# 输入框滚动、查看器等比缩放、全量动作表情库 · 实现说明

适用范围：`UmaAIChat/Assets/DesktopPet`、`UmaAIChatServerPy`、`pet_config.json`、`server.toml`。
状态：已实现并通过本机验证。最后更新：2026-12-06。
**修订提示**：§2 的输入框方案与 §3 的宽高比锁定方案已被 §7（第十六轮）取代，以 §7 为准；§4 资源库部分不变。

---

## 1. 需求与结论

| 需求 | 结论 |
| --- | --- |
| 人设多行输入框内容超出后无法滚动 / 拖动，且需避免与设置页滚动冲突 | 新增 `PetTextScrollArea`，输入框内独立滚轮与拖动；到边界或内容不溢出时转发给设置页 `ScrollRect` |
| 查看器锁定 1.6 宽高比、支持等比拉伸，缩放时按钮与模型不乱，设置页不挡模型 | 以 `clientSize` 为准锁宽高比；查看器 UI 按参考分辨率 `1280×800` 用 `CanvasScaler` 等比缩放；设置页与切换模型面板改左侧浮层 |
| 动作与表情各最多 12 项；允许用户从全部资产中挑选新项添加，默认关闭、启用需满足 12 项约束 | 新增全量资源库（3103 动作 + 115 表情）与资源库面板；`selected` 为设置页项、`disabled` 为关闭项，服务端强制每类启用上限 12 |

`Version2.unity`、`Config.json`、UmaViewer 内核源码、`EditorBuildSettings` 仍为零改动。

---

## 2. 人设输入框滚动

`PetUI.TextAreaRow` 在 `InputField` 根上加 `RectMask2D`，把 `textComponent` 与 placeholder 改为顶部锚定、高度按 `Text.preferredHeight` 增长；新增透明射线面 `TextScrollArea` 挂 `PetTextScrollArea`。

| 事件 | 行为 |
| --- | --- |
| 滚轮 | 先按 42 单位/格滚动文本；已到顶/底或内容不溢出时转发给设置页 ScrollRect |
| 拖动 | 内容溢出时拖动文本内部滚动（除以 `Canvas.scaleFactor` 换算），否则整组拖拽事件转发外层 |
| 点击 | 不实现 `IPointerClickHandler`，冒泡给 `InputField` 获取焦点与光标定位 |

射线面是输入框的子节点且先于父级命中，`ExecuteEvents.ExecuteHierarchy` 在命中层即停止，因此设置页与输入框不会同时响应；透明 Image 不改变视觉。

---

## 3. 查看器宽高比与等比缩放

| 项 | 实现 |
| --- | --- |
| 宽高比 | `ViewerReferenceWidth / ViewerReferenceHeight`（默认 `1280/800 = 1.6`）为唯一口径 |
| 锁定 | `PetRuntime.EnforceViewerAspect()` 每帧读 `_uwc.clientSize`，按变化幅度较大的维度补齐另一个维度；`windowSize = 目标 clientSize + (windowSize - clientSize)`；结果写回 `_cfg.ViewerWindowWidth/Height` |
| UI 缩放 | `PetUI.ApplyScale()`：查看器用 `CanvasScaler.ConstantPixelSize` + `scaleFactor = Screen.width / ViewerReferenceWidth`，桌宠保持 1 |
| 布局 | 查看器 `ApplyLayout` 固定按参考分辨率 1280×800 排布，桌宠仍用实际窗口尺寸 |
| 相机 | 客户区比例恒为 1.6，FOV 与 `ViewerCameraX` 不变，模型相对大小与位置不变 |

设置子页面与切换模型面板由右上改为左上（`24,-24`，尺寸 `520×700`），覆盖左侧对话区而不遮挡画面偏右的模型；新增资源库面板同样放左侧，三者互斥。

等比拉伸后按钮、入口条、服装条、面板、聊天区都按同一比例放大；模型由相机按固定视野渲染，比例一致。新窗口尺寸随 `SaveWindowPosition` 在退出/拖拽落盘。

---

## 4. 全量动作与表情库

### 4.1 数据

`scripts/build_performance_library.py` 从只读盘点 `performance_catalog_dump.txt` 生成 `server/data/performance_library.json`（约 830 KB）：

| 类别 | 数量 | 来源 |
| --- | --- | --- |
| 动作 | 3103 | `3d/motion/event/body/type00/..._loop`（3103 个），按 family 匹配 mini 循环动作，1924 项仅正常体型 |
| 表情 | 115 | `face_type_data.label`（过滤下划线内部项），有同名或同 family 的 `mini_face_type_data.label` 则填 `mini_asset` |

每项含 `id / name / kind / desc / asset / mini_asset / family`，中文名与简述由 family 词典生成，编号保留以便识别。客户端 `PetModelPerformance.MiniFaceOffsets` 已扩到全部 36 个 mini 表情预设；`mini_asset` 为空时该项在 Q 版不播放。

### 4.2 状态与约束

`server.toml [performance]` 新增 `selected = [...]`（设置页展示项，空表示内置 24 项）；`disabled` 仍为关闭项 id；`MAX_PER_KIND = 12`。

