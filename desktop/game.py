"""Recognize a single Windows Unity game without executing anything in its directory."""

import stat
import struct
from dataclasses import dataclass
from pathlib import Path, PurePosixPath

from .packages import LOADERS, TRANSLATORS
from .settings import MAX_INI_BYTES


def checked(root, relative):
    """Constrain every inspected path to the chosen game, including on Windows."""
    bits = PurePosixPath(relative)
    if (
        bits.is_absolute()
        or ".." in bits.parts
        or ":" in str(relative)
        or "\\" in str(relative)
        or not bits.parts
        or any(part.rstrip(". ") != part for part in bits.parts)
    ):
        raise ValueError("安装目标路径无效。")
    current = root
    for part in ("", *bits.parts):
        current = current / part
        try:
            meta = current.lstat()
        except FileNotFoundError:
            continue
        if (
            not (stat.S_ISDIR(meta.st_mode) or stat.S_ISREG(meta.st_mode))
            or getattr(meta, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT
        ):
            raise ValueError("所选游戏包含目录链接或特殊文件，已停止操作。")
    return current


def architecture(file):
    with file.open("rb") as exe:
        if exe.read(2) == b"MZ":
            exe.seek(60)
            offset = exe.read(4)
            if len(offset) == 4:
                exe.seek(struct.unpack("<I", offset)[0])
                if exe.read(4) == b"PE\0\0":
                    kind = {b"\x4c\x01": "x86", b"\x64\x86": "x64"}.get(exe.read(2))
                    if kind:
                        return kind
    raise ValueError("未识别出 Windows x86 或 x64 游戏程序，不能自动匹配加载器。")


def identity(program):
    """An update at the same path invalidates pending installation and restore decisions."""
    info = program.stat()
    return (info.st_dev, info.st_ino, info.st_size, info.st_mtime_ns)


@dataclass(frozen=True)
class Game:
    root: Path
    name: str
    runtime: str
    arch: str
    loader: str
    config: str
    plugin: str
    packages: tuple
    executable: tuple

    def path(self, relative):
        return checked(self.root, relative)

    def ini(self):
        path = self.path(self.config)
        if not path.exists():
            return b""
        if not path.is_file() or path.stat().st_size > MAX_INI_BYTES:
            raise ValueError("配置路径不可读或超过 8 MiB。")
        return path.read_bytes()

    def describe(self, offline):
        # A working custom bootstrap may also load BepInEx. Do not overwrite it.
        existing_loader = (
            self.loader == "BepInEx" and LOADERS[self.runtime, self.arch] not in self.packages
        )
        missing = [
            name
            for name in ("winhttp.dll", "doorstop_config.ini")
            if existing_loader and not self.path(name).is_file()
        ]
        return {
            "missing_bootstrap": missing,
            "name": self.name,
            "runtime": self.runtime,
            "arch": self.arch,
            "loader": self.loader,
            "config": self.config,
            "plugin": self.plugin,
            "installed": self.path(self.plugin).is_file(),
            "packages": [
                {
                    "title": p.title,
                    "name": p.name,
                    "size": p.length,
                    "url": p.url,
                    "local": (offline / p.name).is_file(),
                }
                for p in self.packages
            ],
        }


def detect(root):
    root = Path(root).absolute()
    if not root.is_dir():
        raise ValueError("请选择包含游戏 EXE 的根目录。")
    candidates = []
    for folder in root.glob("*_Data"):
        name = folder.name[:-5]
        if name and checked(root, folder.name).is_dir() and checked(root, name + ".exe").is_file():
            candidates.append(name)
    if len(candidates) != 1:
        if len(candidates) > 1:
            raise ValueError("该目录下有多个游戏程序和对应的数据目录，无法唯一判断安装目标。")
        if (root / "www/data/System.json").is_file() or (root / "data/System.json").is_file():
            raise ValueError("这是 RPG Maker 游戏。请改用 RPGMaker 工作台的「选择游戏目录」。")
        raise ValueError("未找到成对的 游戏名.exe 与 游戏名_Data，请选择 Windows Unity 游戏根目录。")
    name = candidates[0]
    arch = architecture(checked(root, name + ".exe"))
    data = name + "_Data/"
    managed = data + "Managed/"

    def file(path):
        return checked(root, path).is_file()

    dll = file("GameAssembly.dll")
    metadata = checked(root, data + "il2cpp_data").is_dir()
    mono = file(managed + "UnityEngine.dll") or file(managed + "UnityEngine.CoreModule.dll")
    if dll != metadata or mono and dll or not (mono or dll):
        raise ValueError("Unity 运行环境标记不完整或冲突，请先核对 Managed 与 il2cpp_data。")
    runtime = "IL2CPP" if dll else "Mono"
    plugins = "BepInEx/plugins/XUnity.AutoTranslator/"
    rei_config = "AutoTranslator/Config.ini"
    rei = (
        file(rei_config)
        or file(managed + "XUnity.AutoTranslator.Plugin.Core.dll")
        or checked(root, "ReiPatcher").exists()
        or file("SetupReiPatcherAndAutoTranslator.exe")
    )
    packages = []
    if rei:
        if (
            dll
            or checked(root, "BepInEx").exists()
            or not file(managed + "XUnity.AutoTranslator.Plugin.Core.dll")
        ):
            raise ValueError("检测到不完整或并存的 ReiPatcher / BepInEx，请先确认实际使用的安装方式。")
        loader = "ReiPatcher"
        ini, translators = rei_config, managed + "Translators/"
    else:
        loader = "BepInEx"
        ini, translators = "BepInEx/config/AutoTranslatorConfig.ini", plugins + "Translators/"
        has5 = file("BepInEx/core/BepInEx.dll")
        has6 = file("BepInEx/core/BepInEx.Unity.IL2CPP.dll")
        if (has5 and dll) or (has6 and mono) or checked(root, "MelonLoader").exists():
            raise ValueError("现有加载器与目标环境冲突，已保留所有文件。请手动核对安装方式。")
        if not (has5 or has6):
            if any(
                checked(root, p).exists()
                for p in (
                    "BepInEx",
                    "winhttp.dll",
                    "doorstop_config.ini",
                    ".doorstop_version",
                    "version.dll",
                    "dobby.dll",
                )
            ):
                raise ValueError("已有其他加载器或未完成的安装，无法安全安装 BepInEx。请先核对现有文件。")
            if dll and checked(root, "dotnet").exists():
                raise ValueError("游戏已有 dotnet 目录，避免版本冲突，请手工安装 BepInEx。")
            packages.append(LOADERS[runtime, arch])
        elif file("winhttp.dll") and architecture(checked(root, "winhttp.dll")) != arch:
            raise ValueError("现有加载器与游戏程序位数不同。")
        expected = "XUnity.AutoTranslator.Plugin.BepInEx" + ("-IL2CPP" if dll else "") + ".dll"
        other = "XUnity.AutoTranslator.Plugin.BepInEx" + ("" if dll else "-IL2CPP") + ".dll"
        if file(plugins + other):
            raise ValueError("已有 XUnity 插件与游戏运行环境不匹配。")
        if not (file(plugins + expected) and file(plugins + "XUnity.AutoTranslator.Plugin.Core.dll")):
            if checked(root, plugins).exists():
                raise ValueError("已有 XUnity 目录缺少所需组件，请先修复 XUnity。")
            packages.append(TRANSLATORS[runtime])
    plugin = translators + "SakuraTranslate.dll"
    alternate = translators + "SakuraTranslate_IL2CPP.dll"
    if file(alternate):
        if mono or file(plugin):
            raise ValueError("检测到重复或不匹配的 Sakura DLL，请先移出旧版本。")
        plugin = alternate
    return Game(
        root,
        name,
        runtime,
        arch,
        loader,
        ini,
        plugin,
        tuple(packages),
        identity(checked(root, name + ".exe")),
    )
