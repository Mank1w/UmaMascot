"""独立的本机 P1 服务。没有隐式当前角色，也不挂载无档案的旧接口。"""
from __future__ import annotations

import asyncio
import sqlite3
import threading
from collections import deque
from contextlib import asynccontextmanager, suppress
from typing import Annotated, Literal

import psutil
from fastapi import FastAPI, HTTPException, Request
from fastapi.responses import JSONResponse
from pydantic import BaseModel, ConfigDict, Field

from .agent_store import AgentStore, ProfileConflict
from .app import PRODUCT, VERSION
from .llm import LLMManager, Task
from .memory import MemoryService, default_db_path
from .memory.store import LIMIT
from .prompt import PromptBuilder

Id = Annotated[str, Field(pattern=r"^[a-f0-9]{32}$")]


class Identity(BaseModel):
    model_config = ConfigDict(extra="forbid")
    agent_id: Id
    instance_id: Id


class Open(Identity):
    chara_id: int
    primary: bool = False
    owner_pid: int = Field(default=0, ge=0)


class Chat(Identity):
    request_id: Id
    prompt: str = Field(min_length=1, max_length=32768)


class Add(Identity):
    scope: Literal["private", "*"] = "private"
    text: str
    ttl_days: int = 0


class Delete(Identity):
    scope: Literal["private", "*"]
    id: Id


class Persona(Identity):
    name: str = Field(default="", max_length=64)
    user_title: str = Field(default="", max_length=64)
    text: str = Field(default="", max_length=16384)


class ProfilePrompts(PromptBuilder):
    def __init__(self, store, catalog, library, character, persona):
        super().__init__(store, catalog, library)
        self.character = character
        self.profile = persona

    def persona(self):
        return self.profile

    def system_prompt(self, chara_name="", **kwargs):
        # MemoryService 的 role 是私有存储键，不能作为角色名注入模型。
        return super().system_prompt(self.character, **kwargs)


class Session:
    def __init__(self, req, db, prompts, clients, owner):
        self.owner = owner
        self.identity = req
        self.llm = LLMManager(prompts.store, prompts.catalog, prompts, clients=clients)
        self.memory = MemoryService(prompts.store, prompts, self.llm, prompts.library, db=db)
        self.llm.memory = self.memory
        self.memory.sync_chara(req.agent_id)
        self.llm.current_chara_name = prompts.character
        self.current = None
        self.recent = deque(maxlen=256)
        self.memory.start()
        self.llm.start()

    def clear(self):
        with self.memory.lock:
            if self.current:
                self.current.cancel.set()
            self.memory.clear()

    def close(self):
        self.clear()
        self.llm.stop()
        self.memory.stop()

    def state(self):
        items = self.memory.db.list_all()
        shared = sum(item["scope"] == "*" for item in items)
        for item in items:
            if item["scope"] != "*":
                item["scope"] = "private"
        prompts = self.llm.prompts
        cfg = self.memory.store.memory()
        return dict(ok=True, items=items, shared_count=shared, private_count=len(items)-shared,
                    limit=LIMIT, enabled=cfg["enabled"], auto_chat=cfg["auto_chat"],
                    character=prompts.character, persona=prompts.profile,
                    default_text=prompts.default_text(prompts.character))


class Sessions:
    def __init__(self, store, transport, catalog, library, legacy_path):
        self.store, self.transport = store, transport
        self.catalog, self.library = catalog, library
        self.legacy = legacy_path
        self.path = legacy_path.with_name("agents-v1-" + legacy_path.name)
        self.active: dict[str, Session] = {}
        self.retired = set()
        self.lock = threading.RLock()

    def reap(self):
        # 客户端崩溃时没有 leave。Process.is_running 同时检查进程创建时间，避免 PID 重用。
        with self.lock:
            for session in list(self.active.values()):
                if session.owner and not session.owner.is_running():
                    self.leave(session.identity)

    def open(self, req):
        with self.lock:
            self.reap()
            existing = self.active.get(req.agent_id)
            if existing and existing.identity == req:
                return existing
            if existing or req.instance_id in self.retired or any(
                    s.identity.instance_id == req.instance_id for s in self.active.values()):
                raise HTTPException(409, "INSTANCE_CONFLICT")
            if len(self.active) >= 2:
                raise HTTPException(409, "ROSTER_FULL")
            entry = next((e for e in self.library.entries.values() if e["id"] == req.chara_id), None)
            if not entry:
                raise HTTPException(422, "UNKNOWN_CHARACTER")
            try:
                owner = psutil.Process(req.owner_pid) if req.owner_pid else None
            except (psutil.Error, OverflowError):
                raise HTTPException(409, "OWNER_UNAVAILABLE")
            db = AgentStore(self.path, req.agent_id)
            try:
                profile = db.load_profile(entry, self.library, self.legacy,
                                          self.store.persona(), req.primary)
            except ProfileConflict:
                raise HTTPException(409, "PROFILE_CONFLICT")
            prompts = ProfilePrompts(self.store, self.catalog, self.library, entry["cn"], profile)
            session = Session(req, db, prompts, self.transport.clients, owner)
            self.active[req.agent_id] = session
            return session

    def resolve(self, req):
        session = self.active.get(req.agent_id)
        if not session or session.identity.instance_id != req.instance_id:
            raise HTTPException(409, "STALE_INSTANCE")
        return session

    def leave(self, req):
        with self.lock:
            # leave 可能先于网络中尚未送达的 open 到达。
            self.retired.add(req.instance_id)
            current = self.active.get(req.agent_id)
            if current and current.identity.instance_id == req.instance_id:
                self.active.pop(req.agent_id).close()

    def invalidate(self, session, scope):
        targets = self.active.values() if scope == "*" else [session]
        for target in targets:
            target.memory.invalidate(reason="agent_memory")


