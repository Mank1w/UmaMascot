"""独立的本机多桌宠 服务。没有隐式当前角色，也不挂载无档案的旧接口。"""
from __future__ import annotations

import asyncio
import sqlite3
import threading
import time
import json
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


class Erase(BaseModel):
    agent_id: Id
    chara_id: int


class Pair(Identity):
    encounter_id: Id
    peer: Identity


class Turn(Pair):
    index: int = Field(ge=0, le=3)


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
        self.lock = threading.RLock()
        self.social = LLMManager(store, catalog, PromptBuilder(store, catalog, library), clients=transport.clients)
        self.retired = set()
        self.meeting = None
        self.ended = deque(maxlen=256)

    def interrupt(self, agent_id=None):
        meeting = self.meeting
        if meeting and (agent_id is None or agent_id in meeting.members):
            meeting.cancel.set()
            self.ended.append(meeting.pair.encounter_id)
            self.meeting = None

    def expire(self):
        if self.meeting and time.monotonic() >= self.meeting.deadline:
            self.interrupt()

    def reap(self):
        # 客户端崩溃时没有 leave。Process.is_running 同时检查进程创建时间，避免 PID 重用。
        with self.lock:
            self.expire()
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
            if len(self.active) >= 6:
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
                self.interrupt(req.agent_id)
                self.active.pop(req.agent_id).close()

    def invalidate(self, session, scope):
        targets = self.active.values() if scope == "*" else [session]
        for target in targets:
            target.memory.invalidate(reason="agent_memory")


class Encounter:
    """只持有公开角色资料和本场台词，不经过私聊的 prepare / commit / 提取器。"""
    def __init__(self, req, entries):
        self.pair = req
        self.members = (req.agent_id, req.peer.agent_id)
        self.entries = entries
        self.lines = []
        self.results = []
        self.cancel = threading.Event()
        self.deadline = time.monotonic() + 45
        self.busy = False

    def generate(self, transport, index):
        speaker = self.entries[index % 2]
        other = self.entries[1 - index % 2]
        # 只从默认库取公开简介，不能调用含自定义设定的 system_prompt。
        system = (f"你是{speaker['cn']}，正在散步时遇到了{other['cn']}。"
                  f"你的公开设定：{speaker['profile']}\\n对方公开设定：{other['profile']}\\n"
                  "只用自己的口吻说一句自然的中文，最多32字，不带名字前缀或旁白。"
                  "仅回应本场对话，不谈论用户。最后一轮自然道别。\\n" + transport.prompts._format())
        content = json.dumps(dict(本场对话=self.lines, 最后一轮=index == 3), ensure_ascii=False)
        task = Task(prompt=content, source="encounter", cancel=self.cancel,
                    deadline=min(self.deadline, time.monotonic()+9))
        ok, raw, usage = transport._request("chat", [{"role": "system", "content": system},
                                                      {"role": "user", "content": content}],
                                            task=task, single=True, max_tokens=160)
        if not ok or not isinstance(raw, str) or time.monotonic() >= task.deadline:
            return None
        text, action, face = transport.prompts.parse_reply(raw)
        text = " ".join(text.split())[:40]
        if not text:
            return None
        result = dict(ok=True, encounter_id=self.pair.encounter_id, index=index,
                      agent_id=self.members[index % 2], Message=text,
                      Tokens=usage.get("total_tokens", 0), finished=index == 3)
        for key, item in (("Action", action), ("Face", face)):
            if item and item in transport.catalog.enabled(key.lower()):
                result.update({key: item["name"], key+"Asset": item["asset"], key+"MiniAsset": item["mini_asset"]})
        return result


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
        return dict(product=PRODUCT, version=VERSION, status="ok", agents=True, encounters=True, max_members=6,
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

    @app.post("/v1/agents/erase")
    def erase(req: Erase):
        with sessions.lock:
            if req.agent_id in sessions.active:
                raise HTTPException(409, "STILL_ACTIVE")
            try:
                AgentStore(sessions.path, req.agent_id).erase(req.chara_id)
            except ProfileConflict:
                raise HTTPException(409, "PROFILE_CONFLICT")
            return dict(ok=True, agent_id=req.agent_id)

    @app.post("/v1/encounters/start")
    def start(req: Pair):
        with sessions.lock:
            sessions.expire()
            a, b = sessions.resolve(req), sessions.resolve(req.peer)
            if a is b or req.encounter_id in sessions.ended:
                raise HTTPException(409, "INVALID_PAIR")
            if sessions.meeting and sessions.meeting.pair == req:
                return dict(ok=True, encounter_id=req.encounter_id)
            if sessions.meeting or a.current or b.current:
                raise HTTPException(409, "BUSY")
            blocked = a.memory.db.reserve_encounter(req.peer.agent_id, time.time())
            if blocked:
                return dict(ok=False, code=blocked)
            entries = [library.resolve(s.llm.current_chara_name) for s in (a, b)]
            sessions.meeting = Encounter(req, entries)
            return dict(ok=True, encounter_id=req.encounter_id)

    @app.post("/v1/encounters/end")
    def end(req: Pair):
        with sessions.lock:
            if sessions.meeting and sessions.meeting.pair == req:
                sessions.interrupt()
            elif not sessions.meeting or sessions.meeting.pair.encounter_id != req.encounter_id:
                sessions.ended.append(req.encounter_id)
            return dict(ok=True)

    @app.post("/v1/encounters/turn")
    def turn(req: Turn):
        with sessions.lock:
            sessions.expire()
            meeting = sessions.meeting
            if not meeting or meeting.pair.model_dump() != req.model_dump(exclude={"index"}):
                raise HTTPException(409, "STALE_ENCOUNTER")
            if req.index < len(meeting.results):
                return meeting.results[req.index]
            if meeting.busy or req.index != len(meeting.results):
                raise HTTPException(409, "OUT_OF_ORDER")
            meeting.busy = True
        try:
            result = meeting.generate(sessions.social, req.index)
        except Exception:
            with sessions.lock:
                if sessions.meeting is meeting:
                    sessions.interrupt()
            raise
        with sessions.lock:
            sessions.expire()
            if sessions.meeting is not meeting:
                raise HTTPException(409, "STALE_ENCOUNTER")
            if not result:
                sessions.interrupt()
                return dict(ok=False, code="UNAVAILABLE")
            meeting.busy = False
            meeting.results.append(result)
            meeting.lines.append([meeting.entries[req.index % 2]["cn"], result["Message"]])
            if result["finished"]:
                sessions.interrupt()
            return result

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
            sessions.interrupt(req.agent_id)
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
