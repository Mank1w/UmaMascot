# UmaMasCot 客户端（UmaAIChat）

[English](README.md) | 简体中文


本目录是 [UmaMasCot](../README-zh.md) 的 Unity 客户端。普通用户的环境要求、使用方法、支持范围与免责声明都在[根目录 README](../README-zh.md)。本文档说明客户端架构、构建、配置与与服务端的集成。

## 概览

| 项目 | 值 |
| --- | --- |
| 引擎 | Unity **2022.3.62f3c1**，Universal Render Pipeline |
| 脚本后端 | Mono（`scriptingBackend.Standalone = Mono`） |
| 目标平台 | Windows x64（`BuildTarget.StandaloneWindows64`） |
| 场景 | `Assets/Scenes/Version2.unity`（`EditorBuildSettings.asset` 中唯一启用的场景） |
| 运行时入口 | `Assets/DesktopPet/PetRuntime.cs`，通过 `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]` 注入 |
| 模式 | 同一 exe 内的桌宠与查看器两种模式 |
| 窗口集成 | `Assets/Kirurobo/UniWindowController`、Win32 互操作、系统托盘 |
| 运行时配置 | exe 旁的 `Config.json` 与 `pet_config.json`（编辑器内为项目根目录） |
| 服务端 | 本地 Python FastAPI 进程，通常由客户端启动和收尾 |

场景启动后，`PetRuntime` 会创建持久的 `[DesktopPet]` 对象、隐藏旧 UmaViewer UI、创建自定义 UI、初始化服务端进程与托盘图标，并加载配置的角色。旧场景仍负责资源加载、相机与底层 UmaViewer 构建器。

## 运行时架构

### 模式与角色加载

- **桌宠模式：** 角色有 Q 版（`mini`）资源时加载 Q 版模型。145 位角色中有 138 位带 Q 版资源，其余 7 位卫星角色在桌宠模式下回退使用正常体型。桌宠窗口透明、无边框、置顶且可拖动。
- **查看器模式：** 加载正常体型，显示自定义入口条、聊天面板、服装条、角色切换与设置页。窗口固定为 1280×800 或全屏。
- `PetMode` 切换会调整窗口尺寸和位置、切换角色资源，并恢复对应的相机设置。启动模式由 `pet_config.json` 的 `StartInPetMode` 决定。
- `PetViewerInteraction` 只处理查看器输入：左键拖动旋转模型，滚轮在 `ViewerZoomMin`/`ViewerZoomMax` 内缩放，单击模型播放互动动作。
- `PetOverlayLayout` 按当前屏幕工作区计算气泡、菜单与聊天面板所需的扩窗矩形，`PetRuntime` 再把它应用到 Win32 窗口。覆盖层扩窗不会改变角色在屏幕上的视觉大小。

### 旧版查看器代码

原始 UmaViewer 场景和脚本仍保留在 `Assets/Scripts/` 下，自定义 UI 由运行时创建。`PetRuntime.HideLegacyUI()` 会禁用场景中的 `Canvas` 组件并隐藏 `Ground` 对象，因此上游菜单不会显示。

维护时需要注意：

- 资源数据库、`UmaAssetManager` 与 `UmaViewerBuilder` 仍用于加载模型。
- 依赖旧 UI 的上游功能（截图、GIF 录制、PMX/模型导出、Live 音频/歌词、Live 场景）无法从当前界面访问。
- 不要假设旧菜单在构建后的程序中仍然可用。

### 源码索引

