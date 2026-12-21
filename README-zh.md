# UmaMasCot

[English](README.md) | 简体中文

本项目是基于 [UmaAIChat](https://github.com/KLXLjun/UmaAIChat) 的二次开发，而 UmaAIChat 又基于 [UmaViewer](https://github.com/katboi01/UmaViewer)。在此感谢两个项目及其贡献者。

使用的额外库：[UniWindowController](https://github.com/kirurobo/UniWindowController)、[UnityWav](https://github.com/deadlyfingers/UnityWav)，同样感谢它们的开发者。

UmaMasCot 将《赛马娘 Pretty Derby》的 3D 模型（从你本地的游戏数据中加载）呈现为可交互的**桌面宠物**或完整的**模型查看器**，并可通过 OpenAI 兼容的大模型与马娘对话。

### 主要功能

- **桌面宠物** —— 透明无边框、置顶、可拖动；右键菜单；自主走动/跑动并可开关散步模式；最小化到系统托盘、开机自启。
- **记忆与感知** —— 长短期记忆、可选的屏幕感知与主动发言、隐私黑名单。

### 要求/安装方法（普通用户）

1. 安装你所在地区的 **Uma Musume: Pretty Derby** 版本，并在游戏设置中用 **Download All** 下载**全部**游戏数据。内置的 UmaViewer 支持：

   | 版本 | 支持情况 |
   | ---- | -------- |
   | JP（DMM） | ✓ |
   | JP（Steam） | ✓ |
   | KR | ✓ |
   | Global（英文版） | ✓ |

2. 根据版本与安装方式的不同，游戏数据可能位于**不同位置**：

   - **DMM / Steam 旧版安装：** `C:\Users\<你的用户名>\AppData\LocalLow\Cygames\umamusume(?)\`
   - **DMM / Steam 新版安装：** `...\<Umamusume 安装目录>\Umamusume_Data\Persistent(?)\`

   无论哪种情况，目标目录都应包含：

   ```text
   <数据目录>\
   ├── meta
   ├── master\
   │   └── master.mdb
   └── dat\
       ├── 2A\...
       ├── 2B\...
       └── ...\...
   ```

   Windows 版优先使用 `Config.json` 中的 `MainPath`。路径失效时，程序会检查当前用户的 LocalLow 缓存、DMM 安装记录、Steam 游戏库和常见安装目录。找到可加载的资源后会自动保存路径。若未找到，请在启动时选择游戏安装目录或数据目录，点击「保存并继续」。

   也可以在「查看器 → 设置 → 游戏资源路径」中粘贴路径、选择文件夹或重新查找。运行中修改的路径在下次启动时生效。

   > **Global / KR 用户：** 地区与工作模式的开关**不在** UmaMasCot 自己的设置页里（那些下拉框属于 UmaViewer 原版界面）。请在 `Config.json` 中设置：`Region` = `0` 表示 Global、`1` 表示日本；`WorkMode` 保持 `0`（Default）。改动需重启后生效。

3. 获取发布包，[UmaAIChat_DesktopPet_Release.zip](https://github.com/Mank1w/UmaMascot/releases)
4. 运行 `UmaDesktopPet.exe`。右键桌宠打开菜单，从菜单切换到查看器模式。
5. 打开「设置 → LLM」，填入 API 地址 / 密钥 / 模型名即可开始对话。配置保存在服务端旁的 `server.toml` 中。

### 开发者/贡献者

1. [Unity Hub](https://unity3d.com/get-unity/download) 并安装 **Unity 2022.3.62f3c1**（见 `UmaAIChat/ProjectSettings/ProjectVersion.txt`），较新的 2022.3.x 版本也可。
2. 将 `UmaAIChat/` 作为 Unity 项目打开，打开 `Assets/Scenes/Version2` 场景并点击 Play。
   - 注意：如果控制台有报错，可能需要安装 [JSON .NET For Unity](https://assetstore.unity.com/packages/tools/input-management/json-net-for-unity-11347)。
3. Python 服务端位于 `UmaAIChatServerPy/`（conda 环境 `backend`）：`pip install -r requirements.txt`，将 `server.toml.example` 复制为 `server.toml` 并填入密钥，然后运行 `python entry.py`（或使用打包好的 `server.exe`）。
4. 构建脚本在 `UmaAIChatServerPy/scripts/`：`build_server.py`（PyInstaller onedir → `UmaAIChat/Builds/Win64/DesktopPet/server`），以及人设库与动作表情库的生成脚本。
   - `init_server_config.py` 从密钥文件生成机密的 `server.toml`。用 `--key-file PATH` 指定你自己的密钥文件；仓库内不含任何密钥文件。
5. **本机服务端路径配置：** 发布版始终使用内置的 `server/server.exe`，忽略这几项。不带内置服务端的开发版则由 `pet_config.json` 提供：`ServerExecutable`（已留空——填**你自己**的 Python 解释器路径）、`ServerWorkDir`（`../UmaAIChatServerPy`，相对程序数据目录的上级，编辑器下即项目目录）、`ServerArgs`（`server/main.py --config server.toml`，相对工作目录）。这些均不含硬编码的本机解释器路径。

> **目录名：** 项目名为 **UmaMasCot**（最外层文件夹，此前为 `UmaAIChat`）。跨目录的脚本与工具都基于自身位置解析相对路径，因此最外层文件夹可自由改名，真正需要保持不变的只有内层目录名（`UmaAIChat`、`UmaAIChatServerPy`）。

### 双角色私聊与记忆隔离（P1 独立构建）

1. 在 Unity 中执行 `DesktopPet / Build Agents P1`，或调用 `DesktopPet.Editor.PetBuild.BuildAgents`。在 `UmaAIChatServerPy` 下执行 `python scripts/build_server.py --agents`。两者都输出到 `UmaAIChat/Builds/Win64/AgentPet/`，单宠和 P0 沿用原来的入口。
2. 在该目录的 `server/server.toml` 中配置 `[chat]` 的 `api_url`、`model` 和 `api_key`，再运行 `UmaAgentPet.exe`。程序会自动启动本机服务。也可在服务端源码目录手动运行 `python entry.py --agents`，默认使用 `127.0.0.1:32680`。P1 不启动屏幕感知、主动搭话或角色间对话。
3. 在 `pet_config.json` 中用 `CharaId` 和 `AgentSecondCharaId` 选择两位角色。第二项缺省或为 0 时自动选择另一位有 Q 版模型的角色。两项可填同一角色 ID。档案按位置 A/B 和角色 ID 保存，换回原组合可找回原档案。
4. 单击角色打开私聊，点击顶部 A/B 可随时切换。两边可同时等待回复，草稿、未读和历史独立。右键移出，再从另一位的菜单恢复，会保留聊天记录、长期记忆和人设。恢复或重启后使用新的短期上下文。保存人设或清空短期上下文也只影响当前档案。
5. “记忆”页默认写入当前档案。共享需要再次确认，其他档案也可查看或删除共享项。每个档案的私有记忆和整个共享区各有 99 条额度。可在服务端 `[memory]` 中设置 `auto_chat = true` 并重启，启用由模型筛选私聊内容的自动提取。自动提取只写入来源档案，默认关闭。

档案标识及聊天记录保存在 `%LOCALAPPDATA%\UmaAIChat\agents\`。P1 记忆与人设保存在同级的 `agents-v1-memory.sqlite3`，源码服务对应 `agents-v1-memory-dev.sqlite3`。首次注册时只读旧库，每个角色的旧记忆只分给该角色的第一个档案，旧共享项只导入一次。未标记角色的旧聊天记录保留在单宠版。P1 配置文件中的自定义人设仅用于首个主档案。隔离用于防止会话串写，文件仍由当前 Windows 用户以明文保存。

在 `UmaAIChatServerPy` 下执行 `python -m unittest discover -s tests -t .`。两端打包完成且本机游戏资源可用后，执行 `python scripts/probe_agents.py` 验证同角色双档案、逆序回复、草稿、未读、私有记忆、人设和移出恢复。自检使用临时数据、端口 32681 和本地模拟模型。

### 仓库结构

| 路径 | 用途 |
| ---- | ---- |
| `UmaAIChat/` | Unity 客户端（基于 UmaViewer）与 Windows 发布程序 |
| `UmaAIChatServerPy/` | Python FastAPI 服务端与构建脚本 |
| `AGENTS.md` | 详细的项目交接说明（中文） |

### 功能状态

| ✓ - 完全可用 | / - 不完全可用 | x - 不可用 |
| ------------ | ------------ | --------- |

| 功能 | 可用程度 |
| ---- | -------- |
| 查看角色模型 / 动作 / Q 版模型 | ✓ |
| 角色间更换服装与动作 | ✓ |
| 桌面宠物（透明窗口、托盘、自启、自主走动） | ✓ |
| 接入 OpenAI 兼容大模型的 AI 对话 | ✓ |
| 可自定义的提示词 / 人设 / 角色默认人设 | ✓ |
| 识别情绪并驱动动作与表情 | ✓ |
| 可自定义动作与表情（全量资源库搜索） | ✓ |
| 记忆、屏幕感知与主动发言 | ✓ |
| 更好的界面布局与交互 | ✓ |
| 支持更多马娘 | / |
| GPT-SoVITS 语音合成 | / |
