# 145 位角色默认人设库 · 实现说明

适用范围：`UmaAIChat/Assets/DesktopPet`、`UmaAIChatServerPy`、`效果演示/赛马娘官方设定_中文翻译.md`。
状态：已实现并通过本机验证。最后更新：2026-12-06。

---

## 1. 需求与边界

人设表 `效果演示/赛马娘官方设定_中文翻译.md` 给出 145 位角色的官方设定中文译文，与权威名单逐条对齐；此前服务端只有 `server/persona/default.md` 一份特别周专属模板，切换模型后提示词仍沿用特别周性格。本轮把「默认人设」由单一模板改为按角色选取。

| 决策项 | 结论 |
| --- | --- |
| 正文组织 | 通用骨架 + 官方设定译文。沿用 `default.md` 的世界观、说话规则、称呼行与 `{name}`/`{user_title}` 占位符，仅把「性格」段替换为该角色的官方设定译文；特别周继续保留其专属日语台词例句 |
| 自定义设定边界 | 自定义项全局有效，切换角色不改动 `[persona].name/user_title/text/memory`；仅当自定义正文为空时使用该角色默认人设。设置页「恢复默认」回到当前角色的默认人设 |
| 数据口径 | 以 `PetCharaNames.cs` 固化的 145 位名单为准，主流中文译名为键；别名、日文原名仅用于辅助解析，不参与展示 |
| 改动红线 | `Version2.unity`、`Config.json`、UmaViewer 内核源码、`EditorBuildSettings` 仍为零改动；`/v1/*` 既有契约不变 |

---

## 2. 数据与生成链路

`scripts/build_persona_library.py` 为唯一导出入口，输入与输出如下：

| 类别 | 路径 | 用途 |
| --- | --- | --- |
| 输入 | `效果演示/赛马娘官方设定_中文翻译.md` | 145 段官方设定译文，标题格式 `**日文名（中文译名）**` |
| 输入 | `UmaAIChat/Assets/DesktopPet/PetCharaNames.cs` | 收录范围、`chara_data.id`、主流译名、别名、日文原名 |
| 输入 | `server/persona/template.md` | 通用人设骨架，含 `{name}`、`{user_title}`、`{profile}` |
| 输入 | `server/persona/samples_1001.md` | 特别周专属台词例句 |
| 输出 | `server/data/persona_library.json`（约 246 KB） | 145 条完整默认人设正文 |
| 输出 | `server/persona/default.md` | 兜底模板，恒等于特别周条目 |

JSON 以主流译名为键，条目字段为 `id`、`cn`、`jp`、`aliases`、`profile`、`text`、`samples`。`text` 已渲染完毕，只保留 `{name}` 与 `{user_title}` 交由 `PromptBuilder` 替换。

生成时强制校验：人设表与名单的日文名集合完全相同、主流译名逐条一致、译名与正文非空、正文不含花括号、模板含 `{profile}` 且成品无残留。已知笔误 `サクラチトせオー` 归一到名单口径 `サクラチトセオー`；任一校验失败即中止，不写出半成品。

`default.md` 相对上一轮的唯一变化是性格段由特别周的文字转述换为官方设定译文，其余段落与例句逐字不变。

---

## 3. 服务端解析与拼接

| 模块 | 职责 |
| --- | --- |
| `server/persona_library.py` | `PersonaLibrary` 加载 JSON，构建「主流译名 / 别名 / 日文原名 → 条目」索引；归一化时去除全部空白；提供 `resolve`、`default_text`、`info`、`count`；未命中时回退 `default.md` |
| `server/prompt.py` | `default_text(chara_name)`、`persona_text(chara_name)` 接收角色名；自定义正文优先，否则取该角色默认正文；`_body` 替换占位符，四段拼接结构与回复格式段不变 |
| `server/config.py` | `update_persona` 只负责存取，移除文件读取；「正文与默认模板一致 → 置空」的规范化上移到路由层，因为默认正文随角色变化 |
| `server/app.py` | `/v1/config/persona` 的 GET 与 POST 接受可选 `chara` 查询参数；GET 回显 `default_text`、`chara`、`has_default`；POST 若正文等于当前角色默认正文则置空；`persona_get` 的 `resolved_name` 也按该角色取值 |

优先级不变：`/v1/setSystemPrompt` 显式覆盖 > 自定义人设正文 > 当前角色默认正文 > `default.md`。`/v1/chat` 的 `chara` 参数原本只用于取名，现同时决定人设正文。

---

## 4. 当前角色同步契约

屏幕感知的主动发言由后台线程生成，早于任何对话请求，服务端必须记住当前角色。

