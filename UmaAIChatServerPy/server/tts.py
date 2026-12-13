"""TTS 转发：VITS-fast（Gradio WebUI）与 GPT-SoVITS（api_v2.py）。

与 Go 版 API/VITS-fast、API/GPT-Sovits 的 HTTP 调用形式保持一致，本轮不增强。
"""
from __future__ import annotations

import json
import os
import subprocess
import threading
import tomllib
from pathlib import Path
from typing import Any

import httpx

from .config import ConfigStore

VITS_ENDPOINT = "http://127.0.0.1:7860"
LANG_LIST = ("日本語", "简体中文", "English")
GPT_LANG = ("ja", "zh")
TTS_BODY_DEFAULTS: dict[str, Any] = {
    "top_k": 5, "top_p": 1, "temperature": 1, "text_split_method": "cut0",
    "batch_size": 1, "batch_threshold": 0.75, "split_bucket": True,
    "return_fragment": False, "speed_factor": 1.0, "streaming_mode": False,
    "seed": -1, "parallel_infer": True, "repetition_penalty": 1.35,
}


class TTSManager:
    def __init__(self, store: ConfigStore, work_dir: Path):
        self.store = store
        self.work_dir = Path(work_dir)
        self.work_path = self.work_dir / "gpt-sovits"
        self.voice_path = self.work_path / "voice"
        self.character_path = self.work_path / "character"
        for p in (self.work_path, self.voice_path, self.character_path):
            p.mkdir(parents=True, exist_ok=True)
        self.characters: list[str] = []
        self.languages: list[str] = []
        self.session_hash = os.urandom(6).hex()[:11]
        self.vits_ok = False
        self.gs_running = False
        self.gs_process: subprocess.Popen | None = None
        self.lock = threading.RLock()

    def start(self) -> None:
        self.vits_init()
        gs = self.store.get().get("gpt_sovits", {})
        if gs.get("enable"):
            threading.Thread(target=self.gs_run, name="gpt-sovits", daemon=True).start()

    # ------------------------------------------------------------ VITS-fast
    def vits_init(self) -> bool:
        try:
            r = httpx.get(VITS_ENDPOINT, headers={"Accept": "text/html"}, timeout=3)
            if r.status_code != 200:
                return False
            text = r.text
            marker = "<script>window.gradio_config = "
            start = text.find(marker)
            if start < 0:
                return False
            start += len(marker)
            end = text.find(";</script>", start)
            if end < 0:
                return False
            config = json.loads(text[start:end])
            chars, langs = [], []
            for comp in config.get("components", []):
                props = comp.get("props", {}) or {}
                label = props.get("label")
                if label == "character":
                    chars = [c[0] if isinstance(c, list) else c
                             for c in props.get("choices", [])]
                elif label == "language":
                    langs = [c[0] if isinstance(c, list) else c
                             for c in props.get("choices", [])]
            if len(langs) != 3 or not chars:
                return False
            with self.lock:
                self.characters, self.languages = chars, langs
                self.vits_ok = True
            return True
        except Exception:
            return False

    def vits_available(self) -> bool:
        return self.vits_ok or self.vits_init()

    def vits_generate(self, index: int, text: str, language: int, speed: float = 1.0) -> bytes | None:
        if not self.vits_available():
            self.vits_init()
        with self.lock:
            chars, langs = list(self.characters), list(self.languages)
        if index >= len(chars) or language >= len(langs):
            return None
        body = {"data": [text, chars[index], langs[language], speed],
                "index": index, "session_hash": self.session_hash}
        try:
            r = httpx.post(VITS_ENDPOINT + "/run/predict/", json=body,
                           headers={"Accept": "application/json"}, timeout=30)
            if r.status_code != 200:
                return None
            data = r.json().get("data", [])
            if not data or data[0] != "Success":
                return None
            name = data[1].get("name") if isinstance(data[1], dict) else None
            if not name:
                return None
            return Path(name).read_bytes()
        except Exception:
            return None

    # ---------------------------------------------------------- GPT-SoVITS
    def gs_run(self) -> None:
        gs = self.store.get().get("gpt_sovits", {})
        path = Path(gs.get("path", ""))
        python = path / "runtime" / "python.exe"
        script = path / "api_v2.py"
        if not python.exists() or not script.exists():
            return
        args = [str(python), str(script), "-a", str(gs.get("bind_ip", "127.0.0.1")),
                "-p", str(gs.get("port", 9880)), "-c",
                str(path / "GPT_SoVITS" / "configs" / "tts_infer.yaml")]
        try:
            proc = subprocess.Popen(args, cwd=str(path), stdout=subprocess.DEVNULL,
                                    stderr=subprocess.DEVNULL)
            with self.lock:
                self.gs_process = proc
                self.gs_running = True
            proc.wait()
        except Exception:
            pass
        finally:
            with self.lock:
                self.gs_running = False
                self.gs_process = None

    def gs_available(self) -> bool:
        return bool(self.store.get().get("gpt_sovits", {}).get("enable")) and self.gs_running

    def gs_character(self, chara_id: str) -> dict | None:
        f = self.character_path / (chara_id + ".toml")
        if not f.exists():
            return None
        try:
            with f.open("rb") as fp:
                info = tomllib.load(fp)
            info["ref_audio"] = str(self.voice_path / info.get("ref_audio", ""))
            info["aux_ref_audio"] = [str(self.voice_path / x) for x in info.get("aux_ref_audio", [])]
            return info
        except Exception:
            return None

    def gs_generate(self, info: dict, text: str, language: int) -> bytes | None:
        gs = self.store.get().get("gpt_sovits", {})
        body = dict(TTS_BODY_DEFAULTS)
        body.update({
            "text": text,
            "text_lang": GPT_LANG[language] if language < len(GPT_LANG) else GPT_LANG[0],
            "ref_audio_path": info.get("ref_audio", ""),
            "aux_ref_audio_paths": info.get("aux_ref_audio", []),
            "prompt_text": info.get("prompt_text", ""),
            "prompt_lang": info.get("prompt_lang", ""),
        })
        url = f"http://127.0.0.1:{gs.get('port', 9880)}/tts"
        try:
            r = httpx.post(url, json=body, headers={"Accept": "audio/wav"}, timeout=60)
            return r.content if r.status_code == 200 else None
        except Exception:
            return None

    def shutdown(self) -> None:
        with self.lock:
            proc = self.gs_process
        if proc is not None and proc.poll() is None:
            try:
                proc.terminate()
                proc.wait(timeout=5)
            except Exception:
                try:
                    proc.kill()
                except Exception:
                    pass
