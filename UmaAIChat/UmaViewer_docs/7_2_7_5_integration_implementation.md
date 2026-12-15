# 7.2 屏幕感知与双向对话 + 7.5 客户端与服务端整合 · 实现说明

| 项 | 值 |
| --- | --- |
| 文档状态 | 已实施（2026-12-05，S1–S4 一次交付） |
| 适用范围 | `D:\UmaAIChat\UmaAIChat`、`D:\UmaAIChat\UmaAIChatServerPy`、`D:\UmaAIChat\UmaAIChatServer`（冻结）、`Builds\Win64\DesktopPet` |
| 依据 | `7_2_7_5_integration_strategy.md`（评审通过稿）、`AGENTS.md` §7.2 / §7.5 |
| 验证日志 | `UmaViewer_docs\verification\integration_compile.log`、`integration_build.log` |

---

## 0. 结论

按评审结论 D1–D8 与查看器界面口径完成 S1–S4 全部交付：Go 服务端由 Python（FastAPI）整体替代且 `/v1/*` 契约与端口不变；屏幕感知、双向对话、设置子页面、进程托管与发布打包均已落地并通过本机验证。Go 仓库未改动，作为契约对照保留。

三条原则保持不变：`Version2.unity`、`Config.json`、`EditorBuildSettings` 与现有 C# 内核源码零改动；新增客户端代码集中在 `Assets\DesktopPet\`；验收以构建后 exe 与真实 HTTP 请求为准。

---

## 1. 交付范围与阶段对照

| 阶段 | 交付 | 状态 |
| --- | --- | --- |
| S1 | Python 服务端替代 Go、三套 LLM 客户端、FIFO 队列、token 栈、TTS 转发、`server.toml` 合并、配置生成 | 完成 |
| S2 | 真实远程对话、主动发言轮询、入口条收缩与设置页骨架 | 完成 |
| S3 | L1/L2 采集、触发节流、隐私开关与黑名单、设置页三个实现分组、右键菜单开关 | 完成 |
| S4 | Unity 内进程托管、PyInstaller onedir 打包、发布目录组装 | 完成 |
| P1 | OCR(L3)、SSE/WebSocket、崩溃重启、托盘、多显示器、进程列表挑选、三组预留项实装、记忆联动、视觉模型、BUG-001 | 未做，接口预留 |

---

## 2. 服务端实现

### 2.1 目录结构

```
D:\UmaAIChat\UmaAIChatServerPy\
  server\
    main.py              入口（uvicorn.Server，支持 frozen 形态）
    app.py               FastAPI 路由与 lifespan
    config.py            server.toml 读取、生成与局部写回
    llm.py               三套客户端、FIFO 队列、token 栈、情绪/翻译
    tts.py               VITS-fast / GPT-SoVITS 转发与子进程收尾
    perception\
      capture.py         L1/L2/L3 采集
      trigger.py         触发链、节流、待播报队列
  scripts\
    init_server_config.py  从密钥文件生成本机 server.toml
    build_server.py        PyInstaller onedir 打包与组装
  entry.py                打包入口
  server.toml             本机配置（不入库）
  server.toml.example     配置模板（api_key 留空）
  requirements.txt
```

### 2.2 模块与职责

| 模块 | 职责 | 与 Go 版的关系 |
| --- | --- | --- |
| `app.py` | 全部路由、`lifespan` 启动/停止工作线程、请求日志中间件 | 路由与行为对齐 `app.go` |
| `llm.py` | 三套 `httpx.Client`、单 FIFO 串行队列、token 栈（8192 成对裁剪）、情绪与翻译并行、主动发言生成 | 对齐 `API/OpenAI`，失败改为结构化返回而非挂起 |
| `config.py` | `tomllib` 读取 + `tomlkit` 局部写回、掩码、配置热更新 | 合并 `config.toml` 与 `gpt-sovits-config.toml` |
| `tts.py` | Gradio `/run/predict/` 与 `api_v2.py /tts` 调用、GPT-SoVITS 进程拉起与收尾 | 对齐 `API/VITS-fast`、`API/GPT-Sovits` |
| `perception/trigger.py` | 采样线程、变化检测、稳定确认、冷却/每日上限、容量 1 待播报队列 | 新增 |

实现中对百炼 Qwen 的实测问题做了两处加固：LLM 请求遇 429/5xx 最多退避重试 2 次；情绪与翻译请求错峰 0.4 s，避免共用同一后端时触发 QPS 限流。感知配置更新通过 `wake_event` 唤醒采样线程，开关与采样间隔即时生效。

### 2.3 接口契约

