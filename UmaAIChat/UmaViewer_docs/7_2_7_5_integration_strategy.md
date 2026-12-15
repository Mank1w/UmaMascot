# 7.2 屏幕感知与双向对话 + 7.5 客户端与服务端整合 · 合并实施策略（评审通过稿）

| 项    | 值                                                                                                          |
| ---- | ---------------------------------------------------------------------------------------------------------- |
| 文档状态 | **评审通过且已实施**（D1–D8 于 2026-12-05 确认，S1–S4 同日交付）；实施结果以 `7_2_7_5_integration_implementation.md` 为准；后续提示词拼接、自定义设定与动作表情见 `7_2_prompt_performance_implementation.md` |
| 适用范围 | `D:\UmaAIChat\UmaAIChat`（Unity 客户端）、`D:\UmaAIChat\UmaAIChatServerPy`（Python 服务端）、`D:\UmaAIChat\UmaAIChatServer`（Go 冻结对照）、`Builds\Win64\DesktopPet`（发布产物） |
| 对应条目 | `D:\UmaAIChat\AGENTS.md` §7.2、§7.5；边界涉及 §7.3、§7.4                                                          |
| 日期   | 2026-12-05                                                                                                 |
| 事实依据 | 逐项核对 Go 服务端 1,148 行源码、`Assets\DesktopPet\` 全部脚本、`pet_config.json`、构建产物目录与本机 Python 环境；标注「待实测」者为实施期验证项      |

---

## 0. 结论

两项合并为一次交付，采用**单一 Python 服务端 + 客户端最小接入 + 运行时进程托管**路线：

1. 服务端由 Go 1.23 + Echo 整体替换为 **Python（FastAPI + uvicorn）**，**完整保留 `/v1/*` 契约与端口 32679**，并新增屏幕感知、主动发言轮询与健康检查端点。Go 仓库冻结归档为契约参考，不删除、不改动。
2. 屏幕感知放在服务端侧实现（Win32 截图 / 可访问性文本 / OCR），不进 Unity；Unity 仅通过 HTTP 拉取主动发言，避免引入新的原生 DLL 与渲染链路改动。
3. 整合采用 **Unity exe 启动时拉起 Python 后台进程、退出时统一收尾**；对外仍是原来的单 exe 双击启动、单分发包，严格意义的「单一进程」不做（见 §2.3）。
4. 客户端改动限于：`PetChatService.cs` 落地真实 HTTP 实现、`BubbleLoop` 由随机台词改为轮询拉取、新增一个进程托管脚本、查看器入口条收缩并新增设置子页面、少量配置字段；不改 `Version2.unity`、`Config.json`、现有内核源码。
5. 查看器模式对外只保留 **切换模型 / 设置 / 返回桌宠** 三个入口；记忆系统、自定义人设、自定义模型，以及新增的「自定义 LLM」「禁止读取的应用」统一收进设置子页面。详见 §4.7。

三条原则沿用 §7.1 的既定口径：**优先复用既有资产、新增代码与现有内核物理隔离、以构建产物为唯一验收对象**。

### 0.1 为什么服务端可以用 Python（且建议整体替换）

| 维度           | 结论                                                                                                                                                                 |
| ------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| 契约兼容         | 现有 `/v1/*` 为普通表单 + JSON + wav 二进制，无 Go 特有协议；Python 可 1:1 复刻，客户端注释中登记的契约不必改                                                                                         |
| 现有逻辑规模       | Go 服务端共 1,148 行，核心为三套 OpenAI 兼容客户端、一个 FIFO 队列、一个 token 栈、两处 HTTP 转发与进程拉起；无高并发/长连接/内存敏感逻辑，Python 复刻成本低                                                              |
| 感知生态         | Windows 截屏（`mss` / `Pillow.ImageGrab`）、活动窗口与 UIA 可访问性（`pywin32` / `uiautomation`）、轻量 OCR（`rapidocr-onnxruntime`）在 Python 下均为成熟库；Go 侧同类能力需 CGO、COM 绑定或外部 exe，成本显著更高 |
| 已有 Python 依赖 | Go 服务端本就通过 `runtime/python.exe` 拉起 GPT-SoVITS 的 `api_v2.py`；分发包中出现 Python 运行时不是新增负担                                                                                |
| 运行环境         | 指定 conda 环境 `backend`（`E:\Software\Anaconda3\envs\backend\python.exe`，Python 3.11.18），已满足 Web/LLM/图像大部分依赖；实测缺 5 项，补装即可（§3.1）                                              |
| 打包           | PyInstaller onedir 或嵌入式 Python + 依赖目录即可做到用户无 Python 环境运行                                                                                                           |

---

## 1. 范围界定

### 1.1 P0 交付

| 编号   | 能力              | 验收口径                                                                             |
| ---- | --------------- | -------------------------------------------------------------------------------- |
| P0-1 | Python 服务端替代 Go | 现有 5 组 `/v1/*` 路由行为一致；`POST /v1/chat` 返回 `Message/Emotion/Translate`，情绪分类与翻译链路可用 |
| P0-2 | 被动对话通路（用户主动发消息） | 聊天面板发送后得到真实 LLM 回复并展示，失败时有明确提示而非永久等待                                             |
| P0-3 | 屏幕感知（默认关闭，可开启）  | 读取活动窗口标题/进程名与可访问性文本，形成屏幕文本摘要；截图与原始像素不落盘                                          |
| P0-4 | 主动对话通路（桌宠主动说话）  | 屏幕内容变化且满足触发策略时，45–90 s 节奏内出现一条与屏幕内容相关的气泡；无触发时不打扰                                 |
| P0-5 | 触发策略与节流         | 采样间隔、内容变化检测、冷却、每日上限、串行 LLM 队列、静默场景暂停均可配置并生效                                      |
| P0-6 | 隐私边界与用户可控开关     | 默认关闭、显式开关、应用黑名单、敏感窗口跳过、状态可查、关闭后不再采集                                              |
| P0-7 | 一键启动与统一生命周期     | 双击 `UmaDesktopPet.exe` 即可对话，无需手动启动服务端；退出后无残留服务端与 TTS 子进程                         |
| P0-8 | 统一配置与发布产物       | 服务端配置由两份 toml 合并为一份；端口与端点不漂移；形成固定发布目录结构与构建脚本                                     |
| P0-9 | 自定义 LLM 接口         | 设置子页面可查看并修改 LLM 后端（`api_url` / `api_key` / `model` / `proxy` 与三套客户端），改动经 HTTP 写入 `server.toml` 并即时生效；`api_key` 回显脱敏 |
| P0-10 | 禁止读取的应用         | 设置子页面可增删黑名单（进程名、窗口标题关键字），默认含敏感类别；命中应用在前台时完全跳过采集                                        |
| P0-11 | 查看器设置子页面        | 查看器直接可见仅「切换模型 / 设置 / 返回桌宠」；设置页容纳 3 个预留入口 + 2 个新增设置分组；右键菜单另有「屏幕感知」开关                 |

### 1.2 明确不做

| 类别 | 排除内容                                                            | 归属        |
| -- | --------------------------------------------------------------- | --------- |
| 记忆 | RAG 存储/检索、定时抽取；感知文本仅预留为后续写入源                                    | §7.3      |
| 语音 | TTS 播放链路、ASR 输入；现有 `/v1/vits-fast`、`/v1/gpt-sovits` 保持可用但不增强    | §7.4      |
| 人设 | 提示词模板编辑与角色绑定；仅复用 `/v1/setSystemPrompt`                          | §7.4      |
| 视觉 | 截图送多模态 LLM、图像理解                                                 | 不做（成本与隐私） |
| 窗口 | 鼠标穿透、系统托盘、多显示器适配、BUG-001                                        | §7.1 P1   |
| 内核 | `Version2.unity`、`Config.json`、现有 C# 内核源码、`EditorBuildSettings` | 现有红线      |
| 设置页预留项 | 记忆系统、自定义人设、自定义模型三组本轮只做入口与占位提示，不实现功能 | §7.3 / §7.4 |

### 1.3 需求对照

| 原需求                               | 对应交付                            |
| --------------------------------- | ------------------------------- |
| §7.2 读取屏幕内容（截图 / OCR / 可访问性信息）    | P0-3 先做窗口与 UIA 文本；OCR 列 P1，接口预留 |
| §7.2 据此主动向用户说话                    | P0-4                            |
| §7.2 支持用户主动发消息                    | P0-2                            |
| §7.2 触发策略与节流、两条通路、隐私边界与开关         | P0-4 / P0-5 / P0-6              |
| §7.5 一键启动、统一配置、统一生命周期与退出管理        | P0-7 / P0-8                     |
| §7.5 进程拉起与守护、端口与配置统一、打包/安装脚本、发布结构 | P0-7 / P0-8                     |
| D6 允许云端 LLM、自定义 LLM 与禁止读取应用接口       | P0-9 / P0-10 / P0-6             |
| 查看器入口条收缩与设置子页面                       | P0-11                           |

---

## 2. 现状盘点

### 2.1 可直接复用

| 资产                                                                 | 位置                                                                            | 复用方式                                              |
| ------------------------------------------------------------------ | ----------------------------------------------------------------------------- | ------------------------------------------------- |
| `IChatService` / `StubChatService` / `RemoteChatServiceSlot` 与契约注释 | `Assets\DesktopPet\PetChatService.cs`                                         | 界面只依赖接口；把预留位替换为真实实现，UI 零改动                        |
| 主动气泡循环与节流参数                                                        | `PetRuntime.cs` `BubbleLoop()`、`PetConfig.cs` `BubbleIntervalMin/Max = 45/90` | 保留循环与节奏，仅把取台词改为轮询服务端                              |
| 气泡展示与覆盖层尺寸                                                         | `PetUI.cs` `ShowBubble()`、`BubbleOverlayWidth/Height`                         | 原样使用                                              |
| `ChatEndpoint`、`EnableRemoteChat`                                  | `PetConfig.cs`                                                                | 直接启用；端口保持 32679                                   |
| 五组 `/v1/*` 路由与三套 LLM 配置                                            | `UmaAIChatServer\app.go`、`Config\config.go`                                   | 作为 Python 实现的契约与行为基准                              |
| VITS-fast / GPT-SoVITS 转发逻辑                                        | `API\VITS-fast\vits-fast.go`、`API\GPT-Sovits\gpt-sovits.go`                   | 按 HTTP 调用形式照搬（Gradio `/run/predict/`、`api_v2.py`） |
| 单 exe 双模式与运行时注入                                                    | `PetRuntime.cs` `AfterSceneLoad`                                              | 进程托管沿用注入风格新增独立脚本                                  |
| 查看器入口条与浮层构建                                                          | `PetUI.cs` `BuildViewerBar()` / `BuildCharaPanel()`、`PetTheme` 控件工厂          | 入口条结构原样保留仅收缩条目；设置页仿切换模型面板构建                          |
| 权威名单与人设相关提示词                                                       | `PetCharaNames.cs`、`UmaAIChat_legacy\Prompt\`                                 | 仅作后续 §7.4 资产，本轮不动                                 |

### 2.2 缺口

| 缺口     | 说明                                                                                                       |
| ------ | -------------------------------------------------------------------------------------------------------- |
| 对话未联网  | `RemoteChatServiceSlot.Send` 只打日志并回退本地桩；`EnableRemoteChat=false`                                         |
| 无服务端运行 | Go 服务端源码完整但未运行、未生成 `config.toml`；`config.toml` 与 `gpt-sovits-config.toml` 首次运行会生成后返回 `false` 令进程退出，需二次启动 |
| 无屏幕感知  | 工程内无截图、OCR、UIA 实现；`Assets\Kirurobo\` 只提供窗口句柄能力                                                           |
| 无进程托管  | 客户端与服务端需分别启动，端口硬编码 32679                                                                                 |
| 配置分散   | 客户端 `pet_config.json`、服务端 `config.toml` + `gpt-sovits-config.toml` 三处，端点与端口无一致性校验                        |
| 入口分散   | `ViewerEntryNames` 现有 4 项（切换模型、记忆系统、自定义人设、自定义模型）直接铺在查看器入口条；无设置子页面，无用户可配 LLM/黑名单界面            |

### 2.3 关键约束

1. **单一进程不可行**：Unity Mono 运行时与 CPython 无法合并为一个进程，除非为 Unity 编写原生插件嵌入解释器并自行处理 GIL 与生命周期，改动量与风险远超收益。按 §7.5 原文口径落到「单一分发包 + 一键启动 + 统一生命周期」。
2. **Unity 不适合做屏幕感知**：Unity 截屏只能取自身渲染结果；读取其他窗口需 Win32 API 与 OCR 原生依赖，会破坏「新增代码与内核隔离」和现有透明窗口链路。
3. **`PetConfig.Save` 会整体覆写 JSON**：`JsonUtility.ToJson(data, true)` 覆盖整个 `pet_config.json`，因此不宜把服务端配置段塞进该文件（会被 Unity 保存时抹掉）。见 §4.5 方案 B。
4. **LLM 失败会挂起**：客户端契约注释已指出服务端失败时不返回响应，真实 HTTP 实现必须显式设置 timeout 并给出失败提示。
5. **透明窗口依赖原生句柄**：整合与感知的验收仍以构建后 exe 为准，编辑器内 Play 不作为验收依据；进程托管需在 `Application.isEditor` 下跳过。

---

## 3. 服务端语言与形态选型

| 方案                          | 做法                                  | 改动量                     | 感知能力   | 分发复杂度                     | 判定     |
| --------------------------- | ----------------------------------- | ----------------------- | ------ | ------------------------- | ------ |
| A 保留 Go，用 Go 做感知            | 在现有 Echo 服务上新增截图/OCR/UIA            | 中；COM/OCR 需 CGO 或外部 exe | 弱，依赖链重 | 低（单 Go exe）               | 否决     |
| B Go 保留 + Python 感知服务       | Go 继续负责 `/v1/*`，另起 Python 感知进程      | 中；两服务端需协调               | 强      | 高（三进程、两套生命周期/配置）          | 备选     |
| **C 整体替换为 Python 单服务端（已确认）** | FastAPI 复刻 `/v1/*` 并在同一进程内实现感知与主动发言 | 中；约 1,148 行 Go 逻辑等价复刻   | 强      | 中（Python 运行时 + Unity exe） | **已确认** |

推荐 C 的依据：

1. 进程数最少（Unity + 一个后台 Python），与 §7.5 收敛目标一致；配置、日志、生命周期各只有一处。
2. 感知、LLM 队列、主动发言队列在同一进程内共享状态，无需跨进程缓存与同步；LLM 串行化直接沿用现有 FIFO 语义。
3. 契约零变更，客户端只做加法；Go 仓库完整保留，随时可作为行为对照或回滚基准。
4. Python 生态在 Windows 感知侧具有明确优势，且后续 §7.3 记忆、§7.4 自定义模型（Ollama / OpenAI 兼容）都在同一技术栈内，避免继续扩语言栈。

**代价**：引入 Python 运行时打包（体积与冷启动）、需要为发布版做依赖冻结。应对见 §4.5、§6。

### 3.1 Python 依赖基线

**开发环境固定为 `conda activate backend`**（Python 3.11.18，解释器 `E:\Software\Anaconda3\envs\backend\python.exe`）。本机实测盘点：

| 层次 | 已具备（`backend`） | 需补装 | 说明 |
| --- | --- | --- | --- |
| Web | `fastapi 0.163.2`、`uvicorn 0.52.4`、`pydantic 2.14.3`、`starlette 1.3.1`、`websockets 16.0` | — | 复刻 Echo 路由；表单与二进制响应直接支持 |
| LLM | `httpx 0.28.1`、`openai 3.55.0`、`requests 2.34.2` | — | 三套独立 `api_url / api_key / model / proxy`；优先用 `httpx` 实现以便精确控制超时与代理，`openai` SDK 版本较新，若使用需按其当前 API 编写 |
| 窗口与进程 | — | `pywin32`、`psutil` | 前台窗口标题/进程名、进程守护与收尾 |
| 可访问性 | — | `uiautomation`（依赖 `comtypes`） | 读取控件文本，P0 可选启用 |
| 配置 | 标准库 `tomllib` | `tomlkit`（或使用模板化写入） | 读 `server.toml` 用 `tomllib`；设置页经 HTTP 改写配置需保留注释与结构 |
| 图像 | `pillow 13.0.0`、`numpy 2.4.6`、`opencv-python 5.1.0.95`、`onnxruntime 1.32.0` | P1 才需 `mss`、`rapidocr-onnxruntime` | L3 OCR 的列 P1；Pillow `ImageGrab` 已可截图，不额外引入 `mss` |
| 打包 | — | `PyInstaller` | 发布期使用 |

补装命令口径：`conda activate backend` 后仅安装 `pywin32 psutil uiautomation tomlkit pyinstaller`，P1 再按需装 `rapidocr-onnxruntime`；不新建 venv、不动 `stpzw`。依赖版本写入 `requirements.txt` 冻结，供发布期复现。

**打包注意**：`backend` 是通用后端环境（184 个包），直接以其中解释器做 PyInstaller onedir 会带入较多冗余依赖与 conda 路径，需实测产物体积与可移植性；若不可接受，发布期用冻结清单在干净 venv 中打包，开发期仍固定用 `backend`。

### 3.2 默认 LLM 后端与密钥来源

用户已在 `D:\UmaAIChat\效果演示\api_key.md` 提供访问 Qwen 系列的密钥，作为本轮**默认开发验证后端**与 `server.toml` 的初始值来源。

| 项 | 值 |
| --- | --- |
| 供应商 | 阿里云百炼（DashScope），Qwen 系列 |
| 密钥来源 | `D:\UmaAIChat\效果演示\api_key.md`（仅本机保存，明文不写入任何项目文档、源码或版本库） |
| OpenAI 兼容 `api_url` | `https://dashscope.aliyuncs.com/compatible-mode/v1` |
| 默认 `model` | `chat` 用 `qwen-plus`；情绪与翻译用轻量档 `qwen-turbo`；均可在设置页修改 |
| 初始化 | `scripts/init_server_config.py` 从密钥文件读取并生成 `server.toml`；配置模板 `server.toml.example` 的 `api_key` 留空占位 |

约束与口径：

1. `server.toml` 是本机运行配置，不纳入版本库与文档；发布产物只带 `server.toml.example`，密钥由初始化脚本或设置页写入。
2. `GET /v1/config` 对 `api_key` 掩码回显，服务端日志不记录密钥，设置页提交掩码视为不修改。
3. 三套客户端默认共用该 Qwen 后端（R3），并由 D6 的自定义 LLM 接口支持随时切换到其他 OpenAI 兼容端点或 Ollama；端点与模型名不硬编码进客户端。
4. 所给密钥前缀为工作空间型，若百炼要求使用工作空间专属域名，以官方文档与 S1 连通性实测为准，必要时仅改 `api_url` 一项。
5. S1 阶段用一次最小 chat 请求验证连通性与三字段响应，不做批量调用。

---

## 4. 技术设计

### 4.1 分层与职责

| 层         | 组件                                | 职责                               | 禁止事项                        |
| --------- | --------------------------------- | -------------------------------- | --------------------------- |
| 注入层       | `PetServerProcess.cs`（新增）         | 拉起/复用/关闭 Python 后台进程、健康检查、端口一致性  | 不改 `Version2.unity` 与现有内核源码 |
| 客户端对话层    | `RemoteChatService`（替换预留位）        | 表单 POST、timeout、失败提示             | 不改 `IChatService` 与 `PetUI` |
| 客户端气泡层    | `BubbleLoop`                      | 按既有节奏轮询主动发言并展示                   | 不改气泡动画与覆盖层尺寸                |
| 客户端设置层    | `PetUI.SettingsPanel` + `PetSettingsService.cs`（新增） | 查看器设置子页面：预留入口、LLM 与黑名单设置、状态展示；HTTP 读写配置 | 不直接读写 `server.toml`，一律走 HTTP  |
| 服务端 API 层 | `server/app.py`                   | `/v1/*` 路由、健康检查、开关与状态、优雅退出       | 不破坏既有表单/响应契约                |
| 服务端 LLM 层 | `server/llm.py`                   | 三套客户端、FIFO 串行队列、token 栈上下文、情绪与翻译 | 不并发写上下文                     |
| 服务端感知层    | `server/perception/*`             | 采集、文本摘要、变化检测、触发与节流、隐私过滤          | 不落盘像素、不上传原图                 |
| 服务端 TTS 层 | `server/tts.py`                   | VITS-fast / GPT-SoVITS 转发与外部进程收尾 | 本轮不增强                       |
| 配置层       | `server.toml` + `pet_config.json` | 服务端配置单一入口；客户端配置单一入口              | 不写入 `Config.json`           |
| 打包层       | `scripts/build_server.py`、构建脚本    | 依赖冻结、onedir 打包、发布目录组装            | 不改 Unity 构建入口               |

### 4.2 接口契约

保留（行为与 Go 版一致）：

| 路由 | 说明 |
| --- | --- |
| `POST /v1/chat` | 表单 `prompt/emotion/language` → `{"Message","Emotion","Translate"}` |
| `POST /v1/setSystemPrompt`、`POST /v1/clear` | 系统提示词与上下文管理 |
| `GET` 与 `POST /v1/vits-fast`、`GET` 与 `POST /v1/gpt-sovits` | 探活与 wav 合成 |
| `GET /` | 就绪探活字符串 |

新增（沿用 `/v1/*` 命名空间，仅监听 `127.0.0.1`）：

| 路由                          | 说明                            |
| --------------------------- | ----------------------------- |
| `GET /v1/health`            | 返回状态、版本、感知开关；带产品标识供端口复用判定     |
| `GET /v1/proactive/pull`    | 取出一条待播报主动发言，无则空响应；带 TTL 与容量 1 |
| `POST /v1/perception`       | 开关与参数（采样间隔、黑名单、是否启用 UIA/OCR）  |
| `GET /v1/perception/status` | 当前状态、最近一次触发原因（脱敏）             |
| `GET /v1/config`            | 返回当前 LLM 配置摘要（`api_key` 脱敏）、感知策略与黑名单，供设置页回填 |
| `POST /v1/config/llm`       | 更新三套 LLM 客户端配置并重建客户端；写入 `server.toml` 后即时生效 |
| `POST /v1/shutdown`         | 优雅退出，供客户端收尾调用                 |

`/v1/chat` 可选增加 `source` 字段区分 `user` / `proactive`，旧客户端不传时按 `user` 处理，保证向后兼容。

### 4.3 双向对话两条通路

| 通路          | 流程                                                                                                                                                                                 |
| ----------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 被动（用户 → 桌宠） | 聊天面板 `OnSubmit` → `RemoteChatService.Send`（`UnityWebRequest` 表单 POST，显式 timeout）→ Python FIFO 队列 → chat → 并行情绪分类/翻译 → `ChatReply` → `AppendMessage`；失败时 `SetThinking(false)` 并给出提示 |
| 主动（桌宠 → 用户） | 感知层触发 → 同一 FIFO 队列生成一句发言（携带屏幕文本摘要）→ 情绪分类 → 写入容量 1 的待播报队列（TTL 5 min）→ `BubbleLoop` 到点 `GET /v1/proactive/pull` → 有内容则 `ShowBubble`，无内容则本轮不弹                                         |

主动通路选择**轮询**而非 WebSocket/SSE：`BubbleLoop` 已有 45–90 s 的随机间隔，天然适配低频拉取；`UnityWebRequest` 即可实现，无需新增 WebSocket 客户端依赖或线程同步。SSE 列 P1。

**静默规则**：对话面板打开、右键菜单打开、用户刚发言后的冷却期、全屏应用、锁屏/屏保期间暂停触发；与 `PetRuntime.BubbleLoop` 中既有的 `!IsChatOpen && !IsMenuOpen` 判定保持一致。

### 4.4 屏幕感知：采集、触发、隐私

采集层次（按成本递增，逐级可选）：

| 级别 | 内容                                       | 阶段      |
| -- | ---------------------------------------- | ------- |
| L1 | 前台窗口标题 + 进程名（`GetForegroundWindow`）      | P0      |
| L2 | UIA / 可访问性控件文本摘要                         | P0 可选   |
| L3 | 区域截图 + 本地 OCR 文本（`rapidocr-onnxruntime`） | P1，接口预留 |
| L4 | 截图送多模态 LLM                               | 不做      |

L1/L2 已足以支撑「窗口标题/页面主题变化 → 主动说话」的核心体验，且不涉及像素落盘与模型体积；OCR 独立为 P1 可让 P0 快速闭环。

触发与节流链：

```
定时采样（默认 60 s，可配）
  → 隐私过滤（开关 / 黑名单 / 敏感窗口 / 静默场景）
  → 文本指纹（标题 + UIA 摘要 hash）与上次比对，无变化则丢弃
  → 稳定确认（内容连续 N 次一致，避免切换过程抖动）
  → 冷却与每日上限校验
  → 入 FIFO 队列生成发言（与被动通路串行，不抢占上下文）
  → 待播报队列（容量 1，新覆盖旧，TTL 过期丢弃）
```

隐私边界（硬性口径）：

| 项    | 约定                                                               |
| ---- | ---------------------------------------------------------------- |
| 默认状态 | 屏幕感知**默认关闭**，需用户显式开启；关闭时不启动任何采集线程                                |
| 开关入口 | 右键菜单新增开关项 + `POST /v1/perception`；状态在 `/v1/perception/status` 可查 |
| 采集范围 | 仅前台窗口标题、进程名与控件文本；不读剪贴板、不记录键鼠、不采集自身透明窗口                           |
| 像素处理 | L3 截图仅内存处理，用完即弃；不写日志、不写临时文件、不上传原图                                |
| 外发内容 | **允许**结构化文本摘要发往云端 LLM；仅摘要进提示词，不上传截图或原始像素；用户可自行切换为本地模型（Ollama 等） |
| 黑名单  | 可配置进程名/标题关键字，默认覆盖密码管理器、银行、无痕窗口等敏感类别，并预置 QQ、微信等常用项；命中应用在前台时跳过整个采集与触发链 |
| 日志   | 只记录触发原因与脱敏标识，不记录原始文本与截图                                          |
| 退出   | 关闭时清空待播报队列与内存缓存                                                  |


#### 4.4.1 两类用户可配置接口（D6）

| 接口 | 数据形态 | 服务端行为 |
| --- | --- | --- |
| 自定义 LLM | `server.toml` 的 `[chat] / [emotion] / [translate]` 三套 `ClientConfig`，每项含 `api_url`、`api_key`、`model`、`proxy` | `POST /v1/config/llm` 校验后写回 `server.toml`，重建对应客户端；默认值为 §3.2 的百炼 Qwen 后端且三套共用，可在设置页展开分别配置；支持任意 OpenAI 兼容端点与 Ollama（`http://127.0.0.1:11434/v1`），不硬编码厂商列表 |
| 禁止读取的应用 | `server.toml` 的 `perception.blacklist` 字符串数组；元素为进程名（如 `QQ.exe`、`WeChat.exe`）或窗口标题关键字 | `POST /v1/perception` 更新；采集前先匹配前台进程名与标题，命中即整轮丢弃，不进入指纹、摘要、队列与日志 |

`GET /v1/config` 与 `GET /v1/perception/status` 供设置页回填与展示；`api_key` 只回传掩码，提交掩码值视为不修改。设置页与右键菜单的改动一律经 HTTP 落到 `server.toml`，Unity 不直接读写服务端配置文件。

### 4.5 统一配置与生命周期

**配置方案对比**

| 方案                                | 做法                                                                                 | 风险                                              | 判定     |
| --------------------------------- | ---------------------------------------------------------------------------------- | ----------------------------------------------- | ------ |
| A 单一 `pet_config.json`            | 服务端段写进客户端 JSON                                                                     | `PetConfig.Save` 整体覆写会抹掉服务端段，需改 Unity JSON 写入逻辑 | 备选     |
| **B 一份客户端 JSON + 一份服务端 toml（已确认）** | `pet_config.json` 只管客户端；`server.toml` 合并原 `config.toml` + `gpt-sovits-config.toml` | 两处端口需一致性校验                                      | **已确认** |
| C 统一改 toml                        | Unity 无内置 toml 解析，需新增解析库                                                           | 引入新依赖                                           | 否决     |

方案 B 的「统一」落在启动器一处：Python 服务端由 `server.toml` 读取 `port`；Unity 启动时由 `PetServerProcess` 用实际端口校正 `pet_config.json.ChatEndpoint`（或由服务端 `--port` 参数对齐），健康检查通过后才允许对话，端口绝不漂移。用户日常只需编辑 `pet_config.json`（开关、角色、窗口）与 `server.toml`（API Key、模型、感知策略），职责清晰；`server.toml` 的用户可见配置项通过 §4.4.1 的 HTTP 接口改写，避免手工编辑。D3 已确认采用方案 B。

**生命周期**（Unity 侧托管，D4 已确认）

```
双击 UmaDesktopPet.exe
  → PetServerProcess：探测 32679
      - 已有本产品健康实例 → 复用，不重复拉起
      - 无实例 → CREATE_NO_WINDOW 拉起 server.exe，轮询 /v1/health（超时报错提示）
  → 就绪后 PetRuntime 正常注入；Application.isEditor 下跳过托管
  → 用户关闭窗口 / 右键退出
      - POST /v1/shutdown → 等待退出 → 必要时 terminate
      - 一并收尾服务端拉起的 GPT-SoVITS 子进程
```

备选形态为独立 `launcher.exe` 先起服务端再起 Unity，适合后续要做崩溃自动重启与托盘的场景；P0 选 Unity 托管可少一个进程、少一个用户入口，且沿用现有「运行时注入、新增文件隔离」的项目风格。

**发布产物结构**

```
UmaDesktopPet/
  UmaDesktopPet.exe            Unity 单 exe 双模式
  Config.json
  pet_config.json
  UmaDesktopPet_Data/ 等 Unity 既有目录
  server/
    server.exe + _internal/    PyInstaller onedir（backend 环境打包）
    server.toml                服务端唯一配置（本机生成，不入库）
    server.toml.example        配置模板，api_key 留空
    models/                    OCR onnx（P1，本轮为空）
  gpt-sovits/                  可选，沿用现有布局
  logs/
```

**开发期与发布期启动口径**（D7 带来的差异）：

| 形态 | 托管层拉起的命令 |
| --- | --- |
| 开发期 | `E:\Software\Anaconda3\envs\backend\python.exe server\main.py --config server.toml`（或 `pythonw.exe` 无窗口） |
| 发布期 | `server\server.exe --config server.toml`，CREATE_NO_WINDOW |

具体可执行路径与参数由 `pet_config.json` 少量字段（`ServerExecutable` / `ServerArgs` / `ServerWorkDir`）指定，托管层不硬编码环境路径；缺省按发布期形态处理。

构建流程：现有 `DesktopPet/Build Win64` 不变 → `scripts/build_server.py` 在 `backend` 环境（或冻结清单 venv）生成 onedir → 组装脚本复制 `server.toml.example` 与初始化脚本 → 由初始化脚本读取密钥文件生成本机 `server.toml` → 产出可直接双击的根目录。首次运行不再出现「生成配置后必须二次启动」的 Go 版行为，`server.toml` 缺失时按内置默认值直接生成并继续运行。

### 4.6 客户端改动清单

| 文件                                          | 改动                                                                              | 量级         |
| ------------------------------------------- | ------------------------------------------------------------------------------- | ---------- |
| `PetChatService.cs`                         | `RemoteChatServiceSlot` 落地为真实 `UnityWebRequest` 表单 POST，显式 timeout 与失败回退；契约注释同步 | 小          |
| `PetRuntime.cs`                             | `BubbleLoop` 取台词改为轮询 `/v1/proactive/pull`；`Start`/`Quit` 各加一处托管调用               | 小          |
| `PetServerProcess.cs`（新增）                   | 端口探测、进程拉起、健康检查、优雅收尾                                                             | 中（约 100 行） |
| `PetUI.cs`                                  | 入口条收缩为「切换模型 / 设置 / 返回桌宠」；新增设置子页面（6 个分组）；右键菜单增加「屏幕感知」开关项与状态显示                  | 中          |
| `PetSettingsService.cs`（新增）                | `GET /v1/config`、`POST /v1/config/llm`、`POST /v1/perception` 的 `UnityWebRequest` 封装与脱敏回填 | 中          |
| `PetConfig.cs` + `pet_config.json`          | `ViewerEntryNames` 改为两项；增加 `PerceptionEnabled`、`ServerExecutable` / `ServerArgs` / `ServerWorkDir` 等少量字段 | 小          |
| `server/`（新增）                               | Python 服务端全部代码                                                                  | 主体工作量      |
| 现有内核、场景、`Config.json`、`EditorBuildSettings` | **零改动**                                                                         | —          |

### 4.7 查看器设置子页面

**入口条**：`PetConfigData.ViewerEntryNames` 由 4 项收缩为 `{"切换模型","设置"}`，`BuildViewerBar` 的 `count = names.Length + 1` 与固定「返回桌宠」按钮结构不变，因此直接可见的恰好是三个入口。`index == 0` 仍走 `OpenCharaPanel()`，`index == 1` 改为 `OpenSettingsPanel()`；`SetMode` 的显示逻辑不变，切回桌宠时关闭设置页（与 `CloseCharaPanel` 一致）。

**页面形态**：仿 `BuildCharaPanel()` 的浮层，右上锚点、约 520×700，含标题「设置」、「×」关闭与 `ScrollRect` 内容区；沿用 `PetTheme` 控件工厂与现有配色。与切换模型面板互斥，打开其一自动关闭另一。查看器模式窗口尺寸固定，浮层不参与 `PetOverlayKind` 扩窗，`CurrentOverlay` 仍只服务桌宠模式，无需改覆盖层枚举与窗口布局代码。

| 分组 | 本轮状态 | 内容 |
| --- | --- | --- |
| 记忆系统 | 预留 | 沿用「功能开发中，已预留入口」提示，归属 §7.3 |
| 自定义人设 | 预留 | 同上，归属 §7.4 |
| 自定义模型 | 预留 | 同上，口径见下 |
| 自定义 LLM | **实现** | 显示 `api_url / api_key(掩码) / model / proxy`；初始回填 §3.2 的 Qwen 配置，默认「三套共用同一后端」，可展开分别配置 chat/emotion/translate；提供 Ollama 地址预设，也允许任意 OpenAI 兼容端点 |
| 禁止读取的应用 | **实现** | 黑名单增删（进程名或标题关键字），内置 QQ、微信、密码管理器、银行、无痕窗口等常用预设项 |
| 屏幕感知与隐私 | **实现** | 展示当前开关状态与 `/v1/perception/status`，可调采样间隔；主开关仍按 D8 放在右键菜单 |

**数据流**：`PetSettingsService` 打开页面时 `GET /v1/config` 回填；保存走 `POST /v1/config/llm` 与 `POST /v1/perception`，服务端校验后写回 `server.toml` 并即时生效；`api_key` 回显掩码，提交掩码视为不修改；成功后 `ShowToast` 反馈。`PetUI` 只负责控件与事件，不含网络逻辑。

**口径说明**：§7.4「自定义模型」原定义同时包含 LLM 后端可配置与 3D 角色资源扩展，与 D6「自定义 LLM」语义重叠。本轮按「自定义模型 = 3D 角色资源扩展的预留入口、LLM 配置独立放在自定义 LLM 分组」处理，避免两个入口做同一件事；若需合并，实施前调整分组即可（见 §8 余项）。

---

## 5. 阶段划分与验收

| 阶段              | 内容                                                            | 验收口径                                                   |
| --------------- | ------------------------------------------------------------- | ------------------------------------------------------ |
| S1 服务端 Python 化 | 复刻 `/v1/*`、三套 LLM 客户端、FIFO 队列、token 栈、TTS 转发；`server.toml` 合并；按 §3.2 生成配置 | 用现有契约逐路由对拍；一次最小请求验证 Qwen 连通性且 `POST /v1/chat` 返回三字段；Go 版可独立运行作为对照 |
| S2 双通路打通        | `RemoteChatService`、`BubbleLoop` 轮询、新增端点；入口条收缩与设置页骨架（预留分组）        | 构建后 exe 聊天得到真实回复；超时/失败有提示；主动发言可从服务端拉取并弹气泡；查看器仅见三个入口、设置页可打开 |
| S3 感知闭环         | L1/L2 采集、触发节流、隐私开关与黑名单；设置页「自定义 LLM」「禁止读取的应用」「屏幕感知与隐私」分组；右键菜单开关 | 默认关闭；开启后切换窗口在节流窗口内出现相关气泡；黑名单应用不触发；设置页改 LLM/黑名单后即时生效、`api_key` 脱敏；无像素文件落盘 |
| S4 整合与发布        | `PetServerProcess`、基于 `backend` 的 onedir 打包、发布目录与组装脚本             | 双击 exe 即可对话；退出无残留进程；端口无漂移；打包产物在无 conda 环境机器上可运行（待实测）；编译 0 个 `error CS`、Win64 构建成功 |

每阶段沿用项目既有验证方式：`Unity.exe -batchmode` 编译日志、构建日志、`pet_runtime.log` 与新增服务端日志；透明窗口与进程托管相关项一律以构建后 exe 实机验收。

### P1（本轮不做，接口预留）

OCR 文本级感知（L3）与 `rapidocr-onnxruntime`、`mss`、SSE/WebSocket 主动推送、崩溃自动重启与守护、系统托盘开关、多显示器与 DPI 适配、黑名单从运行进程列表挑选、设置页三组预留项的实装、与 §7.3 记忆联动、视觉模型接入、BUG-001。

---

## 6. 风险与应对

| 风险                                          | 应对                                                                           |
| ------------------------------------------- | ---------------------------------------------------------------------------- |
| PyInstaller 产物体积与冷启动                        | 用 onnxruntime 路线而非 Paddle/torch；OCR 模型随 P1 另行附带；服务后台启动与 Unity 加载并行，健康检查设明确超时 |
| `backend` 为通用环境（184 包），PyInstaller 打包冗余与 conda 路径绑定 | 冻结 `requirements.txt`；实测 onedir 体积与可移植性，必要时发布期改用干净 venv 打包（开发期仍用 `backend`） |
| `openai 3.55.0` SDK 版本较新，API 与旧示例不一致 | 优先用 `httpx` 直连 OpenAI 兼容端点，精确控制超时、代理与三套客户端；若用 SDK 则按当前版本 API 编写 |
| 设置页写回 `server.toml` 破坏注释或并发覆盖     | 由 `tomlkit` 局部更新，服务端单写入口加锁；`api_key` 掩码值不覆盖原值；写回后重建客户端原子完成 |
| API Key 泄露到文档、日志或发布包                | 密钥只存 `效果演示\api_key.md` 与本机 `server.toml`；模板留空、加入忽略规则；`GET /v1/config` 掩码、日志不记录；发布包不含真实密钥 |
| OCR 阻塞事件循环 / GIL                            | 感知采集与 OCR 放线程池或独立工作线程，只把文本摘要交给主流程；LLM 队列保持串行                                 |
| UIA COM 跨进程权限与性能                            | L2 设为可关闭项，异常自动降级到 L1；只取前台窗口子树并设超时                                            |
| 感知误触发打扰                                     | 变化检测 + 稳定确认 + 冷却 + 每日上限 + 静默规则四层收敛；待播报队列容量 1                                 |
| LLM 请求挂起                                    | 客户端显式 timeout；服务端队列单任务超时并返回结构化失败                                             |
| 端口占用或双实例                                    | `/v1/health` 带产品标识；非本产品占用时明确报错不抢占                                            |
| 配置文件漂移                                      | 采用方案 B，端口由托管层单点校正；`PetConfig.Save` 保持原样                                      |
| GPT-SoVITS 的 `runtime/python.exe` 与服务端运行时冲突 | 两者独立，不复用解释器；服务端只负责转发与进程收尾                                                    |
| 透明窗口与屏幕采集互相干扰                               | 采集排除自身进程窗口；验收在构建后 exe 上进行                                                    |

---

## 7. 回滚与兼容

| 层级  | 回滚方式                                                                                |
| --- | ----------------------------------------------------------------------------------- |
| 对话  | `EnableRemoteChat=false` 即回退本地桩；UI 无需改动                                             |
| 感知  | 开关关闭即停止采集；`PerceptionEnabled=false` 为默认                                             |
| 服务端 | 保留 `D:\UmaAIChat\UmaAIChatServer` 源码，Go 版可编译独立运行；Python 服务端目录可整体移除（同一时刻只启一个，避免端口冲突） |
| 客户端 | 删除新增 `PetServerProcess.cs` / `PetSettingsService.cs`、还原入口条与菜单改动即回到 §7.1 状态；不改场景与内核，回滚成本低        |
| 设置页 | `ViewerEntryNames` 还原为 4 项即恢复原入口条；关闭设置页不影响对话与感知                                            |
| 配置  | `server.toml` 缺失时按内置默认值生成；`pet_config.json` 新增字段缺省回落到默认                             |

---

## 8. 评审结论

### 8.1 已确认决策（2026-12-05）

| 编号 | 决策项 | 结论 |
| --- | --- | --- |
| D1 | 服务端形态 | **方案 C：整体替换为 Python 单服务端**，Go 仓库冻结保留 |
| D2 | 主动通路 | **轮询**（`GET /v1/proactive/pull`），SSE/WebSocket 列 P1 |
| D3 | 配置方案 | **方案 B**：`pet_config.json` + 合并后的 `server.toml`，端口由托管层单点校正 |
| D4 | 进程托管 | **Unity 内托管**，不做独立 `launcher.exe` |
| D5 | OCR 层次 | **L3 以后再做**；P0 只做 L1（窗口标题/进程名）与 L2（UIA 文本） |
| D6 | 云端 LLM 与两项接口 | **允许**屏幕文本摘要发往云端 LLM；预留并本轮实现「自定义 LLM」与「禁止读取的应用」两类接口（§4.4.1、§4.7） |
| D7 | 开发环境 | **`conda activate backend`**（Python 3.11.18）；已满足大部分依赖，不足部分补装，不新建 venv、不动 `stpzw` |
| D8 | 感知开关入口 | **右键菜单新增**开关项，配合可查状态 |
| 附加 | 查看器界面 | 记忆系统、自定义人设、自定义模型，以及 D6 两项新增统一收入设置子页面；查看器直接可见仅「切换模型 / 设置 / 返回桌宠」（§4.7） |
| 附加 | 默认后端 | 使用 `效果演示\api_key.md` 提供的百炼 Qwen 密钥作为初始 LLM 配置，密钥不写入文档与发布包（§3.2） |

### 8.2 实施期待确认口径（不阻塞开工）

| 编号 | 事项 | 默认处理 |
| --- | --- | --- |
| R1 | §7.4「自定义模型」与 D6「自定义 LLM」语义重叠 | 按 §4.7 口径：前者保留为 3D 资源扩展预留入口，后者承担 LLM 配置 |
| R2 | `backend` 环境直接用 PyInstaller 打包的产物体积与可移植性 | 实测；不可接受时仅在发布期改用冻结清单 venv |
| R3 | 三套 LLM 客户端是否默认共用同一后端 | 默认共用，设置页可展开分别配置 |
| R4 | 黑名单是否支持从运行进程列表挑选 | P0 手动输入 + 常用预设，进程列表挑选列 P1 |
