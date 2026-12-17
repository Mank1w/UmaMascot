"""设置页「模型 ▾」下拉的数据源：GET {api_url}/models（OpenAI 兼容协议）。

只读取、不落盘：地址 / Key / 代理由设置页当前输入提供，Key 为掩码或留空时
回退到已保存的 chat.api_key。任何错误都转成中文 reason，界面仍允许手动填模型名。
"""
from __future__ import annotations

import httpx

from .config import MASK


def resolve_key(api_key: str, store) -> str:
    """掩码或空值表示「不修改」，此时用已保存的 Key 去拉列表。"""
    key = (api_key or "").strip()
    if not key or MASK in key:
        return str(store.client("chat").get("api_key", "")).strip()
    return key


def fetch_models(base_url: str, api_key: str, proxy: str = "",
                 timeout: float = 12.0) -> tuple[list[str], str]:
    """返回 (模型 id 列表, 错误原因)；错误原因为空表示成功。"""
    base = (base_url or "").strip().rstrip("/")
    if not base.lower().startswith(("http://", "https://")):
        return [], "请填写 OpenAI 兼容的 API 地址（http/https）"
    key = (api_key or "").strip()
    if not key:
        return [], "请先填写 API Key"
    try:
        with httpx.Client(base_url=base, timeout=timeout,
                          proxy=(proxy or "").strip() or None,
                          headers={"Authorization": "Bearer " + key}) as client:
            resp = client.get("/models")
    except Exception as exc:  # 网络、代理、DNS、超时统一给友好提示
        return [], "无法读取模型列表：" + str(exc)[:120]
    if resp.status_code != 200:
        return [], f"端点返回 {resp.status_code}：{resp.text[:100]}"
    try:
        data = resp.json()
    except ValueError:
        return [], "该端点未返回 OpenAI 兼容的模型列表，可手动填写模型名"
    rows = data.get("data") if isinstance(data, dict) else None
    ids = sorted({str(row["id"]).strip() for row in (rows or [])
                  if isinstance(row, dict) and row.get("id") and str(row["id"]).strip()})
    if not ids:
        return [], "该端点未返回可用模型，可手动填写模型名"
    return ids, ""