| 文件 | 职责                                                          |
| --- |-------------------------------------------------------------|
| `Assets/DesktopPet/PetRuntime.cs` | 运行时注入、模式切换、角色加载、窗口/相机布局、对话提交、覆盖层、服务端生命周期、托盘回调与 `PetLog`     |
| `Assets/DesktopPet/PetUI.cs` | 动态创建气泡、聊天、右键菜单、查看器入口条、角色面板、设置页、服装条与 Toast                   |
| `Assets/DesktopPet/PetCharaCatalog.cs` | 构建 145 位角色目录、白名单过滤、服装发现与校验、默认服装                             |
| `Assets/DesktopPet/PetCharaNames.cs` | 主流译名、别名、日文名与可育成/卫星分组的权威表                                    |
| `Assets/DesktopPet/PetChatService.cs` | `IChatService`、本地桩与 `RemoteChatService` HTTP 实现及契约注释        |
| `Assets/DesktopPet/PetChatHistory.cs` | 本机 JSONL 显示历史、时间与 token 字段                                  |
| `Assets/DesktopPet/PetModelPerformance.cs` | 把服务端返回的动作/表情资源键应用到正常或 Q 版模型，结束后恢复 idle                      |
| `Assets/DesktopPet/PetSettingsService.cs` | 设置、记忆、感知、动作与对话端点的 HTTP 协程封装及配置数据类                           |
| `Assets/DesktopPet/PetServerProcess.cs` | 健康检查、服务端定位、启动/复用与优雅收尾                                       |
| `Assets/DesktopPet/PetLocalHttp.cs` | 使用 `HttpWebRequest` 且 `Proxy = null` 的本地回环 HTTP 封装（见下方代理说明） |
| `Assets/DesktopPet/PetConfig.cs` | 读写 `pet_config.json`                                        |
| `Assets/DesktopPet/PetWindowStyle.cs` | Win32 窗口样式、固定尺寸查看器、任务栏状态、主窗口显示/隐藏                           |
| `Assets/DesktopPet/PetTrayIcon.cs` | 隐藏的顶层托盘窗口、从 exe 提取图标、左/右键事件                                 |
| `Assets/DesktopPet/PetAutoStart.cs` | HKCU Run 注册表项读写                                             |
| `Assets/DesktopPet/PetOverlayLayout.cs` | 基于工作区的定位与扩窗计算                                               |
| `Assets/DesktopPet/PetTheme.cs` | 配色、程序化圆角 Sprite、中文字体与控件工厂                                   |
| `Assets/DesktopPet/PetTextScrollArea.cs` | 多行输入内容测高、滚动条显隐与滚轮转发                                         |
| `Assets/DesktopPet/PetScrollInputField.cs` | 可滚动多行输入框的 `InputField` 子类                                   |
| `Assets/DesktopPet/PetViewerInteraction.cs` | 查看器旋转、缩放与点击互动                                               |
| `Assets/DesktopPet/PetDualPrototype.cs`、`PetDualActor.cs`、`PetDualRegion.cs`、`PetDualProbe.cs` | 实验性 P0 双桌宠构建                                                |
| `Assets/DesktopPet/Editor/PetBuild.cs` | `DesktopPet/Build Win64` 与 `DesktopPet/Build Dual Pet P0`   |
| `Assets/DesktopPet/Editor/PetDiagnostics.cs` | 只读导出角色资源、角色目录与动作表情目录                                        |
| `Assets/DesktopPet/Editor/Pet*Probe.cs` | UI、滚动、历史、对话时间与布局回归探针                                        |
| `Assets/Scripts/...` | 上游 UmaViewer 内核与随附库                                         |
| `UmaAIChat_legacy/` | 上游 UmaAIChat 实现                                             |

### Windows 集成与本地 HTTP

