# 提示词拼接、自定义设定与动作表情 · 实现说明

适用范围：`UmaAIChatServerPy`、`UmaAIChat/Assets/DesktopPet`、`server.toml`、`pet_config.json`。
状态：已实现并通过本机验证。最后更新：2026-12-05。

---

## 1. 需求与结论

| 需求 | 结论 |
| --- | --- |
| 提示词不能只有一句通用 system prompt，必须拼接 | 新增 `server/prompt.py`，系统提示词按「人设正文 → 当前设定 → 回复格式 → 记忆」四段拼接，用户问题作为独立 user 消息追加 |
| 特别周人设提示词要作为输入 | 内置 `server/persona/default.md`，由 `效果演示/特别周--人设提示词.md` 转成带占位符的模板；用户可在设置页改写 |
| 完成用户自定义设定 | 设置子页面「她的设定」实现名字、称呼、人设正文、恢复默认；服务端 `GET/POST /v1/config/persona` 落盘到 `server.toml` |
| 从游戏资产选约 20 项动作与表情，附简述、可开关 | 新增 `server/catalog.py`，共 24 项（12 动作 + 12 表情），资源名逐项核对资产盘点；设置页「动作与表情」提供开关与 ▶ 预览 |
| LLM 返回包含动作与表情时驱动 3D 模型 | 回复格式要求尾部标记行，服务端剥离并返回资源键；新增 `PetModelPerformance.cs` 落到 `LoadAnimation` / 表情权重 / mini 材质 UV，结束后回 idle |

`Version2.unity`、`Config.json`、UmaViewer 内核源码、`EditorBuildSettings` 仍为零改动。

---

## 2. 提示词链路

### 2.1 拼接结构

| 段 | 内容 | 来源 |
| --- | --- | --- |
| 1 人设正文 | 世界观、说话规则、性格、说话风格与例句；`{name}` / `{user_title}` 占位符可替换 | `server.toml [persona].text`，为空则用 `server/persona/default.md` |
| 2 当前设定 | 名字（留空取素材包角色名，再兜底「赛马娘」）、称呼（留空不特别称呼）、优先级声明 | `[persona].name` / `user_title`，`POST /v1/chat` 的 `chara` 字段 |
| 3 回复格式 | 正文约束、标记行格式、当前**已开启**的动作与表情名称清单 | `server/catalog.py` + `[performance].disabled` |
| 4 记忆 | 已知信息文本，为空则整段省略 | `[persona].memory`，§7.3 记忆系统后续填充 |
| user 消息 | 用户问题（或屏幕摘要），可附加上下文 | `PromptBuilder.user_message` |

主动发言复用同一结构，另加「本次任务」段限定一句话搭话；不注入历史上下文（`token_stack`）。

### 2.2 回复标记与解析

```
正文……
[动作:打招呼][表情:微笑]
```

- `PromptBuilder.parse_reply` 逐行识别 `动作` / `表情` 标记，剥离标记行后返回干净台词。
- 名称必须命中**已开启**目录项，支持精确与包含式匹配；`无` / `默认` / 空值视为不播放。
- 响应新增字段：`Action`、`Face`、`ActionAsset`、`ActionMiniAsset`、`FaceAsset`、`FaceMiniAsset`；`Emotion` 保留并填动作名以兼容旧契约。`Message` / `Translate` 语义不变。
- `[performance].emotion_fallback = false`（默认）：标记由 chat 一次请求产出，不再调用情绪客户端；置 true 且标记全缺时才回退到旧 `_emotion` 分类，避免共用后端触发 QPS 限流。
- `/v1/setSystemPrompt` 非空时整段覆盖拼接结果，空串恢复拼接并清空上下文。

### 2.3 接口契约增补

| 端点 | 形态 |
| --- | --- |
| `POST /v1/chat` | 新增可选表单字段 `chara`（当前素材包角色名）；其余字段不变 |
| `GET /v1/config/persona` | `name / user_title / text / memory / default_text / resolved_name` |
| `POST /v1/config/persona` | 局部更新上述四字段并清空上下文；`{"reset":true}` 恢复默认人设与称呼 |
| `GET /v1/config/actions` | `items`（目录全量 + `enabled`）、`disabled`、`emotion_fallback` |
| `POST /v1/config/actions` | `{"id","enabled"}` 单项切换，或 `{"disabled":[...]}` 批量；可同时设 `emotion_fallback` |
| `GET /v1/config` | 追加 `persona`、`performance` 段 |

`[persona].text` 与 `[persona].memory` 由 `tomlkit` 局部写回，注释与结构保留；人设正文不写日志。

---

## 3. 动作与表情目录

资产核对依据：`UmaViewer_docs/verification/performance_catalog_dump.txt`（由 `DesktopPet/Dump Performance Catalog` 只读导出，含 `3d/motion` 全量路径、`face_type_data` 与 `mini_face_type_data`）。全部 24 项均有 normal 与 mini 两套资源键。