保留（行为一致）：

| 路由 | 说明 |
| --- | --- |
| `POST /v1/chat` | 表单 `prompt/emotion/language` → `{"Message","Emotion","Translate"}`，可选 `source` 字段；失败附 `Error` |
| `POST /v1/setSystemPrompt`、`POST /v1/clear` | 系统提示词与上下文管理 |
| `GET` 与 `POST /v1/vits-fast`、`GET` 与 `POST /v1/gpt-sovits` | 探活与 wav 合成 |
| `GET /` | 就绪探活字符串 |

新增（仅监听 `127.0.0.1`）：

| 路由 | 说明 |
| --- | --- |
| `GET /v1/health` | 状态、产品标识、版本、实际监听端口、感知开关；供进程复用判定 |
| `GET /v1/proactive/pull` | 取出一条待播报主动发言，空则 `{}`；TTL 过期丢弃、消费后清空 |
| `POST /v1/perception` | 开关、采样间隔、冷却、上限、UIA/OCR 开关、黑名单 |
| `GET /v1/perception/status` | 状态、脱敏的最近触发原因与进程、当日计数、待播报标志 |
| `GET /v1/config` | LLM 配置摘要（`api_key` 掩码）与感知配置 |
| `POST /v1/config/llm` | 更新三套配置并重建客户端、写回 `server.toml`、即时生效 |
| `POST /v1/shutdown` | 优雅退出 |

### 2.4 配置与密钥

`server.toml` 是服务端唯一配置，包含 `port`、`chat` / `emotion` / `translate` 三套 `ClientConfig`、`gpt_sovits` 与 `perception` 段。默认后端为阿里云百炼 OpenAI 兼容端点，密钥由 `scripts/init_server_config.py` 从 `效果演示\api_key.md` 读取并写入，明文不进入文档、日志、源码与发布包；`GET /v1/config` 掩码回显，提交掩码视为不修改。

### 2.5 运行环境

固定 `conda activate backend`（Python 3.11.18）。该环境已具备 fastapi / uvicorn / pydantic / httpx / openai / pillow / numpy / onnxruntime / opencv / websockets / tomllib；本轮补装 `pywin32 psutil uiautomation tomlkit pyinstaller`，`rapidocr-onnxruntime` 与 `mss` 留待 L3。未使用 `stpzw`，未新建 venv。

---

## 3. 屏幕感知与主动发言

### 3.1 采集层次

| 级别 | 内容 | 状态 |
| --- | --- | --- |
| L1 | `GetForegroundWindow` 取窗口标题与进程名 | 已实现 |
| L2 | UIA 控件文本（深度 3、最多 40 条，异常降级） | 已实现，可关闭 |
| L3 | `ImageGrab` 截图 + `rapidocr-onnxruntime` OCR | 接口预留，安装依赖后自动启用 |
| L4 | 截图送多模态 LLM | 不做 |

采集只返回结构化文本与指纹，像素不落盘、不上传；自身进程窗口与黑名单命中在采集层直接挡掉。

### 3.2 触发链

```
定时采样（默认 60 s，可配，配置更新即时唤醒）
  → 隐私过滤（开关 / 黑名单 / 自身窗口 / 无前台窗口）
  → 文本指纹与上次比对，无变化则丢弃
  → 稳定确认（连续 N 次一致，默认 2）
  → 冷却（默认 180 s）与每日上限（默认 30）校验
  → 入串行 LLM 队列生成一句主动发言（携带屏幕文本摘要）
  → 待播报队列（容量 1、TTL 300 s，新覆盖旧）
  → Unity BubbleLoop 按 45–90 s 节奏轮询拉取
```

客户端侧静默规则沿用 `!IsChatOpen && !IsMenuOpen`；用户刚发言、全屏与锁屏的进一步静默通过无前台窗口、冷却与客户端轮询节奏共同收敛。主动发言不写入用户对话 token 栈，避免污染上下文。

### 3.3 隐私边界

默认关闭、右键菜单与设置页双入口可开关、应用黑名单（进程名或标题关键字，预置 QQ / 微信 / 密码管理器 / 银行 / 无痕窗口等）、只取窗口标题/进程名/控件文本、不读剪贴板与键鼠、截图只内存处理、日志仅记录脱敏触发原因、关闭时清空待播报与内存缓存。允许结构化文本摘要发往云端 LLM，用户可随时切换任意 OpenAI 兼容端点或 Ollama。

### 3.4 两类用户可配置接口

