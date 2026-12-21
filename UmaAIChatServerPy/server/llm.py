"""三套 OpenAI 兼容客户端与串行 FIFO 队列。

记忆系统接入后：短期上下文 / 轮换由 MemoryService 负责；本模块负责串行执行用户任务，
主请求带 max_tokens=reply_reserve，按 §2.5 分类错误，成功才提交计划。
"""
from __future__ import annotations

import queue
import threading
import time
from concurrent.futures import ThreadPoolExecutor
from dataclasses import dataclass, field
from typing import Any, Callable

import httpx

from .catalog import PerformanceCatalog
from .config import CLIENT_KEYS, ConfigStore
from .prompt import PromptBuilder
from .memory.context import ContextError

DEFAULT_SYSTEM_PROMPT = (
    "You are a helpful assistant. You can help me by answering my questions. "
    "You can also ask me questions."
)
TARGET_LANG = ("Chinese", "English")
DEFAULT_EMOTIONS = "思考,打招呼,一般对话,鼓励"

CLIENT_DEADLINE = 70.0   # 用户任务从入队起的截止时间（默认客户端超时 75 秒）


@dataclass
class Task:
    prompt: str
    emotion: str = DEFAULT_EMOTIONS
    target_lang: int = 0
    source: str = "user"
    chara_name: str = ""
    system_prompt: str | None = None
    callback: Callable[[dict], None] | None = None
    created: float = field(default_factory=time.time)
    deadline: float = 0.0
    cancel: threading.Event = field(default_factory=threading.Event)
    epoch: int | None = None
    revision: int | None = None


def _error(message: str, code: str = "UPSTREAM_FAILED") -> dict:
    return {"Message": "", "Emotion": "默认", "Translate": "", "Error": message,
            "Code": code}


def _num(value: Any) -> int:
    """OpenAI 兼容端返回的 usage 字段偶尔是字符串，统一按整数处理。"""
    try:
        return max(0, int(value or 0))
    except (TypeError, ValueError):
        return 0


def _usage(usage: dict | None) -> tuple[int, int, int]:
    """返回 (prompt, completion, total)；total 缺省时按前两者求和。"""
    u = usage or {}
    p, c = _num(u.get("prompt_tokens")), _num(u.get("completion_tokens"))
    return p, c, _num(u.get("total_tokens")) or p + c


