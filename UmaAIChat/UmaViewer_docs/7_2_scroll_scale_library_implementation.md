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
