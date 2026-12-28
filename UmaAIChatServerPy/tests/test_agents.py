"""只使用临时库和可阻塞假上游，不读取本机配置或调用在线服务。"""
import json
import sqlite3
import os
import time
import tempfile
import threading
import unittest
import uuid
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from unittest.mock import patch

from fastapi.testclient import TestClient

from server.agents import create_agent_app
from server.memory.extract import MemoryExtractor
from server.memory.store import MemoryStore
from ._helpers import FakeClient, FakeResp, make_stack


def uid():
    return uuid.uuid4().hex


class Delayed(FakeClient):
    def __init__(self):
        super().__init__()
        self.started = threading.Event()
        self.release = threading.Event()

    def post(self, url, json=None, **kw):
        self.calls.append(json["messages"])
        prompt = self.calls[-1][-1]["content"]
        if "慢消息" in prompt:
            self.started.set()
            self.release.wait(5)
        return FakeResp("回答 " + prompt)


class AgentTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        root = Path(tmp.name)
        store, catalog, lib, _, llm, _ = make_stack(root)
        self.store = store
        self.fake = Delayed()
        llm.clients["chat"].close()
        llm.clients["chat"] = self.fake
        self.path = root / "legacy.sqlite3"
        app = create_agent_app(store, llm, catalog, lib, legacy_path=self.path)
        self.sessions = app.state.sessions
        client = TestClient(app)
        self.client = client.__enter__()
        self.addCleanup(client.__exit__, None, None, None)
        self.a, self.b = (dict(agent_id=uid(), instance_id=uid()) for _ in range(2))

    def post(self, action, who, status=200, **payload):
        response = self.client.post("/v1/agents/" + action, json=dict(who, **payload))
        self.assertEqual(status, response.status_code, response.text)
        return response.json()

    def open(self):
        self.post("open", self.a, chara_id=1001, primary=True)
        self.post("open", self.b, chara_id=1001)

    def test_reverse_completion_and_context(self):
        self.open()
        self.post("persona", self.a, name="甲号档案", text="私有设定")
        self.post("memory/add", self.a, text="我最爱蓝色水杯")
        with ThreadPoolExecutor() as pool:
            rid = uid()
            slow = pool.submit(self.post, "chat", self.a, prompt="慢消息 水杯", request_id=rid)
            self.assertTrue(self.fake.started.wait(2))
            self.post("chat", self.a, 409, prompt="重发", request_id=rid)
            fast = self.post("chat", self.b, prompt="快消息 水杯", request_id=uid())
            self.assertEqual(self.b["agent_id"], fast["agent_id"])
            self.assertIn("快消息", fast["Message"])
            self.assertFalse(slow.done())
            self.fake.release.set()
            self.assertEqual(rid, slow.result()["request_id"])
        self.assertIn("私有设定", str(self.fake.calls[0]))
        self.assertIn("蓝色水杯", str(self.fake.calls[0]))
        self.assertNotIn("蓝色水杯", str(self.fake.calls[1]))
        self.assertNotIn("甲号档案", str(self.fake.calls[1]))
        self.assertNotIn(self.a["agent_id"], str(self.fake.calls[0]))
        self.post("clear", self.a)
        self.post("chat", self.b, prompt="继续", request_id=uid())
        self.assertIn("快消息", str(self.fake.calls[-1]))
        self.assertNotIn("慢消息", str(self.fake.calls[-1]))
        self.post("chat", self.a, prompt="重来", request_id=uid())
        self.assertNotIn("慢消息", str(self.fake.calls[-1]))

    def test_remove_reopen_drops_old_result_and_samples(self):
        self.store.update_memory({"auto_chat": True})
        self.open()
        self.post("persona", self.a, name="留存")
        self.post("memory/add", self.a, text="我喜欢咸面包")
        old = self.sessions.active[self.a["agent_id"]]
        self.post("chat", self.a, prompt="我每天早上都喜欢慢跑。", request_id=uid())
        self.assertTrue(old.memory.extractor.chat_queue)
        self.assertFalse(self.sessions.active[self.b["agent_id"]].memory.extractor.chat_queue)
        with ThreadPoolExecutor() as pool:
            slow = pool.submit(self.post, "chat", self.a, 409, prompt="慢消息", request_id=uid())
            self.assertTrue(self.fake.started.wait(2))
            self.post("leave", self.a)
            self.post("open", self.a, 409, chara_id=1001)
            new = dict(self.a, instance_id=uid())
            self.post("open", new, chara_id=1001)
            self.post("leave", self.a)
            self.post("clear", self.a, 409)
            self.fake.release.set()
            slow.result()
        old.llm.worker.join(2)
        self.assertFalse(old.llm.worker.is_alive())
        self.assertFalse(old.memory.extractor.chat_queue)
        self.assertFalse(old.memory.ctx.turns)
        state = self.post("state", new)
        self.assertEqual(1, state["private_count"])
        self.assertEqual("留存", state["persona"]["name"])
        self.post("chat", new, prompt="你好", request_id=uid())
        self.assertEqual(2, len(self.fake.calls[-1]))

    def test_scope_and_quota(self):
        self.open()
        with patch("server.memory.store.LIMIT", 1):
            first = self.post("memory/add", self.a, text="私人便签")
            mid = first["items"][0]["id"]
            self.assertEqual("MEMORY_FULL", self.post("memory/add", self.a, text="第二条")["code"])
            self.assertFalse(self.post("memory/delete", self.b, id=mid, scope="private")["deleted"])
            self.assertTrue(self.post("memory/add", self.b, text="私人便签")["ok"])
            self.post("memory/add", self.a, text="共享便签", scope="*")
            state = self.post("state", self.b)
            self.assertEqual((1, 1), (state["private_count"], state["shared_count"]))
            shared = next(i for i in state["items"] if i["scope"] == "*")
            self.post("memory/delete", self.b, id=shared["id"], scope="*")
            self.assertEqual(0, self.post("state", self.a)["shared_count"])
            self.assertEqual(1, self.post("state", self.a)["private_count"])
            self.assertEqual(1, self.sessions.active[self.b["agent_id"]].memory.db.count())

    def test_migration_one_owner_and_legacy_untouched(self):
        old = MemoryStore(self.path)
        for scope in ("スペシャルウィーク", "无关角色", "*"):
            old.add_manual(scope, "原始记录" + scope, 0)
        data = self.path.read_bytes()
        self.open()
        a = self.post("state", self.a)
        b = self.post("state", self.b)
        self.assertEqual(1, a["private_count"])
        self.assertEqual(0, b["private_count"])
        self.assertEqual(1, b["shared_count"])
        for item in a["items"]:
            self.post("memory/delete", self.a, id=item["id"], scope=item["scope"])
        self.post("leave", self.a)
        new = dict(self.a, instance_id=uid())
        self.post("open", new, 409, chara_id=1002)
        self.post("open", new, chara_id=1001)
        self.assertEqual([], self.post("state", new)["items"])
        self.assertEqual(data, self.path.read_bytes())

    @patch.object(MemoryExtractor, "start", lambda self: None)
    def test_auto_extract_separate_queues_and_late_result(self):
        self.store.update_memory({"auto_chat": True})
        self.open()

        def extract(who, label, before_commit):
            mem = self.sessions.active[who["agent_id"]].memory
            extractor = mem.extractor
            for index in range(8):
                mem.offer_chat(mem.role_key, mem.epoch, mem.revision, index,
                               f"我最爱喝{label}{index}", int(time.time()))

            def fake_post(system, payload):
                samples = json.loads(payload)
                self.assertTrue(all(label in sample["text"] for sample in samples))
                before_commit()
                return 200, json.dumps({"items": [samples[-1]["id"]]}), {}

            extractor._post = fake_post
            extractor.last_chat_call = -100
            extractor._tick()

        extract(self.a, "豆浆", lambda: self.post("clear", self.b))
        extract(self.b, "奶茶", lambda: self.post("clear", self.b))
        self.assertIn("豆浆", self.post("state", self.a)["items"][0]["text"])
        self.assertEqual([], self.post("state", self.b)["items"])

    def test_crashed_client_releases_only_its_instances(self):
        self.post("open", self.a, owner_pid=os.getpid(), chara_id=1001)
        self.post("open", self.b, chara_id=1002)
        self.post("memory/add", self.a, text="保留长期记忆")
        old = self.sessions.active[self.a["agent_id"]]
        self.sessions.reap()
        self.assertIs(old, self.sessions.active[self.a["agent_id"]])
        new = dict(self.a, instance_id=uid())
        self.post("open", new, 409, chara_id=1001)
        with patch.object(old.owner, "is_running", return_value=False):
            self.post("open", new, chara_id=1001)
        self.post("state", self.a, 409)
        self.assertEqual(1, self.post("state", new)["private_count"])
        self.assertEqual(0, self.post("state", self.b)["private_count"])

    def test_no_implicit_or_cross_profile_routes(self):
        self.open()
        self.post("state", {}, 422)
        self.post("state", dict(self.a, instance_id=self.b["instance_id"]), 409)
        self.post("memory/add", self.b, 422, scope=self.a["agent_id"], text="非法")
        self.assertEqual(404, self.client.post("/v1/chat").status_code)
        for _ in range(4):
            self.post("open", dict(agent_id=uid(), instance_id=uid()), chara_id=1002)
        self.post("open", dict(agent_id=uid(), instance_id=uid()), 409, chara_id=1002)

    def meet(self, action, pair, status=200, **extra):
        r = self.client.post("/v1/encounters/"+action, json=dict(pair, **extra))
        self.assertEqual(status, r.status_code, r.text)
        return r.json()

    def pair(self):
        return dict(self.a, peer=self.b, encounter_id=uid())

    def test_social_privacy_order_and_cooldown(self):
        self.open()
        self.post("persona", self.a, text="SECRET_BODY", user_title="SECRET_NAME")
        self.post("memory/add", self.b, text="共享 SECRET_MEMORY", scope="*")
        self.post("chat", self.a, prompt="SECRET_CHAT", request_id=uid())
        self.fake.calls.clear()
        pair = self.pair()
        self.meet("start", pair)
        self.meet("start", self.pair(), 409)
        self.meet("turn", pair, 409, index=1)
        for i in range(4):
            result = self.meet("turn", pair, index=i)
            self.assertEqual((self.a, self.b)[i % 2]["agent_id"], result["agent_id"])
            if i == 0:
                self.assertEqual(result, self.meet("turn", pair, index=i))
        self.assertEqual(4, len(self.fake.calls))
        self.assertNotIn("SECRET", str(self.fake.calls))
        self.assertIn("回答", self.fake.calls[1][-1]["content"])
        self.assertFalse(self.sessions.active[self.b["agent_id"]].memory.ctx.turns)
        self.assertEqual("COOLDOWN", self.meet("start", self.pair())["code"])
        self.meet("end", pair)
        self.meet("end", pair)

    def test_social_late_and_limit(self):
        self.open()
        pair = self.pair()
        self.meet("start", pair)
        def blocked(*args, **kwargs):
            self.fake.started.set()
            self.fake.release.wait(3)
            return True, "late", {}
        with patch.object(self.sessions.social, "_request", blocked), ThreadPoolExecutor() as pool:
            delayed = pool.submit(self.meet, "turn", pair, 409, index=0)
            self.assertTrue(self.fake.started.wait(2))
            self.post("chat", self.b, prompt="interrupt", request_id=uid())
            self.fake.release.set()
            delayed.result()
        db = self.sessions.active[self.a["agent_id"]].memory.db
        for _ in range(9):
            self.assertFalse(db.reserve_encounter(uid(), time.time()))
        self.assertEqual("DAILY_LIMIT", self.meet("start", self.pair())["code"])

    def test_social_failure_and_erase(self):
        self.open()
        pair = self.pair()
        self.meet("start", pair)
        with patch.object(self.fake, "post", side_effect=OSError()) as call:
            self.assertFalse(self.meet("turn", pair, index=0)["ok"])
            self.assertEqual(1, call.call_count)
        self.assertIsNone(self.sessions.meeting)
        erase = dict(agent_id=self.a["agent_id"], chara_id=1001)
        self.post("memory/add", self.a, text="仅自己")
        self.post("memory/add", self.a, text="共享偏好", scope="*")
        self.post("erase", erase, 409)
        self.post("leave", self.a)
        self.post("erase", erase)
        self.post("erase", erase)
        self.post("open", dict(self.a, instance_id=uid()), 409, chara_id=1001)
        self.assertEqual(1, self.post("state", self.b)["shared_count"])
        with sqlite3.connect(self.sessions.path) as db:
            for query in ("SELECT * FROM profiles WHERE id=?", "SELECT * FROM memories WHERE scope=?"):
                self.assertIsNone(db.execute(query, (erase["agent_id"],)).fetchone())
        db.close()