def create_agent_app(store, transport, catalog, library, *, legacy_path=None):
    sessions = Sessions(store, transport, catalog, library, legacy_path or default_db_path())

    async def monitor():
        while True:
            await asyncio.sleep(3)
            await asyncio.to_thread(sessions.reap)

    @asynccontextmanager
    async def lifespan(app):
        watcher = asyncio.create_task(monitor())
        try:
            yield
        finally:
            watcher.cancel()
            with suppress(asyncio.CancelledError):
                await watcher
            for session in list(sessions.active.values()):
                sessions.leave(session.identity)
            for client in transport.clients.values():
                if client:
                    client.close()

    app = FastAPI(lifespan=lifespan)
    app.state.sessions = sessions
    app.state.server = None
    app.state.actual_port = 0

    @app.exception_handler(sqlite3.Error)
    async def storage_error(request, exc):
        return JSONResponse({"ok": False, "detail": "STORE_UNAVAILABLE"}, status_code=503)

    @app.get("/v1/health")
    def health():
        return dict(product=PRODUCT, version=VERSION, status="ok", agents=True,
                    port=app.state.actual_port, perception=False)

    @app.post("/v1/shutdown")
    def shutdown():
        if app.state.server:
            app.state.server.should_exit = True
        return "ok"

    @app.post("/v1/agents/open")
    def register(req: Open):
        sessions.open(req)
        return dict(ok=True, **req.model_dump())

    @app.post("/v1/agents/leave")
    def leave(req: Identity):
        sessions.leave(req)
        return {"ok": True}

    @app.post("/v1/agents/state")
    def state(req: Identity):
        with sessions.lock:
            return sessions.resolve(req).state()

    @app.post("/v1/agents/persona")
    def persona(req: Persona):
        with sessions.lock:
            session = sessions.resolve(req)
            profile = {k: getattr(req, k).strip() for k in ("name", "text", "user_title")}
            session.memory.db.save_persona(profile)
            with session.memory.lock:
                session.clear()
                session.llm.prompts.profile = profile
            return session.state()

    @app.post("/v1/agents/clear")
    def clear(req: Identity):
        with sessions.lock:
            sessions.resolve(req).clear()
            return {"ok": True}

    @app.post("/v1/agents/memory/add")
    def add(req: Add):
        with sessions.lock:
            session = sessions.resolve(req)
            scope = "*" if req.scope == "*" else req.agent_id
            result = session.memory.add_item(scope, req.text, req.ttl_days)
            if not result["ok"]:
                # 不将底层存储键暴露在冲突错误的 item 字段中。
                result.pop("item", None)
                return result
            sessions.invalidate(session, scope)
            return session.state()

    @app.post("/v1/agents/memory/delete")
    def delete(req: Delete):
        with sessions.lock:
            session = sessions.resolve(req)
            scope = "*" if req.scope == "*" else req.agent_id
            deleted = session.memory.db.delete(req.id, scope=scope)
            if deleted:
                sessions.invalidate(session, scope)
            return dict(deleted=deleted, **session.state())

    @app.post("/v1/agents/chat")
    async def chat(req: Chat, request: Request):
        with sessions.lock:
            session = sessions.resolve(req)
            if req.request_id in session.recent:
                raise HTTPException(409, "DUPLICATE_REQUEST")
            if session.current:
                raise HTTPException(409, "AGENT_BUSY")
            snap = session.memory.snapshot()
            task = Task(prompt=req.prompt, chara_name=session.llm.current_chara_name,
                        epoch=snap["epoch"], revision=snap["revision"])
            session.recent.append(req.request_id)
            session.current = task

        async def watch():
            while not await request.is_disconnected():
                await asyncio.sleep(.2)
            task.cancel.set()

        watcher = asyncio.create_task(watch())
        try:
            result = await asyncio.to_thread(session.llm.submit, task)
            with sessions.lock:
                sessions.resolve(req)
                if session.memory.snapshot()["epoch"] != task.epoch:
                    raise HTTPException(409, "STALE_REQUEST")
            return dict(agent_id=req.agent_id, instance_id=req.instance_id,
                        request_id=req.request_id, **result)
        finally:
            task.cancel.set()
            watcher.cancel()
            with suppress(asyncio.CancelledError):
                await watcher
            with sessions.lock:
                session.current = None

    return app
