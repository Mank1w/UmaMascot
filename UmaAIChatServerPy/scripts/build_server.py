"""发布期组装：PyInstaller onedir 打包到 Builds/Win64/DesktopPet/server。"""
from __future__ import annotations

import shutil
import subprocess
import sys
from datetime import datetime
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
WORKSPACE = ROOT.parent
DIST = WORKSPACE / "UmaAIChat" / "Builds" / "Win64" / "DesktopPet"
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
    cmd.append(str(ENTRY))
    print("[build] " + " ".join(cmd), flush=True)
    subprocess.run(cmd, cwd=str(ROOT), check=True)
    out = DIST / "server"
    shutil.copytree(tmp_dist / "server", out, dirs_exist_ok=True)
    shutil.copyfile(ROOT / "server.toml.example", out / "server.toml.example")
    target = out / "server.toml"
    if not target.exists():
        shutil.copyfile(ROOT / "server.toml.example", target)
    print(f"[build] output={out}", flush=True)


if __name__ == "__main__":
    main()
