"""发布期组装：PyInstaller onedir 打包到 Builds/Win64/DesktopPet/server。"""
from __future__ import annotations

import shutil
import subprocess
import sys
from datetime import datetime
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
WORKSPACE = ROOT.parent
DIST = WORKSPACE / "UmaAIChat" / "Builds" / "Win64" / ("AgentPet" if "--agents" in sys.argv else "DesktopPet")
ENTRY = ROOT / "entry.py"
BUILD = ROOT / "build"


def main() -> None:
    DIST.mkdir(parents=True, exist_ok=True)
    # 每次输出到唯一临时目录，避免 PyInstaller 删除已有发布目录中的大量文件。
    tmp_dist = ROOT / "build" / "dist" / datetime.now().strftime("%Y%m%d_%H%M%S")
    cmd = [sys.executable, "-m", "PyInstaller", "--noconfirm", "--onedir",
           "--name", "server", "--distpath", str(tmp_dist),
           "--workpath", str(BUILD), "--specpath", str(BUILD),
           "--hidden-import", "uvicorn.lifespan.on",
           "--hidden-import", "uvicorn.protocols.http.auto",
           "--hidden-import", "uvicorn.protocols.websockets.auto",
           "--hidden-import", "win32gui", "--hidden-import", "win32process",
           "--collect-submodules", "server",
           "--add-data", f"{ROOT / 'server' / 'persona'};server/persona",
           "--add-data", f"{ROOT / 'server' / 'data'};server/data"]
    # conda 环境的 _ctypes / _lzma / pyexpat 依赖这些 DLL，PyInstaller 无法自动解析。
    conda_bin = Path(sys.prefix) / "Library" / "bin"
    for dll in ("ffi.dll", "liblzma.dll", "libexpat.dll"):
        src = conda_bin / dll
        if src.exists():
            cmd += ["--add-binary", f"{src};."]
    # sqlite3：记忆系统新增的 stdlib 依赖。PyInstaller 自动收集的 sqlite3.dll 与
    # conda 的 _sqlite3.pyd 导出不匹配，启动报「DLL load failed while importing _sqlite3」；
    # 在 copytree 后用 conda 版本强制覆盖（见下方）。
    cmd.append(str(ENTRY))
    print("[build] " + " ".join(cmd), flush=True)
    subprocess.run(cmd, cwd=str(ROOT), check=True)
    out = DIST / "server"
    shutil.copytree(tmp_dist / "server", out, dirs_exist_ok=True)
    # 用 conda 的 sqlite3.dll 覆盖 PyInstaller 自动收集的小版本，保证 _sqlite3.pyd 可加载。
    conda_sqlite = Path(sys.prefix) / "Library" / "bin" / "sqlite3.dll"
    internal = out / "_internal"
    if conda_sqlite.exists() and (internal / "sqlite3.dll").exists():
        shutil.copyfile(conda_sqlite, internal / "sqlite3.dll")
        print("[build] sqlite3.dll replaced with conda build", flush=True)
    shutil.copyfile(ROOT / "server.toml.example", out / "server.toml.example")
    target = out / "server.toml"
    if not target.exists():
        shutil.copyfile(ROOT / "server.toml.example", target)
    print(f"[build] output={out}", flush=True)


if __name__ == "__main__":
    main()
