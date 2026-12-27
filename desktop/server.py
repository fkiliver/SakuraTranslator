"""Loopback-only assistant. Only the native chooser and --game can grant game access."""

import argparse
import multiprocessing
import secrets
import socket
import threading
import webbrowser
from contextlib import contextmanager
from pathlib import Path
from typing import Literal

import uvicorn
from fastapi import FastAPI, HTTPException, Request
from fastapi.exceptions import RequestValidationError
from fastapi.responses import FileResponse, HTMLResponse, JSONResponse
from pydantic import BaseModel, ConfigDict, Field

from . import receipts
from .game import detect, identity
from .install import Install
from .library import scan
from .local_profile import LocalProfile
from .packages import resources
from .picker import choose_game
from .probe import Probe
from .settings import decode

HOST = "127.0.0.1"
UI = Path(__file__).resolve().parents[1] / "configurator"
ASSETS = {
    "index.html",
    "style.css",
    "tools.css",
    "term-review.css",
    "landscape.svg",
    "game-text.js",
    "term-review.js",
    "ini.js",
    "inspection.js",
    "model-profile.js",
    "app.js",
    "tools.js",
    "desktop.js",
    "desktop.css",
    "library.js",
    "library.css",
}


class Form(BaseModel):
    model_config = ConfigDict(extra="forbid")


class Selection(Form):
    startup: bool = False
    library: str | None = None
    index: int | None = Field(default=None, strict=True, ge=0)


class Ticket(Form):
    ticket: str


class GameOutput(Ticket):
    kind: Literal["cache", "log"]


class Prepare(Ticket):
    settings: dict[str, str]


class Session:
    """One preview at a time. A second preview invalidates the previous approval."""

    def __init__(self, game=None, bundle=None):
        self.startup = game
        self.library = None
        self.plugins, self.offline = bundle or resources()
        self.plan = self.last = None
        self.selection = self.approval = self.undo_id = None
        self.lock = threading.Lock()

    @contextmanager
    def exclusive(self):
        if not self.lock.acquire(blocking=False):
            raise HTTPException(409, "另一项操作还未结束。")
        try:
            yield
        except PermissionError:
            raise HTTPException(409, "请关闭游戏并检查文件是否只读或正被占用。") from None
        except OSError:
            raise HTTPException(409, "文件访问失败，请检查目录、磁盘空间和权限。") from None
        finally:
            self.lock.release()

    def scan_library(self):
        root = choose_game(library=True)
        if root is None:
            return None
        self.library = scan(root, "unity")
        return self.library.describe()

    def select(self, body):
        if body.library is not None or body.index is not None:
            if not self.library or body.startup:
                raise HTTPException(409, "请重新扫描游戏库。")
            root = self.library.resolve(body.library, body.index)
        else:
            root = self.startup if body.startup else choose_game()
        if root is None:
            return None
        game = detect(root)
        directory = game.root.name
        if body.library:
            directory = (
                Path(self.library.root.name) / game.root.relative_to(self.library.root)
            ).as_posix()
        plan = Install(game, self.plugins, self.offline)
        text = decode(plan.config)
        self.plan = plan
        self.approval = None
        self.selection = secrets.token_hex(16)
        if (
            not self.last
            or self.last.game.root != game.root
            or self.last.game.executable != game.executable
        ):
            self.last = receipts.recover(game)
        self.undo_id = secrets.token_hex(16) if self.last else None
        return dict(
            ticket=self.selection,
            directory=directory,
            ini=text,
            undo=self.undo_id,
            restored_files=len(self.last.applied) if self.last else 0,
            **game.describe(self.offline),
        )

    def prepare(self, body):
        if self.selection != body.ticket or not self.plan:
            raise HTTPException(409, "所选游戏已改变，请重新选择。")
        self.approval = None
        changes = self.plan.prepare(body.settings)
        if changes:
            self.approval = secrets.token_hex(16)
        return {
            "ticket": self.approval,
            "changes": changes,
            "target": str(self.plan.game.root) if changes else None,
        }

    def apply(self, body):
        if self.approval != body.ticket or not self.plan:
            raise HTTPException(409, "安装预览已过期，请重新预览。")
        self.approval = self.selection = None
        backup = self.plan.apply()
        self.last, self.plan = self.plan, None
        self.undo_id = secrets.token_hex(16)
        return {
            "backup": backup,
            "undo": self.undo_id,
            "files": len(self.last.applied),
            "saved": receipts.save(self.last),
        }

    def output(self, body):
        # Do not use TranslationDirectory, output paths or links supplied in a game's INI.
        action = (
            self.plan
            if body.ticket == self.selection
            else self.last
            if body.ticket == self.undo_id
            else None
        )
        if not action:
            raise HTTPException(409, "所选游戏发生变化，请重新识别。")
        game = action.game
        if identity(game.path(game.name + ".exe")) != game.executable:
            raise HTTPException(409, "游戏已更新，请重新选择。")
        if body.kind == "cache":
            folder = "BepInEx" if game.loader == "BepInEx" else "AutoTranslator"
            name = folder + "/Translation/zh/Text/_AutoGeneratedTranslations.txt"
        elif game.loader == "BepInEx":
            name = "BepInEx/LogOutput.log"
        else:
            raise ValueError("ReiPatcher 请从日志诊断页面手动选择 Player.log。")
        path = game.path(name)
        if not path.is_file():
            raise ValueError(f"未找到 {name}。如更改过输出路径，请手动选择文件。")
        limit = 32 * 1024**2
        with path.open("rb") as f:
            data = f.read(limit + 1)
        if len(data) > limit:
            raise ValueError("文件超过 32 MiB，请在对应页面手动选择需要检查的部分。")
        try:
            text = decode(data)
        except ValueError:
            raise ValueError("该文件不是 UTF-8 或带 BOM 的 UTF-16 文本。") from None
        return {"text": text, "file": name, "game": game.name}

    def undo(self, body):
        if self.undo_id != body.ticket or not self.last:
            raise HTTPException(409, "没有可以撤销的安装。")
        self.last.undo()
        receipts.forget(self.last.game, self.last.backup)
        self.last = self.plan = None
        self.undo_id = self.approval = self.selection = None
        return {"restored": True}


