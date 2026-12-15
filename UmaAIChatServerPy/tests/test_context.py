"""短期记忆与会话轮换：S01-S03、S05、S07（上下文部分）。"""
from __future__ import annotations

import unittest

from server.memory import context as C
from server.memory.context import Context, Turn, Excerpt, ContextError

CFG = {"context_window": 8192, "reply_reserve": 768, "safety_margin": 512}
B = C.budget(CFG)


def assembler(question, system=""):
    """记录每次组装的 messages，模拟 §6.3 组装（基础 system + kept + 本问）。"""
    calls = []

    def asm(kept, digest, memories):
        parts = [system]
        if digest:
            parts.append(C.excerpt_block_cost and "## 前情摘录\n" +
                         "[" + ",".join('"%s"' % e.text for e in digest) + "]")
        if memories:
            parts.append("## 记忆\n" + ",".join(m["text"] for m in memories))
        msgs = [{"role": "system", "content": "\n\n".join(parts)}]
        for t in kept:
            msgs.append({"role": "user", "content": t.user})
            msgs.append({"role": "assistant", "content": t.assistant})
        msgs.append({"role": "user", "content": question})
        calls.append(msgs)
        return msgs

    def mbytes(items):
        if not items:
            return 0
        return C.size("## 记忆\n" + ",".join(m["text"] for m in items))

    return asm, mbytes, calls


class RotationTests(unittest.TestCase):
    def test_s01_many_short_turns_do_not_force_rotation(self):
        ctx = Context(role="特别周", epoch=1)
        cfg = dict(CFG, context_window=65536)
        for i in range(1, 201):
            q = f"问{i}"
            asm, mb, _ = assembler(q, "人设")
            plan = C.prepare(ctx, q, "人设", cfg, [], asm, mb, now_mono=100 + i)
            self.assertEqual(plan.segment_no, 1)
            self.assertEqual(len(plan.kept), i - 1)
            self.assertEqual(plan.messages[-1]["content"], q)
            C.commit(ctx, plan, q, f"答{i}", 1700000000 + i, 100 + i)

    def test_large_rotation_keeps_recent_suffix_and_older_summary(self):
        ctx = Context(role="x", epoch=1, segment_no=1, next_seq=101,
                      turns=[Turn(i, "q" * 50, "a" * 26, i) for i in range(1,101)])
        asm, mb, _ = assembler("q", "s")
        plan = C.prepare(ctx, "q", "s", CFG, [], asm, mb)
        self.assertEqual(plan.reason, "budget")
        self.assertEqual([t.seq for t in plan.kept], list(range(61,101)))
        self.assertEqual(plan.digest[-1].seq, 60)
        self.assertLessEqual(C.excerpt_block_cost(plan.digest), C.DIGEST_LIMIT)
        self.assertLessEqual(C.cost(plan.messages), B)

    def test_s02_budget_boundary(self):
        """sum(pair) 等于 H 不轮换，超过 H 轮换；请求始终 <= B。"""
        system = "x" * 2800
        for delta, expect_rotate in ((-1, False), (0, False), (1, True)):
            ctx = Context(role="x", epoch=1, segment_no=1, next_seq=2,
                          last_success_mono=100.0)
            base = C.cost([{"role": "system", "content": system},
                           {"role": "user", "content": "q"}])
            h = B - base
            length = (h - 24) // 2 + delta
            ctx.turns = [Turn(1, "u" * length, "a" * length, 1700000000)]
            asm, mb, _ = assembler("q", system)
            plan = C.prepare(ctx, "q", system, CFG, [], asm, mb,
                             now_mono=100.0, now_utc=1700000200)
            self.assertEqual(bool(plan.reason), expect_rotate)
            self.assertLessEqual(C.cost(plan.messages), B)
            # 不拆问答：user/assistant 成对出现
            roles = [m["role"] for m in plan.messages]
            self.assertEqual(roles.count("user"), roles.count("assistant") + 1)

    def test_s03_six_hour_boundary(self):
        """21599 秒沿用，21600 秒轮换且至多带 1 轮；气泡不参与计时。"""
        system = "x" * 2800
        for gap, expect in ((21599, ""), (21600, "idle_6h")):
            ctx = Context(role="特别周", epoch=1, segment_no=1, next_seq=2,
                          last_success_mono=100.0)
            ctx.turns = [Turn(1, "u" * 40, "a" * 40, 1700000000)]
            asm, mb, _ = assembler("q", system)
            plan = C.prepare(ctx, "q", system, CFG, [], asm, mb,
                             now_mono=100.0 + gap, now_utc=1700000200)
            self.assertEqual(plan.reason, expect)
            self.assertLessEqual(len(plan.kept), 1)

    def test_s_persona_and_input_too_long(self):
        system = "x" * (B + 100)
        asm, mb, _ = assembler("q", system)
        with self.assertRaises(ContextError) as e:
            C.prepare(Context(), "q", system, CFG, [], asm, mb)
        self.assertEqual(e.exception.code, "PERSONA_TOO_LONG")
        system2 = "x" * 2800
        asm2, mb2, _ = assembler("q" * 100000, system2)
        with self.assertRaises(ContextError) as e:
            C.prepare(Context(), "q" * 100000, system2, CFG, [], asm2, mb2)
        self.assertEqual(e.exception.code, "INPUT_TOO_LONG")

    def test_s05_failed_plan_does_not_mutate(self):
        """未提交时旧会话不变。"""
        ctx = Context(role="x", epoch=1, segment_no=3, next_seq=4,
                      last_success_mono=100.0)
        ctx.turns = [Turn(i, "u" * 40, "a" * 40, 1700000000 + i) for i in range(1, 5)]
        before = ([t.seq for t in ctx.turns], ctx.segment_no, ctx.next_seq)
        asm, mb, _ = assembler("q", "x" * 2800)
        plan = C.prepare(ctx, "q", "x" * 2800, CFG, [], asm, mb,
                         now_mono=100.0, now_utc=1700000200)
        self.assertEqual(([t.seq for t in ctx.turns], ctx.segment_no, ctx.next_seq), before)


class DigestTests(unittest.TestCase):
    def test_compact_priority_and_dedup(self):
        turns = [
            Turn(1, "你好", "你好呀", 1700000000),
            Turn(2, "我们下次一起去看比赛吧", "好的我答应你", 1700000100),
            Turn(3, "改成周末吧", "行", 1700000200),
        ]
        d = C.compact([], turns, 3, 1700000300)
        self.assertTrue(any("改成" in e.text or "下次" in e.text for e in d))
        self.assertTrue(all(e.seq >= 3 - C.EXCERPT_EXPIRE_TURNS for e in d))
        self.assertLessEqual(len(d), 5)
        # 超过 32 轮的旧摘录被移除
        old = [Excerpt(1, "用户", "很久以前的事", 1690000000, 1)]
        d2 = C.compact(old, [], 40, 1700000300)
        self.assertEqual(d2, [])


if __name__ == "__main__":
    unittest.main()