- `POST /v1/config/actions` 支持 `{"add":id}`、`{"remove":id}`、`{"id":id,"enabled":bool}`、`{"disabled":[...]}`、`{"emotion_fallback":bool}`；统一返回 `ok / reason / items / selected / disabled / enabled_count / limit`。
- 添加时把 id 追加到 `selected` 与 `disabled` → **默认关闭**；仅自定义项可移除。
- 启用时若该类已启用 12 项则返回 `ok=false` 与明确原因，不修改配置；需先关闭其它项。
- `GET /v1/config/actions` 追加 `selected / enabled_count / limit`；`GET /v1/config/actions/library?kind=&q=&page=&size=` 服务端过滤、分页（每页上限 50）并标注 `in_settings / enabled`。

提示词拼接仍只用 `catalog.enabled()`，即设置页中已启用项，关闭项不进入候选清单也不被解析接受。

### 4.3 界面

| 位置 | 内容 |
| --- | --- |
| 设置页「动作与表情」 | 每类显示「已启用 x/12」，▶ 预览、开/关、自定义项 × 移除，新增「从全部动作/表情添加」按钮 |
| 资源库面板（额外页面） | 类别切换、搜索框、每页 7 项（名称 + 简述 + ▶ 预览 + 添加/已添加）、共几项与已启用计数、上一页/下一页、返回设置 |

添加与移除走 HTTP，响应 `ok=false` 时把服务端 `reason` 直接作为 Toast 展示；设置页与资源库状态由同一份 `PerformanceView` 同步。

---

## 5. 验收结果

| 项 | 结果 |
| --- | --- |
| Unity 编译 / 构建 | 0 个 `error CS`；`Build Finished, Result: Success`（`verification/viewer_scale_{compile,build}.log`） |
| 目录与约束 | 初始 24 项、每类 12 启用；添加 `lib_act_acrobat02` 后 25 项且默认关闭；满 12 时启用被拒绝并给出原因；关闭一项后启用成功；移除后回到 24 项 |
| 资源库检索 | `kind=face&q=Warai` 命中 8 项；`q=hello` 命中 31 项；分页字段正常 |
| 打包版 | `server.exe` 加载 `server/data/performance_library.json` 正常 |

GUI 实机待确认：输入框内部滚轮/拖动与边界转发手感、窗口拖边等比缩放手感、设置页与资源库不遮模型、资源库搜索与分页体验。

---

## 6. 回滚与遗留

回滚：移除 `PetTextScrollArea.cs`、资源库面板相关代码与 `server/data/`，还原 `PetUI/PetRuntime/PetConfig/PetModelPerformance.cs` 与 `catalog.py/app.py/config.py` 的增量即可；`server.toml` 的 `selected` 会被忽略，回到内置 24 项。

遗留：资源库动作中文名由 family 词典生成，未覆盖的 family 显示罗马字；无 mini 对应的项在 Q 版只播放动作不改表情；`selected` 为空时回落内置 24 项，因此不支持清空设置页；BUG-001 未动。

---

## 7. 第十六轮：输入框事件修复与查看器双形态（2026-12-06）

### 7.1 输入框滚动失效的根因与修复

实机反馈：人设输入框内滚轮仍驱动设置页外层滚动，文本框自身不动。

只读诊断 `DesktopPet/Probe UI Interfaces` 确认 `InputField` 实现 `IPointerEnterHandler/IDragHandler`，但**不实现** `IScrollHandler`；滚轮由 `StandaloneInputModule` 从 `pointerEnter` 用 `ExecuteEvents.GetEventHandler<IScrollHandler>` 向上查找。上一轮把 `IScrollHandler` 挂在输入框的子射线面上，因此被 `InputField` 根节点的 `IPointerEnterHandler` 完全绕过，直接命中设置页 `ScrollRect`。

改为**嵌套 ScrollRect 必须挂在 InputField 的祖先上**，用 Unity 原生组件处理滚轮与拖动：

| 层级 | 组件 |
| --- | --- |
| 外层 box（480×300） | 透明 `Image`（射线）+ `ScrollRect` + `PetTextScrollArea` |
| viewport | `RectMask2D` |
| content | 顶部锚定，高度由 `PetTextScrollArea` 按 `Text.preferredHeight + 12` 维护 |
| InputField | 拉伸填满 content，多行、左上角对齐 |
| 右侧滚动条 | `Scrollbar` + handle，内容溢出时显示，拖动原生滚动文本 |

`PetTextScrollArea` 同时实现 `IScrollHandler`：与 `ScrollRect` 同节点，读取 `verticalNormalizedPosition`，仅在到达边界时把滚轮转发设置页 `ScrollRect`，保证内外不抢事件。拖拽文本仍是 `InputField` 原生选择，拖动滚动条滚动文本，点击照常聚焦。

### 7.2 禁用拖动缩放，改为全屏 / 固定窗口双形态

用户决定绕开等比拉伸的诸多 bug，取消任意尺寸拉伸：