- `PetWindowStyle` 会同时移除桌宠与固定尺寸查看器的 `WS_THICKFRAME` / `WS_MAXIMIZEBOX`，桌宠模式设置 `WS_EX_TOOLWINDOW`（不占任务栏），查看器模式再恢复任务栏显示。该类还缓存主窗口句柄，供托盘最小化时显示/隐藏窗口。
- `PetTrayIcon` 在主窗口所属的线程上创建隐藏的顶层消息窗口（owner 为主窗口），注册从 `UmaDesktopPet.exe` 提取的托盘图标，并通过加锁队列把左/右键事件交给 `PetRuntime.Update`。
- `PetAutoStart` 读写 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\UmaDesktopPet`。注册表是状态权威，`pet_config.json` 中的 `AutoStartEnabled` 只是镜像。
- 所有本地 HTTP 请求都走 `PetLocalHttp`。它使用 `HttpWebRequest` 并显式设置 `Proxy = null`，避免系统代理把 `127.0.0.1` 的请求转发出去。不要为本地回环请求重新引入 `UnityWebRequest`；开启系统代理时，这曾导致启动健康检查回归。
- 客户端日志经 `PetLog` 写到 exe 旁的 `pet_runtime.log`。

### 服务端进程生命周期

- `PetServerProcess.Ensure()` 在 Unity 编辑器中跳过。在构建后的程序中，它先请求 `GET /v1/health`；如果已有匹配的健康服务端就直接复用，否则启动服务端并按 30 次 × 0.35 秒轮询健康检查。
- **发布形态：** exe 旁存在 `server\server.exe` 时，以 `--config server.toml`、工作目录 `server\` 运行它，忽略 `pet_config.json` 中的开发字段。
- **开发形态：** 没有打包的 `server\server.exe` 时，使用 `ServerExecutable`、`ServerArgs` 与 `ServerWorkDir`。仓库中的 `ServerExecutable` 留空，需要填本机 Python 解释器路径，或自行手动启动服务端。
- `PerceptionEnabled` 为 false 时，客户端会给子进程设置环境变量 `UMA_PET_DISABLE_PERCEPTION=1`。服务端看到该变量后，会在启动采集线程前关闭旧配置中的感知开启状态。
- `PetServerProcess.Shutdown()` 由 `PetRuntime.OnApplicationQuit()` 调用：发送 `POST /v1/shutdown`，最多等三秒，再结束**由本客户端启动**的进程。复用的、原本已在运行的服务端不会被关闭。
- HTTP 基础地址由 `ChatEndpoint` 截取 `/v1/` 之前的部分得到，例如 `http://127.0.0.1:32679/v1/chat` 对应 `http://127.0.0.1:32679`。

## 构建

### 前置条件

- 安装 Unity Hub 与 **Unity 2022.3.62f3c1**，并包含 Windows Build Support。本项目使用 Mono，不需要 IL2CPP 模块。
- 完整的仓库检出：客户端会按相对位置解析路径，角色名册在 `PetCharaNames.cs` 中。
- 编译和构建不需要游戏数据，运行时才需要。
- 只有构建或运行服务端才需要 Python 3.11 环境，构建客户端本身不需要。

### 在编辑器中打开和试运行

1. 用 Unity 打开 `UmaAIChat/`。
2. 打开 `Assets/Scenes/Version2`。
3. 点 Play。

编辑器会跳过透明窗口集成，也**不会自动启动服务端**。如果要在 Play 模式下测试对话，请手动启动服务端，并让 `ChatEndpoint` 指向它。透明效果、托盘、开机启动和服务端进程管理需要在构建后的 Windows 程序中测试。

### 构建命令

Unity 菜单：**DesktopPet → Build Win64**。

命令行：

```powershell
& "<Unity 编辑器路径>\Unity.exe" -quit -batchmode `
  -projectPath "<仓库路径>\UmaAIChat" `
  -executeMethod DesktopPet.Editor.PetBuild.BuildWin64 `
  -logFile "<日志路径>\client-build.log"