| 类别 | 名称 | 简述 | 资源键来源 |
| --- | --- | --- | --- |
| 动作 | 打招呼 / 鼓掌 / 开心 / 大笑 / 肯定 / 思考 / 告别 / 鞠躬 / 干劲十足 / 灵光一闪 / 跳舞 / 吃了一惊 | 各自一句中文简述，见 `server/catalog.py` | `3d/motion/event/body/type00/..._loop` 与 `3d/motion/mini/event/body/type00/anm_min_eve_type00_..._loop` |
| 表情 | 微笑 / 开朗大笑 / 生气 / 难过 / 困扰 / 惊讶 / 苦笑 / 认真 / 困倦 / 慌张 / 眩晕 / 脸红 | 各自一句中文简述 | `face_type_data.label` 与 `mini_face_type_data.label` |

开关状态存 `[performance].disabled`（关闭项 id 列表），目录本身固定，避免误配累积；关闭项既不会进入回复格式的候选清单，也不会被 `parse_reply` 接受。

---

## 4. 3D 模型驱动

`PetModelPerformance.cs` 由 `PetRuntime` 注入，接收 `ChatReply` 或设置页的 `PerformanceItem`：

| 场合 | normal | mini（Q 版） |
| --- | --- | --- |
| 动作 | `UmaAssetManager.LoadAssetBundle` + `UmaContainerCharacter.LoadAnimation(entry)` | 同上，改用 `ActionMiniAsset` |
| 表情 | `FaceEmotionKeyTarget.ChangeEmotionWeight(preset, 1)`，先将其余预设权重归零 | 按 `mini_face_type_data` 索引换算材质 UV：`M_Eye._UVOffset`（右眼 xy / 左眼 zw）、`M_Mouth.mainTextureOffset`、`M_Mayu_L/R.mainTextureOffset` |
| 复位 | 动作结束回 `..._idle01_loop`，表情结束清空 morph 权重 | 动作结束回 `anm_min_eve_..._idle01_loop`，表情回到 `WaraiA` 索引 |

- 当前体型由 `UmaContainerCharacter.IsMini` 判定，切换角色后同步 `charaId`，idle 路径不会沿用上一位角色。
- 表情在动作加载后隔两帧应用，避免动作自带的 facial 动画覆盖预设。
- 被动回复、主动气泡、设置页 ▶ 预览共用同一入口；时长由 `pet_config.json` 的 `PerformanceActionSeconds`（4s）与 `PerformanceFaceSeconds`（8s）控制。
- 加载失败只写 `pet_runtime.log` 警告，不影响对话与气泡展示。

---

## 5. 客户端界面

设置子页面顺序：她的设定 → 动作与表情 → 自定义 LLM → 禁止读取的应用 → 屏幕感知与隐私 → 记忆系统 / 自定义模型预留。查看器入口条仍是「切换模型 / 设置 / 返回桌宠」。

| 组 | 控件 |
| --- | --- |
| 她的设定 | 名字输入框、称呼输入框、300px 多行「人设」文本框、保存设定、恢复默认 |
| 动作与表情 | 按动作/表情分组，逐项显示名称与简述，「已开启 / 已关闭」按钮切换，▶ 立即在模型上预览 |
| 数据获取 | `RefreshSettings` 串行拉取 `/v1/config`、`/v1/perception/status`、`/v1/config/persona`、`/v1/config/actions` 后统一重建内容 |

界面不直接读写 `server.toml`，全部走 HTTP；`PetConfig.Save` 只写客户端 `pet_config.json`。

---

## 6. 验收结果

| 项 | 结果 |
| --- | --- |
| Unity 编译 | 0 个 `error CS`，`Exiting batchmode successfully now!`（`verification/persona_compile.log`） |
| Win64 构建 | 见 `verification/persona_build.log` |
| 拼接提示词 | 系统提示词 1,454 字符，四段齐全，占位符替换为「特别周 / 训练员」 |
| Qwen 实请求 | `POST /v1/chat` 返回「训练员辛苦了！我帮你揉揉肩膀吧？」+ `[动作:打招呼][表情:微笑]`，解析出完整资源键，约 1.3s |
| 自定义设定 | 改称呼为「教练」后回复使用「教练！」；`reset` 恢复「训练员」并清空上下文 |
| 开关 | 关闭 `act_hello` 后 `disabled` 即时写入并退出候选清单，重新开启后清空 |
| 资产导出 | `verification/performance_catalog_dump.txt`，24 项资源名逐项核对存在 |

---

## 7. 回滚与遗留

回滚：删除 `PetModelPerformance.cs`、`server/{prompt,catalog}.py` 与 `server/persona/`，还原各文件的小幅改动，服务端与客户端即回到上一轮状态；`server.toml` 中新增两段会被忽略。

遗留：记忆系统只提供 `[persona].memory` 文本槽位，未做存取与检索；动作暂用单一固定资源而非同类随机；关闭项不影响已在播放的动作；BUG-001 未动。

后续增量（人设输入框内部滚动、查看器 1.6 等比缩放、全量动作表情库与每类 12 项约束）见 `7_2_scroll_scale_library_implementation.md`。
