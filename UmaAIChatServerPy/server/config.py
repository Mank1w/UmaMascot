"""服务端唯一配置：server.toml 的读取、生成与局部写回。

读取用标准库 tomllib，写回用 tomlkit 以保留注释与结构。
api_key 只存在于本机 server.toml，不写入日志、文档或发布包模板。
"""
from __future__ import annotations

import copy
import shutil
import threading
import tomllib
from pathlib import Path
from typing import Any

import tomlkit

DASHSCOPE_URL = "https://dashscope.aliyuncs.com/compatible-mode/v1"

DEFAULTS: dict[str, Any] = {
    "port": 32679,
    "chat": {"api_url": DASHSCOPE_URL, "api_key": "", "model": "qwen-plus", "proxy": ""},
    "emotion": {"api_url": DASHSCOPE_URL, "api_key": "", "model": "qwen-turbo", "proxy": ""},
    "translate": {"api_url": DASHSCOPE_URL, "api_key": "", "model": "qwen-turbo", "proxy": ""},
    "gpt_sovits": {
        "enable": False,
        "path": "D:\\ai\\GPT-SoVITS-v2-240821",
        "port": 9880,
        "bind_ip": "127.0.0.1",
    },
    "persona": {
        "name": "",
        "user_title": "训练员",
        "text": "",
        "memory": "",
    },
    "performance": {
        # selected 不设默认值：缺省表示用 catalog.DEFAULT_SELECTED（默认 12 动作 + 12 表情），
        # 显式写 [] 表示用户把设置页全部删空，避免删除后默认项又自动复活。
        "disabled": [],
        "emotion_fallback": False,
    },
    "memory": {
        "context_window": 65536,
        "reply_reserve": 768,
        "safety_margin": 512,
        "enabled": True,
        "auto_chat": False,
        "auto_screen": False,
    },
    "perception": {
        "enabled": False,
        "sample_interval": 60,
        "cooldown_seconds": 180,
        "daily_limit": 30,
        "stable_count": 2,
        "proactive_ttl": 300,
        "use_uia": True,
        "use_ocr": False,
        "blacklist": [
            "QQ.exe", "WeChat.exe", "Weixin.exe", "WXWork.exe",
            "1Password.exe", "KeePass.exe", "Bitwarden.exe",
            "密码", "银行", "网银", "无痕", "InPrivate", "Incognito",
        ],
    },
}

CLIENT_KEYS = ("chat", "emotion", "translate")
MASK = "********"
MEMORY_INT_KEYS = ("context_window", "reply_reserve", "safety_margin")
MEMORY_BOOL_KEYS = ("enabled", "auto_chat", "auto_screen")


def validate_memory(data: dict[str, Any]) -> tuple[bool, str]:
    """校验 [memory] 预算三项；无效时由调用方整组回退默认值。

    三项必须是整数且排除布尔值（Python bool 是 int 子类），窗口 >= 2048，
    回复预留 >= 128，余量 >= 128，剩余输入预算 >= 1024。
    """
    m = data.get("memory") or {}
    values = []
    for key in MEMORY_INT_KEYS:
        value = m.get(key)
        if isinstance(value, bool) or not isinstance(value, int):
            return False, f"memory.{key} 必须为整数"
        values.append(value)
    window, reserve, margin = values
    if window < 2048:
        return False, "memory.context_window 至少 2048"
    if reserve < 128:
        return False, "memory.reply_reserve 至少 128"
    if margin < 128:
        return False, "memory.safety_margin 至少 128"
    if window - reserve - margin < 1024:
        return False, "memory 剩余输入预算至少 1024"
    return True, ""


def _deep_merge(base: dict, incoming: dict) -> dict:
    out = copy.deepcopy(base)
    for k, v in incoming.items():
        if isinstance(v, dict) and isinstance(out.get(k), dict):
            out[k] = _deep_merge(out[k], v)
        else:
            out[k] = v
    return out


def mask_key(value: str) -> str:
    if not value:
        return ""
    if len(value) <= 8:
        return MASK
    return value[:4] + MASK + value[-4:]