```

产物：

- `UmaAIChat/Builds/Win64/DesktopPet/UmaDesktopPet.exe`
- 构建脚本会把项目根目录的 `Config.json` 与 `pet_config.json` 复制到 exe 旁。
- 构建脚本**不会**构建或复制 Python 服务端。请用 `UmaAIChatServerPy/scripts/build_server.py` 生成 `server\server.exe` 与 `server\_internal` 并放到客户端旁。

一个完整可运行的目录需要客户端、`_Data` 目录、两份 JSON 配置和 `server` 目录。`Builds/` 不纳入版本控制。

### 双桌宠原型

`DesktopPet → Build Dual Pet P0`（或 `DesktopPet.Editor.PetBuild.BuildDualPet`）会带 `PET_DUAL_P0` 宏构建 `Builds/Win64/DualPet/UmaDualPet.exe`。这是使用本地桩的实验性双角色原型，不是标准的 `BuildWin64` 产物，也不在面向用户的文档范围内。它带有 `-dualProbe` 与 `-dualInteractiveProbe` 命令行自检；扩展前请先阅读 `PetDualPrototype.cs` 与 `PetDualProbe.cs`。

### 打包检查清单

1. 用 `BuildWin64` 构建客户端。
2. 把服务端构建到 `UmaAIChat/Builds/Win64/DesktopPet/server`。
3. Python 服务端代码有改动时，必须替换 `server\server.exe`。服务端的 `PYZ` 内嵌在可执行文件中，只更新 `_internal` 不会让代码改动生效。
4. 检查 `Config.json`，不要包含开发者个人的 `MainPath`。
5. 检查 `server\server.toml`，不要带出 API 密钥。建议只附带模板，让用户在设置页填写凭据。
6. 保留随附第三方组件的许可证文件。

## 配置

### `Config.json`

编辑器从项目根目录读取 `Config.json`；构建后的程序从 exe 同目录读取。

| 字段 | 含义 |
| --- | --- |
| `MainPath` | 游戏数据目录的绝对路径，该目录应包含 `meta`、`master\master.mdb` 与 `dat` |
| `Region` | `0` = Global，`1` = Japan；客户端枚举只有这两个值 |
| `WorkMode` | 必须保持 `0`（Default）；本分支不支持其他工作模式 |
| `RegionDetectionPassed` | 为 `true` 时跳过启动时的地区检测提示；请先设好正确的 `Region` |
| `DownloadMissingResources` | 保持 `false`，避免写入/下载到游戏数据目录 |
| 数据库密钥字段 | SQLite3MC 读取器使用的内置解密密钥，不要修改 |

在 Windows 的 Default 模式下，启动时优先使用已有的 `MainPath`。路径无效时，客户端会依次探测本机缓存、DMM 安装记录、Steam 库和常见安装目录。自动探测失败会直接打开路径设置。查看器中的「设置 → 游戏资源路径」也可以修改路径，保存后重启生效。

游戏数据只读。数据库层先尝试明文 `meta`，失败后再通过 `Sqlite3MC` 读取加密数据库；`DownloadMissingResources` 为 false 时不会向游戏目录写入任何文件。

### `pet_config.json`

| 分组 | 键与作用 |
| --- | --- |
| 启动与角色 | `StartInPetMode`、`CharaId`、`CharacterName` |
| 窗口与覆盖层 | `PetWindowWidth/Height`、`PetExpandedWidth/Height`、`PetOverlayGap`、边距、`MenuOverlay*`、`BubbleOverlay*`、`ChatOverlay*`、`Topmost`、`TransparentMode`（`Alpha` 或 `ColorKey`） |
| 查看器 | `ViewerWindowWidth/Height`、`ViewerReferenceWidth/Height`（1280/800）、`ViewerFullscreen`、`ViewerCameraX`、缩放上下限与速度、朝向设置、`CharaScrollSensitivity`、`SettingsScrollSensitivity` |
| 相机 | `CameraMiniY/Z`、`CameraNormalY/Z`、`CameraFov`、`ViewerFaceY` |
| 对话 | `ChatEndpoint`、`EnableRemoteChat`、`ChatTimeoutSeconds`、`ChatEmotionCsv`；`EnableRemoteChat=false` 可回退本地桩 |
| 服务端进程 | `ServerExecutable`、`ServerArgs`、`ServerWorkDir`；存在打包的 `server\server.exe` 时忽略 |
| 气泡与主动发言 | `BubbleDelaySeconds`、气泡最短/最长停留时间与间隔、`ProactiveLines`、`StubReplies` |
| 互动 | `ClickActionSeconds`、`ClickActionKeywords`、`PerformanceActionSeconds`、`PerformanceFaceSeconds` |
| 散步 | `WanderEnabled`、`WanderMoveWindow`、间隔、跑步概率、走/跑速度、最大距离、屏幕边距、侧面朝向与动作资源列表 |
| 感知/自启 | `PerceptionEnabled`、`AutoStartEnabled`（镜像注册表状态） |
| 界面文案 | `ViewerEntryNames` 等菜单文案设置 |
| 服装 | `CurrentCostumeId`、`CharaCostumes`（各角色服装选择） |

界面上的修改会写回 `pet_config.json`。窗口、相机与服务端相关的大部分值在启动时读取，手动编辑后请退出并重新启动。散步、屏幕感知与开机启动的菜单开关也会持久化到这里。

### 与服务端的连接

默认本地端点是 `http://127.0.0.1:32679/v1/chat`，端口必须与 `server\server.toml` 中的 `port` 一致。客户端通过 `GET /v1/health` 判断服务端是否可用，再决定复用还是启动；健康检查响应需要标识 Python 服务。全部端点与请求格式见[服务端 README](../UmaAIChatServerPy/README-zh.md)。

