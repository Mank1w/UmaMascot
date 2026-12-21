"""长期记忆 SQLite 存储（§4）。

单库单表：99 条硬上限、作用域隔离、规范化去重、槽位更正、即时过期过滤。
短连接 + BEGIN IMMEDIATE 事务；数据库不可读 / 占用超时 / 版本过高 / 损坏时
整库降级为不可用，绝不覆盖原文件。
"""
from __future__ import annotations

import os
import re
import sqlite3
import threading
import time
import unicodedata
import uuid
from pathlib import Path
from typing import Any

LIMIT = 99
DAY = 86400
SCHEMA_VERSION = 1
BUSY_TIMEOUT_MS = 500

SOURCES = ("manual", "chat", "screen", "legacy")
AUTO_SOURCES = ("chat", "screen")
TTL_DAYS = (0, 7, 30, 90)

SOURCE_LABEL = {"manual": "用户添加", "chat": "用户原话",
                "screen": "近期活动", "legacy": "旧配置"}

# §4.3.1 句末标点（ norm 时去除）与纯标点判定
_TRAIL_PUNCT = "。！？!?,，.；;"
_PUNCT_CATS = {"Pc", "Pd", "Pe", "Pf", "Pi", "Po", "Ps", "S"}  # 标点 + 符号
_CONTROL_CATS = {"Cc", "Cf", "Cs", "Co", "Cn"}

# §4.3.2 槽位谓词（整句开头匹配，主语「我」或「用户」）
_SLOT_PREDICATES: dict[str, tuple[str, ...]] = {
    "favorite_drink": ("最喜欢喝", "最爱喝"),
    "favorite_food": ("最喜欢吃", "最爱吃"),
    "favorite_color": ("最喜欢的颜色是", "最爱的颜色是"),
    "home_city": ("现在住在", "目前住在"),
}
_NEGATION = ("不", "没", "别", "不是", "不要", "没有", "并非")

# §5.2 两个来源共用的敏感过滤（小写子串 + 正则形态）
_SENSITIVE_WORDS = (
    "密码", "验证码", "密钥", "身份证", "银行卡", "住址", "病历",
    "password", "api_key", "authorization", "bearer", "cookie",
)
_EMAIL_RE = re.compile(r"[^\s@]+@[^\s@]+\.[^\s@]+")
_URL_RE = re.compile(r"(?:https?://|www\.)[^\s]+", re.I)
_DRIVE_RE = re.compile(r"^[A-Za-z]:[\\/]|^\\\\")
_SECRET_RE = re.compile(r"\bsk-[A-Za-z0-9_\-]{8,}", re.I)
_LONG_DIGITS_RE = re.compile(r"\d{7,}")


def is_sensitive(value: str) -> bool:
    """整条样本含任一敏感特征即为 True；调用方不得把原文放进错误信息。"""
    if not isinstance(value, str) or not value:
        return False
    low = value.lower()
    if any(word in low for word in _SENSITIVE_WORDS):
        return True
    if _EMAIL_RE.search(value) or _URL_RE.search(value) or _SECRET_RE.search(value):
        return True
    if _DRIVE_RE.match(value.strip()):
        return True
    stripped = re.sub(r"[\s\-]", "", value)
    return bool(_LONG_DIGITS_RE.search(stripped))


class StoreUnavailable(Exception):
    """数据库不可用（调用方据此降级，不覆盖原文件）。"""


def default_db_path(frozen: bool | None = None) -> Path:
    """发布版 %LOCALAPPDATA%\\UmaAIChat\\memory.sqlite3；源码版同目录 memory-dev.sqlite3。"""
    if frozen is None:
        frozen = bool(getattr(__import__("sys"), "frozen", False))
    base = os.environ.get("LOCALAPPDATA")
    if not base:
        base = str(Path.home() / "AppData" / "Local")
    folder = Path(base) / "UmaAIChat"
    return folder / ("memory.sqlite3" if frozen else "memory-dev.sqlite3")