class LLMManager:
    def __init__(self, store: ConfigStore, catalog: PerformanceCatalog, prompts: PromptBuilder, *, clients=None):
        self.store = store
        self.catalog = catalog
        self.prompts = prompts
        self.memory = None  # 由 main 注入 MemoryService
        self.clients: dict[str, httpx.Client | None] = {}
        self.system_prompt: str | None = None  # /v1/setSystemPrompt 显式覆盖，非空时优先
        self.current_chara_name = ""
        self.session_tokens = 0  # 本次进程累计（含主对话、情绪、翻译、提取）
        self.extraction_tokens = 0
        self.lock = threading.RLock()
        self.queue: queue.Queue[Task | None] = queue.Queue()
        self.request_timeout = 60.0
        self.worker = threading.Thread(target=self._run, name="llm-worker", daemon=True)
        if clients is None:
            self.rebuild_clients()
        else:
            self.clients = clients

    def stop(self) -> None:
        self.queue.put(None)

    def start(self) -> None:
        if not self.worker.is_alive():
            self.worker.start()

    def add_extraction_usage(self, total: int) -> None:
        with self.lock:
            self.session_tokens += max(0, int(total))
            self.extraction_tokens += max(0, int(total))

    def rebuild_clients(self, changes: dict | None = None) -> None:
        with self.lock:
            old = list(self.clients.values())
            self.clients = {}
            for name in CLIENT_KEYS:
                conf = self.store.client(name)
                proxy = conf.get("proxy") or None
                self.clients[name] = httpx.Client(
                    base_url=conf.get("api_url", "").rstrip("/"),
                    timeout=self.request_timeout,
                    proxy=proxy,
                    headers={"Authorization": "Bearer " + conf.get("api_key", "")},
                )
        for client in old:
            try:
                client.close()
            except Exception:
                pass

    def set_system_prompt(self, prompt: str) -> None:
        self.system_prompt = prompt.strip() or None

    def clear_context(self) -> None:
        if self.memory is not None:
            self.memory.clear()

    def set_current_chara(self, name: str) -> bool:
        """同步当前角色；角色变化时由 MemoryService 增加 epoch 并清空上下文。"""
        value = (name or "").strip()
        if not value or value == "*":
            return False
        if self.memory is not None:
            with self.memory.lock:
                changed = self.memory.sync_chara(value)
                self.current_chara_name = value
                return changed
        self.current_chara_name = value
        return True

    # ------------------------------------------------------------ 提交 / 等待
    def submit(self, task: Task, deadline: float = CLIENT_DEADLINE) -> dict:
        box: dict = {}
        done = threading.Event()
        cancel = task.cancel

        def cb(result: dict) -> None:
            box.update(result)
            done.set()

        task.callback = cb
        task.deadline = time.monotonic() + deadline
        if self.memory is not None:
            with self.memory.lock:
                if task.epoch is None:
                    task.epoch = self.memory.epoch
                    task.revision = self.memory.revision
                if task.source == "user":
                    self.memory.pending_user += 1
        self.queue.put(task)
        # 等待完成；超时或客户端断开由路由层设置 cancel。
        while not done.wait(timeout=0.5):
            if cancel.is_set():
                break
            if time.monotonic() >= task.deadline:
                cancel.set()
                break
        return box or _error("LLM 请求超时", "CANCELLED")

    def cancel_task(self, task: Task) -> None:
        if task.cancel is not None:
            task.cancel.set()

    def _run(self) -> None:
        while True:
            task = self.queue.get()
            if task is None:
                return
            try:
                result = self._handle(task)
            except ContextError as e:
                result = _error(e.message, e.code)
            except Exception as e:
                result = _error("LLM 处理异常: " + type(e).__name__, "UPSTREAM_FAILED")
            finally:
                if self.memory is not None and task.source == "user":
                    self.memory.release_pending()
            if task.callback:
                try:
                    task.callback(result)
                except Exception:
                    pass

    # ------------------------------------------------------------ 主处理
    def _expired(self, task: Task) -> bool:
        if task.cancel is not None and task.cancel.is_set():
            return True
        return bool(task.deadline and time.monotonic() > task.deadline)

    def _handle(self, task: Task) -> dict:
        proactive = task.source == "proactive"
        mem = self.memory
        if mem is None:
            return _error("记忆服务未初始化", "UPSTREAM_FAILED")

        # 绑定排队时的角色，执行时重新检索当下有效的记忆。
        with mem.lock:
            epoch, revision = mem.epoch, mem.revision
            if (self._expired(task) or task.epoch != epoch
                    or (proactive and task.revision != revision)):
                return _error("请求已过期", "CANCELLED")
            task.revision = revision
            plan = mem.prepare(task.prompt, proactive=proactive, system_override=task.system_prompt)

        ok, raw, chat_usage = self.request_chat(plan.messages, task=task)
        if not ok and self._last_code == "CONTEXT_LIMIT":
            # 仅用原始系统设定与本次提问重试；成功时提交对应的压缩计划。
            with mem.lock:
                if epoch != mem.epoch or revision != mem.revision or self._expired(task):
                    return _error("请求已过期", "CANCELLED")
                simple = mem.prepare(task.prompt, proactive=proactive,
                                     system_override=task.system_prompt, forced=True)
            if simple.messages != plan.messages:
                plan = simple
                ok, raw, chat_usage = self.request_chat(plan.messages, task=task, single=True)
        if not ok:
            if self._last_code == "CONTEXT_LIMIT":
                return _error("请核对记忆配置中的上下文窗口设置", "CONTEXT_LIMIT")
            return _error(raw, self._last_code)
        if self._expired(task):
            return _error("请求已过期", "CANCELLED")

        message, action, face = self.prompts.parse_reply(raw)
        if not message:
            return _error("回复为空", "EMPTY_REPLY")

        result = {"Message": message, "Emotion": action["name"] if action else "默认",
                  "Translate": "", "Action": "", "Face": "", "ActionAsset": "", "FaceAsset": ""}
        if action:
            result.update({"Action": action["name"], "ActionAsset": action["asset"],
                           "ActionMiniAsset": action["mini_asset"]})
        if face:
            result.update({"Face": face["name"], "FaceAsset": face["asset"],
                           "FaceMiniAsset": face["mini_asset"]})

        need_fallback = (action is None and face is None
                         and bool(self.store.performance().get("emotion_fallback"))
                         and not proactive)
        with ThreadPoolExecutor(max_workers=2) as pool:
            f_emotion = pool.submit(self._emotion, task, message) if need_fallback else None
            f_translate = pool.submit(self._translate, task, message)
            emotion, emotion_usage = f_emotion.result() if f_emotion is not None else ("", {})
            translate, translate_usage = f_translate.result()
        if emotion:
            result["Emotion"] = emotion
        if translate:
            result["Translate"] = translate

        # 本轮消耗 = 主对话 + 情绪回退 + 翻译；SessionTokens 为进程累计值。
        p_list = [_usage(u) for u in (chat_usage, emotion_usage, translate_usage)]
        total_tokens = sum(x[2] for x in p_list)
        with self.lock:
            self.session_tokens += total_tokens
            session_tokens = self.session_tokens
        result.update({"Tokens": total_tokens,
                       "PromptTokens": sum(x[0] for x in p_list),
                       "CompletionTokens": sum(x[1] for x in p_list),
                       "SessionTokens": session_tokens})

        # 正常回复才提交；revision 变化时正常显示，但跳过写回与提取。
        with mem.lock:
            if self._expired(task) or mem.epoch != epoch or (proactive and mem.revision != revision):
                return _error("请求已过期", "CANCELLED")
            if not proactive and mem.revision == revision:
                mem.commit(plan, plan.messages[-1]["content"], message, epoch=epoch, revision=revision)
        return result

    # ------------------------------------------------------------ 请求
    @staticmethod
    def _url(base: str) -> str:
        return base if base.endswith("/chat/completions") else base + "/chat/completions"

    @staticmethod
    def _context_exceeded(status: int, text: str) -> bool:
        low = (text or "").lower()
        return ("context_length_exceeded" in low
                or (status in (400, 413) and any(
                    k in low for k in ("context length", "maximum context", "too many tokens",
                                       "exceeds the", "token limit", "上下文"))))

    def _request(self, name: str, messages: list[dict], task: Task | None = None,
                 single: bool = False, max_tokens: int | None = None) -> tuple[bool, str, dict]:
        conf = self.store.client(name)
        client = self.clients.get(name)
        if client is None:
            return False, name + " 客户端未初始化", {}
        url = self._url(conf.get("api_url", "").rstrip("/"))
        payload: dict[str, Any] = {"model": conf.get("model", ""), "messages": messages}
        if max_tokens is not None:
            payload["max_tokens"] = max_tokens
        last = ""
        for attempt in range(1 if single else 3):
            if task is not None and self._expired(task):
                return False, "请求已过期", {}
            if task and self.memory:
                snap = self.memory.snapshot()
                if task.epoch != snap["epoch"] or task.revision != snap["revision"]:
                    self._last_code = "CANCELLED"
                    return False, "请求已过期", {}
            try:
                timeout = self.request_timeout
                if task and task.deadline:
                    timeout = max(0.1, min(timeout, task.deadline - time.monotonic()))
                r = client.post(url, json=payload, timeout=timeout)
                if r.status_code == 200:
                    data = r.json()
                    return True, data["choices"][0]["message"]["content"] or "", data.get("usage", {}) or {}
                if name == "chat" and self._context_exceeded(r.status_code, r.text):
                    self._last_code = "CONTEXT_LIMIT"
                    return False, "上下文超限", {}
                last = f"{name} HTTP {r.status_code}"
                if r.status_code not in (429, 500, 502, 503, 504):
                    break
            except Exception:
                last = f"{name} 请求失败"
            if attempt < 2 and not single:
                time.sleep(0.8 * (attempt + 1))
        self._last_code = "UPSTREAM_FAILED"
        return False, last, {}

    def request_chat(self, messages: list[dict], task: Task | None = None,
                     single: bool = False) -> tuple[bool, str, dict]:
        self._last_code = "UPSTREAM_FAILED"
        cfg = self.store.memory()
        return self._request("chat", messages, task=task, single=single,
                             max_tokens=int(cfg["reply_reserve"]))

    def _emotion(self, task: Task, message: str) -> tuple[str, dict]:
        text = (f"问：{task.prompt}\n答：{message}\n请分析上面对话发生时回答者的状态。"
                f"只需要告诉我状态，不要回复标点符号或者其他内容。可供选择的状态：{task.emotion}。")
        ok, content, usage = self._request("emotion", [
            {"role": "system", "content": DEFAULT_SYSTEM_PROMPT},
            {"role": "user", "content": text},
        ])
        if not ok:
            return "", {}
        for item in task.emotion.split(","):
            item = item.strip()
            if item and item in content:
                return item, usage
        return "", usage

    def _translate(self, task: Task, message: str) -> tuple[str, dict]:
        if task.target_lang not in (1, 2):
            return "", {}
        time.sleep(0.4)
        text = ("Please translate the following into " + TARGET_LANG[task.target_lang - 1]
                + " without further explanation.:\n" + message + "。")
        ok, content, usage = self._request("translate", [
            {"role": "system", "content": DEFAULT_SYSTEM_PROMPT},
            {"role": "user", "content": text},
        ])
        return (content if ok else ""), usage

    def generate_proactive(self, summary: str, snapshot: dict | None = None) -> dict:
        with self.lock:
            chara = self.current_chara_name
        # 不设 system_prompt：由 prepare 的 proactive 分支注入 PROACTIVE_RULES 与记忆检索。
        task = Task(prompt=summary, source="proactive", chara_name=chara)
        if snapshot is not None:
            task.epoch = snapshot["epoch"]
            task.revision = snapshot["revision"]
        return self.submit(task)
