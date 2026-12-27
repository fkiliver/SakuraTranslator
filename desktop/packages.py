"""Known upstream Windows packages. URLs, hashes and allowed destinations are not browser input."""

import hashlib
import stat
import sys
from dataclasses import dataclass
from io import BytesIO
from pathlib import Path, PurePosixPath
from zipfile import BadZipFile, ZipFile

import httpx


@dataclass(frozen=True)
class Package:
    title: str
    url: str
    length: int
    sha: str

    @property
    def name(self):
        return self.url.rsplit("/", 1)[-1].replace("%2B", "+")

    def read(self, offline):
        local = Path(offline, self.name)
        if local.is_file():
            if local.stat().st_size != self.length:
                raise ValueError(f"{self.name} 本地安装包大小不符。")
            raw = local.read_bytes()
        else:
            try:
                with httpx.stream(
                    "GET",
                    self.url,
                    follow_redirects=True,
                    timeout=60,
                    headers={"Accept-Encoding": "identity"},
                ) as res:
                    res.raise_for_status()
                    buf = bytearray()
                    for part in res.iter_bytes(65536):
                        if len(buf) + len(part) > self.length:
                            raise ValueError(f"{self.name} 长度超出预期。")
                        buf.extend(part)
                    raw = bytes(buf)
            except httpx.HTTPError:
                raise ValueError(
                    f"无法下载 {self.name}。可按清单下载并放入助手旁的 packages 目录。"
                ) from None
        if len(raw) != self.length or hashlib.sha256(raw).hexdigest() != self.sha:
            raise ValueError(f"{self.name} 校验失败，请核对下载来源和版本。")
        return raw

    def files(self, offline):
        try:
            with ZipFile(BytesIO(self.read(offline))) as archive:
                seen, total = set(), 0
                for entry in archive.infolist():
                    if entry.is_dir():
                        continue
                    path = PurePosixPath(entry.filename)
                    total += entry.file_size
                    if (
                        entry.orig_filename != entry.filename
                        or path.is_absolute()
                        or ".." in path.parts
                        or "\\" in entry.filename
                        or ":" in entry.filename
                        or stat.S_ISLNK(entry.external_attr >> 16)
                        or total > 128 * 1024**2
                        or entry.filename.casefold() in seen
                    ):
                        raise ValueError("依赖包含无效路径或体积异常，已停止。")
                    seen.add(entry.filename.casefold())
                    if entry.filename == "changelog.txt":
                        continue  # don't overwrite the game's own changelog
                    if path.parts[0] not in ("BepInEx", "dotnet") and entry.filename not in (
                        "winhttp.dll",
                        ".doorstop_version",
                        "doorstop_config.ini",
                    ):
                        raise ValueError("依赖包含预期范围外的文件。")
                    yield entry.filename, archive.read(entry)
        except BadZipFile:
            raise ValueError(f"{self.name} 压缩包损坏。") from None


MONO = "https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/"
IL2CPP = "https://builds.bepinex.dev/projects/bepinex_be/794/"
XUNITY = "https://github.com/bbepis/XUnity.AutoTranslator/releases/download/v5.6.4/"

LOADERS = {
    ("Mono", "x64"): Package(
        "BepInEx 5.4.23.6",
        MONO + "BepInEx_win_x64_5.4.23.6.zip",
        642076,
        "6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755",
    ),
    ("Mono", "x86"): Package(
        "BepInEx 5.4.23.6",
        MONO + "BepInEx_win_x86_5.4.23.6.zip",
        641457,
        "a4024dafaca5d3784097e34b3c2921415030c0b461e52f30053ed8914be9622d",
    ),
    ("IL2CPP", "x64"): Package(
        "BepInEx 6 · BE 794",
        IL2CPP + "BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794%2B54792c7.zip",
        40460870,
        "0db23e255f957d8c8e1eb5fa4c3a02487b14b9440eb2864abf30e9ec76ca1f60",
    ),
    ("IL2CPP", "x86"): Package(
        "BepInEx 6 · BE 794",
        IL2CPP + "BepInEx-Unity.IL2CPP-win-x86-6.0.0-be.794%2B54792c7.zip",
        37564750,
        "926a28ee84976c8c26a45a3dbc706f5ae8abdd019dd0ed6bd3f1beafc1e6bfdc",
    ),
}
TRANSLATORS = {
    "Mono": Package(
        "XUnity 5.6.4",
        XUNITY + "XUnity.AutoTranslator-BepInEx-5.6.4.zip",
        760364,
        "95e242dc842f09ef1fda87c2d3092fcae5e79141c030f32b7a1fb570065865d7",
    ),
    "IL2CPP": Package(
        "XUnity 5.6.4",
        XUNITY + "XUnity.AutoTranslator-BepInEx-IL2CPP-5.6.4.zip",
        764228,
        "0f3419c7c68bb0aa664bb594efeae15ad7c557e912f9d079f59d184282e7af6d",
    ),
}


def resources():
    """Use only DLLs shipped in this build, never ones discovered in the selected game."""
    here = Path(__file__).resolve().parents[1]
    offline = (Path(sys.executable).parent if getattr(sys, "frozen", False) else here) / "packages"
    plugins = {"Mono": here / "Mono/SakuraTranslate.dll", "IL2CPP": here / "IL2CPP/SakuraTranslate.dll"}
    if not getattr(sys, "frozen", False):
        for key, folder in (("Mono", "Release/net3.5"), ("IL2CPP", "IL2CPPRelease/net6.0")):
            build = here / "SakuraTranslate/bin" / folder / "SakuraTranslate.dll"
            if build.is_file():
                plugins[key] = build
    return plugins, offline