class ConfigStore:
    def __init__(self, path: Path):
        self.path = Path(path)
        self.lock = threading.RLock()
        self.data: dict[str, Any] = {}
        self.memory_warning = ""  # 记录一次配置警告，供日志与设置页读取
        self.load()

    def load(self) -> None:
        with self.lock:
            if not self.path.exists():
                self._write_document(_default_document())
            with self.path.open("rb") as f:
                loaded = tomllib.load(f)
            self.data = _deep_merge(DEFAULTS, loaded)
            ok, reason = validate_memory(self.data)
            if not ok:
                # 三项预算任一无效，整组回退默认值；其余配置保持不变。
                self.data["memory"].update(copy.deepcopy({
                    k: DEFAULTS["memory"][k] for k in MEMORY_INT_KEYS
                }))
                self.memory_warning = reason
                print(f"[config] 警告：{reason}，memory 预算已回退默认值", flush=True)

    def _write_document(self, doc: tomlkit.TOMLDocument) -> None:
        self.path.parent.mkdir(parents=True, exist_ok=True)
        tmp = self.path.with_suffix(".toml.tmp")
        tmp.write_text(tomlkit.dumps(doc), encoding="utf-8")
        tmp.replace(self.path)

    def save(self) -> None:
        with self.lock:
            doc = tomlkit.parse(self.path.read_text(encoding="utf-8"))
            for section, values in self.data.items():
                if section == "memory":
                    # 预算三项与开关都写回；warning 是只读运行态，不落盘。
                    table = doc.get(section)
                    if table is None:
                        table = tomlkit.table()
                        doc[section] = table
                    for k in (*MEMORY_INT_KEYS, *MEMORY_BOOL_KEYS):
                        table[k] = values[k]
                elif isinstance(values, dict):
                    table = doc.get(section)
                    if table is None:
                        table = tomlkit.table()
                        doc[section] = table
                    for k, v in values.items():
                        table[k] = v
                else:
                    doc[section] = values
            self._write_document(doc)
            with self.path.open("rb") as f:
                self.data = _deep_merge(DEFAULTS, tomllib.load(f))

    def get(self) -> dict[str, Any]:
        with self.lock:
            return copy.deepcopy(self.data)

    def client(self, name: str) -> dict[str, str]:
        with self.lock:
            return dict(self.data[name])

    def perception(self) -> dict[str, Any]:
        with self.lock:
            return copy.deepcopy(self.data["perception"])

    def persona(self) -> dict[str, Any]:
        with self.lock:
            return copy.deepcopy(self.data["persona"])

    def memory(self) -> dict[str, Any]:
        with self.lock:
            return copy.deepcopy(self.data["memory"])

    def performance(self) -> dict[str, Any]:
        with self.lock:
            return copy.deepcopy(self.data["performance"])

    def clear_legacy_memory(self, snapshot: str) -> bool:
        """旧 [persona].memory 只在磁盘原值仍等于启动快照时清空（原子写回）。

        返回是否实际清理。数据库导入成功后由 MemoryStore 调用；若期间用户改过
        该字段则保留原值并报告配置警告，避免丢失并发写入。
        """
        with self.lock:
            try:
                doc = tomlkit.parse(self.path.read_text(encoding="utf-8"))
                persona = doc.get("persona")
                if persona is None or str(persona.get("memory", "")) != snapshot:
                    return False
                persona["memory"] = ""
                self._write_document(doc)
                with self.path.open("rb") as f:
                    self.data = _deep_merge(DEFAULTS, tomllib.load(f))
                return True
            except (OSError, ValueError, TypeError):
                return False

    def update_persona(self, payload: dict[str, Any]) -> dict[str, Any]:
        """自定义设定：名字、称呼、人设正文（空正文表示使用当前角色默认人设）。

        旧记忆字段不再接受写入；长期记忆统一由 SQLite 记忆库管理。
        「正文与默认模板一致 → 置空」的规范化由路由层按当前角色完成，此处只负责存取。
        """
        with self.lock:
            applied = {}
            for field in ("name", "user_title", "text"):
                if field in payload and isinstance(payload[field], str):
                    value = payload[field]
                    self.data["persona"][field] = value
                    applied[field] = value
            self.save()
            return applied

    def update_memory(self, payload: dict[str, Any]) -> dict[str, Any]:
        """只接收布尔开关 enabled / auto_chat / auto_screen 的非空子集。

        预算三项不通过设置页修改，只能由部署者编辑 server.toml。
        """
        with self.lock:
            before = self.data["memory"].copy()
            applied: dict[str, bool] = {}
            for key in MEMORY_BOOL_KEYS:
                if key in payload:
                    value = payload[key]
                    if isinstance(value, bool):
                        self.data["memory"][key] = value
                        applied[key] = value
            if applied:
                try:
                    self.save()
                except (OSError, ValueError, tomlkit.exceptions.TOMLKitError):
                    self.data["memory"] = before
                    return {}
            return applied

    def update_performance(self, payload: dict[str, Any]) -> dict[str, Any]:
        """动作与表情开关；disabled 为关闭的目录 id 列表。"""
        with self.lock:
            applied = {}
            if isinstance(payload.get("disabled"), list):
                disabled = [str(x) for x in payload["disabled"]]
                self.data["performance"]["disabled"] = disabled
                applied["disabled"] = disabled
            if isinstance(payload.get("selected"), list):
                selected = [str(x) for x in payload["selected"]]
                self.data["performance"]["selected"] = selected
                applied["selected"] = selected
            if "emotion_fallback" in payload:
                value = bool(payload["emotion_fallback"])
                self.data["performance"]["emotion_fallback"] = value
                applied["emotion_fallback"] = value
            self.save()
            return applied

    def update_llm(self, payload: dict[str, Any]) -> dict[str, Any]:
        """更新三套 LLM 客户端配置；掩码值视为不修改。"""
        with self.lock:
            changes: dict[str, dict] = {k: {} for k in CLIENT_KEYS}
            for name in CLIENT_KEYS:
                item = payload.get(name)
                if not isinstance(item, dict):
                    continue
                for field in ("api_url", "api_key", "model", "proxy"):
                    if field not in item:
                        continue
                    value = str(item[field])
                    if field == "api_key" and (not value or MASK in value):
                        continue
                    changes[name][field] = value
            if payload.get("shared"):
                base = payload.get("shared")
                if isinstance(base, dict):
                    for name in CLIENT_KEYS:
                        for field in ("api_url", "api_key", "model", "proxy"):
                            if field in base:
                                value = str(base[field])
                                if field == "api_key" and (not value or MASK in value):
                                    continue
                                changes[name][field] = value
            for name, fields in changes.items():
                self.data[name].update(fields)
            self.save()
            return changes

    def update_perception(self, payload: dict[str, Any]) -> dict[str, Any]:
        allowed = {
            "enabled", "sample_interval", "cooldown_seconds", "daily_limit",
            "stable_count", "proactive_ttl", "use_uia", "use_ocr", "blacklist",
        }
        with self.lock:
            applied = {}
            for k, v in payload.items():
                if k not in allowed:
                    continue
                if k == "blacklist":
                    if not isinstance(v, list):
                        continue
                    v = [str(x).strip() for x in v if str(x).strip()]
                elif k == "enabled" or k == "use_uia" or k == "use_ocr":
                    v = bool(v)
                elif isinstance(v, bool) or not isinstance(v, (int, float)):
                    continue
                self.data["perception"][k] = v
                applied[k] = v
            self.save()
            return applied

    def public_config(self) -> dict[str, Any]:
        """供设置页回填，api_key 掩码。"""
        data = self.get()
        for name in CLIENT_KEYS:
            data[name]["api_key"] = mask_key(data[name].get("api_key", ""))
        memory = data["memory"]
        memory["warning"] = self.memory_warning
        return {
            "port": data["port"],
            "chat": data["chat"], "emotion": data["emotion"], "translate": data["translate"],
            "persona": data["persona"], "performance": data["performance"],
            "perception": data["perception"], "memory": memory,
        }