def create_app(port, token, session):
    app = FastAPI(openapi_url=None)
    host = f"{HOST}:{port}"

    @app.middleware("http")
    async def protect(request: Request, call_next):
        headers = request.headers
        if headers.get("host") != host:
            return JSONResponse({"detail": "请使用本机助手。"}, 403)
        if request.url.path.startswith("/api/"):
            if (
                request.method != "POST"
                or headers.get("origin") != "http://" + host
                or headers.get("sec-fetch-site", "same-origin") != "same-origin"
                or headers.get("content-type", "").split(";")[0].lower() != "application/json"
                or not secrets.compare_digest(
                    headers.get("x-sakura-session", "").encode(), token.encode()
                )
            ):
                return JSONResponse({"detail": "会话已失效，请从助手重新打开。"}, 403)
            length = headers.get("content-length", "")
            if not length.isdecimal() or len(length) > 9 or int(length) > 12 * 1024**2:
                return JSONResponse({"detail": "设置体积过大。"}, 413)
        response = await call_next(request)
        response.headers["Cache-Control"] = "no-store"
        response.headers["Referrer-Policy"] = "no-referrer"
        response.headers["X-Content-Type-Options"] = "nosniff"
        response.headers["Content-Security-Policy"] = (
            "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; "
            "frame-ancestors 'none'; object-src 'none'; base-uri 'none'; form-action 'none'"
        )
        return response

    @app.exception_handler(RequestValidationError)
    def malformed(request, error):
        return JSONResponse({"detail": "请检查配置、模型参数和服务地址。"}, 422)

    @app.exception_handler(ValueError)
    def failure(request, error):
        return JSONResponse({"detail": str(error)}, 422)

    @app.post("/api/library")
    def library(body: Form):
        with session.exclusive():
            return session.scan_library()

    @app.post("/api/select")
    def select(body: Selection):
        with session.exclusive():
            return session.select(body)

    @app.post("/api/prepare")
    def prepare(body: Prepare):
        with session.exclusive():
            return session.prepare(body)

    @app.post("/api/apply")
    def apply(body: Ticket):
        with session.exclusive():
            return session.apply(body)

    @app.post("/api/undo")
    def undo(body: Ticket):
        with session.exclusive():
            return session.undo(body)

    @app.post("/api/game-output")
    def output(body: GameOutput):
        with session.exclusive():
            return session.output(body)

    @app.post("/api/test")
    def test(body: Probe):
        return body.run()

    @app.post("/api/model-default")
    def profile(body: LocalProfile):
        return body.run()

    @app.post("/api/models")
    def models(body: Probe):
        return body.run(listing=True)

    @app.get("/")
    def home():
        page = (UI / "index.html").read_text(encoding="utf-8")
        return HTMLResponse(page.replace("connect-src 'none'", "connect-src 'self'"))

    @app.get("/{name}")
    def asset(name: str):
        if name == "index.html":
            return home()
        if name not in ASSETS or not (UI / name).is_file():
            raise HTTPException(404)
        return FileResponse(
            UI / name,
            media_type={".js": "text/javascript", ".css": "text/css", ".svg": "image/svg+xml"}.get(
                Path(name).suffix
            ),
        )

    return app


def main():
    multiprocessing.freeze_support()
    parser = argparse.ArgumentParser(description="SakuraTranslator 游戏接入助手")
    parser.add_argument("--game", type=Path, help="启动时识别该目录。安装前仍需确认。")
    parser.add_argument("target", nargs="?", type=Path, help="也可把游戏目录或程序拖到助手图标")
    parser.add_argument("--no-browser", action="store_true")
    args = parser.parse_args()
    with socket.socket() as sock:
        sock.bind((HOST, 0))
        port = sock.getsockname()[1]
        token = secrets.token_urlsafe(32)
        url = f"http://{HOST}:{port}/#{token}"
        startup = args.game or args.target
        if startup and startup.suffix.lower() == ".exe" and startup.is_file():
            startup = startup.parent
        app = create_app(port, token, Session(startup))
        print(url, flush=True)
        if not args.no_browser:
            threading.Timer(0.7, webbrowser.open, args=(url,)).start()
        uvicorn.Server(uvicorn.Config(app, host=HOST, port=port, access_log=False)).run(sockets=[sock])
