"""Local game projects. The two Windows tools share this SQLite format.

The browser only passes opaque ids. Never store requests, credentials, game logs, raw
INI files or launch arguments. Each source revision owns an isolated set of edits.
"""

import json
import os
import sqlite3
import stat
import time
import uuid
from contextlib import contextmanager
from pathlib import Path
from typing import Literal

from pydantic import BaseModel, ConfigDict, Field

_FAMILIES = ("rpg", "unity")
_SCHEMA = """
CREATE TABLE IF NOT EXISTS projects (
    id TEXT PRIMARY KEY, family TEXT NOT NULL, engine TEXT NOT NULL,
    root TEXT NOT NULL, path_key TEXT NOT NULL, folder TEXT NOT NULL,
    opened INTEGER NOT NULL DEFAULT 0, touched INTEGER NOT NULL DEFAULT 0,
    installed INTEGER, pinned INTEGER NOT NULL DEFAULT 0, archived INTEGER NOT NULL DEFAULT 0,
    stage TEXT NOT NULL DEFAULT 'auto', note TEXT NOT NULL DEFAULT '',
    meta INTEGER NOT NULL DEFAULT 0, active INTEGER,
    UNIQUE (family, path_key)
);
CREATE TABLE IF NOT EXISTS strategies (
    project TEXT PRIMARY KEY REFERENCES projects(id), rev INTEGER NOT NULL, payload TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS drafts (
    id INTEGER PRIMARY KEY, project TEXT NOT NULL REFERENCES projects(id),
    slot TEXT NOT NULL, stamp TEXT NOT NULL, rev INTEGER NOT NULL DEFAULT 0,
    touched INTEGER NOT NULL, done INTEGER NOT NULL, total INTEGER NOT NULL,
    alerts INTEGER NOT NULL, modified INTEGER NOT NULL, failures INTEGER NOT NULL,
    exported INTEGER NOT NULL DEFAULT 0, options TEXT NOT NULL,
    UNIQUE (project, slot, stamp)
);
CREATE TABLE IF NOT EXISTS edits (
    draft INTEGER NOT NULL REFERENCES drafts(id), source TEXT NOT NULL,
    original TEXT, value TEXT, checked INTEGER NOT NULL,
    PRIMARY KEY(draft,source)
) WITHOUT ROWID;
"""
_COLUMNS = """
SELECT p.*, s.rev AS policy, d.slot,d.rev,d.done,d.total,d.alerts,d.modified,d.failures,d.exported
FROM projects AS p LEFT JOIN strategies AS s ON p.id=s.project LEFT JOIN drafts AS d ON p.active=d.id AND d.project=p.id
"""
_UNAVAILABLE = "工程库暂不可用，请检查本机应用数据目录和磁盘空间。原游戏文件不受影响。"


class Conflict(ValueError):
    """A second window saved a newer revision. Its work must not be silently overwritten."""


class ProjectEdit(BaseModel):
    model_config = ConfigDict(extra="forbid", strict=True)
    id: str = Field(pattern=r"^[0-9a-f]{32}$")
    meta: int = Field(ge=0)
    stage: Literal["auto", "paused", "done"] | None = None
    pinned: bool | None = None
    archived: bool | None = None
    note: str | None = Field(default=None, max_length=500)


def location():
    home = os.environ.get("LOCALAPPDATA") if os.name == "nt" else os.environ.get("XDG_STATE_HOME")
    base = Path(home) if home else Path.home() / ".local/state"
    return base / "SakuraRPGTools" / "projects.sqlite3"


def _linked(path):
    try:
        info = path.lstat()
    except FileNotFoundError:
        return False
    return stat.S_ISLNK(info.st_mode) or bool(
        getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT
    )


