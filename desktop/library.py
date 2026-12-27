"""A bounded directory index. A scan grants no file writes and reads no game file contents."""

import os
import re
import secrets
import stat
from collections import deque
from dataclasses import dataclass
from pathlib import Path

_MAX_DIRS = 2400
_MAX_DEPTH = 3
_MAX_LISTING = 4000
_SKIP = frozenset(
    {
        "save",
        "saves",
        "logs",
        "cache",
        "node_modules",
        "appdata",
        "windows",
        "system volume information",
        "bepinex",
        "dotnet",
        "melonloader",
        "autotranslator",
        "streamingassets",
        "plugins",
        "js",
        "assets",
        "audio",
        "img",
        "fonts",
        "movies",
        "pictures",
        "graphics",
        "screenshots",
        "localization",
    }
)
_EXPORT = re.compile(r"manualtransfile(?:[._ -].+)?\.json$", re.IGNORECASE)


def _plain(entry):
    meta = entry.stat(follow_symlinks=False)
    return not getattr(meta, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT and (
        stat.S_ISDIR(meta.st_mode) or stat.S_ISREG(meta.st_mode)
    )


def _folder(path):
    return _plain(path) and path.is_dir()


def _file(path):
    try:
        return _plain(path) and path.is_file()
    except FileNotFoundError:
        return False


def _listing(folder):
    names = {}
    with os.scandir(folder) as entries:
        for index, entry in enumerate(entries):
            if index >= _MAX_LISTING:
                raise ValueError("单层条目过多，请选择更小的游戏目录。")
            if not entry.name.startswith((".", "$")):
                names[entry.name.casefold()] = entry
    return names


def _identify(root, items):
    for key, entry in items.items():
        if key.endswith("_data") and key[:-5] + ".exe" in items and _folder(Path(entry.path)):
            return "unity", "IL2CPP" if "gameassembly.dll" in items else "Unity"
    for base in ("www", ""):
        if base and (base not in items or not _folder(root / base)):
            continue
        content = root / base
        data = content / "data"
        if data.exists() and _folder(data) and _file(data / "System.json"):
            js = content / "js"
            mz = js.exists() and _folder(js) and _file(js / "rmmz_core.js")
            return "rpg", "MZ" if mz else "MV" if base else "MV / MZ"
    if any(
        _EXPORT.fullmatch(k)
        and not k.endswith((".progress.json", ".review.json"))
        and v.is_file(follow_symlinks=False)
        for k, v in items.items()
    ):
        return "rpg", "MTool"
    return None


@dataclass
class Library:
    root: Path
    paths: list
    labels: list
    ticket: str
    other: int
    skipped: int
    limited: bool

    def describe(self):
        return {
            "name": self.root.name,
            "games": self.labels,
            "ticket": self.ticket,
            "other": self.other,
            "skipped": self.skipped,
            "limited": self.limited,
        }

    def resolve(self, ticket, index):
        if self.ticket != ticket or type(index) is not int or not 0 <= index < len(self.paths):
            raise ValueError("游戏库已变化，请重新扫描。")
        path = self.paths[index]
        current = self.root
        for name in ("", *path.relative_to(self.root).parts):
            current /= name
            if not _folder(current):
                raise ValueError("游戏目录已变化，请重新扫描。")
        return path


def scan(root, kind):
    """Inspect at most three levels, stopping at the first recognizable game per branch."""
    root = Path(root).absolute()
    if root == root.parent or not _folder(root):
        raise ValueError("请选择游戏库所在的普通文件夹，不能选择盘符根目录或目录链接。")
    result = Library(root, [], [], secrets.token_hex(16), 0, 0, False)
    queue = deque([(root, 0)])
    visited = 0
    while queue:
        path, depth = queue.popleft()
        visited += 1
        try:
            if not _folder(path):
                continue
            items = _listing(path)
            match = _identify(path, items)
            if match:
                target, label = match
                if target == kind or kind == "both":
                    result.paths.append(path)
                    result.labels.append(
                        {
                            "name": path.name,
                            "engine": label,
                            "folder": path.parent.relative_to(root).as_posix() if depth > 1 else "",
                        }
                    )
                else:
                    result.other += 1
                continue
            if depth == _MAX_DEPTH:
                continue
            for key, entry in sorted(items.items()):
                if visited + len(queue) >= _MAX_DIRS:
                    result.limited = True
                    break
                if (
                    key not in _SKIP
                    and not key.endswith("_data")
                    and entry.is_dir(follow_symlinks=False)
                    and _plain(entry)
                ):
                    queue.append((Path(entry.path), depth + 1))
        except (OSError, ValueError):
            if not depth:
                raise
            result.skipped += 1
    return result
