"""Offline desktop integration. Never capture the desktop, inject input, launch an app or use a paid API."""
import base64
import io
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
from http.server import BaseHTTPRequestHandler, HTTPServer

SOURCE = str(Path(__file__).resolve().parents[2] / "src")
CHILD = """
import sys
sys.path.insert(0,sys.argv.pop(1))
from freefall.capture.backends import MSSBackend
from freefall.cli import main
from freefall.act import backend,interrupt
from freefall import pagatidive
from PIL import Image
MSSBackend.grab=lambda self,display,max_edge: Image.new('RGB',(1280,800),'#343456')
backend.live_backend=backend.DryRunBackend
interrupt.UserInputMonitor.start=lambda self:self
interrupt.UserInputMonitor.stop=lambda self:None
pagatidive.launch=lambda name:'app'
async def decline(cmd,verdict):
    print('Review refused',cmd.verb)
    return False
pagatidive.confirm=decline
sys.exit(main())
"""


class MockHandler(BaseHTTPRequestHandler):
    count = 0

    def do_POST(self):
        assert self.path == "/v1/chat/completions"
        message = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        assert message["model"] == "test-vision"
        assert "image_url" in str(message["messages"])
        assert not self.headers.get("Authorization")
        MockHandler.count += 1
        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream")
        self.end_headers()
        chunk = {"choices": [{"delta": {"content": 'say "Simulated answer"\ndone "Tested"\n'}}]}
        self.wfile.write(("data: " + json.dumps(chunk) + "\n\ndata: [DONE]\n\n").encode())


with tempfile.TemporaryDirectory() as work, HTTPServer(("127.0.0.1", 0), MockHandler) as server:
    threading.Thread(target=server.serve_forever,daemon=True).start()
    env = {k:v for k,v in os.environ.items() if not k.startswith("FREEFALL_") and not k.endswith("_API_KEY")}
    env.update(PAGATIDIVE_UI="1", PAGATIDIVE_DESKTOP="1",PAGATIDIVE_REAL_HOME=os.environ["USERPROFILE"],
               USERPROFILE=work,HOME=work, FREEFALL_OPENAI_COMPATIBLE_BASE_URL=f"http://127.0.0.1:{server.server_port}/v1")
    def check(task,mode,expected,pattern,ai=False):
        spec = "openai-compatible:test-vision" if ai else "ollama:local-commands"
        cmd = [sys.executable,"-I","-B","-X","utf8","-c",CHILD,SOURCE,"run","--provider",spec,
               "--decider","local","--stt","off","--capture-backend","mss","--text",task,"--quiet"]
        cmd += ["--live","--yes-live"] if mode=="drive" else ["--dry-run","--no-tap"]
        result = subprocess.run(cmd,cwd=work,env=dict(env,PAGATIDIVE_INSTANT_ONLY="0" if ai else "1",
                                 PAGATIDIVE_MODE=mode),timeout=25,capture_output=True,encoding="utf8")
        out = "\n".join(base64.b64decode(l.split(":")[2]).decode() if l.startswith("PD:") else l
                        for l in result.stdout.splitlines())
        assert result.returncode==expected and pattern in out, (task,out[-1600:],result.stderr[-600:])
        print("PASS",mode,task,flush=True)

    check("Open Notepad","drive",0,'open "Notepad"')
    check("Scroll down","drive",0,"scroll ")
    check("type hello","drive",0,'type "hello"')
    check("click","drive",1,"Review refused click")
    check("double click","dry-run",0,"double ")
    check("tell me about the window","dry-run",1,"Try")
    check("Explain this screen","guide",0,"Simulated answer",True)
    assert MockHandler.count>0
    server.shutdown()
