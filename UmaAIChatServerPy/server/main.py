"""Python 服务端入口：conda activate backend 后 python server/main.py。"""
from __future__ import annotations

import argparse
import os
import sys
from pathlib import Path

ROOT = (Path(sys.executable).resolve().parent if getattr(sys, "frozen", False)
        else Path(__file__).resolve().parent.parent)
if str(ROOT) not in sys.path:
    sys.path.insert(0, str(ROOT))

import uvicorn  # noqa: E402

from server.app import create_app  # noqa: E402
from server.catalog import PerformanceCatalog  # noqa: E402
from server.config import ConfigStore  # noqa: E402
from server.prompt import PromptBuilder  # noqa: E402
from server.persona_library import PersonaLibrary  # noqa: E402
from server.llm import LLMManager  # noqa: E402
from server.memory import MemoryService  # noqa: E402
from server.perception.trigger import PendingProactive, PerceptionLoop  # noqa: E402
from server.tts import TTSManager  # noqa: E402


def main() -> None:
    parser = argparse.ArgumentParser(description="UmaAIChat Python 服务端")
    parser.add_argument("--config", default=str(ROOT / "server.toml"))
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=0)
    parser.add_argument("--work-dir", default=str(ROOT))
    parser.add_argument("--agents", action="store_true", help="启动独立的双档案会话服务")
    args = parser.parse_args()
    if args.agents and args.host != "127.0.0.1":
        parser.error("--agents 仅支持本机回环地址")

    store = ConfigStore(Path(args.config))
    # 桌宠本地开关关闭时，在启动采集线程之前消除旧配置的开启状态。
    if not args.agents and os.environ.get("UMA_PET_DISABLE_PERCEPTION") == "1" and store.perception().get("enabled"):
        store.update_perception({"enabled": False})
    catalog = PerformanceCatalog(store)
    library = PersonaLibrary()
    prompts = PromptBuilder(store, catalog, library)
    llm = LLMManager(store, catalog, prompts)
    if args.agents:
        from server.agents import create_agent_app
        app = create_agent_app(store, llm, catalog, library)
        port = args.port or 32680
    else:
        memory = MemoryService(store, prompts, llm, library)
        llm.memory = memory
        tts = TTSManager(store, Path(args.work_dir))
        pending = PendingProactive(int(store.perception().get("proactive_ttl", 300)))
        loop = PerceptionLoop(store, llm, pending, memory=memory)
        app = create_app(store, llm, tts, loop, pending, catalog, prompts, memory=memory)

        port = args.port or int(store.get().get("port", 32679))
    app.state.actual_port = port
    config = uvicorn.Config(app, host=args.host, port=port, log_level="info",
                            access_log=False)
    server = uvicorn.Server(config)
    app.state.server = server
    print(f"[server] {args.host}:{port} config={args.config}", flush=True)
    server.run()


if __name__ == "__main__":
    main()
