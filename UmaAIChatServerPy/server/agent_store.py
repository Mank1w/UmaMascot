"""P1 的持久档案。角色 ID 用于选人设，档案 ID 才是私有记忆键。"""
from __future__ import annotations

import json
import sqlite3
import time
import uuid
from contextlib import closing
from pathlib import Path

from .memory.store import MemoryStore, SCHEMA_VERSION, normalize_text


class ProfileConflict(Exception):
    pass


class AgentStore(MemoryStore):
    per_scope_limit = True

    def __init__(self, path: Path, agent_id: str):
        self.agent_id = agent_id
        super().__init__(path)
        if not self.available:
            raise sqlite3.OperationalError(self.error)

    def list_all(self):
        return self._rows("scope IN (?, '*')", (self.agent_id,))

    def candidates(self, scope):
        if scope != self.agent_id:
            return []
        # P1 不启用感知，也不把旧的屏幕样本带入私聊。
        return [r for r in super().candidates(scope) if r["source"] != "screen"]

    def count(self):
        # 提取器的容量预检也只计算自己的私有条目。
        return len(self._rows("scope = ?", (self.agent_id,)))

    def delete(self, mid: str, *, scope=None):
        if scope not in (self.agent_id, "*"):
            return False
        return super().delete(mid, scope=scope)

    def save_persona(self, persona: dict):
        with closing(self._connect()) as conn, conn:
            conn.execute("UPDATE profiles SET persona=? WHERE id=?",
                         (json.dumps(persona, ensure_ascii=False), self.agent_id))

    def load_profile(self, entry, library, legacy_path: Path, initial: dict, primary: bool):
        """首次注册与导入在同一事务。旧库只读，重开档案不会复活已删的记忆。"""
        with closing(self._connect()) as conn, conn:
            conn.execute("BEGIN IMMEDIATE")
            conn.execute("""CREATE TABLE IF NOT EXISTS profiles (
                         id TEXT PRIMARY KEY, chara_id INTEGER NOT NULL, persona TEXT NOT NULL)""")
            conn.execute("""CREATE TABLE IF NOT EXISTS imports (
                         source TEXT PRIMARY KEY, owner TEXT NOT NULL)""")
            conn.execute("CREATE TABLE IF NOT EXISTS deleted_profiles (id TEXT PRIMARY KEY)")
            if conn.execute("SELECT 1 FROM deleted_profiles WHERE id=?", (self.agent_id,)).fetchone():
                raise ProfileConflict()
            existing = conn.execute("SELECT * FROM profiles WHERE id=?", (self.agent_id,)).fetchone()
            if existing:
                if existing["chara_id"] != entry["id"]:
                    raise ProfileConflict()
                return json.loads(existing["persona"])

            def claim(key):
                return conn.execute("INSERT OR IGNORE INTO imports VALUES (?, ?)",
                                    (key, self.agent_id)).rowcount == 1

            persona = {}
            carry = primary and claim("persona")
            if carry:
                persona = {k: initial.get(k, "") for k in ("name", "text", "user_title")}
            conn.execute("INSERT INTO profiles VALUES (?, ?, ?)",
                         (self.agent_id, entry["id"], json.dumps(persona, ensure_ascii=False)))
            private = claim("chara/" + str(entry["id"]))
            shared = claim("*")
            now = int(time.time())
            if legacy_path.is_file() and (private or shared):
                uri = legacy_path.resolve().as_uri() + "?mode=ro"
                with closing(sqlite3.connect(uri, uri=True)) as old:
                    if old.execute("PRAGMA user_version").fetchone()[0] != SCHEMA_VERSION:
                        raise sqlite3.DatabaseError("旧记忆库版本不兼容")
                    for scope, *fields in old.execute(
                            "SELECT scope,source,text,norm,slot,created_at,updated_at,expires_at "
                            "FROM memories WHERE expires_at=0 OR expires_at>? ORDER BY updated_at DESC",
                            (now,)):
                        if scope == "*" and shared:
                            target = "*"
                        elif private and (library.resolve(scope) or {}).get("id") == entry["id"]:
                            target = self.agent_id
                        else:
                            continue
                        conn.execute("INSERT OR IGNORE INTO memories VALUES (?,?,?,?,?,?,?,?,?)",
                                     (uuid.uuid4().hex, target, *fields))
            elif carry and not legacy_path.exists():
                # 未升级过的文本没有可信的角色标签，只给首个主档案。
                text = initial.get("memory", "").strip()
                if normalize_text(text):
                    conn.execute("INSERT INTO memories VALUES (?,?,?,?,?,?,?,?,?)",
                                 (uuid.uuid4().hex, self.agent_id, "legacy", text,
                                  normalize_text(text), "", now, now, 0))
            return persona

    def erase(self, chara_id):
        """仅删除已离桌档案。保留迁移标记，禁止重试或旧 open 复活数据。"""
        with closing(self._connect()) as conn, conn:
            conn.execute("BEGIN IMMEDIATE")
            conn.execute("CREATE TABLE IF NOT EXISTS deleted_profiles (id TEXT PRIMARY KEY)")
            if conn.execute("SELECT 1 FROM sqlite_master WHERE type='table' AND name='profiles'").fetchone():
                row = conn.execute("SELECT chara_id FROM profiles WHERE id=?", (self.agent_id,)).fetchone()
                if row and row[0] != chara_id:
                    raise ProfileConflict()
                conn.execute("DELETE FROM profiles WHERE id=?", (self.agent_id,))
            conn.execute("DELETE FROM memories WHERE scope=?", (self.agent_id,))
            conn.execute("INSERT OR IGNORE INTO deleted_profiles VALUES (?)", (self.agent_id,))

    def reserve_encounter(self, peer, now, limit=10, cooldown=600):
        import datetime
        day = datetime.date.fromtimestamp(now).isoformat()
        pair = ":".join(sorted((self.agent_id, peer)))
        with closing(self._connect()) as conn, conn:
            conn.execute("BEGIN IMMEDIATE")
            conn.execute("CREATE TABLE IF NOT EXISTS encounters (day TEXT, pair TEXT, started REAL)")
            conn.execute("DELETE FROM encounters WHERE day<>? AND started<=?", (day, now-cooldown))
            if conn.execute("SELECT count(*) FROM encounters WHERE day=?", (day,)).fetchone()[0] >= limit:
                return "DAILY_LIMIT"
            if conn.execute("SELECT 1 FROM encounters WHERE pair=? AND started>?", (pair, now-cooldown)).fetchone():
                return "COOLDOWN"
            conn.execute("INSERT INTO encounters VALUES (?,?,?)", (day, pair, now))
            return ""
