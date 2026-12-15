"""主链路端到端：S04/S06 错误分类、usage 汇总、精简重试、L10 降级。"""
from __future__ import annotations

import unittest

from server.llm import LLMManager, Task
from server.memory import MemoryService
from tests._helpers import tempdir, make_stack, FakeClient, FakeResp


class LLMMemoryFlowTests(unittest.TestCase):
    def _stack(self, *responses):
        d = tempdir()
        store, cat, lib, prompts, llm, mem = make_stack(d)
        client = FakeClient(*responses)
        llm.clients = {"chat": client, "emotion": client, "translate": client}
        llm.set_current_chara("特别周")
        llm.start()
        return store, llm, mem, client

    def test_large_default_and_history(self):
        store, llm, mem, client = self._stack()
        self.assertEqual(store.memory()["context_window"], 65536)
        for i in range(24):
            self.assertTrue(llm.submit(Task(prompt="消息" + str(i)))["Message"])
        self.assertEqual(len(client.calls[-1]["messages"]), 48)
        self.assertEqual(mem.ctx.segment_no, 1)
        self.assertFalse(mem.has_pending_user())

    def test_proactive_never_includes_chat(self):
        store, llm, mem, client = self._stack()
        llm.submit(Task(prompt="仅对话可见"))
        self.assertTrue(llm.generate_proactive("前台应用")["Message"])
        self.assertEqual(len(client.calls[-1]["messages"]), 2)
        self.assertNotIn("仅对话可见", str(client.calls[-1]))
        self.assertEqual(len(mem.ctx.turns), 1)

    def test_stale_epoch_cancelled_without_call(self):
        _, llm, mem, client = self._stack()
        old = Task(prompt="旧消息", epoch=mem.epoch)
        llm.set_current_chara("东海帝王")
        self.assertEqual(llm.submit(old)["Code"], "CANCELLED")
        self.assertFalse(client.calls)
        self.assertFalse(mem.has_pending_user())

    def test_override_and_failed_retry(self):
        store, llm, mem, client = self._stack(
            FakeResp("回答"), FakeResp("", status=400, text="context_length_exceeded"),
            FakeResp("", status=503))
        store.update_memory({"auto_chat": True})
        llm.set_system_prompt("自定义覆盖")
        llm.submit(Task(prompt="我最爱喝奶茶"))
        self.assertFalse(mem.extractor.chat_queue)
        self.assertEqual(llm.submit(Task(prompt="新消息"))["Code"], "UPSTREAM_FAILED")
        self.assertEqual(len(client.calls), 3)
        self.assertEqual(client.calls[-1]["messages"][0]["content"], "自定义覆盖")
        self.assertEqual(len(mem.ctx.turns), 1)
        self.assertFalse(mem.has_pending_user())

    def test_toggle_write_error_restores_snapshot(self):
        from unittest.mock import patch
        store, llm, mem, client = self._stack()
        before = store.memory()
        with patch.object(store, "save", side_effect=OSError()):
            self.assertFalse(store.update_memory({"enabled": False}))
        self.assertEqual(store.memory(), before)

    def test_s04_usage_sum_and_session(self):
        store, llm, mem, client = self._stack(
            FakeResp("你好呀。[动作:无][表情:默认]",
                     usage={"prompt_tokens": 100, "completion_tokens": 20, "total_tokens": 120}))
        r = llm.submit(Task(prompt="你好", chara_name="特别周"))
        self.assertEqual(r["Message"], "你好呀。")
        self.assertEqual(r["Tokens"], 120)
        self.assertGreaterEqual(r["SessionTokens"], 120)
        self.assertEqual(len(mem.ctx.turns), 1)
        self.assertEqual(mem.ctx.turns[0].user, "你好")

    def test_s06_empty_reply_no_commit(self):
        store, llm, mem, client = self._stack(FakeResp("  [动作:无][表情:默认]  "))
        r = llm.submit(Task(prompt="你好", chara_name="特别周"))
        self.assertEqual(r.get("Code"), "EMPTY_REPLY")
        self.assertEqual(len(mem.ctx.turns), 0)

    def test_s06_context_limit_simplified_retry(self):
        # 先成功提交一轮，令带历史的请求与精简请求不同。
        store, llm, mem, client = self._stack(
            FakeResp("第一轮。[动作:无][表情:默认]"))
        llm.submit(Task(prompt="第一轮问", chara_name="特别周"))
        client.calls.clear()
        # 之后明确超限（400 + context_length_exceeded），精简重试成功。
        client.responses.append(FakeResp("", status=400,
                                         text="context_length_exceeded error", usage={}))
        client.responses.append(FakeResp(
            "精简回复。[动作:无][表情:默认]",
            usage={"prompt_tokens": 50, "completion_tokens": 10, "total_tokens": 60}))
        r = llm.submit(Task(prompt="第二轮问", chara_name="特别周"))
        self.assertEqual(r["Message"], "精简回复。")
        self.assertEqual(len(client.calls), 2)
        # 精简请求只有 system + user 两条，不含历史
        self.assertEqual(len(client.calls[1]["messages"]), 2)
        # 旧原文全部进入压缩：提交后只保留本轮
        self.assertEqual(len(mem.ctx.turns), 1)
        self.assertEqual(mem.ctx.turns[0].user, "第二轮问")
        self.assertEqual(mem.ctx.segment_no, 2)
        self.assertEqual(mem.ctx.digest[0].text, "第一轮问")

    def test_s06_context_limit_persists_failure(self):
        bad = FakeResp("", status=400, text="context_length_exceeded", usage={})
        bad.status_code = 400
        store, llm, mem, client = self._stack(bad, bad)
        r = llm.submit(Task(prompt="你好", chara_name="特别周"))
        self.assertEqual(r.get("Code"), "CONTEXT_LIMIT")
        self.assertEqual(len(mem.ctx.turns), 0)

    def test_persona_too_long_no_remote_call(self):
        store, llm, mem, client = self._stack()
        cfg = store.memory()
        # 直接把人设正文撑爆预算
        store.update_persona({"text": "很长" * 20000})
        r = llm.submit(Task(prompt="你好", chara_name="特别周"))
        self.assertEqual(r.get("Code"), "PERSONA_TOO_LONG")
        self.assertEqual(len(client.calls), 0)

    def test_l10_store_unavailable_degrades(self):
        store, llm, mem, client = self._stack(
            FakeResp("仍然能聊。[动作:无][表情:默认]"))
        mem.db.available = False
        r = llm.submit(Task(prompt="你好", chara_name="特别周"))
        # 数据库不可用时主对话降级到短期记忆，仍正常回复
        self.assertEqual(r["Message"], "仍然能聊。")
        self.assertEqual(mem.list_items()["count"], 0)


if __name__ == "__main__":
    unittest.main()
