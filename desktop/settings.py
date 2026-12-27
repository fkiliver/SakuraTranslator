"""Patch only translation-related INI keys. Preserve the game's other sections and comments."""

import re
from urllib.parse import urlsplit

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


def merge(raw, settings):
    if set(settings) - KEYS or any(
        not isinstance(v, str) or re.search(r"[\r\n\0]", v) for v in settings.values()
    ):
        raise ValueError("插件配置含未知字段或换行。")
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
    return eol.join(output).encode("utf-8")