| 项 | 实现 |
| --- | --- |
| 禁止拖边缩放 | 新增 `PetWindowStyle.cs`，用 Win32 `GetWindowLong/SetWindowLong` 移除 `WS_THICKFRAME` 与 `WS_MAXIMIZEBOX` 并 `SetWindowPos(SWP_FRAMECHANGED)`；保留标题栏与拖动窗口能力。UWC 的 `EnableTransparent` 会重设样式，因此桌宠与查看器窗口模式每帧检查一次、仅在变化时写回；全屏由 Unity 管理，桌宠形态不得恢复缩放边框（2026-12-08 修订，见下方「白框回归」） |
| 窗口模式 | 固定 `ViewerReferenceWidth × ViewerReferenceHeight` = 1280×800，居中 |
| 全屏模式 | `Screen.SetResolution(currentResolution, FullScreenMode.FullScreenWindow)`；返回窗口模式用 `FullScreenMode.Windowed` + UWC 复位 1280×800 并居中 |
| 切换入口 | 查看器入口条新增固定按钮「全屏模式 / 窗口模式」，`PetUI.OnToggleFullscreen` → `PetRuntime.ToggleFullscreen`；状态存 `pet_config.json` 的 `ViewerFullscreen`，启动与模式切换自动应用 |
| 移除 | 删除 `EnforceViewerAspect` 与 `_lastClientSize`；`CurrentSize()` 在查看器恒返回 1280×800 |
| UI 适配 | `ApplyLayout` 在查看器用实际画布高度 `Screen.height / scaleFactor`（全屏 16:9 时为 720），并把三个浮层高度夹到 `min(700, h-48)`；`CanvasScaler` 仍按参考宽度等比缩放 |

全屏时相机由 Unity 按真实屏幕比例计算视野，垂直 FOV 固定，模型不变形、相对大小稳定；按钮与浮层靠锚点定位，随画布缩放。切回桌宠时若处于全屏先恢复窗口，再回到原桌宠位置。

改动文件：`PetTextScrollArea.cs`、`PetWindowStyle.cs`（新增）、`PetUI.cs`、`PetRuntime.cs`、`PetConfig.cs`、两份 `pet_config.json`、`Editor/PetUiProbe.cs`（新增诊断）。编译 0 个 `error CS`、Win64 构建 Success，日志 `verification\{fullscreen_compile.log, fullscreen_build.log, ui_probe.log}`。

**需 GUI 实机确认**：输入框滚轮与滚动条拖动、边界转发；窗口拖边无效、全屏/窗口切换后 UI 与模型位置正常。

### 修订：切回桌宠的白色边框回归（2026-12-08）

用户报告从查看器切回桌宠后，角色周围出现白色圆角底与阴影，且为近期新增。定位结果：原实现用 `_resizeLocked` 记录查看器窗口模式的锁状态，切回桌宠时执行「恢复一次」`PetWindowStyle.SetResizable(true)`，把 `WS_THICKFRAME` / `WS_MAXIMIZEBOX` 加回 UWC 的 borderless 透明窗口。该写回发生在 `ApplyWindowForMode(true)` 之后（UWC 已完成 `EnableTransparent(true)`），此后桌宠模式不再检查样式，于是残留的缩放边框让 Windows 为该窗口重新绘制白色背景、圆角与阴影。再次切回查看器时每帧 `SetResizable(false)` 清除该位，白框随之消失，故只在「切回桌宠」一侧复现。发布版 `pet_runtime.log` 显示是 Alpha 透明、固定窗口模式，多次 `SwitchMode: Viewer → Pet` 均可复现。

修订内容（仅 `PetRuntime.cs`、`PetWindowStyle.cs` 注释）：

| 项 | 修订 |
| --- | --- |
| `PetRuntime.Update` | 桌宠与查看器固定窗口都保持无缩放边框；删除 `_resizeLocked` 字段与 `SetResizable(true)` 恢复分支；全屏形态仍由 Unity 管理，不干预 |
| `ApplyWindowForMode(true)` | UWC 设置透明后同步清一次缩放边框，避免切换当帧闪白 |
| `ApplyFullscreen(false)` | `Screen.SetResolution(..., Windowed)` 会重建窗口，收尾时若已处于桌宠模式则重新应用透明与无边框、恢复桌宠窗口位置；`SetOverlayRect` 的参考尺寸按当前模式取值，不再无条件写 1280×800 |

约束：桌宠透明窗口在任何路径下都不能再被加回 `WS_THICKFRAME`；进入全屏时 `ApplyFullscreen(true)` 的 `SetResizable(true)` 保留，因为该形态由 Unity 自行管理样式。

## 8. 第二十轮：人设输入框滚动的根因修复与拖动滚动（2026-12-12）

用户再次报告：人设正文较长（超出输入框）时无法上下滚动查看、也无法拖动。第十六轮的方案（外层 ScrollRect + `Text.preferredHeight` 推内容高度）在结构上正确，但存在一个此前未察觉的 uGUI 内部机制冲突。

### 8.1 根因

**根因一（滚不动）**：`InputField.UpdateLabel` 只把「当前标签矩形放得下的切片」写入 `textComponent`（多行时由 `SetDrawRangeToContainCaretPosition` 按行切片）。于是第十六轮用 `textComponent.preferredHeight` 推内容高度陷入死循环：标签只剩切片 → 测量值 ≈ 视口高度 → 内容尺寸不变 → InputField 不会在矩形变化时自动重切（`Rebuild` 只更新几何）→ 切片不变。实测探针（`Editor/PetUiScrollProbe.cs`，按 StandaloneInputModule 真实派发路径模拟事件）：1551 字全文、标签只剩 265 字、preferredHeight 280、content 高度卡死 300、滚动条永不出现；滚轮全部被 `PetTextScrollArea` 转发给外层设置页（位移 360），用户看到的就是「页面在动、文本框不动」。

