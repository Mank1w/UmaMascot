"""三套 OpenAI 兼容客户端、串行 FIFO 队列与 token 栈上下文。

行为对齐 Go 版 /API/OpenAI：单队列串行、情绪与翻译并行、超出 max_token 时成对裁剪。
差异：请求失败返回结构化错误，不再挂起等待。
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

DEFAULT_SYSTEM_PROMPT = (
    "You are a helpful assistant. You can help me by answering my questions. "
    "You can also ask me questions."
)
TARGET_LANG = ("Chinese", "English")
MAX_TOKEN = 8192
DEFAULT_EMOTIONS = "思考,打招呼,一般对话,鼓励"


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


def _error(message: str) -> dict:
    return {"Message": "", "Emotion": "默认", "Translate": "", "Error": message}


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
    def __init__(self, store: ConfigStore, catalog: PerformanceCatalog, prompts: PromptBuilder):
        self.store = store
        self.catalog = catalog
        self.prompts = prompts
        self.clients: dict[str, httpx.Client | None] = {}
        self.system_prompt: str | None = None  # /v1/setSystemPrompt 显式覆盖，非空时优先
        self.current_chara_name = ""  # 最近一次客户端同步的角色名，供后台主动发言取用
        self.token_stack: list[dict] = []
        self.session_tokens = 0  # 本次服务端进程累计消耗，供客户端在每句回复下展示
        self.lock = threading.RLock()
        self.queue: queue.Queue[Task] = queue.Queue()
        self.request_timeout = 60.0
        self.worker = threading.Thread(target=self._run, name="llm-worker", daemon=True)
        self.rebuild_clients()

    def start(self) -> None:
        if not self.worker.is_alive():
            self.worker.start()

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
        """兼容旧契约的空值表示恢复拼接提示词；非空则整段覆盖。"""
        self.system_prompt = prompt.strip() or None

    def clear_context(self) -> None:
        with self.lock:
            self.token_stack.clear()

    def set_current_chara(self, name: str) -> bool:
        """同步当前角色；角色变化时清空上下文，避免沿用上一位角色的对话史。"""
        value = (name or "").strip()
        if not value:
            return False
        with self.lock:
            if value == self.current_chara_name:
                return False
            self.current_chara_name = value
            self.token_stack.clear()
        return True

    def submit(self, task: Task) -> dict:
        box: dict = {}
        done = threading.Event()

        def cb(result: dict) -> None:
            box.update(result)
            done.set()

        task.callback = cb
        self.queue.put(task)
        if not done.wait(timeout=self.request_timeout * 3 + 10):
            return _error("LLM 请求超时")
        return box or _error("LLM 未返回结果")

    def _run(self) -> None:
        while True:
            task = self.queue.get()
            try:
                result = self._handle(task)
            except Exception as e:  # 单任务异常不得终止队列
                result = _error("LLM 处理异常: " + str(e))
            if task.callback:
                try:
                    task.callback(result)
                except Exception:
                    pass

    def _handle(self, task: Task) -> dict:
        system = (task.system_prompt or self.system_prompt
                  or self.prompts.system_prompt(task.chara_name, proactive=task.source == "proactive"))
        with self.lock:
            self._trim_tokens()
            messages = [{"role": "system", "content": system}]
            messages.extend({"role": e["role"], "content": e["content"]} for e in self.token_stack)
            messages.append({"role": "user", "content": self.prompts.user_message(task.prompt)})
        ok, raw, chat_usage = self.request_chat(messages)
        if not ok:
            return _error(raw)
        message, action, face = self.prompts.parse_reply(raw)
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
                         and task.source == "user")
        with ThreadPoolExecutor(max_workers=2) as pool:
            f_emotion = pool.submit(self._emotion, task, message) if need_fallback else None
            f_translate = pool.submit(self._translate, task, message)
            emotion, emotion_usage = f_emotion.result() if f_emotion is not None else ("", {})
            translate, translate_usage = f_translate.result()
        if emotion:
            result["Emotion"] = emotion
        if translate:
            result["Translate"] = translate

        # 本轮消耗 = 主对话 + 情绪回退 + 翻译（客户端 language=0 时不产生翻译请求）；
        # SessionTokens 为本进程累计值，客户端按 443K / 1.3M 这类紧凑格式显示。
        p_list = [_usage(u) for u in (chat_usage, emotion_usage, translate_usage)]
        prompt_tokens = sum(x[0] for x in p_list)
        completion_tokens = sum(x[1] for x in p_list)
        total_tokens = sum(x[2] for x in p_list)
        with self.lock:
            self.session_tokens += total_tokens
            session_tokens = self.session_tokens
        result.update({"Tokens": total_tokens, "PromptTokens": prompt_tokens,
                       "CompletionTokens": completion_tokens,
                       "SessionTokens": session_tokens})

        if task.source == "user":
            with self.lock:
                self.token_stack.append({"role": "user", "content": task.prompt,
                                        "token_use": _usage(chat_usage)[0]})
                self.token_stack.append({"role": "assistant", "content": message,
                                        "token_use": _usage(chat_usage)[1]})
        return result

    def _trim_tokens(self) -> None:
        while sum(e["token_use"] for e in self.token_stack) >= MAX_TOKEN and self.token_stack:
            self.token_stack.pop(0)
            if self.token_stack:
                self.token_stack.pop(0)

    @staticmethod
    def _url(base: str) -> str:
        return base if base.endswith("/chat/completions") else base + "/chat/completions"

    def _request(self, name: str, messages: list[dict]) -> tuple[bool, str, dict]:
        conf = self.store.client(name)
        client = self.clients.get(name)
        if client is None:
            return False, name + " 客户端未初始化", {}
        url = self._url(conf.get("api_url", "").rstrip("/"))
        payload = {"model": conf.get("model", ""), "messages": messages}
        last = ""
        for attempt in range(3):
            try:
                r = client.post(url, json=payload)
                if r.status_code == 200:
                    data = r.json()
                    return True, data["choices"][0]["message"]["content"] or "", data.get("usage", {}) or {}
                last = f"{name} HTTP {r.status_code}: {r.text[:200]}"
                if r.status_code not in (429, 500, 502, 503, 504):
                    break
            except Exception as e:
                last = f"{name} 请求失败: {e}"
            if attempt < 2:
                time.sleep(0.8 * (attempt + 1))
        return False, last, {}

    def request_chat(self, messages: list[dict]) -> tuple[bool, str, dict]:
        return self._request("chat", messages)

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
        time.sleep(0.4)  # 与情绪请求错峰，避免共用后端时触发 QPS 限流
        text = ("Please translate the following into " + TARGET_LANG[task.target_lang - 1]
                + " without further explanation.:\n" + message + "。")
        ok, content, usage = self._request("translate", [
            {"role": "system", "content": DEFAULT_SYSTEM_PROMPT},
            {"role": "user", "content": text},
        ])
        return (content if ok else ""), usage

    def generate_proactive(self, summary: str) -> dict:
        with self.lock:
            chara = self.current_chara_name
        task = Task(prompt=self.prompts.user_message(summary), source="proactive",
                    chara_name=chara)
        return self.submit(task)
