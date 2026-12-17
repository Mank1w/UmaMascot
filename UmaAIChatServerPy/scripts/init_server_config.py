"""从 效果演示/api_key.md 读取密钥并生成本机 server.toml。

用法：python scripts/init_server_config.py [--key-file PATH] [--target PATH]
不在任何输出中打印密钥内容。
"""
from __future__ import annotations

import argparse
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
if str(ROOT) not in sys.path:
    sys.path.insert(0, str(ROOT))

from server.config import generate_from_template  # noqa: E402


def read_key(path: Path) -> str:
    if not path.exists():
        return ""
    for line in path.read_text(encoding="utf-8", errors="ignore").splitlines():
        line = line.strip()
        if line.startswith("sk-"):
            return line
    return ""


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--key-file", default="",
                        help="本机密钥文件路径；不入库，留空则 api_key 为空")
    parser.add_argument("--target", default=str(ROOT / "server.toml"))
    parser.add_argument("--root", default=str(ROOT))
    args = parser.parse_args()
    key = read_key(Path(args.key_file)) if args.key_file else ""
    target = generate_from_template(Path(args.root), Path(args.target), key)
    print(f"[init] config={target} api_key={'loaded' if key else 'empty'}")


if __name__ == "__main__":
    main()