@contextmanager
def _transaction(write=False):
    path = location()
    conn = None
    try:
        if _linked(path.parent) or any(
            _linked(Path(str(path) + ext)) for ext in ("", "-wal", "-shm", "-journal")
        ):
            raise ValueError(_UNAVAILABLE)
        path.parent.mkdir(parents=True, exist_ok=True)
        conn = sqlite3.connect(path, timeout=4, isolation_level=None)
        conn.row_factory = sqlite3.Row
        conn.execute("PRAGMA foreign_keys=ON")
        conn.execute("PRAGMA trusted_schema=OFF")
        version = conn.execute("PRAGMA user_version").fetchone()[0]
        if version in (0, 1):
            # The schema is created once, atomically, even if both tools start at once.
            conn.executescript("BEGIN IMMEDIATE;\n" + _SCHEMA + "\nPRAGMA user_version=2;\nCOMMIT;")
        elif version != 2:
            raise ValueError("工程库版本不匹配，请使用与工程库匹配的新版工具。")
        with conn:  # Roll back all writes if the caller or the commit fails.
            conn.execute("BEGIN IMMEDIATE" if write else "BEGIN")
            yield conn
    except (sqlite3.Error, OSError, UnicodeError, OverflowError) as error:
        raise ValueError(_UNAVAILABLE) from error
    finally:
        if conn is not None:
            conn.close()


def _now():
    return time.time_ns() // 1_000_000


def _card(row):
    rpg = row["family"] == "rpg"
    total, done, alerts = row["total"] or 0, row["done"] or 0, row["alerts"] or 0
    modified, failures = row["modified"] or 0, row["failures"] or 0
    has_draft = row["rev"] is not None
    installed = row["installed"]
    if rpg:
        desc = f"已译 {done} / {total}" if total else ("暂无待译文本" if has_draft else "等待提取文本")
        if row["slot"] and row["slot"] != "native":
            desc += " · MTool"
        if failures:
            desc += f" · 失败 {failures}"
        state = (
            "待开始"
            if not total
            else "待翻译"
            if not done
            else "翻译中"
            if done < total
            else "待复核"
            if alerts
            else "已译完"
        )
    else:
        state = "待识别" if installed is None else "已接入" if installed else "待接入"
        desc = state
        if row["policy"]:
            desc += " · 已存策略"
            if not installed:
                state = "已配置"
        if has_draft:
            desc += f" · 缓存已校 {done} / {total}"
            if modified:
                desc += f" · 修改 {modified}"
            if total:
                state = "已校完" if done == total and not alerts else "校对中" if done else "待校对"
    if alerts:
        desc += f" · 待复核 {alerts}"
    manual = {"done": "已完成", "paused": "已暂停"}.get(row["stage"])
    return {
        "id": row["id"],
        "name": Path(row["root"]).name,
        "folder": row["folder"],
        "family": row["family"],
        "engine": row["engine"],
        "note": row["note"],
        "pinned": bool(row["pinned"]),
        "archived": bool(row["archived"]),
        "stage": row["stage"],
        "meta": row["meta"],
        "updated": row["touched"],
        "opened": row["opened"],
        "installed": None if installed is None else bool(installed),
        "status": manual or state,
        "description": desc,
        "draft": has_draft,
        "policy": row["policy"] or 0,
        "slot": row["slot"],
        "done": done,
        "total": total,
        "alerts": alerts,
        "modified": modified,
        "failures": failures,
        "exported": row["exported"] or 0,
    }


def _get(db, project, family=None):
    row = db.execute(_COLUMNS + " WHERE p.id=?", (project,)).fetchone()
    if row is None or (family is not None and row["family"] != family):
        raise ValueError("未找到该工程，请重新扫描游戏库。")
    return row


def catalog(family=None):
    if not location().exists():
        return []
    with _transaction() as db:
        query = _COLUMNS + (" WHERE p.family=?" if family else "")
        rows = db.execute(
            query + " ORDER BY p.archived, p.pinned DESC, p.touched DESC, p.root COLLATE NOCASE",
            (family,) if family else (),
        )
        return [_card(row) for row in rows]


