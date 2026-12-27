"""Patch only translation-related INI keys. Preserve the game's other sections and comments."""

import json
import re
from urllib.parse import urlsplit

from .story_notes import validate_notes

MAX_INI_BYTES = 8 * 1024**2

KEYS = frozenset(
    [
        "ModelName",
        "ModelVersion",
        "Endpoint",
        "ApiProtocol",
        "ApiModel",
        "UseApiKey",
        "TraditionalChinese",
        "MaxConcurrency",
        "RequestTimeoutSeconds",
        "HistorySize",
        "HistoryMode",
        "HistoryChars",
        "HistoryTimeoutSeconds",
        "MaxTokensMode",
        "StaticMaxTokens",
        "DynamicMaxTokensMultiplier",
        "TemperatureOverride",
        "TopPOverride",
        "ProtectGameText",
        "KeepOriginal",
        "StoryNotes",
        "ImageButtonLabels",
        "FixDegeneration",
        "EnableShortDelay",
        "DisableSpamChecks",
        "Debug",
        "DictMode",
        "Dict",
    ]
)


def decode(raw):
    try:
        text = raw.decode("utf-16" if raw.startswith((b"\xff\xfe", b"\xfe\xff")) else "utf-8-sig")
    except UnicodeError:
        raise ValueError("配置编码不受支持。请先备份并转为 UTF-8。") from None
    if "\0" in text:
        raise ValueError("配置包含异常的空字符。")
    return text


def validate_endpoint(endpoint):
    try:
        parts = urlsplit(endpoint)
        if (
            parts.scheme not in ("http", "https")
            or not parts.hostname
            or parts.port == 0
            or parts.username is not None
            or "\\" in parts.netloc
            or parts.fragment
            or re.search(r"[\x00-\x20]", endpoint)
        ):
            raise ValueError
    except ValueError:
        raise ValueError("请填写有效的 HTTP(S) 模型接口地址。") from None
    return parts


def text_frameworks(mode):
    if mode == "preserve":
        return {}
    if mode not in ("core", "text", "imgui"):
        raise ValueError("未知的文字组件预设。")
    entries = {
        "Enable" + kind: "True"
        for kind in ("UGUI", "UIElements", "NGUI", "TextMeshPro", "FairyGUI")
    }
    entries["EnableTextMesh"] = str(mode != "core")
    entries["EnableIMGUI"] = str(mode == "imgui")
    return entries


def parse_json(raw):
    """Refuse duplicate mapping keys even when their JSON escapes differ."""

    def pairs(items):
        result = dict(items)
        if len(result) != len(items):
            raise ValueError("配置中有重复的映射。")
        return result

    return json.loads(raw, object_pairs_hook=pairs)


def validate_buttons(raw):
    if not raw:
        return
    try:
        rules = parse_json(raw)
    except (ValueError, RecursionError):
        raise ValueError("图片按钮映射格式有误或包含重复条目。") from None
    if not isinstance(rules, dict) or len(rules) > 64:
        raise ValueError("图片按钮映射必须为对象，最多 64 条。")
    for key, value in rules.items():
        names = key.split("|")
        if (
            len(names) != 2
            or not isinstance(value, str)
            or len(value) > 40
            or any(
                not part or part.strip() != part or len(part) > 96 or re.search(r"[\x00-\x1f<>|=]", part)
                for part in (*names, value)
            )
        ):
            raise ValueError("请按“按钮名|图片名=中文”填写图片按钮映射。")


def merge(raw, settings, compatibility="preserve"):
    if set(settings) - KEYS or any(
        not isinstance(v, str) or re.search(r"[\r\n\0]", v) for v in settings.values()
    ):
        raise ValueError("插件配置含未知字段或换行。")
    validate_buttons(settings.get("ImageButtonLabels", ""))
    if "StoryNotes" in settings:
        # The legacy assistant can send INI strings directly, outside Strategy.
        try:
            notes = parse_json(settings["StoryNotes"] or "{}")
        except (ValueError, RecursionError):
            raise ValueError("剧情记忆格式有误或包含重复条目。") from None
        notes = validate_notes(notes)
        settings = {
            **settings,
            "StoryNotes": json.dumps(notes, ensure_ascii=False, separators=(",", ":")),
        }
    validate_endpoint(settings.get("Endpoint", ""))
    if not settings.get("ApiModel", "").strip():
        raise ValueError("请先填写模型 ID。")
    text = decode(raw)
    ending = re.search(r"\r\n?|\n", text)
    eol = ending[0] if ending else "\r\n"
    groups = {
        "Service": {"Endpoint": "SakuraTranslate"},
        "General": {"Language": "zh", "FromLanguage": "ja"},
        "Sakura": settings,
    }
    if frameworks := text_frameworks(compatibility):
        groups["TextFrameworks"] = frameworks
    pending = {g.lower(): {k.lower(): (k, v) for k, v in fields.items()} for g, fields in groups.items()}
    sections, known, output, active = set(), set(), [], None

    def flush():
        if active in pending:
            i = len(output)
            while i and not output[i - 1].strip():
                i -= 1
            output[i:i] = [f"{key}={value}" for key, value in pending[active].values()]

    for line in re.split(r"\r\n?|\n", text) if text else []:
        header = re.fullmatch(r"\s*\[([^\]]+)\]\s*(?:[;#].*)?", line)
        if header:
            flush()
            active = header[1].strip().lower()
            if active in pending and active in sections:
                raise ValueError("现有配置含重复分组。请先在配置助手中核对。")
            sections.add(active)
        elif active in pending and (item := re.match(r"^(\s*([^;#=\s][^=]*?)\s*=\s*)", line)):
            key = item[2].lower()
            if (active, key) in known:
                raise ValueError("现有配置中同一选项出现多次。")
            if key in pending[active]:
                known.add((active, key))
                line = item[1] + pending[active].pop(key)[1]
        output.append(line)
    flush()
    for group, fields in groups.items():
        if group.lower() not in sections:
            if output and output[-1].strip():
                output.append("")
            output.extend([f"[{group}]", *(f"{k}={v}" for k, v in fields.items()), ""])
    if raw.strip() and not sections.intersection(pending):
        raise ValueError("配置文件缺少 XUnity 分组，已保留原文件。")
    encoded = eol.join(output).encode("utf-8")
    if len(encoded) > MAX_INI_BYTES:
        raise ValueError("合并后的配置超过 8 MiB，请先精简词表或配置。")
    return encoded
