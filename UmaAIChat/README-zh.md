# UmaMasCot

[English](README.md) | 简体中文

本项目是基于 [UmaAIChat](https://github.com/KLXLjun/UmaAIChat) 的二次开发，而 UmaAIChat 又基于 [UmaViewer](https://github.com/katboi01/UmaViewer)。在此感谢两个项目及其贡献者，没有他们的工作就没有本项目。

使用的额外库：[UniWindowController](https://github.com/kirurobo/UniWindowController)、[UnityWav](https://github.com/deadlyfingers/UnityWav)，同样感谢它们的开发者。

UmaMasCot 将《赛马娘 Pretty Derby》的 3D 模型（从你本地的游戏数据中加载）呈现为可交互的**桌面宠物**或完整的**模型查看器**，并可通过 OpenAI 兼容的大模型与马娘对话。配套的 Python（FastAPI）服务端负责提示词拼接、记忆、屏幕感知与 TTS，运行时只需一个自包含的发布目录。

### 主要功能

- **桌面宠物** —— 透明无边框、置顶、可拖动；右键菜单；自主走动/跑动并可开关散步模式；最小化到系统托盘、开机自启。
- **查看器模式** —— 全屏或固定 1280×800 窗口、模型等比缩放、更换服装与动作、截图与 GIF 录制（继承自 UmaViewer）。
- **AI 对话** —— 支持 OpenAI 兼容端点，可编辑人设与自定义设定，145 位角色默认人设，聊天记录附带 token 用量与时间小字。
- **情绪驱动动作表情** —— 由大模型标记驱动动作与表情；全量 3103 个动作 / 115 个表情资源库可搜索添加，每类最多启用 12 项。
- **记忆与感知** —— 长短期记忆、可选的屏幕感知与主动发言、隐私黑名单（默认关闭）。
- **可选 TTS** —— 集成 GPT-SoVITS，默认关闭。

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

   数据目录由 `Config.json`（发布版在 exe 旁，编辑器版为 `UmaAIChat/Config.json`）中的 `MainPath` 字段指定，默认是 DMM 的 `LocalLow\Cygames\umamusume` 路径。若使用 Steam / 新版安装或 Global 客户端，请把 `MainPath` 改为上面的实际数据目录并重启。

   > **Global / KR 用户：** 地区与工作模式的开关**不在** UmaMasCot 自己的设置页里（那些下拉框属于 UmaViewer 原版界面）。请在 `Config.json` 中设置：`Region` = `0` 表示 Global、`1` 表示日本；`WorkMode` 保持 `0`（Default）。改动需重启后生效。

3. 获取发布包，或使用 `Builds/Win64/DesktopPet/`。Python 服务端已打包在 `server/` 下（`server.exe` + `_internal`），无需单独配置服务端。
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
