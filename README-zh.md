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

### 多桌宠模式（开发中）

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
| 单桌宠语音朗读与听写（外部服务） | / |
| 单桌宠自定义 3D 模型（Win64 AssetBundle） | ✓ |

### 单桌宠扩展接口

`UmaDesktopPet.exe` 的查看器设置对应同目录的 `pet_config.json`。以下接口默认关闭，模型、语音资源及服务由用户提供。

| 配置项 | 约定 |
| --- | --- |
| `TtsEndpoint` | HTTP(S) POST 表单 `text`、`id`、`index`、`language`。返回 PCM16 WAV，单声道或双声道，8–192 kHz，最多 16 MiB。兼容现有 `/v1/gpt-sovits` 和 `/v1/vits-fast` 的完整地址。 |
| `TtsVoice`、`TtsLanguage` | 音色传给 `id`，留空取当前角色 ID。非负整数音色同时传给 `index`，其余取 0。语言默认 `1`。 |
| `AsrEndpoint` | HTTP(S) POST `audio/wav`，PCM16。返回 UTF-8 JSON `{"text":"…"}`。手动结束录音后提交，30 秒超时取消。结果追加到草稿。 |
| `CustomModelPath` | 可信本地文件，绝对路径或相对 exe 目录。Unity 2022.3 URP、Win64 独立 AssetBundle，内含一个 Prefab、网格及材质，朝向 +Z。沿用当前角色人设，留空恢复内置模型。 |

模型可选 Animator 参数包括触发器 `Click`、`Walk`、`Run`、`Idle`、与回复 `Action` / `Face` 值同名的触发器，以及播放期间为真的布尔值 `Speaking`。
