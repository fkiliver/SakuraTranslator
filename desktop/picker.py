"""The browser cannot supply a filesystem path. Open a native picker on request."""

from multiprocessing import get_context
from pathlib import Path
from threading import Lock


def _choose(pipe, library):
    try:
        try:
            from tkinter import TclError, Tk, filedialog
        except ImportError:
            pipe.send(None)
            return
        root = Tk()
        root.withdraw()
        try:
            root.attributes("-topmost", True)
            selected = filedialog.askdirectory(
                parent=root,
                mustexist=True,
                title="选择游戏库，将检查下三层目录中的游戏" if library else "选择包含游戏程序的目录",
            )
            pipe.send(selected or "")
        finally:
            root.destroy()
    except (OSError, RuntimeError, TclError):
        pipe.send(None)
    finally:
        pipe.close()


_picker = Lock()


def choose_game(library=False):
    # Tk requires its own main thread on macOS and Windows. Do not run it on a web worker.
    if not _picker.acquire(blocking=False):
        raise ValueError("已有一个选择目录窗口，请先完成上一次选择。")
    try:
        ctx = get_context("spawn")
        read, write = ctx.Pipe(duplex=False)
        with read, write:
            child = ctx.Process(target=_choose, args=(write, library), daemon=True)
            child.start()
            write.close()
            try:
                path = read.recv() if read.poll(300) else None
            except EOFError:
                path = None
            finally:
                child.join(1)
                if child.is_alive():
                    child.terminate()
                    child.join()
        if path is None:
            raise ValueError("无法打开选择窗口。请检查桌面环境，或用 --game 指定游戏目录。")
        return Path(path) if path else None
    finally:
        _picker.release()
