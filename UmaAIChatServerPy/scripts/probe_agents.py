"""用临时配置、隔离的记忆库及本地假上游验证成品，不需要 API 密钥。"""
from __future__ import annotations

import json
import os
import socket
import subprocess
import tempfile
import threading
import time
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

BUILD = Path(__file__).resolve().parents[2] / "UmaAIChat/Builds/Win64/AgentPet"
PORT = 32681


class FakeModel(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_POST(self):
        messages = json.loads(self.rfile.read(int(self.headers["Content-Length"])))["messages"]
        prompt = messages[-1]["content"]
        if "slow" in prompt:
            time.sleep(2)
        payload = json.dumps({"choices": [{"message": {"content": "echo " + prompt}}]}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(payload)))
        self.end_headers()
        self.wfile.write(payload)


def probe(tmp: Path, model: ThreadingHTTPServer):
    with socket.socket() as test:
        test.bind(("127.0.0.1", PORT))
    cfg = tmp / "probe.toml"
    cfg.write_text("".join(
        f'[{section}]\napi_url = "http://127.0.0.1:{model.server_port}/v1"\napi_key = "probe"\n'
        for section in ("chat", "emotion", "translate")), encoding="utf-8")
    env = dict(os.environ, LOCALAPPDATA=str(tmp), NO_PROXY="127.0.0.1")
    api = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    root = f"http://127.0.0.1:{PORT}/v1/"
    server = subprocess.Popen([BUILD / "server/server.exe", "--agents", "--port", str(PORT),
                               "--config", cfg, "--work-dir", tmp], cwd=tmp, env=env)
    try:
        for _ in range(100):
            if server.poll() is not None:
                raise RuntimeError("服务未启动")
            try:
                with api.open(root + "health", timeout=1) as resp:
                    if json.load(resp).get("agents"):
                        break
            except OSError:
                time.sleep(.2)
        else:
            raise TimeoutError("等待 P1 服务超时")
        log = BUILD / "pet_runtime.log"
        offset = log.stat().st_size if log.exists() else 0
        client = subprocess.run([BUILD / "UmaAgentPet.exe", "-agentProbe", "-logFile",
                                 BUILD / "agent_probe.log"], cwd=BUILD, timeout=150)
        lines = log.read_bytes()[offset:].decode("utf-8", errors="replace")
        print(lines)
        if client.returncode or "AGENT_PASS" not in lines:
            raise RuntimeError("P1 验证失败")
    finally:
        if server.poll() is None:
            try:
                api.open(root + "shutdown", data=b"", timeout=2).close()
                server.wait(timeout=8)
            except (OSError, subprocess.TimeoutExpired):
                server.terminate()
                server.wait(timeout=5)


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as folder, ThreadingHTTPServer(("127.0.0.1", 0), FakeModel) as model:
        threading.Thread(target=model.serve_forever, daemon=True).start()
        try:
            probe(Path(folder), model)
        finally:
            model.shutdown()
