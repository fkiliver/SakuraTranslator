"""Remember the last completed install per selected game, outside the game tree.

Receipts contain only relative paths and checksums. Never take a restore path from a
game directory, the browser, or a backup archive. Every file must still match when undo runs.
"""

import hashlib
import json
import os
import re
from pathlib import Path, PurePosixPath
from tempfile import NamedTemporaryFile

from .game import checked
from .install import Entry, Install

_BACKUP = re.compile(r"\.sakura-backups/[0-9]{8}-[0-9]{6}-[0-9a-f]{8}")
_DIGEST = re.compile(r"[0-9a-f]{64}")


def storage():
    home = os.environ.get("LOCALAPPDATA") if os.name == "nt" else os.environ.get("XDG_STATE_HOME")
    return Path(home) if home else Path.home() / ".local/state"


def _file(game):
    key = hashlib.sha256(os.fsencode(os.path.normcase(str(game.root)))).hexdigest()
    return checked(storage(), "SakuraRPGTools/installs/" + key + ".json")


def _serialize(action):
    return {
        "version": 1,
        "backup": action.backup,
        "runtime": action.game.runtime,
        "loader": action.game.loader,
        "arch": action.game.arch,
        "executable": list(action.game.executable),
        "entries": [
            [c.target, c.before.hex() if c.before else None, c.digest.hex()] for c in action.applied
        ],
        "folders": action.created,
    }


def save(action):
    """If a portable/locked user profile is not writable, keep the in-session undo available."""
    try:
        path = _file(action.game)
        path.parent.mkdir(parents=True, exist_ok=True)
        tmp = None
        try:
            with NamedTemporaryFile("w", dir=path.parent, encoding="utf8", delete=False) as f:
                tmp = Path(f.name)
                json.dump(_serialize(action), f)
                f.flush()
                os.fsync(f.fileno())
            os.replace(tmp, path)
            return True
        finally:
            if tmp:
                tmp.unlink(missing_ok=True)
    except (OSError, ValueError):
        return False


def _allowed(game, name, before):
    if name in (game.plugin, game.config):
        return True
    if game.loader != "BepInEx" or before is not None:
        return False
    return name.startswith(
        ("BepInEx/core/", "BepInEx/patchers/", "BepInEx/plugins/XUnity.", "dotnet/")
    ) or name in (
        "winhttp.dll",
        ".doorstop_version",
        "doorstop_config.ini",
        "BepInEx/plugins/README (AutoTranslator).md",
    )


def recover(game):
    try:
        path = _file(game)
        if not path.is_file() or path.stat().st_size > 1024 * 1024:
            return None
        doc = json.loads(path.read_text(encoding="utf-8"))
        if (
            doc["version"] != 1
            or doc["runtime"] != game.runtime
            or doc["loader"] != game.loader
            or doc["arch"] != game.arch
            or doc["executable"] != list(game.executable)
            or not _BACKUP.fullmatch(doc["backup"])
            or not isinstance(doc["entries"], list)
            or not 0 < len(doc["entries"]) <= 2048
            or not isinstance(doc["folders"], list)
        ):
            return None
        action = Install(game, {}, None)
        action.backup = doc["backup"]
        ancestors, seen = set(), set()
        for name, before, digest in doc["entries"]:
            if (
                not _allowed(game, name, before)
                or not _DIGEST.fullmatch(digest)
                or before is not None
                and not _DIGEST.fullmatch(before)
                or name.casefold() in seen
                or PurePosixPath(name).as_posix() != name
            ):
                return None
            game.path(name)
            seen.add(name.casefold())
            ancestors.update(p.as_posix() for p in PurePosixPath(name).parents if p.parts)
            action.applied.append(
                Entry(name, bytes.fromhex(before) if before else None, b"", bytes.fromhex(digest))
            )
        if any(name not in ancestors for name in doc["folders"]):
            return None
        action.created = doc["folders"]
        return action
    except (KeyError, TypeError, ValueError, AttributeError, RecursionError, OSError):
        return None


def forget(game, backup):
    # Do not remove a newer receipt written by a different assistant session.
    try:
        path = _file(game)
        if path.is_file() and path.stat().st_size <= 1024 * 1024:
            saved = json.loads(path.read_text(encoding="utf-8"))
            if isinstance(saved, dict) and saved.get("backup") == backup:
                path.unlink()
    except (ValueError, RecursionError, OSError):
        pass
