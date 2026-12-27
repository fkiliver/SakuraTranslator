"""Game-local options shared by the native workbench and the standalone assistant."""

import json
import re
from typing import Literal

from pydantic import BaseModel, ConfigDict, Field

from .settings import decode, validate_buttons


Compatibility = Literal["preserve", "core", "text", "imgui"]


class Strategy(BaseModel):
    """Deliberate allowlist. Provider, host, key, raw INI and service options never enter the database."""

    model_config = ConfigDict(extra="forbid", strict=True)
    HistoryMode: Literal["Dialogue", "Smart", "Story"]
    HistorySize: int = Field(ge=0, le=10)
    HistoryChars: int = Field(ge=16, le=32768)
    HistoryTimeoutSeconds: int = Field(ge=1, le=3600)
    ProtectGameText: bool
    FixDegeneration: bool
    EnableShortDelay: bool
    DisableSpamChecks: bool
    Debug: bool
    KeepOriginal: list[str]
    ImageButtonLabels: dict[str, str] = Field(default_factory=dict, max_length=64)
    ComponentMode: Compatibility = "preserve"
    DictMode: Literal["None", "MatchOriginalText", "Full"]
    Dict: dict[str, str | list[str]]


def defaults():
    return dict(
        HistoryMode="Story",
        HistorySize=6,
        HistoryChars=2048,
        HistoryTimeoutSeconds=120,
        ProtectGameText=True,
        FixDegeneration=True,
        EnableShortDelay=False,
        DisableSpamChecks=False,
        Debug=False,
        KeepOriginal=[],
        ImageButtonLabels={},
        ComponentMode="preserve",
        DictMode="MatchOriginalText",
        Dict={},
    )


def _unique(pairs):
    result = dict(pairs)
    if len(result) != len(pairs):
        raise ValueError("配置中有重复的映射。")
    return result


def read_sakura(raw):
    """Never use an address, key or path from a game for a connection."""
    current = ""
    result = {}
    for line in decode(raw).splitlines():
        header = re.fullmatch(r"\s*\[([^\]]+)\]\s*(?:[;#].*)?", line)
        if header:
            current = header[1].strip().lower()
        elif current == "sakura" and not line.lstrip().startswith(("#", ";")) and "=" in line:
            name, value = line.split("=", 1)
            key = name.strip().lower()
            if key in result:
                raise ValueError("Sakura 配置有重复选项，请先核对 INI 文件。")
            result[key] = value.strip()
    return result


def from_ini(entries, *, current=None):
    options = checked(current) if current is not None else defaults()
    for key, example in list(options.items()):
        raw = entries.get(key.lower())
        if raw is None or key == "ComponentMode":
            continue
        try:
            if isinstance(example, bool):
                value = {"true": True, "false": False}[raw.lower()]
            elif isinstance(example, int):
                value = int(raw)
            elif isinstance(example, (dict, list)):
                value = json.loads(raw, object_pairs_hook=_unique) if raw else type(example)()
            else:
                values = ("Dialogue", "Smart", "Story", "None", "MatchOriginalText", "Full")
                value = next((v for v in values if v.lower() == raw.lower()), raw)
            options[key] = value
        except (ValueError, KeyError, RecursionError):
            raise ValueError(f"游戏内的 {key} 无法识别，请先核对 INI。") from None
    return checked(options)


def checked(options):
    try:
        result = Strategy.model_validate(options).model_dump()
    except ValueError:
        raise ValueError("翻译策略格式或参数超出范围，请检查配置。") from None
    validate_buttons(dump(result["ImageButtonLabels"]))
    if any(not item.strip() or re.search(r"[\r\n\0]", item) for item in result["KeepOriginal"]):
        raise ValueError("保留原文的标签需每行填写一条。")
    return result


def dump(value):
    return json.dumps(value, ensure_ascii=False, separators=(",", ":"), allow_nan=False) if value else ""


def plugin_options(options):
    """ComponentMode belongs to XUnity, other fields to the Sakura section."""
    return {
        name: dump(value) if isinstance(value, (dict, list)) else str(value)
        for name, value in checked(options).items()
        if name != "ComponentMode"
    }