**根因二（拖不动）**：`InputField` 自身实现 `IBeginDragHandler/IDragHandler/IEndDragHandler`（鼠标拖选），事件路由在输入框层截断，祖先 ScrollRect 永远收不到拖拽；滚动条因根因一隐藏，故「完全没法拖」。

**根因三（潜在射线抢占）**：内容高出视口后，输入框底图的可射线范围随 content 延伸到设置页下方各行（`GraphicRaycaster` 不做部分裁剪，仅整图 cull），会抢占下方控件的滚轮与点击。

### 8.2 修复设计

| 项 | 实现 |
| --- | --- |
| 全量测高 | `PetTextScrollArea` 弃用 `preferredHeight`，改用独立 `TextGenerator.GetPreferredHeight` 按【全文 + 当前可用宽度】测量（按文本与宽度缓存）；先按无滚动条宽度判定溢出，出现滚动条后按窄 14px 复测一次（变窄只会增高，溢出状态不会翻转，无需迭代） |
| 标签重切 | 新增 `PetScrollInputField : InputField`，暴露 `RefreshLabel()`（内部调 `UpdateLabel`）；`PetTextScrollArea` 在 content 尺寸变化后调用，让标签按新矩形重切为全文，打破死循环 |
| 拖动滚动 | `PetScrollInputField` 重写 `OnBeginDrag/OnDrag/OnEndDrag`：内容溢出时把拖拽转发给内层 `ScrollRect`（抓住正文拖、1:1 跟手，Clamped 边界）；不溢出时转发外层设置页 `ScrollRect`（与滚轮转发策略一致）。点击聚焦、光标定位保持原生；内容溢出期间鼠标拖选被拖动滚动取代（仍可双击选词、Ctrl+A、键盘选择） |
| 射线裁剪 | 新增 `PetScrollInputHit : Image` 作为输入框底图，`Raycast` 覆写把命中范围限制在内层可视窗口内，避免内容高出视口后抢占下方控件 |
| 滚轮边界 | `PetTextScrollArea.OnScroll` 保持「先内后外」：内层可滚时消费；不溢出或到达边界时转发外层设置页（NaN/不溢出场景显式走转发分支，两个方向都转发） |
| 打字跟随 | 订阅 `onValueChanged`：聚焦编辑时内容变化，把光标所在行滚进可视窗口（`TextGenerator` 行定位 + content 位置钳制），避免在上方阅读时输入落到视口外 |
| 尺寸收缩 | 内容高度收缩（删文本）时把越界的滚动位置收回可视范围 |

工厂：`PetTheme.ScrollInput`（新增，外观与 `Input` 一致）；`PetUI.TextAreaRow` 改用它并接线 `f.Init(scroll, _settingsScroll)`、`inputHit.clipRect = viewport`、`PetTextScrollArea.Init` 收 `PetScrollInputField`。

### 8.3 验证

- 探针（编辑器内重建 PetUI 设置页、灌 1551 字长文本、模拟真实滚轮/拖拽派发）：
  - 修复前（`verification\persona_scroll_red.log`）：content 卡死 300、标签 265/1551、滚动条隐藏、滚轮驱动外层 360、拖拽无效 —— 复现用户报告。
  - 修复后（`verification\persona_scroll_green.log`，探针自带汇总 `persona_scroll_check.log`）：**RESULT: PASS**（11 项全过）——content 1632、标签全文 1551/1551、滚动条显示；滚轮驱动内层 126 且外层 0（隔离）；内层到底后滚轮转发外层 360；底部向上滚回升 −126；向下拖 80px 内层 −80（1:1 跟手）；短文本时 content 保持 300、滚动条隐藏、滚轮整体转发外层。
- 编译与构建：batchmode 0 个 `error CS`；Win64 构建 Success（`Assembly-CSharp.dll` 更新于 2026-12-12 17:42），日志 `verification\persona_scroll_build.log`。
- 探针受批处理限制（无渲染帧、GraphicRegistry 未注册，射线无结果），事件派发用「合成命中」兜底；`PetScrollInputHit` 的射线裁剪与设置页下方控件不被抢占，需 GUI 实机确认。

改动文件：`PetTextScrollArea.cs`（重写测高与转发）、`PetScrollInputField.cs`（新增）、`PetTheme.cs`（ScrollInput 工厂）、`PetUI.cs`（TextAreaRow 接线）、`Editor/PetUiScrollProbe.cs`（新增诊断，可回归复跑）。

**需 GUI 实机确认**：长人设滚轮/拖动/滚动条三种滚动方式、打字时光标跟随、设置页下方控件（保存按钮等）的点击与滚轮不被输入框抢占、短人设时页面整体滚动手感。

### 8.4 全屏测高不准回归（2026-12-12 晚修订）

