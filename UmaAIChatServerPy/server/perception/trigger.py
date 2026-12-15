"""感知触发链、节流、隐私过滤与待播报队列。

采样 → 隐私过滤 → 文本指纹变化 → 稳定确认 → 冷却/每日上限 → 串行 LLM 队列 → 待播报队列。
"""
from __future__ import annotations

import datetime
import threading
import time
from typing import Any

from ..config import ConfigStore
from ..llm import LLMManager
from . import capture as cap


class PendingProactive:
    """容量 1、TTL 过期丢弃；新内容覆盖旧内容。"""

    def __init__(self, ttl: int = 300):
        self.ttl = ttl
        self._ttl_value = ttl
        self.lock = threading.RLock()
        self.item: dict | None = None
        self.created = 0.0

    def push(self, reply: dict) -> None:
        with self.lock:
            self.item = dict(reply)
            self.created = time.time()

    def pull(self) -> dict | None:
        with self.lock:
            if self.item is None:
                return None
            ttl = self._ttl
            if ttl > 0 and time.time() - self.created > ttl:
                self.item = None
                return None
            item = self.item
            self.item = None
            return item

    def clear(self) -> None:
        with self.lock:
            self.item = None

    @property
    def _ttl(self) -> int:
        return self._ttl_value

    def set_ttl(self, value: int) -> None:
        with self.lock:
            self._ttl_value = value


class PerceptionLoop(threading.Thread):
    def __init__(self, store: ConfigStore, llm: LLMManager, pending: PendingProactive,
                 memory=None):
        super().__init__(name="perception-loop", daemon=True)
        self.store = store
        self.llm = llm
        self.pending = pending
        self.memory = memory
        self.stop_event = threading.Event()
        self.wake_event = threading.Event()
        self.lock = threading.RLock()
        self.last_fingerprint = ""
        self.stable_fingerprint = ""
        self.stable_hits = 0
        self.last_trigger = 0.0
        self.daily_count = 0
        self.daily_date = ""
        self.last_reason = "尚未采样"
        self.last_capture: dict = {}

    def stop(self) -> None:
        self.stop_event.set()
        self.wake_event.set()

    def notify(self) -> None:
        """配置更新后唤醒采样线程，使开关与采样间隔即时生效。"""
        self.wake_event.set()

    def reset_stability(self) -> None:
        """关闭感知 / 黑名单变化时清空指纹与稳定计数（§5.4.3）。"""
        with self.lock:
            self.last_fingerprint = ""
            self.stable_fingerprint = ""
            self.stable_hits = 0
            self.last_capture = {}

    def status(self) -> dict[str, Any]:
        cfg = self.store.perception()
        with self.lock:
            return {
                "enabled": bool(cfg.get("enabled")),
                "use_uia": bool(cfg.get("use_uia")),
                "use_ocr": bool(cfg.get("use_ocr")),
                "sample_interval": cfg.get("sample_interval"),
                "cooldown_seconds": cfg.get("cooldown_seconds"),
                "daily_limit": cfg.get("daily_limit"),
                "blacklist": list(cfg.get("blacklist", [])),
                "last_reason": self.last_reason,
                "last_process": self.last_capture.get("process", ""),
                "daily_count": self.daily_count,
                "pending": self.pending.item is not None,
            }

    def _reason(self, text: str) -> None:
        with self.lock:
            self.last_reason = text

    def _tick(self) -> None:
        snap = self.memory.snapshot() if self.memory else None
        cfg = self.store.perception()
        self.pending.set_ttl(int(cfg.get("proactive_ttl", 300)))
        if not cfg.get("enabled"):
            self._reason("屏幕感知已关闭")
            return
        today = datetime.date.today().isoformat()
        with self.lock:
            if self.daily_date != today:
                self.daily_date, self.daily_count = today, 0
            count = self.daily_count
        if count >= int(cfg.get("daily_limit", 30)):
            self._reason("已达每日上限")
            return
        if time.time() - self.last_trigger < int(cfg.get("cooldown_seconds", 180)):
            self._reason("冷却中")
            return
        shot = cap.capture(list(cfg.get("blacklist", [])),
                           bool(cfg.get("use_uia")), bool(cfg.get("use_ocr")))
        status = shot["status"]
        if status != "ok":
            self._reason({"idle": "无前台窗口", "self": "自身窗口",
                          "blocked": "黑名单命中", "unavailable": "采集组件不可用"}.get(status, status))
            return
        fp = shot["fingerprint"]
        with self.lock:
            self.last_capture = shot
            if fp == self.last_fingerprint:
                self._reason("屏幕内容无变化")
                return
            if fp == self.stable_fingerprint:
                self.stable_hits += 1
            else:
                self.stable_fingerprint, self.stable_hits = fp, 1
            hits = self.stable_hits
        need = max(1, int(cfg.get("stable_count", 2)))
        if hits < need:
            self._reason(f"等待内容稳定（{hits}/{need}）")
            return
        with self.lock:
            self.last_fingerprint = fp
            self.stable_fingerprint, self.stable_hits = "", 0
        self.last_trigger = time.time()

        # §5.1：通过全部筛选后，在 generate_proactive 前交付一次屏幕样本用于记忆提取。
        capture_version = time.time()
        if self.memory is not None:
            if snap != self.memory.snapshot():
                return
            self.memory.offer_screen(snap["role"], snap["epoch"], snap["revision"],
                                     shot, int(capture_version))

        reply = self.llm.generate_proactive(shot["summary"], snapshot=snap)
        with self.lock:
            self.daily_count += 1
        if reply.get("Error") or not reply.get("Message"):
            self._reason("主动发言生成失败：" + str(reply.get("Error", "空回复"))[:80])
            return
        item = {"Message": reply["Message"],
                           "Emotion": reply.get("Emotion", "默认"),
                           "Translate": reply.get("Translate", ""),
                           "Action": reply.get("Action", ""),
                           "Face": reply.get("Face", ""),
                           "ActionAsset": reply.get("ActionAsset", ""),
                           "ActionMiniAsset": reply.get("ActionMiniAsset", ""),
                           "FaceAsset": reply.get("FaceAsset", ""),
                           "FaceMiniAsset": reply.get("FaceMiniAsset", "")}
        if self.memory is not None:
            with self.memory.lock:
                if snap != self.memory.snapshot() or not self.store.perception().get("enabled"):
                    return
                self.pending.push(item)
        else:
            self.pending.push(item)
        self._reason("已生成主动发言：" + shot["process"])

    def run(self) -> None:
        while not self.stop_event.is_set():
            try:
                self._tick()
            except Exception as e:
                self._reason("采集异常：" + str(e)[:80])
            interval = max(5, int(self.store.perception().get("sample_interval", 60)))
            self.wake_event.wait(interval)
            self.wake_event.clear()
