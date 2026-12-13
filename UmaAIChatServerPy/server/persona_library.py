"""角色默认人设库：按素材包角色名解析各自的默认人设正文。

数据由 scripts/build_persona_library.py 从官方设定中文翻译导出，以主流中文译名为键；
别名、日文原名仅用于辅助解析，不参与展示。未命中时回退 persona/default.md（特别周）。
"""
from __future__ import annotations

import json
import re
from pathlib import Path

DATA_FILE = Path(__file__).resolve().parent / "data" / "persona_library.json"
FALLBACK_FILE = Path(__file__).resolve().parent / "persona" / "default.md"
FALLBACK_TEXT = "你是陪伴用户的桌面宠物。"


def _norm(value: str) -> str:
    return re.sub(r"\s+", "", value or "").strip()


class PersonaLibrary:
    def __init__(self, data_file: Path = DATA_FILE, fallback_file: Path = FALLBACK_FILE):
        self.source = ""
        self.roster = ""
        self.entries: dict[str, dict] = {}
        self._index: dict[str, str] = {}
        try:
            doc = json.loads(Path(data_file).read_text(encoding="utf-8"))
            self.source = doc.get("source", "")
            self.roster = doc.get("roster", "")
            self.entries = doc.get("entries", {}) or {}
        except (OSError, ValueError):
            pass
        for cn, entry in self.entries.items():
            for key in [cn, entry.get("jp", ""), *(entry.get("aliases") or [])]:
                if key and _norm(key):
                    self._index.setdefault(_norm(key), cn)
        try:
            self.fallback = Path(fallback_file).read_text(encoding="utf-8").strip()
        except OSError:
            self.fallback = FALLBACK_TEXT

    @property
    def count(self) -> int:
        return len(self.entries)

    def resolve(self, name: str) -> dict | None:
        key = _norm(name)
        cn = self._index.get(key)
        return self.entries.get(cn) if cn else None

    def default_text(self, name: str = "") -> str:
        entry = self.resolve(name)
        return (entry.get("text") or self.fallback).strip() if entry else self.fallback

    def info(self, name: str = "") -> dict:
        """供配置端点回显：是否命中、解析到的名字与官方设定摘要。"""
        entry = self.resolve(name)
        return {
            "chara": entry["cn"] if entry else "",
            "jp": entry.get("jp", "") if entry else "",
            "profile": entry.get("profile", "") if entry else "",
            "has_default": entry is not None,
            "count": self.count,
        }