def backup(target):
    """Create a consistent snapshot at a new path selected by the native launcher."""
    if (
        not target.is_absolute()
        or target.suffix.lower() != ".sqlite3"
        or target.name.lower() == "projects.sqlite3"
        and target.parent == location().parent
    ):
        raise ValueError("请选择新的 .sqlite3 备份文件。")
    if not location().is_file():
        raise ValueError("还没有可备份的工程，请先扫描游戏库。")
    try:
        # Reserve the new name before SQLite opens it. Existing files are never replaced.
        with target.open("xb"):
            pass
    except FileExistsError:
        raise ValueError("备份文件已经存在，请另选文件名。") from None
    except OSError:
        raise ValueError("无法创建备份，请检查文件夹权限。") from None
    with _transaction() as source:
        destination = sqlite3.connect(target)
        try:
            source.backup(destination)
            if destination.execute("PRAGMA quick_check").fetchone()[0] != "ok":
                raise ValueError("备份校验失败。请检查可用磁盘空间。")
        finally:
            destination.close()


def _register(db, root, family, engine, folder, opened, installed):
    root = Path(os.path.abspath(root))
    if family not in _FAMILIES or not root.name:
        raise ValueError("请选择游戏目录。")
    key = os.path.normcase(str(root))
    when = _now() if opened else 0
    db.execute(
        """
        INSERT INTO projects(id,family,engine,root,path_key,folder,opened,touched,installed)
        VALUES (?,?,?,?,?,?,?,?,?)
        ON CONFLICT(family,path_key) DO UPDATE SET
            engine=CASE WHEN excluded.opened OR NOT projects.opened THEN excluded.engine ELSE projects.engine END,
            folder=CASE WHEN excluded.opened OR length(projects.folder)>length(excluded.folder)
                        THEN projects.folder ELSE excluded.folder END,
            opened=CASE WHEN excluded.opened THEN excluded.opened ELSE projects.opened END,
            touched=CASE WHEN excluded.opened THEN excluded.touched ELSE projects.touched END,
            installed=COALESCE(excluded.installed,projects.installed)
    """,
        (uuid.uuid4().hex, family, engine, str(root), key, folder, when, when, installed),
    )
    return _card(db.execute(_COLUMNS + " WHERE p.family=? AND p.path_key=?", (family, key)).fetchone())


def register(root, family, engine, installed=None):
    path = Path(root)
    with _transaction(True) as db:
        return _register(db, path, family, engine, path.parent.name, True, installed)


def remember(library):
    """One transaction for the entire scan. Never read game files or replace prior work."""
    result = []
    with _transaction(True) as db:
        for path, label in zip(library.paths, library.labels):
            family = "unity" if label["engine"] in ("Unity", "IL2CPP", "Mono") else "rpg"
            where = (
                (Path(library.root.name) / path.parent.relative_to(library.root)).as_posix()
                if path != library.root
                else path.parent.name
            )
            result.append(_register(db, path, family, label["engine"], where, False, None))
    for label, project in zip(library.labels, result):
        label["project"] = project
    return result


def resolve(project, family):
    with _transaction() as db:
        row = _get(db, project, family)
        root = Path(row["root"])
        if (
            not root.is_absolute()
            or root == root.parent
            or os.path.normcase(str(root)) != row["path_key"]
        ):
            raise ValueError("工程路径异常，请重新选择游戏。")
    if any(_linked(p) for p in (root, *root.parents) if p != p.parent) or not root.is_dir():
        raise ValueError("原游戏目录已移动、不可用或变成了链接。工程和进度仍保留。")
    return root


def edit(body, family=None):
    with _transaction(True) as db:
        row = _get(db, body.id, family)
        if body.meta != row["meta"]:
            raise Conflict("这份工程信息已在其他窗口更新，请刷新工程库后再修改。")
        patch = body.model_dump(exclude_none=True, exclude={"id", "meta"})
        if "note" in patch:
            patch["note"] = patch["note"].replace("\0", "").strip()
        if patch:
            db.execute(
                "UPDATE projects SET pinned=?,archived=?,stage=?,note=?,touched=?,meta=meta+1 WHERE id=?",
                (
                    *(patch.get(k, row[k]) for k in ("pinned", "archived", "stage", "note")),
                    _now(),
                    body.id,
                ),
            )
        return _card(_get(db, body.id))


