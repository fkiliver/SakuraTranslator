"""Build a plan before touching the game. Never replace unrelated plugins or loader files."""

import hashlib
import os
from dataclasses import dataclass
from datetime import datetime
from pathlib import Path
from tempfile import NamedTemporaryFile
from uuid import uuid4

from .game import detect, identity
from .settings import merge


def fingerprint(path):
    if not path.exists():
        return None
    if not path.is_file():
        raise ValueError(f"{path.name} 不是普通文件。")
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").digest()


@dataclass
class Entry:
    target: str
    before: bytes | None
    after: bytes
    digest: bytes

    def describe(self):
        return {"file": self.target, "action": "更新" if self.before else "新增", "size": len(self.after)}


class Install:
    def __init__(self, game, plugins, offline):
        self.game = game
        self.plugins, self.offline = plugins, offline
        self.config = game.ini()
        self.plugin = fingerprint(game.path(game.plugin))
        self.changes = []
        self.applied = []
        self.created = []
        self.backup = ".sakura-backups/" + datetime.now().strftime("%Y%m%d-%H%M%S-") + uuid4().hex[:8]

    def verify(self):
        if (
            detect(self.game.root) != self.game
            or self.game.ini() != self.config
            or (fingerprint(self.game.path(self.game.plugin)) != self.plugin)
        ):
            raise ValueError("游戏、配置或插件已发生变化，请重新选择游戏并确认。")

    def prepare(self, settings, compatibility="preserve"):
        if self.applied:
            raise ValueError("已完成安装，请重新识别目录后再更新。")
        # A rejected edit must not leave the previous preview eligible for apply().
        self.changes.clear()
        self.verify()
        game = self.game
        if settings.get("ImageButtonLabels") and game.runtime != "Mono":
            raise ValueError("图片按钮中文标签仅支持 Mono，请先清空映射。普通文字组件预设仍可用。")
        config = merge(self.config, settings, compatibility)
        plugin = self.plugins[game.runtime]
        if not plugin.is_file():
            raise ValueError("缺少匹配的 Sakura 插件。请使用完整助手或先编译对应的 DLL。")
        changes, seen = [], set()

        def add(name, content, replace=False):
            if name.casefold() in seen:
                raise ValueError("安装包中存在重复目标，已停止。")
            seen.add(name.casefold())
            target = game.path(name)
            previous, digest = fingerprint(target), hashlib.sha256(content).digest()
            if previous == digest:
                return
            if previous and not replace:
                raise ValueError(f"{name} 已存在且内容不同，已保留原文件。请先核对已有组件。")
            changes.append(Entry(name, previous, content, digest))

        for package in game.packages:
            for name, payload in package.files(self.offline):
                add(name, payload)
        add(game.plugin, plugin.read_bytes(), True)
        add(game.config, config, True)
        self.changes = changes
        return [c.describe() for c in changes]

    def _create_parents(self, path):
        dirs = []
        parent = path.parent
        while not parent.exists():
            dirs.append(parent)
            parent = parent.parent
        for folder in reversed(dirs):
            folder.mkdir()
            self.created.append(folder.relative_to(self.game.root).as_posix())

    def _store(self, name, content, previous):
        target = self.game.path(name)
        self._create_parents(target)
        with NamedTemporaryFile(dir=target.parent, prefix=".sakura-", suffix=".tmp", delete=False) as f:
            temp = Path(f.name)
            try:
                f.write(content)
                f.flush()
                os.fsync(f.fileno())
            except BaseException:
                f.close()
                temp.unlink(missing_ok=True)
                raise
        try:
            if previous != fingerprint(self.game.path(name)):
                raise ValueError(f"{name} 在写入期间已更改。")
            if previous is not None:
                os.replace(temp, target)
            elif os.name == "nt":
                os.rename(temp, target)  # Windows never replaces a file with rename
            else:
                os.link(temp, target)
        finally:
            temp.unlink(missing_ok=True)

    def _original(self, change):
        return self.game.path(self.backup + "/" + change.target + ".bak")

    def apply(self):
        if not self.changes or self.applied:
            raise ValueError("没有可执行的安装计划。")
        self.verify()
        for change in self.changes:
            if fingerprint(self.game.path(change.target)) != change.before:
                raise ValueError(f"{change.target} 在预览后发生了变化。请重新识别。")
        try:
            for change in self.changes:
                if change.before is not None:
                    dest = self._original(change)
                    dest.parent.mkdir(parents=True, exist_ok=True)
                    with dest.open("xb") as f:
                        f.write(self.game.path(change.target).read_bytes())
                    if fingerprint(dest) != change.before:
                        raise ValueError("备份校验失败，已停止安装。")
            for change in self.changes:
                self._store(change.target, change.after, change.before)
                self.applied.append(change)
            self._verify_installed()
        except (OSError, ValueError):
            self.undo()
            raise
        return self.backup if any(c.before for c in self.applied) else ""

    def _verify_installed(self):
        for change in self.applied:
            if fingerprint(self.game.path(change.target)) != change.digest:
                raise ValueError(f"{change.target} 与安装内容不同，请手动核对。")
            if change.before and fingerprint(self._original(change)) != change.before:
                raise ValueError("原始备份已变化，不能直接还原。")

    def undo(self):
        # Never remove an edited file. Retain backups even after a successful undo.
        if identity(self.game.path(self.game.name + ".exe")) != self.game.executable:
            raise ValueError("游戏程序已更新，无法按上一次安装记录还原。请手动核对备份。")
        self._verify_installed()
        while self.applied:
            change = self.applied[-1]
            if change.before:
                self._store(change.target, self._original(change).read_bytes(), change.digest)
            else:
                path = self.game.path(change.target)
                if fingerprint(path) != change.digest:
                    raise ValueError("检测到安装后修改，已停止撤销。")
                path.unlink()
            self.applied.pop()
        for name in reversed(self.created):
            try:
                self.game.path(name).rmdir()  # only directories we created and still empty
            except OSError:
                pass
        self.created.clear()
        self.changes.clear()
