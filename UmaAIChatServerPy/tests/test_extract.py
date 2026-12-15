"""定时提取与主链路：L05-L08、L10、S07。"""
from __future__ import annotations

import json
import tempfile
import time
import unittest
from pathlib import Path

from server.memory.extract import (chat_acceptable, chat_sentences, parse_chat_response,
                                   parse_screen_response, screen_standardize)
from server.memory.store import is_sensitive
from tests._helpers import tempdir, make_stack, FakeClient, FakeResp


class ParseTests(unittest.TestCase):
    def test_l06_chat_parse(self):
        self.assertEqual(parse_chat_response('{"items":[41]}', {41, 42}), [41])
        self.assertEqual(parse_chat_response('```json\n{"items":[41]}\n```', {41}), [])
        self.assertEqual(parse_chat_response('{"items":[41],"x":1}', {41}), [])
        self.assertEqual(parse_chat_response('{"items":[true]}', {41}), [])
        # 重复编号只处理一次（§5.2）
        self.assertEqual(parse_chat_response('{"items":[41,41]}', {41}), [41])
        self.assertEqual(parse_chat_response('{"items":[999]}', {41}), [])

    def test_l06_screen_parse(self):
        self.assertEqual(parse_screen_response(
            '{"items":[{"id":58,"activity":"game_dev"}]}', {58: {"game_dev"}}),
            {58: "game_dev"})
        self.assertEqual(parse_screen_response(
            '{"items":[{"id":58,"activity":"coding"}]}', {58: {"game_dev"}}), {})

    def test_l05_local_filters(self):
        self.assertTrue(chat_acceptable("我最喜欢喝乌龙茶"))
        self.assertFalse(chat_acceptable("你明天有空吗？"))
        self.assertFalse(chat_acceptable("别忘了帮我记一下"))
        self.assertFalse(chat_acceptable("密码是 1234567"))
        self.assertEqual(chat_sentences("第一句。第二句！第三句？第4句"),
                         ["第二句", "第三句？", "第4句"])
        self.assertFalse(chat_acceptable(chat_sentences("我喜欢喝什么？")[0]))
        self.assertFalse(chat_sentences("这件事不要记。我最喜欢喝红茶。"))
        self.assertFalse(chat_sentences("长" * 161))

    def test_l07_screen_standardize(self):
        shot = {"status": "ok", "process": "Unity.exe", "title": "MyGame - Unity Editor",
                "lines": ["调试日志"], "fingerprint": "fp1"}
        out = screen_standardize(shot, [])
        self.assertEqual(out["fingerprint"], "fp1")
        self.assertIn("game_dev", out["allowed"])
        self.assertNotIn("调试日志", out["hints"])
        self.assertIn("调试", out["hints"])
        self.assertNotIn("调试", screen_standardize(dict(shot, use_ocr=True), [])["hints"])
        self.assertEqual(screen_standardize({"status": "blocked", "process": "QQ.exe"}, []), None)
        self.assertEqual(screen_standardize(shot, ["Unity.exe"]), None)


class MemoryServiceTests(unittest.TestCase):
    def test_scheduled_extraction_and_version_guard(self):
        with tempfile.TemporaryDirectory() as d:
            cfg, _, _, _, llm, mem = make_stack(Path(d))
            llm.set_current_chara("特别周")
            cfg.update_memory({"auto_chat": True, "auto_screen": True})
            cfg.update_perception({"enabled": True})
            ex = mem.extractor
            now = int(time.time())
            for i in range(8):
                mem.offer_chat(mem.role_key, mem.epoch, mem.revision, i, f"我最爱喝奶茶{i}", now)

            def choose_chat(system, payload):
                sample = json.loads(payload)[-1]
                return 200, json.dumps({"items": [sample["id"]]}), {"total_tokens": 95}

            ex._post = choose_chat
            ex.last_chat_call = -100
            ex._tick()
            self.assertEqual(mem.list_items()["items"][0]["text"], "我最爱喝奶茶7")
            self.assertFalse(ex.chat_queue)
            self.assertEqual(llm.extraction_tokens, 95)

            def choose_screen(system, payload):
                self.assertNotIn("工程名称", payload)
                self.assertNotIn("project1", payload)
                sample = json.loads(payload)[0]
                return 200, json.dumps({"items": [{"id": sample["id"], "activity": "game_dev"}]}), {}

            shot = dict(process="Unity.exe", title="project1", lines=["工程名称 编译"],
                        status="ok", fingerprint="demo")
            self.assertTrue(mem.offer_screen(mem.role_key, mem.epoch, mem.revision, shot, now))
            ex.screen_queue[0].queued_mono -= 610
            ex.last_screen_call = -100
            ex._post = choose_screen
            ex._tick()
            self.assertIn("用户近期在做游戏开发", [r["text"] for r in mem.list_items()["items"]])
            self.assertTrue(mem.offer_screen(mem.role_key, mem.epoch, mem.revision, shot, now))
            mem.invalidate(reason="perception")
            self.assertFalse(ex.screen_queue)

    def test_s07_same_alias_no_reset_and_switch(self):
        d = tempdir()
        store, cat, lib, prompts, llm, mem = make_stack(d)
        mem.sync_chara("特别周")
        llm.set_current_chara("特别周")
        # 手动构造一次提交以填充短期
        from server.memory.context import Plan, Context
        plan = Plan(epoch=mem.epoch, revision=mem.revision, segment_no=1,
                    kept=[], digest=[], messages=[], reason="first")
        mem.commit(plan, "问1", "答1")
        self.assertEqual(len(mem.ctx.turns), 1)
        epoch_before = mem.epoch
        # 同角色重复同步无操作（别名解析到同一 cn 亦如此）
        changed = mem.sync_chara("特别周")
        self.assertFalse(changed)
        self.assertEqual(len(mem.ctx.turns), 1)
        self.assertEqual(mem.epoch, epoch_before)
        # 换角色清空短期
        self.assertTrue(mem.sync_chara("东海帝王"))
        self.assertEqual(len(mem.ctx.turns), 0)
        self.assertGreater(mem.epoch, epoch_before)

    def test_l08_delete_invalidates_revision(self):
        d = tempdir()
        store, cat, lib, prompts, llm, mem = make_stack(d)
        mem.sync_chara("特别周")
        r = mem.add_item("特别周", "我最喜欢喝乌龙茶", 0)
        rid = r["item"]["id"]
        rev = mem.revision
        out = mem.delete_item(rid)
        self.assertTrue(out["deleted"])
        self.assertGreater(mem.revision, rev)
        self.assertFalse(mem.delete_item(rid)["deleted"])

    def test_memory_disabled_rejects_add(self):
        d = tempdir()
        store, cat, lib, prompts, llm, mem = make_stack(d)
        mem.sync_chara("特别周")
        store.update_memory({"enabled": False})
        r = mem.add_item("特别周", "某条记忆", 0)
        self.assertEqual(r["code"], "MEMORY_DISABLED")

    def test_role_changed_rejects_add(self):
        d = tempdir()
        store, cat, lib, prompts, llm, mem = make_stack(d)
        mem.sync_chara("特别周")
        r = mem.add_item("别的角色", "某条记忆", 0)
        self.assertEqual(r["code"], "INVALID_INPUT")


if __name__ == "__main__":
    unittest.main()