用户报告：窗口模式（1280×800）正常，全屏（2560×1600）输入框下方出现大量空白。根因：`PetTextScrollArea.Measure` 调 `TextGenerator.GetPreferredHeight` 后未除以 `pixelsPerUnit`——TextGenerator 输出处于「缩放后」的生成器空间（与 `Text.OnPopulateMesh` 顶点一致），官方 `Text.preferredHeight` 的实现即 `GetPreferredHeight(...) / pixelsPerUnit`；动态字体下 `Text.pixelsPerUnit == canvas.scaleFactor`（`Text.cs` L553-555），而全屏时 `ApplyScale` 令 scaleFactor=2，测高恰好翻倍。窗口模式 scaleFactor=1，除不除都一样，故探针与实机此前均未暴露。修复：`Measure` 与 `RevealCaret` 的 `GetPreferredHeight` / `gen.lines[].topY / height` 统一除以 `label.pixelsPerUnit`，缓存键同步加入 ppu。

验证：探针新增「全屏缩放」阶段（canvas 切 Overlay、scaleFactor=2）——旧算法测高 3320 ≈ 真实高度 1632 的 2 倍（空白实证来源）；修复后全屏 content 1672 vs 窗口 1632（40 行 × 每行 1px 动态字体度量舍入，容差内），滚动条与标签全文正常，窗口模式 11 项检查无回归。日志 `verification\persona_scroll_scale_green.log`、构建 `verification\persona_scroll_scale_build.log`（0 error CS，Win64 Success，dll 更新 18:58）。仍需 GUI 实机确认全屏下输入框高度贴合文本。

## 9. 2026-12-15 三种窗口形态的 UI 回归

### 9.1 聊天文字与缩放

旧实现按 `CanvasScaler.scaleFactor` 标记已排版的记录，动态字体实际取值来自 `Canvas.scaleFactor`。两者相差一帧时，旧字号测出的尺寸被当成新布局缓存。另一个问题是按最大宽度测高后又收窄了短气泡。在 `verification/ui_layout_repro.log` 中，模拟旧比例 0.984375 切到 2 后，「你的室友是谁」内宽只有 115.81，标签高 27.43，实际需要 58。末行分别为「谁」和「！」。主动发言气泡当时未启用。

现在查看器按宽、高相对 1280×800 的较小比例缩放，桌宠与托盘小窗口维持原生像素。切换时立即同步 Canvas，历史布局缓存按实际比例和视口尺寸失效。先定气泡宽度，留一个物理像素余量，再按最终内宽测高。隐藏期间收到的回复先保存，面板重开时统一重排并恢复滚动锚点。关闭设置、模型、资源库或记忆子页后才重新显示聊天，避免底层内容透出和输入抢焦点。

### 9.2 控件边界

- 人设与记忆共用多行输入组件。记忆编辑区高 140，支持滚轮、拖动、滚动条、粘贴及光标跟随。按 Unicode 码点显示字数，超过 160 会提示并保留草稿，服务端存储规则不变。列表正文与来源信息分别测高。服务端不可用时显示重试提示。
- 仅给固定尺寸的标题和按钮启用字号适配。设置页长状态、黑名单项与动作说明按内容测高。服装栏根据聊天区右侧剩余宽度排布，窄按钮为长名称预留三行。资源库和设置页忽略过期的读取回调。
- 主动发言在返回时重新检查当前模式和覆盖层状态，超长内容按可见字符分页。右键在查看器客户区不再打开桌宠菜单。桌宠和托盘右键入口保留，托盘临时窗口只显示菜单。

### 9.3 贴边展开

`PetWindowStyle.WorkArea` 根据角色中心取得显示器工作区并转换到主屏左下原点。原逻辑把角色背后的透明留白也计入选边条件，贴边时两个方向都可能失败，进而强行平移整个窗口。`PetOverlayLayout.Calculate` 按左右净空间选边，两边都能放下时尊重 `PetExpandedSide`。先限制面板坐标，再用角色区和面板的并集分配窗口与留白。拖动展开窗口后按实际角色中心反算折叠位置并重新选边。

这次更新取代桌宠实现说明 §23.4 中「角色垂直居中、相机 z 随高度缩放」的假设。扩窗时相机高度、距离和角色位置都保持不变，使用偏轴投影将原来的取景映射到窗口内的角色区域。收起、切换模式时调用 `ResetProjectionMatrix`。保留原来的 DWM 过渡遮罩。

### 9.4 回归方法

在 Unity 批处理命令中指定 `-executeMethod DesktopPet.Editor.PetUiLayoutProbe.RunRegression`。检查 `LAYOUT_PROBE_OK`、`HISTORY_PROBE_OK` 和 `[ScrollProbe] RESULT: PASS` 三个标记。布局探针使用临时历史和人工构造的服务端数据，覆盖 1280×800、2560×1600、1920×1080、3440×1440、1366×768、1024×768，遍历 145 位角色和七条资源组成的完整列表页。边缘测试共 216 组，含四种工作区、九个锚点、三种覆盖层和两种方向偏好，每组还校验三个不同深度的投影点。

### 9.5 验证记录

2026-12-15 的回归结果见 `verification/ui_layout_final.log`，以上三项均通过。Win64 离线副本实测窗口与全屏查看器右键无菜单，原句末尾的「！」和「谁」均处于气泡内。粘贴 161 字记忆草稿可滚到首尾，显示红色超限计数。未提交草稿，也未连接模型服务。