def normalize_text(value: str) -> str:
    """norm(s)：NFKC + casefold + 去全部空白 + 去句末标点。"""
    s = unicodedata.normalize("NFKC", value or "").casefold()
    s = "".join(ch for ch in s if not ch.isspace())
    return s.rstrip(_TRAIL_PUNCT)


def clean_display(value: Any) -> str:
    """展示文本清洗：折空白、拒绝空 / 纯标点 / 控制字符，保留原字形。"""
    if not isinstance(value, str):
        return ""
    s = " ".join(value.split())
    if not s:
        return ""
    if any(unicodedata.category(ch) in _CONTROL_CATS for ch in s):
        return ""
    if all(unicodedata.category(ch) in _PUNCT_CATS or ch.isspace() for ch in s):
        return ""
    return s


def detect_slot(value: str) -> str:
    """按明确句型识别单值槽；多件事、否定或无匹配一律留空。"""
    s = (value or "").strip().rstrip(_TRAIL_PUNCT).strip()
    if not s or len(s) > 60:
        return ""
    if any(word in s for word in _NEGATION):
        return ""
    # 句中分隔符表示多件事；句末标点已在上面去除。
    if any(sep in s for sep in ("，", ",", "、", "；", ";", "。", "！", "？", "!", "?")):
        return ""
    for slot, predicates in _SLOT_PREDICATES.items():
        for subject in ("我", "用户"):
            for pred in predicates:
                head = subject + pred
                if s.startswith(head):
                    tail = s[len(head):].strip()
                    if tail and 1 <= len(tail) <= 30:
                        return slot
    return ""


def _valid_id(mid: Any) -> bool:
    return isinstance(mid, str) and bool(re.fullmatch(r"[0-9a-f]{32}", mid))


