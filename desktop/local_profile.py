"""Shared, opt-in default for the two local desktop apps. No API key or game data."""

import json
import math
import os
import re
import stat
from pathlib import Path
from tempfile import NamedTemporaryFile
from threading import Lock
from typing import Literal
from urllib.parse import urlsplit

from pydantic import BaseModel, ConfigDict

_PROFILES = {"galtransl:4", "galtransl:3.8", "galtransl:3.7", "sakura:2.0beta1", "sakura:1.0"}
_ROUTES = {"chat_completions": "/v1/chat/completions", "responses": "/v1/responses"}
_LOCK = Lock()


def _location():
    base = os.environ.get("LOCALAPPDATA") if os.name == "nt" else os.environ.get("XDG_CONFIG_HOME")
    return (Path(base) if base else Path.home() / ".config") / "SakuraRPGTools" / "model-profile.json"


def _valid(doc):
    if not isinstance(doc, dict) or type(doc.get("version")) is not int or doc["version"] not in (1, 2):
        return False
    fields = {"version", "endpoint", "model", "profile", "protocol"}
    if doc["version"] == 2:
        fields.update(("temperature", "top_p"))
        for key, maximum in (("temperature", 2), ("top_p", 1)):
            value = doc.get(key)
            if value is not None and (
                type(value) not in (int, float) or not 0 <= value <= maximum or not math.isfinite(value)
            ):
                return False
    if set(doc) != fields or any(
        not isinstance(doc[k], str) for k in ("endpoint", "model", "profile", "protocol")
    ):
        return False
    if doc["profile"] not in _PROFILES or doc["protocol"] not in _ROUTES:
        return False
    name, url = doc["model"], doc["endpoint"]
    if (
        not name.strip()
        or len(name) > 512
        or re.search(r"[\x00-\x1f\x7f-\x9f\u2028-\u202e\u2066-\u2069\ud800-\udfff]", name)
    ):
        return False
    if len(url) > 1024 or not re.fullmatch(
        r"https?://[^/?#@\\\s]+/v1/(?:chat/completions|responses)/?", url
    ):
        return False
    try:
        parts = urlsplit(url)
        return (
            bool(parts.hostname)
            and parts.port != 0
            and parts.path.rstrip("/") == _ROUTES[doc["protocol"]]
            and parts.username is None
            and all(32 < ord(c) < 127 for c in url)
        )
    except ValueError:
        return False


def _link(path):
    try:
        return path.is_symlink() or bool(
            getattr(path.lstat(), "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT
        )
    except FileNotFoundError:
        return False


class LocalProfile(BaseModel):
    model_config = ConfigDict(extra="forbid")
    action: Literal["read", "save", "clear"]
    profile: dict | None = None

    def run(self):
        with _LOCK:
            try:
                return self._run(_location())
            except (OSError, UnicodeError, json.JSONDecodeError, RecursionError):
                raise ValueError("读写本机模型预设失败，请检查文件格式与权限。") from None

    def _run(self, path):
        if _link(path.parent) or _link(path):
            raise ValueError("默认预设路径不能指向目录链接。")
        if self.action == "save":
            if not _valid(self.profile):
                raise ValueError("默认模型只能保存标准接口地址、模型、模板、协议与采样参数。")
            path.parent.mkdir(exist_ok=True, parents=True)
            tmp = None
            try:
                with NamedTemporaryFile("w", dir=path.parent, encoding="utf-8", delete=False) as fp:
                    tmp = Path(fp.name)
                    json.dump(self.profile, fp, ensure_ascii=False, indent=2, allow_nan=False)
                os.replace(tmp, path)
            finally:
                if tmp:
                    tmp.unlink(missing_ok=True)
            return self.profile
        if not path.exists():
            return None
        if not path.is_file() or path.stat().st_size > 16384:
            raise ValueError("本机模型预设不可用。")
        saved = json.loads(path.read_text(encoding="utf-8-sig"))
        if not _valid(saved):
            raise ValueError("本机模型预设格式不受支持，请重新保存。")
        if self.action == "clear":
            path.unlink()
            return None
        return saved