从全屏直接退出后，Unity 会在下次启动时沿用全屏状态，曾导致桌宠窗口无法缩回 160×200。启动时现在显式恢复窗口模式，并保留查看器偏好。按 Esc 退出全屏时同时更新按钮和保存值。右上、右下两个位置分别在隔离的 Win64 测试构建中验证了菜单、聊天、主动气泡均向左展开，收起前后角色中心固定在 (2478, 1498) 和 (2478, 102)。日志见 `verification/ui_edge_red.log`、`verification/ui_edge_green.log`。左侧与多显示器场景仅做了布局和投影测试。正式构建不包含自动切换的测试脚本。

## 10. 2026-12-16 消息时间小字与人设输入框去重

### 10.1 时间显示

`PetChatHistory.Entry` 新增 `time`（Unix 秒），追加消息时由 `PetUI.AppendMessage` 取当前时间一起落盘；旧记录缺字段时值为 0，不显示小字，不影响加载。`PetUI.FormatChatTime` 按日期关系输出：今天 `HH:mm`，昨天 / 前天 `昨天 ` / `前天 ` + `HH:mm`，今年其余日期 `MM-dd HH:mm`，往年 `yyyy-MM-dd HH:mm`。LLM 回复的小字为「时间 · 本轮 X」，用户句只有时间；没有时间的旧记录整行隐藏。行高只在首次出现小字时增加 20px，token 回填不重复占行。`LateUpdate` 比较日期，跨午夜重绑可见行刷新「昨天 / 今天」。

三种形态共用 `RowView` 虚拟行，12px 小字挂在气泡下方，随 CanvasScaler 等比缩放：桌宠（scale=1，620×560 覆盖层）、窗口（1280×800，scale=1）、全屏（按宽高较小比例放大）不需要各自排版。`Tokens` 控件名保留不变，只是文本改为时间 + token 的组合。

### 10.2 人设输入框去重

`scripts/build_persona_library.py` 不再把 `template.md` 拼进每条 `text`，145 条默认正文只保留官方设定译文（特别周另附例句），`default.md` 同步重建。`server/persona_library.py` 新增 `common_text()`：从 `template.md` 去掉 `{profile}` 段、替换 `{name}` / `{user_title}`，只由 `PromptBuilder.system_prompt()` 注入；`/v1/config/persona` 的 `default_text` 仍返回角色特有正文，所以设置页人设输入框不再每段重复通用规则。实际发给模型的 system prompt 含通用段 + 角色正文 + 当前设定 + 回复格式，行为未降级。

### 10.3 验证

`PetChatTimeProbe.Run` 单测五种日期关系与旧记录；`PetHistoryProbe.Run` 检查 200 条混合时间的落盘 / 回放、小字文案与滚动锚点。服务端 35 项测试全绿，`common_text()` 与 `default_text()` 的包含关系已单独核对。

### 10.4 发布版与旧人设兼容验证

2026-12-16 重新打包 Win64 随附服务端，保留现有 server.toml。使用隔离配置启动发布版，确认人设接口默认正文与新版 default.md 一致。读取、保存和生成提示词时，character_text 仅拆分与旧版模板完整匹配的公共段，保留修改过的角色正文及追加例句。通用段使用设置中的有效名字和称呼。服务端 37 项测试通过，覆盖 145 位角色。

Unity 批处理 RunRegression 通过，见 verification/chat_meta_verify.log。桌宠聊天面板、1280×800 窗口及多种全屏尺寸均检查时间标签可见性、12px 字号、文本尺寸和行边界。回放 203 条记录通过。未做桌面实机目视验收。

## 11. 2026-12-17 默认动作表情换版与默认项可删除

### 11.1 口径

旧版 `server/catalog.py` 的 `ENTRIES` 是 2026-12-05 按通用语义挑的 12 动作 + 12 表情，其中部分动作不是特别周会做出来的。以用户当前 `server.toml [performance]` 的 `selected` 减去 `disabled` 得到的 24 项启用集合为准（截图模糊，配置与日志更准确），把这 24 项升为新的默认目录，**id 保持不变**，因此旧配置无需人工改写即可平滑迁移。

| 类别 | 新默认 12 项 |
| --- | --- |
| 动作 | `act_think` 思考、`act_idea` 灵光一闪、`act_surprise` 吃了一惊，`lib_act_hello05` 打招呼 05、`lib_act_clap01` 鼓掌 01、`lib_act_happy04` 开心 04、`lib_act_laugh10` 大笑 10、`lib_act_byebye06` 告别 06、`lib_act_bow16` 鞠躬 16、`lib_act_good02` 肯定 02、`lib_act_gatts06` 干劲 06、`lib_act_dance02` 跳舞 02 |
| 表情 | `face_smile` 微笑、`face_laugh` 开朗大笑、`face_angry` 生气、`face_sad` 难过、`face_troubled` 困扰、`face_surprised` 惊讶、`face_wry` 苦笑、`face_serious` 认真、`face_sleepy` 困倦、`face_flustered` 慌张，`lib_face_Base` 基础 · Base、`lib_face_KusyoAL` KusyoAL · KusyoAL |

9 个资源库动作都带 `mini_asset`（Q 版可用），normal / mini 资源键从 `performance_library.json` 逐项复制，`__init__` 改为「默认目录覆盖同 id 资源库条目」，让 `ENTRIES` 成为唯一权威。`DEFAULT_SELECTED` 随之自动变成这 24 项。

