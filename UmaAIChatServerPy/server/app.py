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
from .memory import MemoryService
from .model_catalog import fetch_models, resolve_key
from .prompt import PromptBuilder
from .perception.trigger import PendingProactive, PerceptionLoop
from .tts import TTSManager

PRODUCT = "UmaAIChatServerPy"
VERSION = "1.0.0"


def create_app(store: ConfigStore, llm: LLMManager, tts: TTSManager,
               loop: PerceptionLoop, pending: PendingProactive,
               catalog: PerformanceCatalog, prompts: PromptBuilder,
               memory: MemoryService | None = None) -> FastAPI:
    mem = memory
    if mem is not None:
        mem.pending = pending

    @asynccontextmanager
    async def lifespan(app: FastAPI):
        # 先初始化存储与提取线程，再启动感知与对话队列。
        if mem is not None:
            mem.start()
        llm.start()
        tts.start()
        if not loop.is_alive():
            loop.start()
        try:
            yield
        finally:
            # 先停采样、禁止新提取与写回，再唤醒提取线程。
            loop.stop()
            if mem is not None:
                mem.stop()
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
    async def chat(request: Request, prompt: str = Form(""), emotion: str = Form(""),
                   language: str = Form("0"), chara: str = Form("")):
        task = Task(prompt=prompt, emotion=emotion or "思考,打招呼,一般对话,鼓励",
                    target_lang=_int(language), chara_name=chara)

        if mem is not None:
            with mem.lock:
                llm.set_current_chara(chara)
                task.epoch, task.revision = mem.epoch, mem.revision

        async def watch_disconnect() -> None:
            try:
                while not await request.is_disconnected():
                    await asyncio.sleep(0.5)
                llm.cancel_task(task)
            except Exception:
                pass

        watcher = asyncio.create_task(watch_disconnect())
        try:
            result = await asyncio.to_thread(llm.submit, task)
        finally:
            watcher.cancel()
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
        if not store.perception().get("enabled"):
            return JSONResponse({})
        return JSONResponse(item or {})

    @app.post("/v1/perception")
    def perception_update(payload: dict[str, Any] = Body(default_factory=dict)):
        applied = store.update_perception(payload)
        if mem is not None and applied:
            # 黑名单变化或关闭感知：增加 revision，丢弃待提取样本与待播报。
            mem.invalidate(reason="perception")
        if "blacklist" in applied or applied.get("enabled") is False:
            loop.reset_stability()
            pending.clear()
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
        # 三套客户端永远共用一份配置：只接受 shared，独立字段一律忽略。
        shared = payload.get("shared")
        changes = store.update_llm({"shared": shared} if isinstance(shared, dict) else {})
        llm.rebuild_clients(changes)
        if mem is not None:
            mem.invalidate(reason="llm_config")
        return {"ok": True, "applied": {k: {f: ("********" if f == "api_key" else v)
                                            for f, v in fields.items()}
                                        for k, fields in changes.items()},
                "config": store.public_config()}

    @app.get("/v1/config/llm/models")
    def llm_models(api_url: str = "", api_key: str = "", proxy: str = ""):
        """设置页「模型 ▾」：按当前地址 + Key 拉取该端点支持的 OpenAI 兼容模型。"""
        models, error = fetch_models(api_url, resolve_key(api_key, store), proxy)
        if error:
            return {"ok": False, "reason": error, "models": [], "count": 0}
        return {"ok": True, "models": models, "count": len(models), "reason": ""}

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
        # 旧记忆字段在新版恒为空，保留字段仅为兼容旧客户端。
        return {"name": p.get("name", ""), "user_title": p.get("user_title", ""),
                "text": prompts.library.character_text(p.get("text", "")), "memory": "",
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
            text = prompts.library.character_text(payload["text"])
            payload = dict(payload, text="" if text == prompts.default_text(key) else text)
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

    # ------------------------------------------------------------ 记忆系统（§7.1）
    @app.get("/v1/memory")
    def memory_list():
        if mem is None:
            return {"ok": False, "code": "STORE_UNAVAILABLE", "message": "记忆库暂不可用"}
        return mem.list_items()

    @app.post("/v1/memory/add")
    def memory_add(payload: dict[str, Any] = Body(default_factory=dict)):
        if mem is None:
            return {"ok": False, "code": "STORE_UNAVAILABLE", "message": "记忆库暂不可用"}
        scope = payload.get("scope")
        text = payload.get("text")
        ttl = payload.get("ttl_days", 0)
        if not isinstance(scope, str) or not isinstance(text, str):
            return {"ok": False, "code": "INVALID_INPUT", "message": "输入无效，请检查内容"}
        if type(ttl) is not int or ttl not in (0, 7, 30, 90):
            return {"ok": False, "code": "INVALID_INPUT", "message": "期限必须是 0 / 7 / 30 / 90"}
        result = mem.add_item(scope, text, ttl)
        if not result.get("ok"):
            return result
        return {"ok": True, "result": result["result"], "item": result.get("item")}

    @app.post("/v1/memory/delete")
    def memory_delete(payload: dict[str, Any] = Body(default_factory=dict)):
        if mem is None:
            return {"ok": False, "code": "STORE_UNAVAILABLE", "message": "记忆库暂不可用"}
        mid = payload.get("id")
        if not isinstance(mid, str):
            return {"ok": False, "code": "INVALID_INPUT", "message": "输入无效"}
        return mem.delete_item(mid)

    @app.post("/v1/config/memory")
    def config_memory(payload: dict[str, Any] = Body(default_factory=dict)):
        allowed = {"enabled", "auto_chat", "auto_screen"}
        clean = {k: payload[k] for k in allowed if k in payload and isinstance(payload[k], bool)}
        if not clean or len(clean) != len(payload):
            return {"ok": False, "code": "INVALID_INPUT", "message": "没有可更新的开关"}
        if mem is None:
            return {"ok": False, "code": "STORE_UNAVAILABLE", "message": "记忆库暂不可用"}
        with mem.lock:
            before = store.memory()
            if not store.update_memory(clean):
                return {"ok": False, "code": "CONFIG_WRITE_FAILED", "message": "配置写入失败"}
            if any(before[k] != v for k, v in clean.items()):
                mem.invalidate(reason="config_memory")
        return {"ok": True, "settings": {k: bool(store.memory()[k]) for k in allowed}}

    @app.post("/v1/shutdown")
    def shutdown():
        server = app.state.server
        if server is not None:
            server.should_exit = True
        return "ok"

    return app