| 接口 | 数据 | 行为 |
| --- | --- | --- |
| 自定义 LLM | `server.toml` 三套 `ClientConfig` | `POST /v1/config/llm` 支持 `shared`（三套共用）或分别配置；默认共用 Qwen 后端，支持 Ollama 与任意 OpenAI 兼容端点，不硬编码厂商列表 |
| 禁止读取的应用 | `perception.blacklist` 字符串数组 | `POST /v1/perception` 更新；命中前台应用整轮丢弃，不进入指纹、摘要、队列与日志 |

---

## 4. 客户端改动

### 4.1 逐文件清单

| 文件 | 改动 |
| --- | --- |
| `PetChatService.cs` | `RemoteChatServiceSlot` 换为 `RemoteChatService`：`WWWForm` 表单 POST、显式 timeout、失败明确提示；`IChatService` 与 `PetUI` 不变 |
| `PetRuntime.cs` | 注册真实实现并调用 `PetServerProcess.Ensure`；`BubbleLoop` 改为 `PullProactive` 轮询；`Quit` 调用托管收尾 |
| `PetServerProcess.cs`（新增） | 端口探测、健康检查、进程拉起、优雅退出与超时强杀；编辑器内跳过 |
| `PetSettingsService.cs`（新增） | 配置/状态/黑名单/开关的 HTTP 协程封装与数据类 |
| `PetUI.cs` | 入口条收缩、设置子页面（6 分组）、右键菜单感知开关、与切换模型面板互斥 |
| `PetConfig.cs` + `pet_config.json` | `ViewerEntryNames` 两项；新增 `ChatTimeoutSeconds` / `ChatEmotionCsv` / `PerceptionEnabled` / `ServerExecutable` / `ServerArgs` / `ServerWorkDir`；`MenuOverlayHeight=230`；`EnableRemoteChat=true` |
| 内核、场景、`Config.json`、`EditorBuildSettings` | 零改动 |

### 4.2 双向通路

| 通路 | 流程 |
| --- | --- |
| 被动 | 聊天面板 `OnSubmit` → `RemoteChatService`（表单 POST，timeout 75 s）→ FIFO 队列 → chat + 并行情绪/翻译 → `ChatReply.DisplayText` → `AppendMessage`；失败清除 thinking 并给出提示 |
| 主动 | 感知触发 → 同一队列 → 待播报队列 → `BubbleLoop` 轮询 `GET /v1/proactive/pull` → `ShowBubble`；空响应本轮不弹 |

### 4.3 查看器界面与设置子页面

查看器直接可见仅 **切换模型 / 设置 / 返回桌宠**（`ViewerEntryNames` 两项 + 固定返回按钮，`BuildViewerBar` 结构不变）。设置页仿 `BuildCharaPanel` 的 520×700 浮层，含 `ScrollRect`，与切换模型面板互斥，不参与 `PetOverlayKind` 扩窗。

| 分组 | 状态 | 内容 |
| --- | --- | --- |
| 记忆系统 / 自定义人设 / 自定义模型 | 预留 | 占位提示与 Toast，自定义模型按 R1 归为 3D 资源扩展 |
| 自定义 LLM | 实现 | 共用/分别两种模式，`api_url / api_key(掩码) / model / proxy` 编辑与保存 |
| 禁止读取的应用 | 实现 | 输入新增、逐项删除、列表展示 |
| 屏幕感知与隐私 | 实现 | 开关、状态、采样间隔 |

数据经 `PetSettingsService` 走 HTTP，`PetUI` 不含网络逻辑；`api_key` 掩码提交视为不修改。

### 4.4 右键菜单

新增第四项「屏幕感知：开/关」，`MenuOverlayHeight` 由 160 调整为 230；点击后写回 `pet_config.json` 并调用 `POST /v1/perception`，与设置页共用状态。

---

## 5. 进程托管与发布

### 5.1 生命周期

```
双击 UmaDesktopPet.exe
  → PetServerProcess.Ensure（协程，编辑器内跳过）
      - GET /v1/health 命中产品标识 → 复用现有实例
      - 否则拉起无窗口后台进程，最多轮询 30 次 × 0.35 s 等就绪
  → PetRuntime 正常注入
  → 关闭窗口 / 右键退出
      - POST /v1/shutdown → 等待 3 s → 必要时 Kill
      - 服务端 lifespan 停止感知线程、清空队列、收尾 GPT-SoVITS 子进程
```

### 5.2 启动口径

| 形态 | 可执行文件 | 参数 |
| --- | --- | --- |
| 发布期（优先） | `<exe 目录>\server\server.exe` | `--config server.toml`，工作目录同 exe |
| 开发期 | `pet_config.json` 的 `ServerExecutable`（backend 解释器） | `ServerArgs` 指向 `server/main.py`，`ServerWorkDir` 为源码根 |

