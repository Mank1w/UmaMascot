"""长期记忆存储与检索：L01-L04、L09。"""
from __future__ import annotations

import sqlite3
import time
import unittest

from server.memory import retrieve as R
from server.memory.store import (MemoryStore, LIMIT, default_db_path, normalize_text,
                                 detect_slot, clean_display, is_sensitive)
from tests._helpers import tempdir


class FakeCfg:
    def __init__(self):
        self.cleared = False

    def clear_legacy_memory(self, snapshot):
        self.cleared = True
        return True


class StoreTests(unittest.TestCase):
    def test_l01_legacy_import_once(self):
        d = tempdir()
        cfg = FakeCfg()
        s = MemoryStore(d / "m.db", legacy_memory="  她的旧记忆文本  ", config=cfg)
        self.assertTrue(s.available)
        self.assertEqual(s.count(), 1)
        self.assertTrue(cfg.cleared)
        self.assertEqual(s.list_all()[0]["source"], "legacy")
        # 重启不再导入
        s2 = MemoryStore(d / "m.db", legacy_memory="  她的旧记忆文本  ", config=cfg)
        self.assertEqual(s2.count(), 1)
        # 删除后重启不恢复
        s2.delete(s2.list_all()[0]["id"])
        s3 = MemoryStore(d / "m.db", legacy_memory="", config=cfg)
        self.assertEqual(s3.count(), 0)

    def test_l01_version_too_high_no_overwrite(self):
        d = tempdir()
        p = d / "m.db"
        c = sqlite3.connect(str(p))
        c.execute("PRAGMA user_version=2")
        c.commit()
        c.close()
        s = MemoryStore(p)
        self.assertFalse(s.available)
        self.assertTrue(p.exists())

    def test_l02_manual_dedup_and_promotion(self):
        s = MemoryStore(tempdir() / "m.db")
        a = s.add_manual("特别周", "我最喜欢喝乌龙茶。", 0)
        self.assertEqual(a["result"], "created")
        self.assertEqual(detect_slot("我最喜欢喝乌龙茶。"), "favorite_drink")
        b = s.add_manual("特别周", "我最喜欢喝乌龙茶", 7)
        self.assertEqual(b["result"], "duplicate")
        self.assertEqual(b["item"]["expires_at"], a["item"]["expires_at"])
        conflict = s.add_manual("特别周", "我最喜欢喝咖啡", 0)
        self.assertEqual(conflict["code"], "SLOT_CONFLICT")
        # 自动项被手动提升
        s.upsert_auto("Tokio", "chat", "我最爱喝奶茶", int(time.time()))
        promo = s.add_manual("Tokio", "我最爱喝奶茶", 30)
        self.assertEqual(promo["result"], "promoted")
        self.assertEqual(promo["item"]["source"], "manual")
        # 不同角色独立
        self.assertEqual(s.add_manual("特别周", "我最喜欢喝乌龙茶。", 0)["result"], "duplicate")

    def test_l03_capacity_99(self):
        s = MemoryStore(tempdir() / "m.db")
        for i in range(LIMIT):
            r = s.add_manual("特别周", "独立的事实%d号" % i, 0)
            self.assertEqual(r["result"], "created")
        self.assertEqual(s.count(), LIMIT)
        self.assertEqual(s.add_manual("特别周", "再来一条", 0)["code"], "MEMORY_FULL")
        # 自动项满库直接跳过，不逐出
        self.assertEqual(s.upsert_auto("特别周", "chat", "新的偏好", int(time.time()))["result"], "skipped")
        self.assertEqual(s.count(), LIMIT)

    def test_expiry_boundary(self):
        s = MemoryStore(tempdir() / "m.db")
        now = int(time.time())
        s.add_manual("特别周", "会过期的事实", 7, now=now - 8 * 86400)
        self.assertEqual(s.count(), 0)
        s.add_manual("特别周", "长期有效", 0, now=now)
        self.assertEqual(s.count(), 1)

    def test_helpers(self):
        self.assertEqual(normalize_text("我最喜欢喝乌龙茶。"), "我最喜欢喝乌龙茶")
        self.assertEqual(clean_display("！！！"), "")
        self.assertTrue(is_sensitive("密码是 abc"))
        self.assertFalse(is_sensitive("我最喜欢喝乌龙茶"))


class RetrieveTests(unittest.TestCase):
    def test_l04_reproducible_example(self):
        role, q = "特别周", "喝什么？"
        cands = [
            {"id": "a", "scope": "特别周", "source": "manual", "text": "我最喜欢喝乌龙茶",
             "norm": "我最喜欢喝乌龙茶", "slot": "favorite_drink", "updated_at": 300},
            {"id": "b", "scope": "*", "source": "manual", "text": "我最喜欢喝红茶",
             "norm": "我最喜欢喝红茶", "slot": "favorite_drink", "updated_at": 200},
            {"id": "c", "scope": "别的角色", "source": "manual", "text": "我最喜欢喝咖啡",
             "norm": "我最喜欢喝咖啡", "slot": "favorite_drink", "updated_at": 250},
            {"id": "d", "scope": "特别周", "source": "manual", "text": "我喜欢画画",
             "norm": "我喜欢画画", "slot": "", "updated_at": 100},
        ]
        selected = R.select(cands, q, role)
        self.assertEqual(len(selected), 1)
        self.assertEqual(selected[0]["text"], "我最喜欢喝乌龙茶")
        self.assertEqual(R.memory_block(selected).count('"source"'), 1)
        # 无关问题无命中
        self.assertEqual(R.select(cands, "今天天气怎么样", role), [])

    def test_l04_screen_limit_and_topics(self):
        cands = []
        for i in range(5):
            cands.append({"id": "s%d" % i, "scope": "特别周", "source": "screen",
                          "text": "用户近期在写代码", "norm": "写代码%d" % i, "slot": "",
                          "updated_at": 100 + i})
        cands.append({"id": "m", "scope": "特别周", "source": "manual", "text": "我最喜欢喝乌龙茶",
                      "norm": "乌龙茶", "slot": "favorite_drink", "updated_at": 999})
        selected = R.select(cands, "写代码和喝什么", "特别周", limit=3, screen_limit=1)
        self.assertLessEqual(sum(1 for x in selected if x["source"] == "screen"), 1)


if __name__ == "__main__":
    unittest.main()
