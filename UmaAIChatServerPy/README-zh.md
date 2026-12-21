# UmaMasCot 服务端（UmaAIChatServerPy）

[English](README.md) | 简体中文

## 概览

| 项目 | 值 |
| --- | --- |
| 运行时 | Python **3.11**（发布环境为名为 `backend` 的 conda 环境） |
| 框架 | FastAPI + Uvicorn |
| 默认监听 | `127.0.0.1:32679`（默认仅本机回环） |
| 配置 | 单一 `server.toml`；模板为 `server.toml.example` |
| API 文档 | FastAPI 自带的 Swagger / ReDoc 已关闭（`docs_url=None`、`redoc_url=None`） |
| 健康检查标识 | `product = "UmaAIChatServerPy"`，`version = "1.0.0"` |
| 长期记忆持久化 | `%LOCALAPPDATA%\UmaAIChat\` 下的 SQLite |
| 聊天历史 | 由客户端持有，不在服务端 |
| 游戏数据访问 | 不访问。客户端读取游戏数据，只把角色名与资源标识发给服务端 |

服务端负责代理 OpenAI 兼容大模型、拼接提示词、解析动作/表情标记、管理短期上下文与长期记忆、可选地观察前台窗口以主动发言，并保留旧版 TTS 接口。它没有身份验证和 TLS，设计上只供本机访问。

## 从源码运行

### 安装

```powershell
cd UmaAIChatServerPy
python -m venv .venv
.venv\Scripts\Activate.ps1
pip install -r requirements.txt
Copy-Item server.toml.example server.toml
```

然后编辑 `server.toml`，至少填写 `[chat].api_url`、`[chat].api_key` 与 `[chat].model`。也可以让桌面客户端的设置页写入这些值。由设置页管理时，`chat`、`emotion`、`translate` 三段必须使用同一个端点、密钥与模型；客户端总是只发送一份 `shared` 配置。

启动：

```powershell
python entry.py
```

或显式指定：

```powershell
python server/main.py --config server.toml --host 127.0.0.1 --port 32679
```

`entry.py` 是 PyInstaller 入口，也可以直接从源码运行。`main.py` 支持 `--config`、`--host`、`--port` 与 `--work-dir`；端口传 `0` 表示使用 `server.toml` 中的 `port`。

检查是否启动：

```powershell
Invoke-RestMethod http://127.0.0.1:32679/v1/health
```

发布目录中的打包服务端在自身目录下以 `server.exe --config server.toml` 运行。桌面客户端通常会自启动它，不要再手动启动第二份。

### 本机配置生成

`scripts/init_server_config.py` 可以从本机文件读取密钥并生成配置：

```powershell
python scripts/init_server_config.py --key-file "<你的密钥文件>"
```

脚本读取文件中第一行以 `sk-` 开头的内容，写入三段 LLM 配置；不会打印密钥。生成的 `server.toml` 已被版本控制忽略，请勿提交。

### 屏幕感知关闭开关

桌面客户端的感知开关关闭时，会给子进程设置环境变量 `UMA_PET_DISABLE_PERCEPTION=1`。服务端以此启动时，`server/main.py` 会在采集循环启动**之前**关闭旧配置中的 `[perception].enabled`，避免 `server.toml` 中残留的开启状态让服务端在用户已关闭时仍开始采集前台信息。

手动测试：

```powershell
$env:UMA_PET_DISABLE_PERCEPTION = "1"
python entry.py
```

## 配置参考（`server.toml`）

服务端会把文件与 `server/config.py` 中的默认值合并。通过 API 写入时会用 `tomlkit` 保留注释与排版。手动编辑后需重启；通过 API 的更新会重建 LLM 客户端并把相关功能状态传播到运行中的服务。

| 段 | 键 | 含义 |
| --- | --- | --- |
| 顶层 | `port` | 监听端口，默认 `32679` |
| `[chat]` | `api_url`、`api_key`、`model`、`proxy` | 主对话客户端使用的 OpenAI 兼容端点。地址可以是基础 URL，也可以是完整的 `/chat/completions` 地址。 |
| `[emotion]` | 同上 | 仅在主回复没有动作/表情标记且 `[performance].emotion_fallback` 为 true 时，用于回退判断情绪 |
| `[translate]` | 同上 | 翻译客户端；只在请求要求中文或英文翻译（`language` 为 1 或 2）时使用 |
| `[gpt_sovits]` | `enable`、`path`、`port`、`bind_ip` | 可选的 GPT-SoVITS 进程集成；当前客户端不使用 |
| `[persona]` | `name`、`user_title`、`text`、`memory` | 全局自定义人设。`name` 留空使用角色名；`user_title` 留空不特别称呼；`text` 留空使用角色默认人设。`memory` 是旧字段，会导入一次后清空；新记忆统一保存在 SQLite。 |
| `[performance]` | `selected`、`disabled`、`emotion_fallback` | 设置页显示项（`selected`）、关闭项 id（`disabled`）与可选情绪回退。不写 `selected` 时使用默认 12 动作 + 12 表情；显式写 `[]` 表示用户全部移除。每类最多启用 12 项。 |
| `[memory]` | `context_window`、`reply_reserve`、`safety_margin`、`enabled`、`auto_chat`、`auto_screen` | 短期上下文预算（按 UTF-8 字节保守估算）与长期记忆、自动提取开关。三项预算整组校验，无效时带警告回退默认值。`auto_chat`、`auto_screen` 默认关闭。 |
| `[perception]` | `enabled`、`sample_interval`、`cooldown_seconds`、`daily_limit`、`stable_count`、`proactive_ttl`、`use_uia`、`use_ocr`、`blacklist` | 屏幕感知开关、节流参数与黑名单。感知默认关闭，OCR 默认关闭。 |

说明：

- `[chat]`、`[emotion]`、`[translate]` 为兼容而分成三段，但 `POST /v1/config/llm` 只接受一份 `shared` 对象并写入三段。手动改端点时，三段要一起改。
- API 密钥以明文保存在 `server.toml`。`GET /v1/config` 会掩码；服务端不会打印密钥。
- `server.toml` 已被 `.gitignore` 排除，不要把个人配置打进发布包。
- 预算约束为：`context_window >= 2048`、`reply_reserve >= 128`、`safety_margin >= 128`，且 `context_window - reply_reserve - safety_margin >= 1024`。

## HTTP API

除根路径外，接口都在 `/v1/` 下。大部分修改接受 JSON；`/v1/chat` 与旧版提示词、TTS 接口使用表单字段。

| 方法 | 路径 | 用途 |
| --- | --- | --- |
| GET | `/` | 返回 `The service is ready.` |
| GET | `/v1/health` | `{status, product, version, port, perception}` |
| POST | `/v1/chat` | 表单字段 `prompt`、`emotion`、`language`、`chara`，返回下方回复对象 |
| POST | `/v1/setSystemPrompt` | 表单字段 `prompt`；设置系统提示词覆盖值（留空则恢复），并清空上下文 |
| POST | `/v1/clear` | 清空当前短期对话上下文 |
| GET / POST | `/v1/vits-fast` | VITS-fast 探活与 WAV 合成（旧版 TTS） |
| GET / POST | `/v1/gpt-sovits` | GPT-SoVITS 探活与 WAV 合成（旧版 TTS） |
| GET | `/v1/proactive/pull` | 取出下一条主动发言；感知关闭或无内容时返回 `{}` |
| POST | `/v1/perception` | 更新感知设置的一部分；JSON |
| GET | `/v1/perception/status` | 感知循环状态与最近原因 |
| GET | `/v1/config` | 对外配置，API 密钥已掩码 |
| POST | `/v1/config/llm` | JSON `{"shared": {"api_url", "api_key", "model", "proxy"}}`，写入三段 LLM 配置并重建客户端 |
| GET | `/v1/config/llm/models` | 查询参数 `api_url`、`api_key`、`proxy`；拉取 `{api_url}/models` 供设置页下拉 |
| POST | `/v1/config/chara` | JSON `{"chara": "角色名"}`；同步当前角色，角色变化时清空上下文 |
| GET / POST | `/v1/config/persona` | 查询参数 `chara`；读取或写入 `name`/`user_title`/`text`；`{"reset": true}` 恢复默认 |
| GET | `/v1/config/actions` | 当前动作/表情设置项与启用数量 |
| GET | `/v1/config/actions/library` | 分页搜索：`kind`、`q`、`page`、`size` |
| POST | `/v1/config/actions` | `add`、`remove`、`id` + `enabled`、`disabled` 或 `emotion_fallback` |
| GET | `/v1/memory` | 列出长期记忆 |
| POST | `/v1/memory/add` | JSON `scope`、`text`、`ttl_days`（`0`、`7`、`30`、`90`） |
| POST | `/v1/memory/delete` | JSON `id` |
| POST | `/v1/config/memory` | JSON，只能是布尔键 `enabled`、`auto_chat`、`auto_screen` 的非空子集 |
| POST | `/v1/shutdown` | 请求优雅关闭服务端 |

### `POST /v1/chat` 契约

请求（`application/x-www-form-urlencoded`）：

| 字段 | 含义 |
| --- | --- |
| `prompt` | 用户消息 |
| `emotion` | 候选情绪标签 CSV；只在情绪回退路径使用 |
| `language` | `0` = 不翻译，`1` = 中文，`2` = 英文；当前桌面客户端固定发送 `0` |
| `chara` | 当前角色显示名；用于解析默认人设与记忆作用域 |

响应 JSON：

| 字段 | 含义 |
| --- | --- |
| `Message` | 去掉动作/表情标记行的回复正文 |
| `Emotion` | 选中的动作名或回退标签 |
| `Translate` | 请求了翻译时的译文 |
| `Action`、`Face` | 选中的目录名称，可为空 |
| `ActionAsset`、`ActionMiniAsset`、`FaceAsset`、`FaceMiniAsset` | 客户端在正常/Q 版模型上使用的资源键 |
| `Tokens`、`PromptTokens`、`CompletionTokens` | 本轮总用量，含主对话、情绪回退与翻译 |
| `SessionTokens` | 服务端进程启动以来的累计用量 |
| `Code`、`Error` | 结构化错误；成功时 `Code` 为空 |

请求失败时的 `Code` 取值：`PERSONA_TOO_LONG`、`INPUT_TOO_LONG`、`CONTEXT_LIMIT`、`UPSTREAM_FAILED`、`EMPTY_REPLY`、`CANCELLED`。`Code` 非空时，客户端显示 `Error`，不播放动作，也不显示本轮 token。

如果 HTTP 客户端断开连接，服务端会取消在途请求。

### 设置与动作端点

- `GET /v1/config/persona` 返回已保存的自定义人设、当前角色默认正文、解析后的显示名，以及是否命中默认人设。
- `POST /v1/config/persona` 若正文与当前角色默认一致，会存为空字符串，表示继续使用角色默认；`{"reset": true}` 恢复空名字、空正文与默认称呼。
- `POST /v1/config/actions` 支持：
  - `{"add": "<id>"}`：把资源库项加入设置页，默认关闭。
  - `{"remove": "<id>"}`：从设置页移除，默认项也可移除，之后可从资源库加回。
  - `{"id": "<id>", "enabled": true|false}`：开关；同类已有 12 项启用时，继续启用会失败。
  - `{"disabled": ["<id>", ...]}`：整体替换关闭集合。
  - `{"emotion_fallback": true|false}`：设置回退开关。
- `GET /v1/config/llm/models` 使用传入的密钥；为空或掩码时回退已存密钥。部分服务商不支持 `/models`，此时设置页允许手动填模型名。

## 运行时行为

### 提示词拼接与回复解析

`server/prompt.py` 按顺序拼接 system 提示词：

1. `server/persona/template.md` 中的通用模板
2. 角色特有的默认人设或全局自定义正文
3. 当前身份设定（角色名与对用户的称呼）
4. 回复格式，只列出已启用的动作与表情名称
5. 较早对话的前情摘录（若有）
6. 检索到的长期记忆（若有）
7. 主动发言时的专项规则

当前问题作为单独的 user 消息发送；主动发言时屏幕摘要会以 `【背景】` 段落加入。模型被要求输出一行 `[动作:名称][表情:名称]` 标记，解析后从显示文本中剥离。服务端只在已启用目录内解析名称。

桌面客户端的 `language` 固定为 `0`，所以正常使用时不翻译；翻译客户端保留给其他调用方或未来界面。

### 短期上下文

- 短期对话状态保存在内存中，不写入 SQLite，也不写服务端历史文件。服务端重启、角色实际变化、显式清空上下文或修改人设/系统提示词时会清空；LLM、记忆与感知配置变化只会让待提取的记忆样本按 revision 失效，不会清空当前短期对话。
- 上下文预算按 UTF-8 字节保守估算，不是服务商计费 token 数。超出预算或空闲六小时后轮换；较早的内容可压缩为摘录。
- `GET /v1/clear` 清空当前短期上下文；客户端的显示历史与此独立。

### 长期记忆

- 冻结/打包的服务端使用 `%LOCALAPPDATA%\UmaAIChat\memory.sqlite3`，源码运行使用同目录的 `memory-dev.sqlite3`。
- 全库硬上限 99 条；按当前角色作用域或全局 `*` 隔离，去重，可带 TTL。手动添加的期限为 `0`、`7`、`30`、`90` 天。自动聊天/屏幕提取默认关闭，由 `[memory].auto_chat` 与 `[memory].auto_screen` 控制。
- 检索是对最多 99 行的本地字面/特征匹配，不使用向量模型、向量数据库或分词服务。
- 旧的 `[persona].memory` 会在导入记忆库后从 `server.toml` 清空。长期记忆通过 `/v1/memory*` 接口管理。

### 屏幕感知与主动发言

- 默认路径只读取前台窗口标题、进程名，以及（开启 `use_uia` 时）Windows UI Automation 文本。L3 OCR 为可选功能，需要额外安装 `rapidocr-onnxruntime` 及其 Pillow/numpy 等依赖，默认关闭。
- 服务端会忽略自身客户端/服务端进程，以及命中黑名单（进程名或窗口标题做大小写不敏感子串匹配）的窗口。采集文本只存在于内存，不持久化截图或像素。
- `[perception]` 控制采样间隔、冷却、每日上限、稳定次数与主动发言 TTL。`GET /v1/proactive/pull` 把待发内容交给客户端；感知关闭时返回 `{}`。
- 主动发言请求不包含聊天原文，只使用角色人设、屏幕摘要与允许的长期记忆。客户端把返回文本显示为气泡，并可应用动作/表情标记。
- 桌面客户端关闭感知时会给服务端设置 `UMA_PET_DISABLE_PERCEPTION=1`，见上文。

### 旧版 TTS

服务端保留与 Go 版兼容的 VITS-fast 和 GPT-SoVITS HTTP 接口。VITS-fast 探测固定地址 `http://127.0.0.1:7860`；GPT-SoVITS 开启后使用 `[gpt_sovits].path` 下已安装的运行时，并启动其 `api_v2.py`。当前桌面客户端没有语音播放代码，因此这些接口只供外部调用方或未来的客户端使用。TTS 配置不会出现在 `GET /v1/config` 中。