def _check_strategy_rev(row, rev):
    version = row["policy"] or 0
    if type(rev) is not int or rev != version:
        raise Conflict("另一窗口已更新工程策略，请先导出当前配置，再载入最新策略。")
    return version


def _write_strategy(db, row, rev, options):
    """Check and update a Unity policy inside the caller's write transaction."""
    version = _check_strategy_rev(row, rev)
    try:
        if not isinstance(options, dict):
            raise TypeError
        encoded = json.dumps(options, ensure_ascii=False, separators=(",", ":"), allow_nan=False)
        size = len(encoded.encode("utf-8"))
    except (TypeError, ValueError, RecursionError):
        raise ValueError("工程策略格式无效，请检查词表与配置。") from None
    if size > 8 * 1024 * 1024:
        raise ValueError("工程策略超过 8 MiB，请单独导出词表。")
    db.execute(
        """INSERT INTO strategies(project,rev,payload) VALUES(?,?,?)
        ON CONFLICT(project) DO UPDATE SET rev=excluded.rev,payload=excluded.payload""",
        (row["id"], version + 1, encoded),
    )
    return version + 1


def strategy(project, *, rev=None, options=None):
    """Read or update the Unity strategy independently of any cache draft."""
    with _transaction(options is not None) as db:
        row = _get(db, project, "unity")
        if options is None:
            saved = db.execute("SELECT payload FROM strategies WHERE project=?", (project,)).fetchone()
            return {"rev": row["policy"] or 0, "options": json.loads(saved[0]) if saved else None}
        version = _write_strategy(db, row, rev, options)
        db.execute("UPDATE projects SET touched=? WHERE id=?", (_now(), project))
        return {"rev": version, "project": _card(_get(db, project))}


def connected(project, installed):
    with _transaction(True) as db:
        _get(db, project, "unity")
        db.execute("UPDATE projects SET installed=?,touched=? WHERE id=?", (installed, _now(), project))
        return _card(_get(db, project))


def read(project, slot, stamp, *, previous=False):
    """Load a single revision. Older data is returned only for explicit reuse previews."""
    with _transaction() as db:
        _get(db, project)
        op = "<>" if previous else "="
        row = db.execute(
            "SELECT * FROM drafts WHERE project=? AND slot=? AND stamp"
            + op
            + "? ORDER BY touched DESC,id DESC LIMIT 1",
            (project, slot, stamp),
        ).fetchone()
        if row is None:
            return {"rev": 0, "edits": [], "options": {}}
        edits = db.execute("SELECT source,original,value,checked FROM edits WHERE draft=?", (row["id"],))
        return {
            "rev": row["rev"],
            "edits": [(s, orig, t, bool(ok)) for s, orig, t, ok in edits],
            "options": json.loads(row["options"]),
        }


def prior_version(project, slot, stamp):
    """Metadata only. A source update never imports old translations without a preview."""
    with _transaction() as db:
        row = db.execute(
            "SELECT options FROM drafts WHERE project=? AND slot=? AND stamp<>? "
            "ORDER BY touched DESC, id DESC LIMIT 1",
            (project, slot, stamp),
        ).fetchone()
        return {"options": json.loads(row["options"])} if row is not None else None