### 11.2 默认项可以删除，也可以找回

- `catalog.remove()` 去掉「默认项不可移除」拦截；`PetUI.BuildPerformanceRows()` 去掉 `if (captured.custom)`，设置页每一行都显示 `×`；`RemoveFromSettings` 失败时回显服务端 `reason`。
- 删掉后能在资源库面板找回：`library_page()` 把「在 `BY_ID` 中但已不在 `selected`」的默认项作为 `family="默认"` 的候选并入池，`add()` 同时接受资源库 id 与 `BY_ID` 的 id。加回沿用既有规则（默认关闭，可再开启），每类 12 项上限不变。
- 删除全部后不能复活默认项：`config.DEFAULTS` 与 `server.toml.example` 不再写 `selected`，`server.toml`（源码目录与发布目录）也清掉旧 `selected` / `disabled`。`catalog.selected()` 改为「键缺失 → `DEFAULT_SELECTED`；显式 `[]` → 空」，由设置页首次增删时才写入该键。
- 旧配置迁移：`selected()` 会过滤掉已不在目录中的废弃 id，旧 `disabled` 中的废弃 id 也不再命中任何项；对本次用户配置，迁移结果恰好就是新默认 24 项且全部启用，界面无跳变。

### 11.3 验证与发布

`backend` 环境脚本验证 5 项：全新配置为 24 项 / 12+12 全启用且动作都有 Q 版资源；旧 `selected`+`disabled` 迁移后集合不变；默认项删除 → 资源库可见 → 加回（默认关闭）→ 开启回到 12；全部删除后重建 `ConfigStore` 仍为空；额外添加项开启时被 12 项上限拒绝。

服务端代码在 PyInstaller 的 PYZ 内，客户端 `PetUI.cs` 在 `Assembly-CSharp.dll` 内，两者都必须重新构建才生效：`scripts/build_server.py` 与 `DesktopPet.Editor.PetBuild.BuildWin64`，日志见 `verification/perf_default_server_build.log`、`verification/perf_default_unity_build.log`。发布目录的 `server.toml` 已保留用户密钥，仅清理 `[performance]` 旧列表。

两项构建均成功（`[DesktopPet] 构建完成`、0 个 `error CS`，`server.exe` 与 `Assembly-CSharp.dll` 时间戳已更新）。另用隔离配置在 32680 端口启动新 `server.exe` 做端到端复核：`GET /v1/config/actions` 返回 24 项 / 12+12 全启用；`POST remove act_think` → 23 项；资源库检索「思考」可见已删除默认项；`add` 加回（默认关闭）后 `toggle` 开启回到 12/12；最后经 `/v1/shutdown` 正常收尾，未触碰用户实际配置。设置页每行 `×` 的实际目视效果待 GUI 实机确认。

## 12. 2026-12-17 自定义 LLM 固定三套共用与端点/模型下拉

### 12.1 三套共用成为唯一模式

`PetUI.cs` 删除「模式：三套共用 / 分别配置」按钮、`_settingsSeparate` 字段与分别配置分支，`SaveLlm()` 固定提交 `LlmPayload.shared`；`ClientConfig()` 一并移除。设置页在「自定义 LLM」标题下写明「三套客户端始终共用同一份配置；仅支持 OpenAI 兼容端点」。服务端 `POST /v1/config/llm` 也收紧：只把 `shared` 转交 `store.update_llm()`，独立 `chat` / `emotion` / `translate` 字段一律忽略，避免脚本绕过 UI 造成三套配置漂移。`update_llm()` 的独立字段分支保留但不再经 API 暴露。

### 12.2 地址预设与模型下拉

`InputRowWithButton()` 把地址与模型两行输入框缩到 380，右侧留「选择 ▾」「模型 ▾」按钮。下拉是挂在 `_settingsPanel`（而非 `_viewerPanel`）上的独立浮层 `LlmDropdown`：标题、关闭、可过滤搜索框、ScrollRect 列表；`BuildSettingsContent()` 重建前与切离设置页时都先 `CloseLlmDropdown()`，`_llmDropdownSerial` 丢弃在途请求，避免选中已销毁的输入框。

- 地址预设 `LlmEndpointPresets` 共 8 项，均为 OpenAI 兼容协议：DeepSeek `https://api.deepseek.com/v1`、Qwen 阿里云百炼 `https://dashscope.aliyuncs.com/compatible-mode/v1`、ChatGPT / OpenAI `https://api.openai.com/v1`、Moonshot、智谱 GLM、硅基流动、火山方舟、Groq。项格式为「显示名|地址」，选中时只把地址写入输入框，输入框仍可手填自定义兼容端点。
- 模型下拉打开时按当前地址 / Key / 代理请求 `GET /v1/config/llm/models`，返回列表可输入关键字过滤；因部分端点 `/models` 返回上百项，一次最多渲染 60 行并提示总数。选中项写回 `s_model`，端点不支持或网络失败时给中文 Toast，手填始终可用。

### 12.3 新接口与验证

