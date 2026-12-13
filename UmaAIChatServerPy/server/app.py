"""FastAPI 路由：完整保留 Go 版 /v1/* 契约，并新增感知、配置与主动发言端点。"""
from __future__ import annotations

import asyncio
import time
from contextlib import asynccontextmanager
from typing import Any

from fastapi import Body, FastAPI, Form, Request
from fastapi.responses import JSONResponse, Response

from .catalog import MAX_PER_KIND, PerformanceCatalog
from .config import ConfigStore
from .llm import LLMManager, Task
from .prompt import PromptBuilder
from .perception.trigger import PendingProactive, PerceptionLoop
from .tts import TTSManager

PRODUCT = "UmaAIChatServerPy"
VERSION = "1.0.0"


def create_app(store: ConfigStore, llm: LLMManager, tts: TTSManager,
               loop: PerceptionLoop, pending: PendingProactive,
               catalog: PerformanceCatalog, prompts: PromptBuilder) -> FastAPI:
    @asynccontextmanager
    async def lifespan(app: FastAPI):
        llm.start()
        tts.start()
        if not loop.is_alive():
            loop.start()
        try:
            yield
        finally:
            loop.stop()
            pending.clear()
            tts.shutdown()

    app = FastAPI(title=PRODUCT, version=VERSION, lifespan=lifespan, docs_url=None, redoc_url=None)
    app.state.server = None
    app.state.actual_port = 0

    @app.middleware("http")
    async def log_request(request: Request, call_next):
        start = time.time()
        response = await call_next(request)
        print(f"[request] {request.method} {request.url.path} {response.status_code} "
              f"{int((time.time() - start) * 1000)}ms", flush=True)
        return response

    def _int(value: str | None, default: int = 0) -> int:
        try:
            return int(value)
        except (TypeError, ValueError):
            return default

    @app.get("/")
    def root():
        return "The service is ready."

    @app.get("/v1/health")
    def health():
        return {"status": "ok", "product": PRODUCT, "version": VERSION,
                "port": app.state.actual_port or store.get().get("port"),
                "perception": bool(store.perception().get("enabled"))}

    @app.post("/v1/chat")
    async def chat(prompt: str = Form(""), emotion: str = Form(""), language: str = Form("0"),
                   chara: str = Form("")):
        llm.set_current_chara(chara)
        task = Task(prompt=prompt, emotion=emotion or "思考,打招呼,一般对话,鼓励",
                    target_lang=_int(language), chara_name=chara)
        result = await asyncio.to_thread(llm.submit, task)
        return JSONResponse(result)

    @app.post("/v1/setSystemPrompt")
    def set_system_prompt(prompt: str = Form("")):
        llm.set_system_prompt(prompt)
        llm.clear_context()
        return "ok"

    @app.post("/v1/clear")
    def clear_context():
        llm.clear_context()
        return "ok"

    @app.get("/v1/vits-fast")
    def vits_available():
        return Response(status_code=200 if tts.vits_available() else 404)

    @app.post("/v1/vits-fast")
    async def vits_generate(text: str = Form(""), index: str = Form("0"), language: str = Form("0")):
        data = await asyncio.to_thread(tts.vits_generate, _int(index), text, _int(language), 1.0)
        return Response(content=data or b"", media_type="audio/wav",
                        status_code=200 if data else 500)

    @app.get("/v1/gpt-sovits")
    def gs_available():
        return Response(status_code=200 if tts.gs_available() else 404)

    @app.post("/v1/gpt-sovits")
    async def gs_generate(text: str = Form(""), id: str = Form("0"), language: str = Form("0")):
        info = tts.gs_character(id)
        if info is None:
            return Response(status_code=404)
        data = await asyncio.to_thread(tts.gs_generate, info, text, _int(language))
        return Response(content=data or b"", media_type="audio/wav",
                        status_code=200 if data else 500)

    # ------------------------------------------------------------ 新增端点
    @app.get("/v1/proactive/pull")
    def proactive_pull():
        item = pending.pull()
        return JSONResponse(item or {})

    @app.post("/v1/perception")
    def perception_update(payload: dict[str, Any] = Body(default_factory=dict)):
        applied = store.update_perception(payload)
        loop.notify()
        return {"ok": True, "applied": applied, "status": loop.status()}

    @app.get("/v1/perception/status")
    def perception_status():
        return loop.status()

    @app.get("/v1/config")
    def config_get():
        return store.public_config()

    @app.post("/v1/config/llm")
    def config_llm(payload: dict[str, Any] = Body(default_factory=dict)):
        changes = store.update_llm(payload)
        llm.rebuild_clients(changes)
        return {"ok": True, "applied": {k: {f: ("********" if f == "api_key" else v)
                                            for f, v in fields.items()}
                                        for k, fields in changes.items()},
                "config": store.public_config()}

    @app.post("/v1/config/chara")
    def chara_sync(payload: dict[str, Any] = Body(default_factory=dict)):
        """客户端启动/切换模型时同步当前角色；角色变化顺带清空上下文。"""
        chara = str(payload.get("chara") or "").strip()
        changed = llm.set_current_chara(chara)
        return {"ok": True, "changed": changed, "chara": llm.current_chara_name,
                "resolved": prompts.library.info(llm.current_chara_name)}

    @app.get("/v1/config/persona")
    def persona_get(chara: str = ""):
        key = chara.strip() or llm.current_chara_name
        p = store.persona()
        info = prompts.library.info(key)
        return {"name": p.get("name", ""), "user_title": p.get("user_title", ""),
                "text": p.get("text", ""), "memory": p.get("memory", ""),
                "default_text": prompts.default_text(key),
                "resolved_name": prompts.settings(key).get("name", ""),
                "chara": info["chara"], "has_default": info["has_default"]}

    @app.post("/v1/config/persona")
    def persona_update(payload: dict[str, Any] = Body(default_factory=dict), chara: str = ""):
        key = chara.strip() or llm.current_chara_name
        if payload.get("reset"):
            payload = {"name": "", "user_title": "训练员", "text": ""}
        elif isinstance(payload.get("text"), str):
            # 与当前角色默认正文一致时视为「使用默认」，不写入 server.toml。
            if payload["text"].strip() == prompts.default_text(key).strip():
                payload = dict(payload, text="")
        applied = store.update_persona(payload)
        llm.clear_context()
        return {"ok": True, "applied": applied, "persona": persona_get(key)}

    @app.get("/v1/config/actions")
    def actions_get():
        return {"items": catalog.items(), "selected": catalog.selected(),
                "disabled": sorted(catalog.disabled()),
                "enabled_count": catalog.enabled_count(), "limit": MAX_PER_KIND,
                "emotion_fallback": bool(store.performance().get("emotion_fallback"))}

    @app.get("/v1/config/actions/library")
    def actions_library(kind: str = "", q: str = "", page: int = 0, size: int = 20):
        return catalog.library_page(kind, q, page, size)

    @app.post("/v1/config/actions")
    def actions_update(payload: dict[str, Any] = Body(default_factory=dict)):
        if "add" in payload:
            result = catalog.add(str(payload["add"]))
        elif "remove" in payload:
            result = catalog.remove(str(payload["remove"]))
        elif "id" in payload and "enabled" in payload:
            result = catalog.toggle(str(payload["id"]), bool(payload["enabled"]))
        elif "disabled" in payload:
            result = {"ok": True, "disabled": catalog.set_disabled(
                [str(x) for x in payload["disabled"]])}
        else:
            result = {"ok": True, "disabled": sorted(catalog.disabled())}
        if "emotion_fallback" in payload:
            store.update_performance({"emotion_fallback": bool(payload["emotion_fallback"])})
        return {**result, "items": catalog.items(), "selected": catalog.selected(),
                "enabled_count": catalog.enabled_count(), "limit": MAX_PER_KIND}

    @app.post("/v1/shutdown")
    def shutdown():
        server = app.state.server
        if server is not None:
            server.should_exit = True
        return "ok"

    return app
