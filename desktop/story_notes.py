"""Reviewed, project-local facts for the current source text."""

import re
import unicodedata

_ANCHOR = re.compile(r"[\u3041-\u3096\u30a1-\u30fa\u3400-\u4dbf\u4e00-\u9fff\uff66-\uff9d]")
_RESERVED = frozenset("<>[]{}|=\\`#%()¥￥｜")
_PROMPT = re.compile(
    r"(?:^|\s)(?:system|developer|assistant|user|tool|javascript|vbscript)\s*[:：]"
    r"|控制符【\d+】|⟦[SM]\d+⟧",
    re.IGNORECASE,
)


def _units(text):
    return len(text.encode("utf-16-le")) // 2


def _plain(text, minimum, maximum):
    return (
        isinstance(text, str)
        and len(text) <= maximum
        and text == text.strip()
        and not _PROMPT.search(text)
        and not any(
            c in _RESERVED or unicodedata.category(c) in {"Cc", "Cf", "Cs", "Zl", "Zp"} for c in text
        )
        and minimum <= _units(text) <= maximum
    )


def validate_notes(value: dict) -> dict[str, str]:
    """Return an independent copy, using the Unity runtime's UTF-16 limits."""
    if not isinstance(value, dict) or len(value) > 256:
        raise ValueError("StoryNotes 应为最多 256 条的 JSON 对象")
    for key, note in value.items():
        if not _plain(key, 2, 48) or not _ANCHOR.search(key):
            raise ValueError("剧情锚词应为 2 到 48 个 UTF-16 单元的纯文本，且包含日文假名或汉字")
        if not _plain(note, 1, 128):
            raise ValueError("剧情备注应为 1 到 128 个 UTF-16 单元的单行纯文本")
    return dict(value)