def _default_document() -> tomlkit.TOMLDocument:
    doc = tomlkit.document()
    doc.add(tomlkit.comment("UmaAIChat Python 服务端配置（本机生成，不入库）"))
    doc.add("port", DEFAULTS["port"])
    for name in CLIENT_KEYS:
        table = tomlkit.table()
        for k, v in DEFAULTS[name].items():
            table.add(k, v)
        doc.add(name, table)
    gs = tomlkit.table()
    for k, v in DEFAULTS["gpt_sovits"].items():
        gs.add(k, v)
    doc.add("gpt_sovits", gs)
    for name in ("persona", "performance"):
        table = tomlkit.table()
        for k, v in DEFAULTS[name].items():
            table.add(k, v)
        doc.add(name, table)
    per = tomlkit.table()
    for k, v in DEFAULTS["perception"].items():
        per.add(k, v)
    doc.add("perception", per)
    mem = tomlkit.table()
    for k, v in DEFAULTS["memory"].items():
        mem.add(k, v)
    doc.add("memory", mem)
    return doc


def generate_from_template(root: Path, target: Path, api_key: str = "") -> Path:
    """初始化脚本调用：从模板复制并写入密钥。"""
    target = Path(target)
    target.parent.mkdir(parents=True, exist_ok=True)
    example = Path(root) / "server.toml.example"
    if example.exists() and not target.exists():
        shutil.copyfile(example, target)
    if not target.exists():
        target.write_text(tomlkit.dumps(_default_document()), encoding="utf-8")
    if api_key:
        doc = tomlkit.parse(target.read_text(encoding="utf-8"))
        for name in CLIENT_KEYS:
            if name in doc:
                doc[name]["api_key"] = api_key
        tmp = target.with_suffix(".toml.tmp")
        tmp.write_text(tomlkit.dumps(doc), encoding="utf-8")
        tmp.replace(target)
    return target
