"""MemoryService：组合短期上下文、长期存储、检索与定时提取（§7–8）。

对调用方提供 prepare / commit / reset / offer_screen / offer_chat / invalidate / start / stop。
每个服务实例持有自己的角色与短期状态；状态锁保护角色、epoch、revision、样本入队与提交判断。
"""
from __future__ import annotations

import sqlite3
import threading
import time
from typing import Any

from ..config import ConfigStore
from . import context, retrieve
from .context import Context, ContextError, Plan, Turn, Excerpt
from .extract import MemoryExtractor
from .store import MemoryStore, default_db_path, is_sensitive, clean_display, SOURCE_LABEL

# 保留键 `*` 表示所有角色，不接受作为角色名写入角色记忆。
GLOBAL_SCOPE = "*"


class MemoryService:
    def __init__(self, store: ConfigStore, prompts, llm, personas,
                 db_path=None, clock=None, *, db=None):
        self.store = store
        self.prompts = prompts
        self.llm = llm
        self.personas = personas
        self.lock = threading.RLock()
        self.clock = clock or time.time
        self.role = ""
        self.role_key = ""  # 规范化后的角色键（别名解析为 entry["cn"]）
        self.epoch = 1
        self.revision = 0
        self.ctx = Context()
        self.pending_user = 0
        self.pending = None
        legacy = self.store.persona().get("memory", "")
        path = db_path or default_db_path()
        self.db = db if db is not None else MemoryStore(path, legacy_memory=legacy, config=self.store)
        self.extractor = MemoryExtractor(self, self.db, self.store, llm)

    # ------------------------------------------------------------ 角色与版本
    def _resolve(self, name: str) -> str:
        """§1 角色归属：PersonaLibrary.resolve → entry["cn"]；未命中用去空白原名。"""
        raw = (name or "").strip()
        entry = self.personas.resolve(raw) if raw else None
        if entry is not None:
            return str(entry["cn"])
        return raw  # 可能为空 → 只读全局，禁止写角色记忆

    def snapshot(self) -> dict[str, Any]:
        with self.lock:
            return {"role": self.role_key, "epoch": self.epoch, "revision": self.revision}

    def sync_chara(self, name: str) -> bool:
        """同角色别名同步无操作；角色实际变化才增加 epoch 并清空短期状态。"""
        key = self._resolve(name)
        with self.lock:
            if key == "*" or key == self.role_key:
                return False
            self.role_key = key
            self.role = (name or "").strip()
            self.epoch += 1
            self.revision += 1
            self._reset_locked()
            return True

    def _reset_locked(self) -> None:
        self.ctx = Context(role=self.role_key, epoch=self.epoch)
        self._discard_pending()

    def _discard_pending(self):
        self.extractor.discard()
        if self.pending is not None:
            self.pending.clear()

    def invalidate(self, *, reason: str = "") -> None:
        """删除 / 关闭记忆 / 改变提取权限 / 换 LLM / 感知变更时增加 revision。

        短期原文与摘要保留（聊天框不动）；待提取 / 待重试样本由提取器按 revision 复核丢弃。
        """
        with self.lock:
            self.revision += 1
            self._discard_pending()
        self.extractor.wake_event.set()

    def clear(self, *, hard: bool = True) -> None:
        """/v1/clear、保存或重置人设、setSystemPrompt：增加 epoch 并清空短期状态。"""
        with self.lock:
            self.epoch += 1
            self.revision += 1
            self._reset_locked()
        self.extractor.wake_event.set()

    def has_pending_user(self) -> bool:
        with self.lock:
            return self.pending_user > 0

    # ------------------------------------------------------------ 样本
    def offer_chat(self, role: str, epoch: int, revision: int,
                   turn_seq: int, text: str, at_utc: int) -> None:
        with self.lock:
            if role != self.role_key or epoch != self.epoch:
                return
            if not self.store.memory()["enabled"] or not self.store.memory()["auto_chat"]:
                return
            # 显式覆盖 system prompt 期间暂停自动采样（§6.1）。
            if self.llm.system_prompt:
                return
            if is_sensitive(text):
                return
            if revision == self.revision and role and self.db.available:
                self.extractor.offer_chat(role, epoch, revision, turn_seq, text, at_utc)

    def offer_screen(self, role: str, epoch: int, revision: int,
                     shot: dict, at_utc: int) -> bool:
        with self.lock:
            if role != self.role_key or epoch != self.epoch or revision != self.revision:
                return False
            cfg = self.store.memory()
            if not cfg["enabled"] or not cfg["auto_screen"]:
                return False
            if not self.store.perception().get("enabled") or self.llm.system_prompt:
                return False
            return bool(role and self.db.available and self.extractor.offer_screen(role, epoch, revision, shot, at_utc))

    # ------------------------------------------------------------ 生命周期
    def start(self) -> None:
        self.db.purge_expired()
        self.extractor.start()

    def stop(self) -> None:
        self.extractor.stop()

    # ------------------------------------------------------------ 检索与准备
    def _assemble(self, question: str, proactive: bool):
        """构造 assemble / memory_bytes 闭包，基于同一份基础 system 快照。"""
        cfg = self.store.memory()
        role = self.role_key
        question_text = self.prompts.user_message(question)

        def digest_block(excerpts: list[Excerpt]) -> str:
            return self.prompts.digest_block(excerpts)

        def memory_block(items: list[dict]) -> str:
            return retrieve.memory_block(items)

        def assemble(kept: list[Turn], digest: list[Excerpt],
                     memories: list[dict]) -> list[dict]:
            d = digest_block(digest)
            m = memory_block(memories)
            system = self.prompts.system_prompt(
                role, proactive=proactive, digest=d, memories=m)
            messages = [{"role": "system", "content": system}]
            for t in kept:
                messages.append({"role": "user", "content": t.user})
                messages.append({"role": "assistant", "content": t.assistant})
            messages.append({"role": "user", "content": question_text})
            return messages

        def memory_bytes(items: list[dict]) -> int:
            if not items:
                return 0
            # 拼接前后字节差：含前置两个换行分隔符与整段内容。
            return context.size("\n\n" + memory_block(items))

        return assemble, memory_bytes

    def prepare(self, question: str, *, proactive: bool = False,
                system_override: str | None = None, forced: bool = False,
                now_mono: float | None = None, now_utc: int | None = None) -> Plan:
        """主请求前调用：检索 + 预算 + 切分，返回计划。失败抛 ContextError。"""
        cfg = self.store.memory()
        with self.lock:
            role = self.role_key
            epoch = self.epoch
            revision = self.revision
            # 主动搭话只读允许的长期条目，绝不携带用户问答与摘录。
            ctx = Context(role=role, epoch=epoch) if proactive else self.ctx

        candidates: list[dict] = []
        if cfg["enabled"] and not forced and not system_override and not self.llm.system_prompt:
            try:
                rows = self.db.candidates(role or GLOBAL_SCOPE)
            except (sqlite3.Error, OSError):
                rows = []
            if proactive or not (cfg["auto_screen"] and self.store.perception().get("enabled")):
                rows = [r for r in rows if r["source"] != "screen"]
            rows = [r for r in rows if context.size("\n\n" + retrieve.memory_block([r])) <= context.MEMORY_LIMIT]
            candidates = retrieve.select(rows, question, role, limit=1 if proactive else 99)

        if system_override:
            system = system_override
        elif self.llm.system_prompt:
            system = self.llm.system_prompt
        else:
            # 基础 system 不含摘要与记忆，供预算基线计算；assemble 内部再按快照重建。
            system = self.prompts.system_prompt(role, proactive=proactive)

        # 显式覆盖 system 时禁止追加摘要或记忆，但保留预算检查。
        assemble, memory_bytes = self._assemble(question, proactive)
        if system_override or self.llm.system_prompt:
            candidates = []
            original = assemble

            def assemble_plain(kept, digest, memories):
                msgs = original(kept, [], [])
                msgs[0]["content"] = system
                return msgs

            assemble = assemble_plain

        return context.prepare(
            ctx, self.prompts.user_message(question), system, cfg, candidates, assemble, memory_bytes,
            now_mono=now_mono, now_utc=now_utc, revision=revision, forced=forced,
        )

    def release_pending(self) -> None:
        with self.lock:
            self.pending_user = max(0, self.pending_user - 1)

    def commit(self, plan: Plan, user_text: str, assistant_text: str,
               *, at_utc: int | None = None,
               now_mono: float | None = None,
               epoch: int | None = None, revision: int | None = None) -> Turn | None:
        """成功回复后在锁内复核任务有效性，通过才提交；返回本轮 Turn。"""
        at_utc = int(time.time()) if at_utc is None else at_utc
        now_mono = time.monotonic() if now_mono is None else now_mono
        with self.lock:
            if plan.epoch != self.epoch or plan.revision != self.revision:
                return None
            if epoch is not None and epoch != self.epoch:
                return None
            if revision is not None and revision != self.revision:
                return None
            turn = context.commit(self.ctx, plan, user_text, assistant_text, at_utc, now_mono)
            should_extract = (self.store.memory()["enabled"]
                              and self.store.memory()["auto_chat"]
                              and not is_sensitive(user_text))
            snap = (self.role_key, self.epoch, self.revision)
        if should_extract:
            self.offer_chat(*snap, turn.seq, user_text, at_utc)
        return turn

    # ------------------------------------------------------------ 管理 API
    def list_items(self) -> dict[str, Any]:
        cfg = self.store.memory()
        with self.lock:
            role = self.role_key
        if not self.db.available:
            return {"ok": False, "code": "STORE_UNAVAILABLE",
                    "message": "记忆库暂不可用", "count": 0, "limit": 99, "items": []}
        try:
            items = self.db.list_all()
        except (sqlite3.Error, OSError):
            return _business_error({"code": "STORE_UNAVAILABLE"})
        return {
            "ok": True,
            "chara": role,
            "settings": {**{k: bool(cfg[k]) for k in ("enabled", "auto_chat", "auto_screen")},
                         "warning": self.store.memory_warning},
            "perception_enabled": bool(self.store.perception().get("enabled")),
            "count": len(items),
            "limit": 99,
            "items": items,
        }

    def add_item(self, scope: str, text: str, ttl_days: int) -> dict[str, Any]:
        cfg = self.store.memory()
        if not cfg["enabled"]:
            return {"ok": False, "code": "MEMORY_DISABLED", "message": "长期记忆已关闭"}
        with self.lock:
            role = self.role_key
        if scope == GLOBAL_SCOPE:
            target = GLOBAL_SCOPE
        elif not role:
            return {"ok": False, "code": "INVALID_INPUT", "message": "尚无法确定当前角色"}
        elif scope != role:
            return {"ok": False, "code": "INVALID_INPUT", "message": "只能为当前角色或所有角色添加"}
        else:
            target = role
        result = self.db.add_manual(target, text, ttl_days)
        if not result.get("ok"):
            return _business_error(result)
        return {"ok": True, "result": result["result"], "item": result.get("item")}

    def delete_item(self, mid: str) -> dict[str, Any]:
        with self.lock:
            try:
                deleted = self.db.delete(mid)
            except (sqlite3.Error, OSError):
                return _business_error({"code": "STORE_UNAVAILABLE"})
            if deleted:
                self.invalidate(reason="delete")
            return {"ok": True, "deleted": deleted}


def _business_error(result: dict) -> dict[str, Any]:
    code = result.get("code", "INVALID_INPUT")
    messages = {
        "INVALID_INPUT": "输入无效，请检查内容",
        "MEMORY_FULL": "记忆已满，请先删除不需要的条目。",
        "SLOT_CONFLICT": "已有同类记忆，请先核对并删除原项。",
        "STORE_UNAVAILABLE": "记忆库暂不可用",
        "ROLE_CHANGED": "角色已变化，请重试",
    }
    out = {"ok": False, "code": code, "message": messages.get(code, "操作失败")}
    if "item" in result:
        out["item"] = result["item"]
    return out