| 项 | 实现 |
| --- | --- |
| 状态 | `LLMManager.current_chara_name`，内存态，不落盘；`set_current_chara` 仅在角色变化时更新并清空上下文 |
| 新端点 | `POST /v1/config/chara`，JSON `{"chara":"主流译名"}`，返回 `ok`、`changed`、`chara`、`resolved`（解析出的中文名、日文名、设定摘要、是否命中、库容量） |
| 补充来源 | `POST /v1/chat` 的 `chara` 表单字段同样调用 `set_current_chara`，兼容未同步的旧客户端 |
| 主动发言 | `generate_proactive` 用 `current_chara_name` 构造 Task，后台生成的提示词与当前角色一致 |
| 上下文 | 角色变化清空 `token_stack`，避免上一位角色的对话史串入新角色 |

客户端在启动与每次切换模型时调用该端点；启动期服务端可能尚未拉起，故按 0.5 秒间隔最多重试 20 次。

---

## 5. 客户端改动

| 文件 | 改动 |
| --- | --- |
| `PetSettingsService.cs` | 新增 `CharaPayload` 序列化类型 |
| `PetUI.cs` | 新增 `CharaQuery()`，用 `Uri.EscapeDataString` 编码 `_cfg.CharacterName`；`/v1/config/persona` 的 GET、保存、恢复默认三处均附 `?chara=`；设置页分区标题显示当前角色名 |
| `PetRuntime.cs` | 新增 `SyncCharaRoutine()`；`Start()` 在 `PetServerProcess.Ensure` 之后、`SetChara()` 在落盘配置之后各触发一次；`SetChara()` 另调 `_ui.RefreshSettings()` 立即刷新设置页缓存的人设正文 |

打开设置页总会触发 `RefreshSettings()`，因此人设正文输入框回填的是当前角色的默认人设；保存与恢复默认都按同一角色口径判定。发布包由 `scripts/build_server.py` 的既有 `--add-data` 覆盖新增文件。

---

## 6. 验收结果

| 项 | 结果 |
| --- | --- |
| 数据导出 | 145 条，与 `PetCharaNames.cs` 145 行逐条对应；无缺失、无重复、无译名不一致；别名与日文原名解析均命中；全库占位符与译文逐条校验 0 错，清单见 `verification/persona_library_check.txt` |
| 服务端单元验证 | 「无声铃鹿」正文含「大逃げ」而「特别周」不含；自定义正文优先于角色默认；与默认一致的正文保存后 `[persona].text` 仍为空；切换角色后自定义正文保留；恢复默认后取到新角色设定 |
| 真实 HTTP 验证 | `POST /v1/config/chara`、`GET /v1/config/persona?chara=…`、`GET /v1/config/persona`（按当前角色）、`/v1/health`、`/v1/shutdown` 均返回预期结构，中文查询参数正确解码 |
| Unity 编译 | `persona_library_compile.log`：退出码 0，`0` 个 `error CS`，`Exiting batchmode successfully now!` |
| Unity 构建 | `persona_library_build.log`：退出码 0，`0` 个 `error CS`；`Assembly-CSharp.dll` 已更新 |
| 发布包 | `scripts/build_server.py` 重新打包；`_internal` 与新包逐文件比对无差异，`server.exe` 已热替换；启动发布版 `server.exe` 验证 `/v1/config/chara` 与 `/v1/config/persona` 返回对应角色设定 |
| 配置状态 | 开发版与发布版 `server.toml` 的 `[persona].text` 均为空，角色默认人设立即生效 |
| 切换即时刷新 | 切换模型后由 `RefreshSettings()` 主动回填；模拟切换「米浴」并请求人设端点，返回米浴设定而不含东海帝王设定；`verification/persona_refresh_{compile,build}.log` 均 0 个 `error CS` |

---

## 7. 回滚与遗留

回滚顺序：删除 `server/persona_library.py`、`server/data/persona_library.json`、`server/persona/template.md`、`server/persona/samples_1001.md` 与构建脚本，还原上一版 `default.md`；服务端退回单模板 `default_text()` 与 `ConfigStore.update_persona` 的原判定；客户端移除 `CharaQuery()`、`SyncCharaRoutine()` 与三处 URL 参数。`[persona]` 结构未变，无需迁移配置。

遗留：除特别周外，其余角色没有专属台词例句，语气主要由官方设定译文与通用说话规则约束；按角色分别存储自定义设定、以及为更多角色补充台词例句均未实现，需要时另立一轮。旧可执行文件保留为 `server.exe.bak_20261206` 可用于回滚。

**运行期注意**：新服务端与客户端构建完成后，若 32679 上仍是由旧 `server.exe` 启动的进程，服务端会忽略 `?chara=` 且 `/v1/config/chara` 返回 404，设置页会固定显示特别周默认正文。需先结束旧进程并拉起新 `server.exe`（或重启桌宠由其托管拉起）。曾于 2026-12-06 21:31 出现该现象，按上述方式处理后恢复。
