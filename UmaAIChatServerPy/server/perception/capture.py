"""屏幕采集 L1/L2（L3 OCR 为可选接口预留）。

L1：前台窗口标题 + 进程名；L2：UIA 控件文本；L3：截图 + 本地 OCR 文本。
只返回结构化文本，不落盘任何像素；黑名单与自身窗口在这一层直接挡掉。
"""
from __future__ import annotations

import hashlib
from typing import Any

try:
    import win32gui
    import win32process
    import psutil
except ImportError:  # 非 Windows 或缺依赖时不阻塞服务启动
    win32gui = None
    win32process = None
    psutil = None

SELF_PROCESSES = {"python.exe", "pythonw.exe", "server.exe", "UmaDesktopPet.exe"}
MAX_UIA_LINES = 40
MAX_SUMMARY_CHARS = 600


def _matches(text: str, blacklist: list[str]) -> bool:
    low = text.lower()
    return any(str(item).lower() in low for item in blacklist if item)


def _process_name(pid: int) -> str:
    if psutil is None or pid <= 0:
        return ""
    try:
        return psutil.Process(pid).name()
    except Exception:
        return ""


def _uia_lines(hwnd: int) -> list[str]:
    try:
        import uiautomation as auto
        control = auto.ControlFromHandle(hwnd)
        if control is None:
            return []
        lines: list[str] = []

        def walk(node, depth: int) -> None:
            if len(lines) >= MAX_UIA_LINES or depth > 3:
                return
            try:
                children = node.GetChildren()
            except Exception:
                return
            for child in children:
                if len(lines) >= MAX_UIA_LINES:
                    return
                try:
                    name = (child.Name or "").strip()
                except Exception:
                    name = ""
                if name and name not in lines:
                    lines.append(name[:120])
                walk(child, depth + 1)
        walk(control, 0)
        return lines
    except Exception:
        return []


def _ocr_lines() -> list[str]:
    """L3 接口预留：安装 rapidocr-onnxruntime 后自动启用，否则静默降级。"""
    try:
        from PIL import ImageGrab
        from rapidocr_onnxruntime import RapidOCR
        image = ImageGrab.grab()
        import numpy as np
        result, _ = RapidOCR()(np.array(image))
        return [str(r[1]) for r in (result or [])][:MAX_UIA_LINES]
    except Exception:
        return []


def capture(blacklist: list[str], use_uia: bool = True, use_ocr: bool = False) -> dict[str, Any]:
    if win32gui is None:
        return {"status": "unavailable", "title": "", "process": "", "lines": [],
                "fingerprint": "", "summary": ""}
    hwnd = win32gui.GetForegroundWindow()
    if not hwnd:
        return {"status": "idle", "title": "", "process": "", "lines": [],
                "fingerprint": "", "summary": ""}
    title = win32gui.GetWindowText(hwnd) or ""
    try:
        _, pid = win32process.GetWindowThreadProcessId(hwnd)
    except Exception:
        pid = 0
    process = _process_name(pid)
    if process in SELF_PROCESSES:
        return {"status": "self", "title": title, "process": process, "lines": [],
                "fingerprint": "", "summary": ""}
    if _matches(process, blacklist) or _matches(title, blacklist):
        return {"status": "blocked", "title": title, "process": process, "lines": [],
                "fingerprint": "", "summary": ""}
    lines = _uia_lines(hwnd) if use_uia else []
    if use_ocr:
        lines = (lines + _ocr_lines())[:MAX_UIA_LINES]
    raw = (title + "\n" + process + "\n" + "\n".join(lines[:20])).encode("utf-8", "ignore")
    fingerprint = hashlib.sha256(raw).hexdigest()[:16]
    summary = f"前台应用：{process}\n窗口标题：{title}\n界面文字：" + "；".join(lines[:12])
    return {"status": "ok", "title": title, "process": process, "lines": lines,
            "fingerprint": fingerprint, "summary": summary[:MAX_SUMMARY_CHARS]}