class MemoryStore:
    per_scope_limit = False

    def __init__(self, path: Path, legacy_memory: str = "", config: Any = None):
        """path 为数据库文件；legacy_memory 为启动快照中的旧文本；config 用于导入成功后原子清理旧字段。"""
        self.path = Path(path)
        self.config = config
        self.lock = threading.RLock()
        self.available = False
        self.error = ""
        self._initialize(legacy_memory or "")

    # ------------------------------------------------------------ 连接与建库
    def _connect(self) -> sqlite3.Connection:
        conn = sqlite3.connect(str(self.path), timeout=BUSY_TIMEOUT_MS / 1000)
        conn.row_factory = sqlite3.Row
        conn.execute(f"PRAGMA busy_timeout={BUSY_TIMEOUT_MS}")
        conn.execute("PRAGMA secure_delete=ON")
        return conn

    def _initialize(self, legacy_memory: str) -> None:
        try:
            self.path.parent.mkdir(parents=True, exist_ok=True)
            conn = self._connect()
            try:
                conn.execute("BEGIN IMMEDIATE")
                version = int(conn.execute("PRAGMA user_version").fetchone()[0])
                if version > SCHEMA_VERSION:
                    raise StoreUnavailable(f"数据库版本 {version} 高于支持版本")
                conn.execute("""
                    CREATE TABLE IF NOT EXISTS memories (
                        id          TEXT PRIMARY KEY NOT NULL,
                        scope       TEXT NOT NULL,
                        source      TEXT NOT NULL CHECK (source IN ('manual','chat','screen','legacy')),
                        text        TEXT NOT NULL,
                        norm        TEXT NOT NULL,
                        slot        TEXT NOT NULL DEFAULT '',
                        created_at  INTEGER NOT NULL,
                        updated_at  INTEGER NOT NULL,
                        expires_at  INTEGER NOT NULL DEFAULT 0,
                        UNIQUE (scope, norm)
                    )
                """)
                conn.execute("""
                    CREATE UNIQUE INDEX IF NOT EXISTS one_value_per_slot
                        ON memories(scope, slot) WHERE slot <> ''
                """)
                if version == 0:
                    # 首次建库：旧 [persona].memory 整段只导入一次，成功后再置 user_version=1。
                    snapshot = legacy_memory.strip()
                    if snapshot:
                        norm = normalize_text(snapshot)
                        if norm:
                            now = int(time.time())
                            conn.execute(
                                "INSERT INTO memories (id,scope,source,text,norm,slot,created_at,updated_at,expires_at) "
                                "VALUES (?,?,?,?,?,?,?,?,?)",
                                (uuid.uuid4().hex, "*", "legacy", snapshot, norm, "", now, now, 0))
                    conn.execute(f"PRAGMA user_version={SCHEMA_VERSION}")
                else:
                    # 版本 1：物理清理过期项。
                    conn.execute("DELETE FROM memories WHERE expires_at <> 0 AND expires_at <= ?",
                                 (int(time.time()),))
                conn.commit()
            except Exception:
                conn.rollback()
                raise
            finally:
                conn.close()
        except Exception as e:
            self.available = False
            self.error = f"记忆库不可用：{type(e).__name__}"
            return

        self.available = True
        # 提交成功后清理旧字段，仅在磁盘原值仍等于启动快照时执行。
        if legacy_memory.strip() and self.config is not None:
            try:
                if not self.config.clear_legacy_memory(legacy_memory):
                    self.error = "旧记忆字段导入后清理失败，已保留原配置"
                    print("[memory] 警告：旧记忆字段清理失败，保留原配置", flush=True)
            except Exception:
                self.error = "旧记忆字段导入后清理失败，已保留原配置"

    # ------------------------------------------------------------ 读
    @staticmethod
    def _public(row: sqlite3.Row) -> dict[str, Any]:
        return {
            "id": row["id"], "scope": row["scope"], "source": row["source"],
            "text": row["text"], "created_at": row["created_at"],
            "updated_at": row["updated_at"], "expires_at": row["expires_at"],
        }

    def _rows(self, where: str, params: tuple, full: bool = False) -> list[dict[str, Any]]:
        now = int(time.time())
        conn = self._connect()
        try:
            sql = ("SELECT * FROM memories WHERE " + where +
                   " AND (expires_at = 0 OR expires_at > ?) "
                   "ORDER BY updated_at DESC, id ASC")
            rows = conn.execute(sql, (*params, now)).fetchall()
            if full:
                return [dict(r) for r in rows]
            return [self._public(r) for r in rows]
        finally:
            conn.close()

    def list_all(self) -> list[dict[str, Any]]:
        """全库有效记录，按 updated_at DESC, id ASC。"""
        if not self.available:
            return []
        return self._rows("1=1", ())

    def count(self) -> int:
        if not self.available:
            return 0
        conn = self._connect()
        try:
            now = int(time.time())
            row = conn.execute(
                "SELECT COUNT(*) AS n FROM memories WHERE expires_at = 0 OR expires_at > ?",
                (now,)).fetchone()
            return int(row["n"])
        finally:
            conn.close()

    def candidates(self, scope: str) -> list[dict[str, Any]]:
        """当前角色 + 全局 `*` 的有效记录，供检索候选集使用；屏幕项由调用方按开关过滤。"""
        if not self.available:
            return []
        return self._rows("scope IN (?, ?)", (scope, "*"), full=True)

    def by_id(self, mid: str) -> dict[str, Any] | None:
        if not self.available or not _valid_id(mid):
            return None
        rows = self._rows("id = ?", (mid,))
        return rows[0] if rows else None

    def purge_expired(self) -> None:
        if not self.available:
            return
        try:
            conn = self._connect()
            try:
                conn.execute("BEGIN IMMEDIATE")
                conn.execute("DELETE FROM memories WHERE expires_at <> 0 AND expires_at <= ?",
                             (int(time.time()),))
                conn.commit()
            except Exception:
                conn.rollback()
            finally:
                conn.close()
        except Exception:
            pass

    # ------------------------------------------------------------ 写
    def _write(self, fn) -> dict[str, Any]:
        """在 BEGIN IMMEDIATE 事务内完成清过期 / 查重 / 容量 / 写入；失败回滚。"""
        if not self.available:
            return {"ok": False, "code": "STORE_UNAVAILABLE"}
        try:
            conn = self._connect()
        except Exception:
            self.available = False
            self.error = "记忆库连接失败"
            return {"ok": False, "code": "STORE_UNAVAILABLE"}
        try:
            conn.execute("BEGIN IMMEDIATE")
            now = int(time.time())
            conn.execute("DELETE FROM memories WHERE expires_at <> 0 AND expires_at <= ?", (now,))
            result = fn(conn, now)
            conn.commit()
            return result
        except StoreUnavailable:
            conn.rollback()
            raise
        except Exception as e:
            conn.rollback()
            self.error = f"记忆库写入失败：{type(e).__name__}"
            return {"ok": False, "code": "STORE_UNAVAILABLE"}
        finally:
            conn.close()

    def add_manual(self, scope: str, text: str, ttl_days: int, now: int | None = None) -> dict[str, Any]:
        """手动添加。scope 已由调用方规范化（当前角色规范名或 `*`，或只读全局）。"""
        clean = clean_display(text)
        if not scope or not clean or len(clean) > 160:
            return {"ok": False, "code": "INVALID_INPUT"}
        if ttl_days not in TTL_DAYS or isinstance(ttl_days, bool):
            return {"ok": False, "code": "INVALID_INPUT"}
        norm = normalize_text(clean)
        if not norm:
            return {"ok": False, "code": "INVALID_INPUT"}
        slot = detect_slot(clean)

        def tx(conn: sqlite3.Connection, ts: int) -> dict[str, Any]:
            # 手动项有效期从写入成功时起算；调用方可注入 now 便于测试到期边界。
            stamp = now if now is not None else ts
            expires = stamp + ttl_days * DAY if ttl_days else 0
            return self._upsert(conn, ts, scope, "manual", clean, norm, slot, stamp, expires)

        try:
            return self._write(tx)
        except StoreUnavailable:
            return {"ok": False, "code": "STORE_UNAVAILABLE"}

    def upsert_auto(self, scope: str, source: str, text: str,
                    evidence_at: int) -> dict[str, Any]:
        """自动提取写入。chat 90 天、screen 7 天，有效期以证据采集时间计算。"""
        if source not in AUTO_SOURCES or not scope:
            return {"ok": False, "code": "INVALID_INPUT"}
        clean = clean_display(text)
        norm = normalize_text(clean)
        if not clean or not norm:
            return {"ok": False, "code": "INVALID_INPUT"}
        try:
            evidence = int(evidence_at)
        except (TypeError, ValueError):
            return {"ok": False, "code": "INVALID_INPUT"}
        # 证据不得来自未来；上限 30 分钟样本时限由提取器保证，这里只做单调约束。
        evidence = min(evidence, int(time.time()))
        slot = detect_slot(clean) if source == "chat" else ""
        ttl = 90 if source == "chat" else 7
        expires = evidence + ttl * DAY

        def tx(conn: sqlite3.Connection, ts: int) -> dict[str, Any]:
            return self._upsert(conn, ts, scope, source, clean, norm, slot, evidence, expires)

        try:
            return self._write(tx)
        except StoreUnavailable:
            return {"ok": False, "code": "STORE_UNAVAILABLE"}

    def _upsert(self, conn: sqlite3.Connection, now: int, scope: str, source: str,
                text: str, norm: str, slot: str, evidence: int,
                expires: int) -> dict[str, Any]:
        """§4.3 去重与更正表，全在一个事务内执行。"""
        row = conn.execute("SELECT * FROM memories WHERE scope = ? AND norm = ?",
                           (scope, norm)).fetchone()
        manual = source == "manual"

        if row is not None:
            existing_source = row["source"]
            if existing_source in ("manual", "legacy"):
                # 相同手动 / 旧配置文字：任意新写入都不改有效期与归属。
                return {"ok": True, "result": "duplicate", "item": self._public(row)}
            if manual:
                # 相同自动文字 + 手动：提升为手动，按用户选择重设有效期。
                conflict = self._slot_conflict(conn, scope, slot, row["id"])
                if conflict is not None:
                    return {"ok": False, "code": "SLOT_CONFLICT", "item": self._public(conflict)}
                conn.execute(
                    "UPDATE memories SET source='manual', text=?, norm=?, slot=?, "
                    "updated_at=?, expires_at=? WHERE id=?",
                    (text, norm, slot, now, expires, row["id"]))
                return {"ok": True, "result": "promoted",
                        "item": self._public(conn.execute(
                            "SELECT * FROM memories WHERE id=?", (row["id"],)).fetchone())}
            # 相同自动文字 + 自动：仅按较新证据续期，不因旧批次倒退时间。
            if evidence > row["updated_at"]:
                conn.execute("UPDATE memories SET updated_at=?, expires_at=? WHERE id=?",
                             (evidence, expires, row["id"]))
            return {"ok": True, "result": "duplicate",
                    "item": self._public(conn.execute(
                        "SELECT * FROM memories WHERE id=?", (row["id"],)).fetchone())}

        if slot:
            slot_row = conn.execute(
                "SELECT * FROM memories WHERE scope = ? AND slot = ? AND slot <> ''",
                (scope, slot)).fetchone()
            if slot_row is not None:
                existing_source = slot_row["source"]
                if existing_source in ("manual", "legacy"):
                    if manual:
                        return {"ok": False, "code": "SLOT_CONFLICT",
                                "item": self._public(slot_row)}
                    # 已有手动：丢弃自动候选，保留手动。
                    return {"ok": True, "result": "skipped"}
                # 已有自动：手动或更新的证据原位替换；更早的自动证据丢弃。
                if manual or evidence >= slot_row["updated_at"]:
                    conn.execute(
                        "UPDATE memories SET source=?, text=?, norm=?, slot=?, "
                        "updated_at=?, expires_at=? WHERE id=?",
                        (source, text, norm, slot, evidence, expires, slot_row["id"]))
                    return {"ok": True, "result": "updated",
                            "item": self._public(conn.execute(
                                "SELECT * FROM memories WHERE id=?",
                                (slot_row["id"],)).fetchone())}
                return {"ok": True, "result": "skipped"}

        query = "SELECT COUNT(*) FROM memories"
        if self.per_scope_limit:
            count = conn.execute(query + " WHERE scope=?", (scope,)).fetchone()[0]
        else:
            count = conn.execute(query).fetchone()[0]
        if count >= LIMIT:
            if manual:
                return {"ok": False, "code": "MEMORY_FULL"}
            # 自动项满库直接跳过，不挤掉旧条目。
            return {"ok": True, "result": "skipped", "full": True}
        mid = uuid.uuid4().hex
        conn.execute(
            "INSERT INTO memories (id,scope,source,text,norm,slot,created_at,updated_at,expires_at) "
            "VALUES (?,?,?,?,?,?,?,?,?)",
            (mid, scope, source, text, norm, slot, evidence, evidence, expires))
        return {"ok": True, "result": "created",
                "item": self._public(conn.execute(
                    "SELECT * FROM memories WHERE id=?", (mid,)).fetchone())}

    @staticmethod
    def _slot_conflict(conn: sqlite3.Connection, scope: str,
                       slot: str, exclude_id: str) -> sqlite3.Row | None:
        if not slot:
            return None
        row = conn.execute(
            "SELECT * FROM memories WHERE scope = ? AND slot = ? AND slot <> '' AND id <> ?",
            (scope, slot, exclude_id)).fetchone()
        if row is not None and row["source"] in ("manual", "legacy"):
            return row
        return None

    def delete(self, mid: str, *, scope: str | None = None) -> bool:
        """事务中真正删除一行；重复删除返回 False。"""
        if not self.available:
            raise sqlite3.OperationalError("memory store unavailable")
        if not _valid_id(mid):
            return False
        conn = self._connect()
        try:
            with conn:
                if scope is not None:
                    return conn.execute("DELETE FROM memories WHERE id = ? AND scope = ?",
                                        (mid, scope)).rowcount > 0
                return conn.execute("DELETE FROM memories WHERE id = ?", (mid,)).rowcount > 0
        finally:
            conn.close()