存在打包版 `server.exe` 时忽略开发期配置，避免发布产物依赖本机 conda 环境。端口探测复用实例时不发送 shutdown，避免误关其他会话的服务端。

### 5.3 发布结构

```
Builds\Win64\DesktopPet\
  UmaDesktopPet.exe + Unity 既有目录
  Config.json、pet_config.json
  server\
    server.exe + _internal\      PyInstaller onedir（约 239 MB）
    server.toml                  本机生成，api_key 留空
    server.toml.example
```

`scripts/build_server.py` 用 `backend` 环境打包并组装；`--add-binary` 显式携带 conda 的 `ffi.dll`、`liblzma.dll`、`libexpat.dll`（PyInstaller 无法自动解析，缺 `ffi.dll` 会导致 `_ctypes` 导入失败）。发布包只带模板与空密钥的 `server.toml`，**首次使用前需二选一**：在查看器「设置 → 自定义 LLM」填入 `api_key` 并保存，或本机运行 `scripts\init_server_config.py --target <产物>\server\server.toml` 生成配置；否则聊天会返回服务端错误提示。

---

## 6. 验收结果

| 项 | 结果 |
| --- | --- |
| Unity 编译 | 0 个 `error CS`，`integration_compile.log` 结尾 `Exiting batchmode successfully now!` |
| Win64 构建 | `Build Finished, Result: Success`（`integration_build.log`） |
| 端点对拍 | `/`、`/v1/health`、`/v1/config`、`/v1/perception/status`、`/v1/proactive/pull`、`/v1/setSystemPrompt`、`/v1/clear`、`/v1/vits-fast`（未启服务返回 500）、`/v1/gpt-sovits`（404）全部符合契约 |
| Qwen 连通性 | 一次最小 `POST /v1/chat` 返回三字段，耗时约 1.2 s |
| 配置接口 | `POST /v1/config/llm` 共用与分别模式、`POST /v1/perception` 开关与黑名单均即时生效；`GET /v1/config` 的 `api_key` 掩码回显 |
| 感知闭环 | 开启后采集到前台应用 `dontstarve_steam_x64.exe`，生成主动发言「哎呀，又在饥荒世界里冒险啦？小心别被蜘蛛追哦～」，情绪「打招呼」；轮询取到后队列清空；关闭后停止采集 |
| 打包版 | `server.exe --config server.toml --port 32680` 启动成功，`/v1/health` 返回实际端口 32680、`/v1/config` 200、`/v1/shutdown` 正常 |

---

## 7. 与评审稿的偏差

| 项 | 说明 |
| --- | --- |
| 打包 DLL | R2 实测确认需显式携带 3 个 conda DLL，已写入打包脚本 |
| 发布目录层级 | PyInstaller 初次输出为 `server\server\`，已整理为 `server\`；最终改为每次输出唯一临时目录再 `copytree` 覆盖，避免 PyInstaller 批量删除已有发布目录 |
| 初始化脚本 | 发布目录不再复制依赖源码包的 `init_server_config.py`，改为组装时生成 `api_key` 为空的 `server.toml` |
| LLM 加固 | 新增 429/5xx 退避重试与情绪/翻译错峰（实测百炼限流后补充） |
| 配置热更新 | 新增 `wake_event` 唤醒，使采样间隔与开关即时生效 |
| 托管优先级 | 打包版存在时优先于 `pet_config.json` 中的开发期命令 |
| 健康检查 | `port` 返回实际监听端口而非配置值 |

---

## 8. 回滚与遗留

| 层级 | 回滚方式 |
| --- | --- |
| 对话 | `EnableRemoteChat=false` 回退本地桩 |
| 感知 | 关闭开关（默认关闭），清空待播报 |
| 服务端 | Go 仓库 `D:\UmaAIChat\UmaAIChatServer` 完整保留，可独立编译运行；Python 服务端目录可整体移除（同一时刻只启一个，避免端口冲突） |
| 客户端 | 删除 `PetServerProcess.cs` / `PetSettingsService.cs`，还原入口条与菜单改动即回到 §7.1 状态 |
| 配置 | `ViewerEntryNames` 还原 4 项；`server.toml` 缺失时按默认值生成 |

遗留 P1 见 §1；已知 BUG-001 按要求未动。

后续增量（提示词四段拼接、自定义设定、24 项动作与表情目录及 3D 驱动）单独记录于 `7_2_prompt_performance_implementation.md`，本文所列契约与端口未变。