`server/model_catalog.py` 提供 `resolve_key()`（掩码 `********` 或空值回退已保存的 `chat.api_key`，新填 Key 优先）与 `fetch_models()`（`httpx.Client(base_url=...)` 请求 `/models`，解析 OpenAI 标准 `{"data":[{"id":...}]}`，排序去重；地址、Key、网络、HTTP 状态、非 JSON 结构均返回中文 reason）。路由 `GET /v1/config/llm/models?api_url=&api_key=&proxy=` 返回 `ok / models / count / reason`，不落盘、不缓存。

`backend` 环境验证：本地 stub 端点的 `/v1/models` 正确解析 3 个模型；非法地址 / 空 Key / 连接失败均有中文 reason；掩码回退；`TestClient` 直连路由成功；`POST /v1/config/llm` 同时带 `chat.model=rogue-model` 与 `shared.model` 时三套都取 shared 值。另用真实 Key 实测百炼兼容端点 `/models` 返回 197 个模型，DeepSeek 用错误 Key 如实报 401。构建日志见 `verification/llm_dropdown_{server,unity}_build.log`；两项构建均成功（0 个 `error CS`）。隔离配置在 32680 端口启动新 `server.exe` 复核打包版：`GET /v1/config/llm/models` 返回 197 项且含 `qwen-plus`，空地址给中文错误，`POST /v1/config/llm` 带独立 `chat.model=rogue-model` 时三套都取 `shared.model`，最后 `/v1/shutdown` 正常收尾。下拉浮层的 GUI 实机目视效果待确认。

### 12.4 关于 `效果演示/1.cs` 跳过 Unity 开场动画

该脚本是社区流传的 `SkipUnityLogo` 写法：`[RuntimeInitializeOnLoadMethod(BeforeSplashScreen)]` + `SplashScreen.Stop(StopImmediate)`，`#if !UNITY_EDITOR` 只在构建后生效，`[Preserve]` 防裁剪，WebGL 走 `focusChanged`、其它平台在 `Task.Run` 后台线程调用。Unity 2022.3 官方手册明确：只有 Plus / Pro / Enterprise 可完全关闭启动画面与 Unity 标志，Personal 版不能关闭 Show Splash Screen、不能禁用 Unity 标志、叠加不透明度最低 0.5。因此这不是官方支持的跳过方式，效果依赖版本与许可证，且后台线程调用 Unity API 有竞态/崩溃风险。本项目 `ProjectSettings.asset` 已是 `m_ShowUnitySplashScreen: 0`、`m_SplashScreenLogos: []`；若仍出现 Made with Unity，通常属许可证在构建时强制加回（实测结论见 §12.5）。当轮未把该脚本加入 `Assets/`；后续实测见 §12.5。

### 12.5 第二十八轮：实装 1.cs 的试验与 git 收尾（2026-12-17 晚）

**git 布局**：先把第 25～27 轮累积的 35 个文件提交为基线 `7c49aab`（并把图片搜索临时目录 `searched-images/` 加入 `.gitignore`），再把 `效果演示/1.cs` 原样复制到 `Assets/DesktopPet/SkipUnitySplash.cs`、配唯一 guid 的 `.meta`，单独提交 `342dcf8`。试验改动与基线彻底分离，撤销只需 `git revert 342dcf8` 后重新构建 Win64；密钥、构建产物、文档仍按既有 `.gitignore` 排除。

**构建**：Unity `BuildWin64` 三次均成功、0 个 `error CS`；`Assembly-CSharp.dll` 中可检出 `SkipUnitySplash`（3 处），`#if !UNITY_EDITOR` 不妨碍 player 编译。构建日志有 `Licensing::Module Error: Access token is unavailable; failed to update`（许可令牌离线刷新失败，不影响构建）。

**对照与实验**：用 `ctypes` 枚举启动期可见窗口（10s、0.1s 间隔）+ 连续屏幕截图。基线版与实验版都只出现两个小 `UnityWndClass` 窗口（`121x171` / `107x133`，标题 `UmaViewer`），出现时间略有抖动，均无大尺寸 Unity splash 窗口；截图也未见黑白 logo 画面。结合 `m_ShowUnitySplashScreen: 0` 与 `m_ShowUnitySplashLogo: 0`，结论是**当前许可/设置下发布版本来就不显示 Made with Unity，因此没有可跳过的对象**。透明分层窗口用 GDI 截图抓不到内容，故以窗口枚举为主证据。

**脚本是否真的执行**：临时在 `AsyncSkip` 里写标记文件（未提交），重新构建并启动，0.8s 时得到 `before, thread=5` 与 `stop ok`——`BeforeSplashScreen` 回调被触发、`Task.Run` 后台线程调用 `SplashScreen.Stop(StopImmediate)` 正常返回且无异常；`pet_runtime.log` 的 Boot → Start → Tray → Window → Server → Character loaded 全链路正常。探针随后移除、脚本恢复为 `342dcf8` 内容并重建，最终程序集不含探针字符串，工作区干净。

**结论**：脚本可运行、无副作用，但当前构建无法证明「跳过」的视觉效果；保留 `342dcf8` 作为保险（若日后许可或构建设置让 splash 回来，它有机会提前停止），也可随时 revert。日志见 `verification/skip_splash_{unity,probe,final}_build.log`，窗口快照在临时目录 `splash_{baseline,skip}_windows.txt`。
