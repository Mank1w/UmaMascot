"""测试公共工具：临时目录、伪配置、伪客户端、可控时钟。"""
from __future__ import annotations

import tempfile
from pathlib import Path

from server.config import ConfigStore
from server.catalog import PerformanceCatalog
from server.persona_library import PersonaLibrary
from server.prompt import PromptBuilder
from server.llm import LLMManager, Task
from server.memory import MemoryService


class FakeResp:
    def __init__(self, content: str, status: int = 200, usage: dict | None = None,
                 text: str = ""):
        self.status_code = status
        self.text = text or content
        self._content = content
        self._usage = usage or {"prompt_tokens": 10, "completion_tokens": 5, "total_tokens": 15}

    def json(self):
        return {"choices": [{"message": {"content": self._content}}],
                "usage": self._usage}


class FakeClient:
    """按调用顺序返回响应对象；记录每次请求的 payload。"""

    def __init__(self, *responses):
        self.responses = list(responses)
        self.calls: list[dict] = []
        self.default = FakeResp("默认回复。[动作:无][表情:默认]")

    def post(self, url, json=None, timeout=None):
        self.calls.append(json or {})
        if self.responses:
            r = self.responses.pop(0)
            # 兼容传入字符串（转成 FakeResp）与 FakeResp 实例
            return r if isinstance(r, FakeResp) else FakeResp(str(r))
        return self.default

    def close(self):
        pass


def make_stack(tmp: Path, db_name: str = "m.db"):
    store = ConfigStore(tmp / "server.toml")
    catalog = PerformanceCatalog(store)
    lib = PersonaLibrary()
    prompts = PromptBuilder(store, catalog, lib)
    llm = LLMManager(store, catalog, prompts)
    mem = MemoryService(store, prompts, llm, lib, db_path=tmp / db_name)
    llm.memory = mem
    return store, catalog, lib, prompts, llm, mem


def tempdir() -> Path:
    return Path(tempfile.mkdtemp())
