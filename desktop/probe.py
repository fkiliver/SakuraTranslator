"""Explicit model probes use only a fixed greeting. Never forward the game INI or glossary."""

import json
from typing import Literal
from urllib.parse import urlunsplit

import httpx
from pydantic import BaseModel, ConfigDict, Field, SecretStr

from .settings import validate_endpoint


class Probe(BaseModel):
    model_config = ConfigDict(extra="forbid")
    endpoint: str
    protocol: Literal["ChatCompletions", "Responses"] = "ChatCompletions"
    model: str = ""
    key: SecretStr = SecretStr("")
    profile: str = "Sakura:2.0beta1"
    temperature: float | None = Field(None, ge=0, le=2)
    top_p: float | None = Field(None, ge=0, le=1)
    timeout: int = Field(60, ge=1, le=120)
    limit: int = Field(512, ge=1, le=1048576)

    def payload(self):
        if not self.model.strip():
            raise ValueError("请填写模型 ID。")
        gal = self.profile.lower().startswith("galtransl:")
        messages = []
        prompt = "将下面的日文文本翻译成中文：こんにちは"
        if gal:
            messages.append(
                {"role": "system", "content": "你是一个视觉小说翻译模型，将日文翻译成简体中文。"}
            )
            prompt = "参考以下术语表（可为空，格式为src->dst #备注）：\n\n根据以上术语表的对应关系和备注，结合历史剧情和上下文，将下面的文本从日文翻译成简体中文：\nこんにちは"
        elif not self.profile.lower().startswith("sakura:2"):
            messages.append(
                {"role": "system", "content": "你是一个轻小说翻译模型，可以流畅地将日文翻译成简体中文。"}
            )
        messages.append({"role": "user", "content": prompt})
        if self.protocol == "Responses":
            return {
                "model": self.model,
                "input": messages,
                "stream": False,
                "store": False,
                "max_output_tokens": self.limit,
            }
        temperature, top_p = (0.3, 0.8) if gal else (0.1, 0.3)
        return {
            "model": self.model,
            "messages": messages,
            "stream": False,
            "max_tokens": self.limit,
            "temperature": temperature if self.temperature is None else self.temperature,
            "top_p": top_p if self.top_p is None else self.top_p,
        }

    def run(self, listing=False):
        url = self.endpoint
        parts = validate_endpoint(url)
        if listing:
            if parts.query or parts.path.rstrip("/") not in (
                "",
                "/v1",
                "/v1/chat/completions",
                "/v1/responses",
            ):
                raise ValueError("自定义网关请直接填写模型 ID。")
            url = urlunsplit((parts.scheme, parts.netloc, "/v1/models", "", ""))
        secret = self.key.get_secret_value().strip()
        if any(ord(c) < 33 or ord(c) > 126 for c in secret):
            raise ValueError("请检查临时密钥。")
        headers = {"Authorization": "Bearer " + secret} if secret else {}
        payload = None if listing else self.payload()
        try:
            with httpx.stream(
                "GET" if listing else "POST",
                url,
                json=payload,
                headers=headers,
                timeout=min(10, self.timeout) if listing else self.timeout,
                trust_env=False,
                follow_redirects=False,
            ) as res:
                res.raise_for_status()
                raw = bytearray()
                for chunk in res.iter_bytes(65536):
                    raw.extend(chunk)
                    if len(raw) > 2 * 1024**2:
                        raise ValueError("模型响应超过 2 MiB。")
        except httpx.HTTPStatusError as exc:
            raise ValueError(
                f"接口返回 HTTP {exc.response.status_code}，请核对地址、权限与模型 ID。"
            ) from None
        except httpx.TimeoutException:
            raise ValueError("模型请求超时，请检查服务和超时设置。") from None
        except (httpx.HTTPError, httpx.InvalidURL):
            raise ValueError("模型连接失败，请核对主机、端口和协议。") from None
        try:
            doc = json.loads(raw)
            if listing:
                names = [
                    r["id"]
                    for r in doc["data"]
                    if isinstance(r, dict) and isinstance(r.get("id"), str) and r["id"].strip()
                ]
                if not names:
                    raise KeyError
                return {"models": list(dict.fromkeys(names))[:2000]}
            if self.protocol == "Responses":
                if doc.get("status") not in (None, "completed"):
                    raise KeyError
                answer = "".join(
                    c["text"]
                    for m in doc["output"]
                    if m.get("type") == "message" and m.get("role") == "assistant"
                    for c in m["content"]
                    if c.get("type") == "output_text"
                )
            else:
                choice = doc["choices"][0]
                if choice.get("finish_reason") not in (None, "stop", "eos"):
                    raise KeyError
                answer = choice["message"]["content"]
            if not isinstance(answer, str) or not answer.strip() or "<think>" in answer.lower():
                raise KeyError
            return {"translation": answer.strip()[:500]}
        except (ValueError, AttributeError, KeyError, IndexError, TypeError, RecursionError):
            raise ValueError("模型响应没有可用内容，请检查协议、输出上限与模型。") from None