## 功能实现说明

- **对话：** `EnableRemoteChat` 为 true 时 `PetRuntime` 使用 `RemoteChatService`，否则使用 `StubChatService`。远程表单字段为 `prompt`、`emotion`、`language`、`chara`。服务端返回 `Message`、`Emotion`、`Translate`、动作/表情名称与资源键、token 统计以及可选的结构化错误。
- **历史：** `PetChatHistory` 以 JSONL 保存显示历史，位置是 `%LOCALAPPDATA%\UmaAIChat\chat-history.jsonl`（编辑器内为 `chat-history-dev.jsonl`）。历史启动时载入用于显示，不会在重启后重新发送给服务端。
- **人设：** 145 位角色的默认人设正文与全局自定义项由服务端管理。客户端在请求人设与对话时带上当前角色，供服务端解析默认设定。多行人设输入框使用自定义可滚动 `InputField`。
- **动作与表情：** 服务端返回所选动作/表情的目录资源键；`PetModelPerformance` 解析正常与 Q 版资源，并在配置的停留时间后恢复 idle。
- **记忆与感知：** UI 通过 `PetSettingsService` 读写服务端设置。屏幕感知开关会串行提交并与服务端确认；开关变化后客户端会丢弃旧的主动发言结果。`UMA_PET_DISABLE_PERCEPTION` 见上文。
- **托盘与自启：** 托盘图标从当前 exe 提取；任务栏和托盘使用随附的应用图标。开机启动只写入当前用户的 Run 项。
- **散步：** 开启后，运行时会周期性播放行走或奔跑循环、移动透明窗口，移动时模型转为侧面，结束后恢复 idle 与正面朝向。覆盖层打开、拖动或加载中会让位。
- **缺失功能：** 客户端没有 TTS 播放代码；设置中的自定义 3D 模型只是占位；多桌宠只有上述 P0 原型。

## 验证与诊断

| 工具 | 命令或输出 |
| --- | --- |
| 运行日志 | exe 旁的 `pet_runtime.log`（编辑器内为项目根目录） |
| 构建 | `-executeMethod DesktopPet.Editor.PetBuild.BuildWin64` |
| 仅编译检查 | `Unity.exe -quit -batchmode -projectPath "<仓库路径>\UmaAIChat" -logFile "<日志>"` |
| 角色资源盘点 | `DesktopPet/Dump Character Assets` 或 `DesktopPet.Editor.PetDiagnostics.DumpCharacterAssets` |
| 角色目录盘点 | `DesktopPet/Dump Chara Catalog` 或 `DesktopPet.Editor.PetDiagnostics.DumpCharaCatalog` |
| 动作表情盘点 | `DesktopPet/Dump Performance Catalog` 或 `DesktopPet.Editor.PetDiagnostics.DumpPerformanceCatalog` |
| UI 布局回归 | `-executeMethod DesktopPet.Editor.PetUiLayoutProbe.RunRegression` |
| 人设输入框滚动测试 | `-executeMethod DesktopPet.Editor.PetUiScrollProbe.Run` |
| 对话时间格式测试 | `-executeMethod DesktopPet.Editor.PetChatTimeProbe.Run` |
| 历史记录测试 | `-executeMethod DesktopPet.Editor.PetHistoryProbe.Run` |
| UI 接口测试 | `-executeMethod DesktopPet.Editor.PetUiProbe.Probe` |

盘点结果写入被版本控制忽略的 `UmaViewer_docs/verification/`；全新克隆中该目录可能不存在，遇到路径错误时请先创建。构建产物与验证日志同样不纳入发布仓库。

## 第三方组件与许可证

客户端包含或随附 UmaViewer 及多个库。它们各自的许可证文件为准，例如 `Assets/Kirurobo/UniWindowController/LICENSE.md`、`Assets/Plugins/Lame-For-Unity/LICENSE`、`Assets/Scripts/uGIF/LICENSE.txt`。部分随附库的许可证文件位于各自代码目录旁，再分发前请逐一检查。游戏衍生图片与角色翻译文本仍受[根目录免责声明](../README-zh.md#免责声明)所述权利人约束。
