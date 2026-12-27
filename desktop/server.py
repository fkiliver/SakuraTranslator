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

from . import projects, receipts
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
    "projects.js",
    "projects.css",
}


class Form(BaseModel):
    model_config = ConfigDict(extra="forbid")


class Selection(Form):
    project: str | None = Field(None, pattern=r"^[0-9a-f]{32}$")
    startup: bool = False
    library: str | None = None
    index: int | None = Field(default=None, strict=True, ge=0)


class Ticket(Form):
    ticket: str


class GameOutput(Ticket):
    kind: Literal["cache", "log"]


class ReviewChanges(Ticket):
    rev: int = Field(ge=0)
    edits: list[tuple[str, str, str, bool]]
    total: int = Field(ge=0)
    done: int = Field(ge=0)
    alerts: int = Field(ge=0)
    modified: int = Field(ge=0)
    exported: bool = False


class Strategy(Form):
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
    DictMode: Literal["None", "MatchOriginalText", "Full"]
    Dict: dict[str, str | list[str]]


class StrategySave(Ticket):
    rev: int = Field(ge=0)
    options: Strategy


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
        self.project = self.cache_ticket = None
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
        try:
            projects.remember(self.library)
        except ValueError as exc:
            return dict(self.library.describe(), project_error=str(exc))
        return self.library.describe()

    def select(self, body):
        if body.project is not None:
            if body.library is not None or body.index is not None or body.startup:
                raise HTTPException(422, "请只选择一个工程。")
            root = projects.resolve(body.project, "unity")
        elif body.library is not None or body.index is not None:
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
        self.cache_ticket = None
        self.project = None
        project_error = None
        try:
            self.project = projects.register(
                game.root, "unity", game.runtime, game.path(game.plugin).is_file()
            )
        except ValueError as exc:
            project_error = str(exc)
        return dict(
            project=self.project,
            project_error=project_error,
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
        issue = self.sync_project(True)
        return {
            "project": self.project,
            "project_error": issue,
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
        result = {"text": text, "file": name, "game": game.name}
        if body.kind == "cache" and self.project:
            try:
                saved = projects.read(self.project["id"], "cache", "unity")
                self.cache_ticket = secrets.token_hex(16)
                result["binding"] = dict(ticket=self.cache_ticket, project=self.project, **saved)
            except ValueError as exc:
                result["project_error"] = str(exc)
        return result

    def strategy(self, body):
        if not self.project or body.ticket not in (self.selection, self.undo_id):
            raise HTTPException(409, "当前工程已切换，请重新选择游戏。")
        key = self.project["id"]
        if isinstance(body, StrategySave):
            result = projects.strategy(key, rev=body.rev, options=body.options.model_dump())
            self.project = result["project"]
            return result
        result = projects.strategy(key)
        if result["options"] is not None:
            try:
                Strategy.model_validate(result["options"])
            except ValueError:
                raise ValueError("这份策略已损坏，请重新保存。") from None
        return result

    def save_review(self, body):
        if not self.project or not self.cache_ticket or body.ticket != self.cache_ticket:
            raise HTTPException(409, "缓存来源已变化，请先导出补丁再打开对应工程。")
        if any(not src or "\0" in src for src, *_ in body.edits):
            raise ValueError("缓存原文无效。")
        result = projects.save(
            self.project["id"],
            "cache",
            "unity",
            body.rev,
            body.edits,
            done=body.done,
            total=body.total,
            alerts=body.alerts,
            modified=body.modified,
            exported=body.exported,
        )
        self.project = result["project"]
        return result

    def sync_project(self, installed):
        # Installation / undo is authoritative even if the independent project database is read-only.
        if self.project:
            try:
                self.project = projects.connected(self.project["id"], installed)
            except ValueError as exc:
                return str(exc)
        return None

    def undo(self, body):
        if self.undo_id != body.ticket or not self.last:
            raise HTTPException(409, "没有可以撤销的安装。")
        self.last.undo()
        self.sync_project(self.last.game.path(self.last.game.plugin).is_file())
        self.cache_ticket = None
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
        return JSONResponse({"detail": str(error)}, 409 if isinstance(error, projects.Conflict) else 422)

    @app.post("/api/projects/list")
    def list_projects(body: Form):
        return projects.catalog("unity")

    @app.post("/api/projects/edit")
    def edit_project(body: projects.ProjectEdit):
        return projects.edit(body, "unity")

    @app.post("/api/projects/strategy")
    def read_strategy(body: Ticket):
        with session.exclusive():
            return session.strategy(body)

    @app.post("/api/projects/strategy/save")
    def save_strategy(body: StrategySave):
        with session.exclusive():
            return session.strategy(body)

    @app.post("/api/projects/save")
    def save_review(body: ReviewChanges):
        with session.exclusive():
            return session.save_review(body)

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