## 数据文件与生成脚本

仓库内提交的数据：

- `server/data/persona_library.json`：145 位角色，以主流中文译名为键，包含用于解析的日文名与别名。兜底正文为 `server/persona/default.md`；`server/persona/template.md` 是通用提示词；`server/persona/samples_1001.md` 是特别周例句。
- `server/data/performance_library.json`：3,103 个动作与 115 个表情，供设置页资源库使用。
- `server/catalog.py`：默认 24 项（12 动作 + 12 表情）。

生成脚本：

- `scripts/build_persona_library.py` 读取本机未入库的 `效果演示\赛马娘官方设定_中文翻译.md` 与客户端角色表，生成人设库。
- `scripts/build_performance_library.py` 读取本机未入库的 `UmaAIChat\UmaViewer_docs\verification\performance_catalog_dump.txt`，生成动作表情库。
- 这两个输入位置都不在发布仓库中，生成的 JSON 已提交；全新克隆无法直接重新生成，需要维护者提供原始翻译/盘点文件。
- `scripts/init_server_config.py` 见上文。

人设与动作表情数据来源于游戏内容，相关权利见根目录免责声明。

## 测试

在本目录下使用 Python 3.11 运行：

```powershell
python -m pytest -q
```

`tests/` 中有 38 个测试函数，覆盖上下文预算、提示词/人设处理、LLM 用量汇总、记忆存储/检索/提取，以及感知与主动发言门控。测试不调用真实大模型，也不需要游戏数据。首次运行可能在本目录生成 `pytest` 缓存；该目录已被版本控制忽略。