def save(
    project,
    slot,
    stamp,
    rev,
    entries,
    *,
    done,
    total,
    alerts,
    modified=0,
    failures=0,
    exported=False,
    options=None,
    strategy_options=None,
    strategy_rev=None,
    expected_strategy_rev=None,
):
    """Commit rows and an optional Unity strategy under one write lock.

    expected_strategy_rev guards edits validated against an unchanged policy, without writing it.
    """
    if (strategy_options is None) != (strategy_rev is None):
        raise ValueError("保存工程策略时请同时提供策略内容和版本。")
    if not (0 <= done <= total and 0 <= alerts <= total and 0 <= modified <= total and failures >= 0):
        raise ValueError("工程统计异常，请重新检查。")
    encoded = (
        json.dumps(options, ensure_ascii=True, separators=(",", ":"), allow_nan=False)
        if options is not None
        else None
    )
    if encoded and len(encoded) > 16 * 1024 * 1024:
        raise ValueError("工程词表过大，请先导出词表。")
    with _transaction(True) as db:
        unity = strategy_options is not None or expected_strategy_rev is not None
        owner = _get(db, project, "unity" if unity else None)
        key = (project, slot, stamp)
        row = db.execute(
            "SELECT id,rev FROM drafts WHERE project=? AND slot=? AND stamp=?", key
        ).fetchone()
        if type(rev) is not int or rev != (row["rev"] if row else 0):
            raise Conflict("另一窗口已保存更新的进度。未覆盖对方的修改，请导出当前副本后重新打开工程。")
        if expected_strategy_rev is not None:
            _check_strategy_rev(owner, expected_strategy_rev)
        result = {"rev": rev + 1}
        if strategy_options is not None:
            result["strategy_rev"] = _write_strategy(db, owner, strategy_rev, strategy_options)
        now = _now()
        if row is None:
            cursor = db.execute(
                """INSERT INTO drafts(project,slot,stamp,rev,touched,done,total,alerts,
                modified,failures,exported,options) VALUES(?,?,?,1,?,?,?,?,?,?,?,?)""",
                (
                    *key,
                    now,
                    done,
                    total,
                    alerts,
                    modified,
                    failures,
                    now if exported else 0,
                    encoded or "{}",
                ),
            )
            draft = cursor.lastrowid
        else:
            draft = row["id"]
            db.execute(
                """UPDATE drafts SET rev=rev+1, touched=?,done=?,total=?,alerts=?,modified=?,
                failures=?,exported=COALESCE(?,exported),options=COALESCE(?,options) WHERE id=?""",
                (now, done, total, alerts, modified, failures, now if exported else None, encoded, draft),
            )
        # Each entry represents the current value relative to the immutable input at this revision.
        db.executemany(
            """INSERT INTO edits(draft,source,original,value,checked) VALUES(?,?,?,?,?)
            ON CONFLICT(draft,source) DO UPDATE SET original=excluded.original,value=excluded.value,checked=excluded.checked""",
            (
                (draft, s, original, value, checked)
                for s, original, value, checked in entries
                if checked or value != original
            ),
        )
        db.executemany(
            "DELETE FROM edits WHERE draft=? AND source=?",
            ((draft, s) for s, original, value, checked in entries if not checked and value == original),
        )
        db.execute("UPDATE projects SET active=?,touched=? WHERE id=?", (draft, now, project))
        result["project"] = _card(_get(db, project))
        return result


def review_position(project, slot, stamp, *, update=None):
    """Optional desktop cursor, isolated from draft revisions and web settings.

    Do not mark an edit or touch project ordering merely because a user read a line.
    Store a row number and fingerprint only. Cache appends keep the same draft key.
    """
    with _transaction(update is not None) as db:
        if update is not None:
            db.execute("""CREATE TABLE IF NOT EXISTS review_positions (
                draft INTEGER PRIMARY KEY REFERENCES drafts(id) ON DELETE CASCADE,
                position INTEGER NOT NULL, fingerprint TEXT NOT NULL)""")
            pos, fingerprint = update
            db.execute(
                """INSERT INTO review_positions(draft,position,fingerprint)
                   SELECT id,?,? FROM drafts WHERE project=? AND slot=? AND stamp=?
                   ON CONFLICT(draft) DO UPDATE SET position=excluded.position, fingerprint=excluded.fingerprint""",
                (pos, fingerprint, project, slot, stamp),
            )
        elif db.execute("SELECT 1 FROM sqlite_master WHERE type='table' AND name='review_positions'").fetchone():
            row = db.execute(
                """SELECT p.position, p.fingerprint FROM review_positions p JOIN drafts d ON d.id=p.draft
                   WHERE d.project=? AND d.slot=? AND d.stamp=?""",
                (project, slot, stamp),
            ).fetchone()
            if row:
                return tuple(row)
    return None
