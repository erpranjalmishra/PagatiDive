"""PagatiDive Windows integration. Active only for the desktop UI's child process."""
import asyncio
import base64
import ctypes
import os
from pathlib import Path
import subprocess
import sys
import uuid
from urllib.parse import urlsplit

from . import instant
from .act.mapping import Mapping
from .brain import RunResult
from .clock import ActionTiming
from .commands import Command, parse_line
from .redact import redact


def report(kind, message):
    encoded = base64.b64encode(redact(str(message))[:2400].encode()).decode()
    print(f"PD:{kind}:{encoded}", flush=True)


def foreground():
    import ctypes.wintypes as wt
    get = ctypes.windll.user32.GetForegroundWindow
    get.restype = wt.HWND
    return get()


async def confirm(cmd, verdict):
    """Fail closed on a stale, declined, timed-out or displaced request."""
    win = foreground()
    key = uuid.uuid4().hex
    text = f"{cmd.raw}\n{verdict.reason}"
    if not win or len(text) > 2400:
        return False
    print(f"PDASK:{key}:" + base64.b64encode(text.encode()).decode(), flush=True)
    try:
        async with asyncio.timeout(58):
            answer = await asyncio.to_thread(sys.stdin.readline, 128)
        if answer.strip() != "allow:" + key:
            return False
        for _ in range(10):
            await asyncio.sleep(0.08)
            if foreground() == win:
                return True
        report("error", "The foreground window changed. Restore the original app and try again.")
    except (TimeoutError, OSError, ValueError):
        pass
    return False


async def watch_stop(brain, executor):
    while not brain.killswitch.stopped:
        if Path("stop.request").exists():
            brain.killswitch.trigger("Stopped from PagatiDive")
            break
        await asyncio.sleep(0.05)
    executor.release_all()


def open_target(name):
    """Launch known applications and folders or an ordinary web page. No command shell."""
    root = Path(os.environ["SystemRoot"])
    home = Path(os.environ["PAGATIDIVE_REAL_HOME"])
    pf = Path(os.environ["ProgramFiles"])
    x86 = Path(os.environ.get("ProgramFiles(x86)", pf))
    apps = {
        "notepad": root / "System32/notepad.exe", "calculator": root / "System32/calc.exe",
        "paint": root / "System32/mspaint.exe", "file explorer": root / "explorer.exe",
        "explorer": root / "explorer.exe", "task manager": root / "System32/taskmgr.exe",
        "edge": x86 / "Microsoft/Edge/Application/msedge.exe",
        "chrome": pf / "Google/Chrome/Application/chrome.exe",
        "firefox": pf / "Mozilla Firefox/firefox.exe",
        "vs code": home / "AppData/Local/Programs/Microsoft VS Code/Code.exe",
        "word": pf / "Microsoft Office/root/Office16/WINWORD.EXE",
        "excel": pf / "Microsoft Office/root/Office16/EXCEL.EXE",
        "powerpoint": pf / "Microsoft Office/root/Office16/POWERPNT.EXE",
    }
    key = name.strip().lower().removesuffix(".exe")
    key = {"google chrome": "chrome", "microsoft edge": "edge", "visual studio code": "vs code",
           "microsoft word": "word", "microsoft excel": "excel", "windows explorer": "explorer"}.get(key,key)
    if key in {"downloads", "pictures", "documents", "desktop", "music", "videos"}:
        path = home / key.capitalize()
        if not path.is_dir():
            raise ValueError("The requested folder is unavailable.")
        exe, args, kind = apps["explorer"], [str(path)], "folder"
    elif key in apps:
        exe, args, kind = apps[key], [], "app"
    else:
        url = name if "://" in name else "https://" + name
        u = urlsplit(url)
        if (u.scheme != "https" or not u.hostname or "." not in u.hostname or u.username is not None
                or any(c.isspace() or c in '"<>\x00\\' for c in url)):
            raise ValueError("Choose a known app, a personal folder or an HTTPS website.")
        exe = next((apps[b] for b in ("edge", "chrome", "firefox") if apps[b].is_file()), None)
        args, kind = [url], "url"
    if exe is None or not exe.is_file():
        raise ValueError("That app is not installed in the expected location.")
    return exe, args, kind


def launch(name):
    exe, args, kind = open_target(name)
    # Never pass a model key, session secrets or the temporary profile to an opened app.
    env = {k: v for k, v in os.environ.items() if k.upper() in {
        "SYSTEMROOT", "WINDIR", "PATH", "SYSTEMDRIVE", "PROGRAMFILES", "PROGRAMFILES(X86)",
        "PROGRAMW6432", "PROGRAMDATA", "LOCALAPPDATA", "APPDATA", "TEMP", "TMP", "USERNAME",
        "USERDOMAIN", "HOMEDRIVE", "HOMEPATH", "PUBLIC", "COMMONPROGRAMFILES", "COMPUTERNAME"
    }}
    env["USERPROFILE"] = os.environ["PAGATIDIVE_REAL_HOME"]
    subprocess.Popen([str(exe), *args], env=env, cwd=str(exe.parent), stdin=subprocess.DEVNULL,
                     stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, close_fds=True)
    return kind


async def desktop_task(brain, text, live):
    """Use the stock model loop or dispatch one parsed, safety-checked local command."""
    from .capture.displays import cursor_position
    local = os.environ.get("PAGATIDIVE_INSTANT_ONLY") == "1"
    intent = instant.match(text, platform="windows") if not brain.cfg.guide else None
    if not intent:
        if local:
            return RunResult("error", error='Try “open Notepad”, “scroll down” or “type hello”, or select an AI model.')
        return await brain.run(text)
    frame = await brain.ring.wait_first()
    if not frame:
        return RunResult("error", error="No screen frame. Check that the desktop is unlocked.")
    pointer = Mapping.for_frame(frame).to_shot(*cursor_position())
    lines = instant.plan(intent, frame.width, frame.height, pointer)
    brain.task = text
    with brain.acting():
        for i, line in enumerate(lines, 1):
            cmd = parse_line(line, width=frame.width, height=frame.height)
            if not isinstance(cmd, Command) or brain._stopping():
                return RunResult("stopped", error="Invalid or interrupted command.")
            now = brain.clock.now()
            timing = ActionTiming(1, i, cmd.raw, frame.t, now, now, now, now)
            await brain._dispatch(cmd, timing, frame)
            if brain._stopping() or timing.extra.get("verdict") == "deny" or timing.extra.get("error") or not brain.timings:
                return RunResult("stopped", error=timing.extra.get("error") or "The action was declined or interrupted.")
    return RunResult("done", "Input dispatched." if live else "No input sent.", commands=len(lines), timings=brain.timings)


async def run(brain, text, live):
    watcher = asyncio.create_task(watch_stop(brain, brain.executor))
    try:
        result = await desktop_task(brain, text, live)
        ok = result.status in ("done", "asked") or (not live and result.status == "unverified")
        for reply in brain.said[-3:]:
            if reply and reply != result.summary:
                report("note", reply)
        report("note" if ok else "error", result.summary if ok else (result.error or result.summary or result.status))
        return result
    except Exception as exc:
        report("error", str(exc))
        raise
    finally:
        watcher.cancel()