## 打包

```powershell
cd UmaAIChatServerPy
python scripts/build_server.py
```

脚本会：

- 以 `entry.py` 为入口运行 PyInstaller `--onedir`，并为 Uvicorn 与 Windows 采集库补隐藏导入。
- 把 `server/persona` 与 `server/data` 作为数据文件打入。
- 输出到唯一的 `build\dist\<时间戳>\server` 目录，再复制到 `UmaAIChat\Builds\Win64\DesktopPet\server`。
- 在可用时复制 conda 的 `ffi.dll`、`liblzma.dll`、`libexpat.dll` 与 `sqlite3.dll`。该脚本按项目的 conda `backend` 环境编写；在其他环境中构建时请实测生成的程序能否启动。
- 复制 `server.toml.example`；仅当目标不存在时才从模板创建 `server.toml`，因此已有的本机配置会保留。

输出目录包含 `server.exe`、`_internal\`、`server.toml` 与 `server.toml.example`（运行后可能还有 `gpt-sovits` 目录）。客户端的 `PetBuild.BuildWin64` 不会创建这个目录，组装发布包时需要单独构建服务端。

打包注意：

- Python 代码变化后必须重新构建并替换 `server.exe`；`PYZ` 内嵌在该可执行文件中，只复制 `_internal\` 不够。
- 如果 `server.toml` 含真实 API 密钥，不要分发。建议只附带模板，由设置页或 `scripts/init_server_config.py` 在本机生成。
- `build/` 与 `gpt-sovits/` 已被 `.gitignore` 排除。
- 构建后先在打包出的 `server.exe` 上验证 `/v1/health`，再组装桌面客户端。

## 安全与隐私说明

- 服务端是本地辅助进程，没有身份验证、TLS 或 CORS 配置；请保持监听回环地址，不要把 `32679` 端口暴露到局域网或互联网。
- API 密钥以明文保存在 `server.toml`。`GET /v1/config` 会掩码，但文件和备份仍需妥善保管。
- 开启屏幕感知后，窗口标题、进程名与界面文字可能被读取，并作为主动发言请求的一部分发送给配置的大模型。请使用黑名单和总开关；不需要时关闭感知。
- 对话内容与记忆提取样本可能发送给配置的大模型。本项目没有自营云服务或账号系统。
- 服务端日志输出到 stdout（`[request] ...`、`[config] ...`、`[server] ...`）。由桌面客户端启动时没有控制台窗口；需要查看日志时请手动运行服务端。

## 已知限制

- 屏幕采集与 TTS 面向 Windows；非 Windows 环境会把采集降级为不可用。整个产品只支持 Windows x64。
- OCR 是可选功能，需要 `requirements.txt` 之外的额外包。
- 当前桌面客户端不使用 `language` 翻译，也没有调用旧版 TTS 接口。
- 长期记忆是 99 条上限的小型本地词法存储，不支持向量检索。
- 对话响应一次性以 JSON 返回，不支持流式输出。
- 数据生成脚本依赖本机未入库的输入，见上文。
- 手动修改 `server.toml` 后需要重启；需要即时生效时优先使用客户端设置页。
- API 没有身份验证，只适合本机回环使用。
