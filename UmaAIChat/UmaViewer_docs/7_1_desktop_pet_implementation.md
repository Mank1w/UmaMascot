# 7.1 桌面宠物双模式实现说明

| 项 | 值 |
| --- | --- |
| 状态 | 已实现并通过 Unity 编译与 Win64 构建；透明窗口与模型显示需构建后 exe 实机验证 |
| 日期 | 2026-12-04 |
| 主工程 | `D:\UmaAIChat\UmaAIChat` |
| 构建产物 | `D:\UmaAIChat\UmaAIChat\Builds\Win64\DesktopPet\UmaDesktopPet.exe`（169 MB） |
| 编译日志 | `UmaViewer_docs\verification\desktoppet_compile.log`（退出码 0，`0` 个 `error CS`） |
| 构建日志 | `UmaViewer_docs\verification\desktoppet_build.log`（`Build Finished, Result: Success.`） |
| 配置 | 工程根 `pet_config.json`；构建后自动复制到 exe 同目录 |
| 关联文档 | `7_1_desktop_pet_strategy.md`（评审稿）、`D:\UmaAIChat\AGENTS.md` §7.1 |

---

## 1. 交付范围

### 1.1 桌宠模式

| 需求 | 实现 | 位置 |
| --- | --- | --- |
| 透明无边框 | `isTransparent=true` + `transparentType=Alpha`；插件同时设置 borderless | `PetRuntime.SetupWindow` / `ApplyWindowForMode` |
| 置顶 | `isTopmost=true`（配置可关） | 同上 |
| 左键拖动 | 自建 `Input` 轮询，位移超过 10 px 判定拖拽，按帧增量改 `windowPosition` | `PetRuntime.HandleInput` |
| 不做穿透 | `isHitTestEnabled=false` + `hitTestType=None` + 显式 `isClickThrough=false` | 同上 |
| 自动显示 3D 角色并待机 | `LoadUma(chara, "00", mini:true)`，待机 `anm_min_eve_chr{id}_00_idle01_loop` | `PetRuntime.LoadCharacterRoutine` |
| 主动对话气泡 5–15 s 后消失 | 深色圆角气泡 + 绿色「● ● ●」+ 小三角；随机停留 5–15 s 后淡出；随机间隔 45–90 s 再次触发 | `PetUI.BubbleRoutine` / `PetRuntime.BubbleLoop` |
| 左键单击呼出用户对话框 | 拖拽阈值内的左键单击切换聊天面板；面板含标题、左右气泡、输入框、发送按钮 | `PetRuntime.HandleInput` / `PetUI.BuildChat` |
| 右键菜单（两个按钮） | 白色圆角 + 青绿边框；桌宠模式「切换到查看器 / 关闭」，查看器模式「切换到桌宠 / 关闭」 | `PetUI.BuildMenu` |
| 小人（Q 版）体型 | `mini=true` 分支，资源前缀 `3d/chara/mini/...` | `PetRuntime.BuildPreloadList` |

### 1.2 查看器模式

| 需求 | 实现 |
| --- | --- |
| 正常体型 | `mini=false`，资源前缀 `3d/chara/body|head/...`，待机 `anm_eve_chr{id}_00_idle01_loop` |
| 用户发送对话与回复展示 | 聊天面板常驻；用户输入后显示用户气泡，桩服务延迟约 0.6–1.1 s 返回演示回复并追加角色气泡 |
| 后续功能入口 | 右上竖排「切换模型 / 记忆系统 / 自定义人设 / 自定义模型 / 返回桌宠」；第一阶段前四项均为预留入口并提示「功能开发中」，第八轮起「切换模型」已实现（见 §16），其余三项仍为预留 |
| 隐藏原场景复杂 UI | 运行时禁用场景中全部 `Canvas`（只禁渲染，不删对象、不断引用），隐藏 `Ground` |
| 窗口形态 | `isTransparent=false` 恢复不透明与边框，窗口放大到 1280×800，相机左移让角色位于画面右侧 |

### 1.3 明确不做

- 不真实调用 LLM、不启动 Go 服务端、不生成 `config.toml`、不发任何 HTTP 请求。
- 不做读屏/OCR、记忆系统、语音、TTS、人设模板（第一阶段范围；模型切换逻辑已于第八轮实现，见 §16）。
- 不做鼠标穿透、系统托盘、多显示器适配。

---

## 2. 实现路线

### 2.1 分层

| 层 | 组件 | 职责 |
| --- | --- | --- |
| 注入层 | `DesktopPetBootstrap`（`AfterSceneLoad`） | 运行时创建 `[DesktopPet]`，不修改任何 `.unity` |
| 窗口层 | `UniWindowController` v0.9.3（归档整包搬回） | 透明、置顶、尺寸、位置、无边框 |
| 视图层 | `PetRuntime` | 模式切换、mini/normal 加载、相机、输入分发、配置持久化 |
| UI 层 | `PetUI` + `PetTheme` | 动态创建气泡 / 聊天面板 / 右键菜单 / 入口条 / Toast |
| 对话层 | `IChatService` + `StubChatService` + `RemoteChatServiceSlot` | 界面与实现解耦，当前只注册本地桩 |
| 内核层 | 原 `Version2.unity` 全部对象与脚本 | 保持原样，提供资源索引、shader、模型组装能力 |

### 2.2 文件清单

| 类型 | 路径 | 说明 |
| --- | --- | --- |
| 复制 | `Assets\Kirurobo\UniWindowController\**` | 归档整包（含 `.meta`、`.asmdef`、x86/x64 原生 DLL） |
| 修改（复制后） | `...\Runtime\Scripts\UniWindowMoveHandle.cs` | `using UnityEditor` 包进 `#if UNITY_EDITOR`，避免 Player 构建 CS0246 |
| 新增 | `Assets\DesktopPet\PetConfig.cs` | 配置模型与读写 |
| 新增 | `Assets\DesktopPet\PetTheme.cs` | 配色、程序化圆角 9-slice Sprite、中文字体、控件工厂 |
| 新增 | `Assets\DesktopPet\PetChatService.cs` | 对话接口、本地桩、远程接口预留位与契约注释 |
| 新增 | `Assets\DesktopPet\PetUI.cs` | 全部动态 UI |
| 新增 | `Assets\DesktopPet\PetRuntime.cs` | 主控制器与注入入口 |
| 新增 | `Assets\DesktopPet\Editor\PetBuild.cs` | Win64 一键构建（菜单 `DesktopPet/Build Win64`） |
| 新增 | `pet_config.json` | 工程根配置 |

**零改动**：`Assets\Scenes\*.unity`、`EditorBuildSettings.asset`、`Config.json`、全部现有 C# 源码、游戏数据目录。

### 2.3 `ProjectSettings.asset` 变更（7 个字段）

| 字段 | 原值 | 现值 | 原因 |
| --- | --- | --- | --- |
| `useFlipModelSwapchain` | 1 | 0 | Windows 透明窗口硬条件（插件官方推荐） |
| `fullscreenMode` | 2 | 3 | Windowed，允许运行时自由设置窗口尺寸 |
| `allowFullscreenSwitch` | 1 | 0 | 官方推荐 |
| `visibleInBackground` | 0 | 1 | 失焦后仍显示桌宠 |
| `scriptingBackend.Standalone` | 1 (IL2CPP) | 0 (Mono) | 本机 Unity 未安装 IL2CPP 模块，首次构建因此失败；Mono 下原生 DLL 的 P/Invoke 正常 |
| `defaultCursor` | 游戏自定义光标 GUID | `{fileID: 0}` | 鼠标进入窗口后保持系统光标样式 |
| `preserveFramebufferAlpha` | 0 | 1 | 保留帧缓冲 alpha，DWM 才能按 alpha 合成透明窗口 |

`runInBackground=1`、`resizableWindow=1`、`defaultScreenWidth/Height` 均保持原值；窗口尺寸由 UWC 运行时设置。

---

## 3. 关键技术决策

| 决策 | 原因 |
| --- | --- |
| 新脚本放 `Assets\DesktopPet\` 而非 `Assets\Scripts\` | `Assets\Scripts\umamusume.asmdef` 会覆盖子目录且不引用插件程序集；放顶层进 `Assembly-CSharp`，可同时引用 `umamusume` 与 `Unity.UniWindowController` |
| 弃用官方 `DragMoveCanvas.prefab`，自写 `Input` 轮询 | 该预制体的全屏透明 `Image`（`raycastTarget=1`）会屏蔽 3D 输入，且组件无 `IPointerClickHandler`、`OnBeginDrag` 不区分左右键；自写轮询可统一区分「拖动 / 左键单击 / 右键菜单」 |
| 关闭命中检测时显式 `isClickThrough=false` | 插件的 `isHitTestEnabled=false` 只提前返回，不会解除已生效的穿透 |
| 复用 `EventSystem.current`，绝不新建第二个 | 两个 EventSystem 会导致输入被处理两次；注入时机选 `AfterSceneLoad` 保证场景 EventSystem 已加载 |
| 只禁用 Canvas 组件，不删除 UI 对象 | `UmaViewerBuilder.LoadUma` 有 6 处以上无空值保护的 `UmaViewerUI.Instance` 硬引用，删对象会触发空引用异常 |
| 等待 `ShaderList.Count > 0` 再加载角色 | `UmaViewerMain.Start()` 末尾才预载 `shader.a` 并填充全局 shader；超时 45 s 时主动补载一次 |
| mini 预载清单用 `3d/chara/mini/...` | 官方 UI 的预载清单未区分 mini，仍指向 normal 路径；按 `LoadMiniUma` 实际读取路径重建，并修正待机名 `anm_min_eve_`（不是 `anm_mini_`） |
| 中文字体用 `Resources\Fonts\NotoSansCJKsc-Bold.otf` | 随包、无系统字体依赖；TMP 默认字体无中文且工程内中文 TMP 资产文件名乱码 |
| 圆角底板程序化生成 | 不依赖预制体；`Sprite.Create` 带 `border`，配 `Image.Type.Sliced` 与 `ConstantPixelSize` Canvas |
| 编辑器内不创建 UWC 组件 | 透明在 Editor 内不可用，且插件会抢占 Game 视图窗口句柄；Editor 下 UI 与角色仍可见便于调试，构建后才有透明 |

---

## 4. 对话接口预留

界面仅依赖 `IChatService.Send(MonoBehaviour host, string message, Action<ChatReply> onReply)`。当前注册 `StubChatService`（延迟返回演示文案），`EnableRemoteChat=true` 时注册 `RemoteChatServiceSlot`，后者**只打印日志并回退到桩，不发请求**。

已登记的后端契约（供后续实现 `UnityWebRequest` 协程时直接替换 `Send`）：

| 项 | 值 |
| --- | --- |
| 端点 | `POST http://127.0.0.1:32679/v1/chat` |
| Content-Type | `application/x-www-form-urlencoded; charset=utf-8`（**不是 JSON**） |
| 表单字段 | `prompt`、`emotion`（逗号分隔动作名 CSV）、`language`（0 不翻译 / 1 中文 / 2 英文） |
| 成功响应 | `{"Message":"...","Emotion":"...","Translate":"..."}`（字段名首字母大写） |
| 展示规则 | `Translate` 非空优先，否则 `Message` |
| 必需防护 | 显式设置 `timeout`；服务端 LLM 失败时会挂起不返回 |

启用前提：Go 服务端已启动且 `config.toml` 中 `chat`/`emotion`/`translate` 三套 OpenAI 兼容端点配置完成。本次不启动服务端、不创建 `config.toml`。

---

## 5. 构建与验证

| 步骤 | 命令 / 入口 | 结果 |
| --- | --- | --- |
| 编译校验 | `Unity.exe -quit -batchmode -projectPath ... -logFile desktoppet_compile.log` | 退出码 0，`Exiting batchmode successfully now!`，0 个 `error CS` |
| Win64 构建 | `Unity.exe -quit -batchmode -projectPath ... -executeMethod DesktopPet.Editor.PetBuild.BuildWin64` | `Build Finished, Result: Success.` |
| 首次构建失败 | `Currently selected scripting backend (IL2CPP) is not installed.` | 已将 `scriptingBackend.Standalone` 改为 Mono 后重建成功 |
| 无窗口冒烟 | `UmaDesktopPet.exe -batchmode -nographics -logFile <path>`（30 s 超时终止） | `pet_runtime.log` 完整出现 `Boot → Start → Window → Preload → Character loaded`，无 `UNHANDLED` / `ERROR`；Player 日志无托管异常堆栈 |

冒烟测试实测（`verification/desktoppet_runtime_sample.log`）：

```text
Boot: AfterSceneLoad
Start: mode=Pet, charaId=1001, editor=False
Window: handle ready, size=(640.00, 800.00), pos=(87.00, 364.00)
Preload: mini=True, entries=156, shaderList=499
Character loaded: mini=True, id=1001
```

据此可确认：运行时注入生效、窗口句柄 attach 成功并应用了尺寸、角色 1001 的 Q 版资源存在（156 条预载）、shader 环境就绪（499 个）、`LoadUma(mini:true)` 未抛异常。仍需在带图形界面的实机运行中确认透明画面、模型渲染、拖拽手感与 UI 布局（`-nographics` 下 URP fallback shader 警告属预期）。

**运行日志**：发布版 `Assets\ReleaseLogGate.cs` 在 `BeforeSceneLoad` 关闭 `Debug.unityLogger`，因此 exe 运行时 Unity 日志里看不到 `[DesktopPet]` 输出。桌宠改写入 exe 同目录的 `pet_runtime.log`，记录 `Boot / Start / Preload / Character loaded / Window / SwitchMode / UNHANDLED` 等节点，供实机排障。

构建脚本在成功后把工程根 `Config.json` 与 `pet_config.json` 复制到 exe 同目录——UmaViewer 与桌宠配置均以 `Application.dataPath/..` 为读取路径，缺文件会导致解密密钥与角色 ID 取默认值。

产物目录 `Builds\Win64\DesktopPet\`：`UmaDesktopPet.exe`、`UnityPlayer.dll`、`UmaDesktopPet_Data\`、`MonoBleedingEdge\`、`Config.json`、`pet_config.json`。

---

## 6. 实机验收清单（需在构建后 exe 上执行）

| 编号 | 检查项 |
| --- | --- |
| A1 | 启动后为无边框透明小窗口，仅 Q 版角色可见，无查看器 UI、无地面 |
| A2 | 角色播放待机动作，无洋红材质、无缺部件、无报错弹窗 |
| A3 | 窗口始终置顶，切换焦点到其他应用后仍显示 |
| A4 | 左键按住角色或空白处拖动，窗口平滑跟随；松开即停 |
| A5 | 启动约 2.5 s 后弹出主动对话气泡，5–15 s 内自动淡出消失 |
| A6 | 左键单击（不拖动）呼出聊天面板；发送后显示用户气泡与演示回复 |
| A7 | 右键弹出白色青绿边框菜单，仅两项；「关闭」能退出进程 |
| A8 | 菜单「切换到查看器」后：窗口变为 1280×800 不透明、正常体型角色、左侧常驻聊天面板、右上 4 个功能入口 + 返回桌宠 |
| A9 | 各入口点击显示「功能开发中，已预留入口」；「返回桌宠」能切回小人与透明窗口 |
| A10 | 关闭后重启，窗口位置保持；`pet_config.json` 中的 `WindowX/Y` 已更新 |
| A11 | exe 同目录生成 `pet_runtime.log`，依次出现 `Boot` → `Start` → `Preload` → `Character loaded` → `Window`；`Preload` 的 `entries` 大于 0，无 `UNHANDLED` / `ERROR` |
| A12 | 桌宠窗口背景完全透明（只看到角色，没有黑框）；`pet_runtime.log` 的 `DIAG` 行显示 `bg=RGBA(0.000, 0.000, 0.000, 0.000)`、`PostProcessLayer:False`、`hdr=False` |
| A13 | 鼠标移入窗口后始终保持系统光标，不变成游戏自定义样式 |
| A14 | 气泡 / 聊天面板 / 右键菜单呼出时窗口临时扩展到 900×620，角色保持原有视觉大小并停在左侧，UI 完整显示在右侧；覆盖层全部关闭后窗口收回 160×200 |

透明效果在 Unity 编辑器内不可见，**Editor Play 的结果不作为验收依据**。

---

## 7. 已知限制与可调参数

| 项 | 说明 | 调整位置 |
| --- | --- | --- |
| 相机距离/高度 | mini 与 normal 的相机数值为按旧版桌宠值推算，源码无官方 mini 常量；若角色过大/过小或偏移，改 `pet_config.json` 的 `CameraMiniY/Z`、`CameraNormalY/Z`、`ViewerCameraX` | 配置，无需改代码 |
| 在线译名下载 | `Config.json` 的 `Language=0`(En) 会让 `UmaViewerMain.Start` 尝试联网拉译名；网络不可达时可能拖慢启动，最长等待 45 s 后走 shader 兜底 | 可选把 `Language` 改为 1 跳过在线下载（非红线字段，需另行确认） |
| mini 资源存在性 | `1001` 的 `3d/chara/mini/body/mbdy1001_00/...` 未实测；若报错，改 `CharaId` 为已确认有 mini 资源的角色 | 配置 |
| `LoadMiniUma` 材质空引用 | 插件内部 `FirstOrDefault` 未判空；已用 try/catch 包裹加载并输出错误日志，失败时可能残留半成品模型 | 日志 `角色组装失败` |
| 语音按钮 | 参考图输入区含麦克风按钮，本次只实现输入框 + 发送（语音属于 §7.4，未纳入界面先行范围） | 后续迭代 |
| 启动开销 | 桌宠仍复用完整 `Version2` 场景，主场景 `Start` 会填充角色/服装/Live 列表与 UI 面板（已隐藏） | 需要时再评估早退 |
| 托盘/穿透/多屏 | 未实现，按 §7.1 P1 处理 | — |

---

## 8. 回滚

| 层级 | 操作 |
| --- | --- |
| 即时切回查看器 | `pet_config.json` 置 `StartInPetMode=false`（仍是同一 exe 的查看器形态） |
| 恢复原始查看器 | 删除 `Assets\DesktopPet\` 与 `Assets\Kirurobo\`、删除工程根 `pet_config.json`；还原 `ProjectSettings.asset` 的 5 个字段 |
| 全量回滚 | 删除 `D:\UmaAIChat\UmaAIChat`，将 `D:\UmaAIChat\backup\UmaAIChat` 复制回原位 |

`Assets\Kirurobo\UniWindowController\` 的归档源保存在 `UmaAIChat_legacy\Assets\Kirurobo\UniWindowController\`，可随时重新复制。

---

## 9. 第二轮修复（实机反馈，2026-12-04）

用户实机运行后反馈三项问题，均已修复并重新构建（产物路径不变）。

### 9.1 问题与处理

| 问题 | 根因 | 处理 |
| --- | --- | --- |
| 桌宠背景是黑框而非透明 | 工程 `preserveFramebufferAlpha=0`；主相机挂 `PostProcessLayer` 做全屏 blit 写回 alpha=1；相机 HDR 开启；相机背景可能被其它脚本覆盖 | `preserveFramebufferAlpha=1`；`DisableCameraExtras()` 禁用 `CameraOrbit`/`PostProcessLayer`/`TransformGizmo`；`cam.allowHDR=false`；`ForceTransparentBackground()` 强制 `SolidColor + Color.clear`，并在 `Update` 中检测 `backgroundColor.a > 0.01` 时立即纠正 |
| 气泡 / 对话面板 / 菜单被小窗口裁剪 | 用户把桌宠窗口调为 160×200，透明窗口是矩形，UI 只能画在窗口内 | 覆盖层呼出时窗口临时扩展到 `PetExpandedWidth/Height`（900×620），角色按高度比例拉远相机保持视觉大小、平移到 u=0.22，UI 全部停靠另一侧；覆盖层全部关闭后收回小窗口，避免长期遮挡桌面 |
| 鼠标进入窗口变成游戏自定义光标 | `ProjectSettings.asset` 的 `defaultCursor` 指向游戏光标贴图、`cursorHotspot=(40,4)` | 置为 `{fileID: 0}` / `(0,0)`，并在 `Start()` 调 `Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto)` 兜底 |

### 9.2 新增配置项

| 字段 | 默认值 | 说明 |
| --- | --- | --- |
| `PetExpandedWidth` / `PetExpandedHeight` | 900 / 620 | UI 呼出时的窗口尺寸 |
| `PetExpandedSide` | `Right` | `Right` = 角色在左、UI 在右；`Left` 反之 |
| `TransparentMode` | `Alpha` | 按 framebuffer alpha 透明；若仍出现底色框，改成 `ColorKey` 后**重启 exe 即可**（运行时读取，无需重建）——该模式按纯黑抠色，角色上的纯黑像素也会被抠掉 |

用户调整的 `PetWindowWidth=160`、`PetWindowHeight=200`、`WindowX/Y` 已同步回工程根 `pet_config.json`；构建脚本会把这份配置复制到 exe 同目录。

### 9.3 验证

- 编译：退出码 0，`0` 个 `error CS`（仅旧文件 `CopyCameraToRTFeature.cs` 的过时 API 警告）。
- 构建：`Build Finished, Result: Success.`。
- Player 诊断（`verification/desktoppet_runtime_alpha_sample.log`）：
  ```text
  Start: mode=Pet, transparent=Alpha, petSize=160x200, expanded=900x620
  Window: handle ready, size=(160.00, 200.00)
  Expand: True, size=(900.00, 620.00)
  DIAG: transparent=True, type=Alpha, clear=SolidColor, bg=RGBA(0.000, 0.000, 0.000, 0.000), hdr=False
  DIAG: cameraComponents=CameraOrbit:False PostProcessLayer:False UniversalAdditionalCameraData:True TransformGizmo:False
  Character loaded: mini=True, id=1001
  Expand: False, size=(160.00, 200.00)
  ```
  `-batchmode` 下 `ReadPixels` 读到的 `cornerPixel` 是 Unity 默认灰，不能作为透明判据；透明画面仍需 GUI 实机确认。

### 9.4 已知副作用

- 气泡在启动 2.5 s 后首次弹出，会触发一次窗口扩展（5–15 s 后收回）。若不希望启动即扩窗，调大 `BubbleDelaySeconds` / `BubbleIntervalMin`。
- 扩展以窗口左上角为锚点，角色会从窗口中心移到左侧，视觉上有一次位置调整；窗口位置未做屏幕边界钳制。
- 扩展期间透明区域会挡住桌面鼠标（本次明确不做穿透），收回后恢复。

---

## 10. 第三轮修复：拖拽与覆盖层布局（实机反馈，2026-12-04）

| 问题 | 根因 | 处理 |
| --- | --- | --- |
| 拖拽时人物虚影、不流畅 | 用 `Input.mousePosition`（**窗口客户区坐标**）做 `windowPosition += delta`；窗口一移动，鼠标相对坐标就反向变化，形成反馈震荡，叠加 60 fps 与 MSAA 产生残像 | 改用 UWC `cursorPosition` 屏幕绝对坐标：`windowPosition = 起始窗口位置 + (当前绝对光标 − 起始绝对光标)`；拖拽期间 `targetFrameRate=120`（结束恢复）；`cam.allowMSAA=false`；新增 `DragInvertY` 保险配置 |
| 菜单 / 气泡离角色很远 | 三种覆盖层共用一套 900×620 窗口，且 UI 固定停靠窗口最右端 | 新增 `PetOverlayKind`（None/Menu/Bubble/Chat）。窗口 = 角色区 + `PetOverlayGap` + 对应 UI 尺寸 + 留白；所有覆盖层统一贴到紧贴角色的 UI 矩形。菜单 → 444×248、气泡 → 784×248、对话 → 844×608 |
| 桌宠在右上角时呼出界面跑出屏幕 | 固定向右扩展、窗口位置不变 | 计算目标 X1 后检测 `X1 < 8 || X1+W1 > screenW-8`：空间不足自动把 UI 翻到角色左侧；Y 方向同样钳制；两侧都放不下则整体钳制回屏幕内 |
| 扩窗时角色位置跳变 | 窗口变大但位置不变，角色从窗口中心移到 u≈0.22 | 位置补偿 `X1 = X0 + W0/2 − charCenterX`、`Y1 = Y0 + H0/2 − H1/2`，保持角色屏幕绝对坐标不变；拖拽结束时由扩展位置反推折叠位置 `_collapsedPos`，收回与下次呼出都以此为准 |

### 10.1 新增配置项

| 字段 | 默认值 | 说明 |
| --- | --- | --- |
| `PetOverlayGap` | 16 | 角色与侧边 UI 的间距（像素） |
| `PetOverlayMarginX` / `PetOverlayMarginY` | 24 / 24 | 扩展窗口留白 |
| `MenuOverlayWidth/Height` | 220 / 116 | 右键菜单所需空间 |
| `BubbleOverlayWidth/Height` | 560 / 150 | 主动气泡所需空间 |
| `ChatOverlayWidth/Height` | 620 / 560 | 对话面板所需空间 |
| `DragInvertY` | false | 若实机拖拽上下方向相反，改 true 后重启 exe 即可，无需重建 |

`PetExpandedWidth/Height` 保留为兼容字段，不再参与布局计算。

### 10.2 验证

编译 0 个 `error CS`，构建 `Build Finished, Result: Success.`。Player 诊断（`verification/desktoppet_runtime_final_sample.log`）：

```text
Window: handle ready, size=(160.00, 200.00), pos=(459.00, 397.00)
Overlay: Bubble, win=784x248, uiRight=True, pos=(435.00, 373.00)
DIAG: transparent=True, type=Alpha, bg=RGBA(0.000, 0.000, 0.000, 0.000), hdr=False
Character loaded: mini=True, id=1001
```

位置补偿校验：折叠态角色屏幕中心 = (459+80, 397+100) = **(539, 497)**；扩展态 = (435+104, 373+124) = **(539, 497)**，完全一致。

### 10.3 仍需实机确认

- 拖拽残影是否随绝对坐标 + 120 fps + 关闭 MSAA 消除；若仍有，下一步考虑 `ColorKey` 模式或原生 `RedrawWindow` 强制重绘。
- 若拖拽上下方向相反，把 exe 目录 `pet_config.json` 的 `DragInvertY` 改为 `true` 并重启。
- 自动左右换向只在带图形界面、且有真实屏幕分辨率的环境下生效（多显示器仍为 P1）。

---

## 11. 第四轮（实机反馈，2026-12-04）

| 反馈 | 结论 |
| --- | --- |
| 拖拽虚影/不流畅、菜单气泡离角色很远、右上角呼出跑出屏幕 | 用户确认 **已完全解决**（§10） |
| 扩窗时角色位置跳变 | 用户确认 **依然存在**，决定暂不修复，登记为 **BUG-001**（§12） |
| 右键菜单点击屏幕任意其它位置（失焦）自动收起 | 已实现，见 11.1 |
| 删除双击 exe 时的 Unity 启动动画 | 已做最大幅度压缩，见 11.2；能否彻底删除受许可证限制 |
| 切换到查看器时窗口强制居中 | 已实现，见 11.3 |

### 11.1 菜单失焦自动收起

| 触发范围 | 实现 |
| --- | --- |
| 窗口内左键点击菜单以外 | 原有 `HandleInput` 逻辑已处理（`HideMenu()` + 抑制本次点击） |
| 窗口外（桌面 / 其它应用） | 新增 `OnApplicationFocus(false)` 立即 `HideMenu()`；`Update` 中再加 `!Application.isFocused` 兜底，并用 `_menuOpenedAt` + 0.3 s 保护，避免菜单弹出瞬间被误收 |

菜单收起后 `PetUI.CurrentOverlay → None`，窗口在下一帧自动收回折叠尺寸，角色与布局恢复。

### 11.2 Unity 启动画面

官方限制（Unity 2022.3 + Personal）：`Show Splash Screen` 与 `Show Unity Logo` 在 Inspector 中是许可证强制项；Unity 官方支持文档说明 **Unity 6 之前的 Personal 计划无法禁用启动画面或 Unity 徽标**，Unity 6 Personal / Plus / Pro / Enterprise 才允许关闭。

本次在 `ProjectSettings.asset` 中做的处理：

| 字段 | 原值 | 现值 | 效果 |
| --- | --- | --- | --- |
| `m_SplashScreenAnimation` | 2 (Custom，带缩放动画) | 0 (Static) | 去掉缩放动画 |
| `m_SplashScreenLogos` | 一条 logo，duration 3.5 s | `[]` | 去掉 3.5 秒自定义 logo 段 |
| `m_ShowUnitySplashScreen` | 1 | 0 | 尝试关闭启动画面 |
| `m_ShowUnitySplashLogo` | 1 | 0 | 尝试关闭 Unity 徽标 |

构建后核对：四项均保持现值，Unity **没有把开关强制改回 1**，构建 `Success`；但构建日志仍列出 `Built-in Texture2D: Splash Screen Unity Logo`（2.7 MB）被打包。因此：

- 已确定删除的是「动画」部分：Custom 缩放动画与 3.5 秒自定义 logo 段。
- **是否还显示静态启动画面，需实机双击 exe 确认**（无 GUI 环境无法判定）。
- 若仍显示，属许可证限制；合规的彻底删除路径只有升级到 Unity 6（Personal 已允许禁用）或换用 Pro/Plus/Enterprise 许可。不采用修改 `UnityPlayer.dll` / 破解产物等绕过方式。

### 11.3 查看器窗口居中

`CenterViewerWindow()` 在 `ApplyWindowForMode` 设置完查看器尺寸之后执行：

```text
windowPosition = ((screenW - ViewerW) / 2, (screenH - ViewerH) / 2)
```

UWC 坐标系为主显示器左下原点、向上为正。切回桌宠时由 `RestorePetWindowPosition()` 恢复 `_collapsedPos`，不破坏用户原来摆放的位置。

### 11.4 验证

编译 0 个 `error CS`、构建 `Build Finished, Result: Success.`；Player 冒烟日志正常（`Boot → Window → Overlay: Bubble 784x248 → DIAG alpha=0 → Character loaded`），无异常。菜单失焦收起与查看器居中需在 GUI 实机确认。

---

## 12. 已知 BUG 台账

| 项 | 内容 |
| --- | --- |
| 编号 | **BUG-001** |
| 标题 | 桌宠覆盖层呼出扩窗时，角色仍发生位置跳变 |
| 状态 | **FIXED / 待 GUI 实机确认** —— 2026-12-12 第二十一轮修复（见 §23） |
| 现象 | 气泡 / 菜单 / 对话面板呼出，窗口从 160×200 扩展到对应尺寸（及收回）时，角色在屏幕上出现一次可见的位移、拉伸或动作突变 |
| 复现 | 启动 exe → 等主动气泡弹出，或右键呼出菜单 → 观察角色位置 |
| 影响 | 仅视觉；透明、拖拽、窗口尺寸、UI 布局、对话、模式切换均正常 |
| 已尝试但未奏效 | ① 窗口位置补偿 `X1 = X0 + W0/2 − charCenterX`、`Y1 = Y0 + H0/2 − H1/2`（数值校验：折叠态与扩展态角色屏幕中心均为 `(539,497)`，理论一致）；② 相机距离按 `H1/H0` 比例拉远以保持角色像素高度；③ 角色 GameObject 横向平移到 `charCenterX`；④ 拖拽结束由扩展位置反推 `_collapsedPos` |
| 根因（2026-12-12 第二次修订，代码与实机日志实证） | **两个独立成因叠加**。① **持续性下移 + 俯视变形（主因）**：`ApplyCharacterLayout` 在扩窗态把相机高度 y 与距离 z 一起乘 `ratio`——z 保像素大小正确，但 y 把相机从 0.55m 抬到 1.67m（chat ratio≈3.04）而角色世界高度不变，仍水平朝向，导致角色在窗口内落到中心以下 `petY·(ratio−1)·pxPerWorld ≈ 181px`，且从头顶上方俯视产生「低头/前倾」透视变形（用户观察到的「动作突变」——实机日志证明动画未变，是视角变了）；而窗口位置补偿 `Y1 = Y0+H0/2−H1/2` 假设角色位于窗口垂直正中，两者矛盾 → 角色在屏幕上**持续**下移约 5–6 行（用户按 IDE 行号实测）。2026-12-04 的「数值校验角色中心 (539,497) 一致」只验证了窗口数学（假设角色在窗口正中），从未验证相机会真的把角色摆在窗口正中。② **过渡帧拉伸（次因）**：Win32 改窗口尺寸当帧起 Unity 后缓冲仍是旧尺寸，DWM 把旧帧按新窗口矩形拉伸 1–3 帧，形成瞬时闪跳（§23 第一版修复已用整窗 alpha + 角色渲染遮罩解决） |
| 修复（2026-12-12 第二版） | ① 相机 y 改为扩窗时**保持 `petY` 不缩放**、只缩放 z（`PetRuntime.ApplyCharacterLayout`）——扩窗前后取景角度完全一致，角色窗口内偏移与折叠态逐像素相同，位置补偿对任意模型高度精确成立（偏移项两态相消）；俯视变形随之消失。② 保留第一版过渡遮罩（整窗 alpha 置 0 + 临时关角色渲染，等后缓冲跟上后 0.12s 淡入，0.5s 超时兜底；纯移动不过渡；`SwitchMode` 入口 `ForceOverlayWindowCleanup()`） |
| 涉及文件 | `Assets\DesktopPet\PetRuntime.cs`：`ApplyCharacterLayout`（相机 y 去掉 `×ratio`）、`SetPetWindowMasked` / `OverlayWindowRoutine` / `SetCharacterRenderersHidden` / `ForceOverlayWindowCleanup`（新增）、`ApplyOverlay` 两处窗口直改走遮罩、`SwitchMode` 入口收尾过渡状态 |
| 暂缓原因（历史） | 用户判断当前可接受，优先推进菜单交互、启动画面、查看器居中等功能项（2026-12-04） |
| 后续备选（如本修复观感仍不满意） | 固定窗口方案：桌宠窗口常驻最大扩展尺寸不缩放，覆盖层只切 UI 可见性，窗口永不改尺寸（零跳变）；代价是需启用 UWC 逐像素不透明度命中测试让空白区域点击穿透（点击行为从「整矩形可点」变为「仅角色轮廓与 UI 可点」），且 ColorKey 模式不兼容，改动面涉及拖拽 / 走动 / 模式切换全部坐标语义 |
| 记录日期 | 2026-12-04；2026-12-12 修复 |

---

## 13. 第五轮：查看器布局与回车发送（实机反馈，2026-12-04）

### 13.1 对话面板遮挡角色模型

| 项 | 内容 |
| --- | --- |
| 现象 | 查看器模式下角色被压在左侧对话面板后面，只能透过面板看到轮廓 |
| 根因 | `ViewerCameraX = -0.85`。相机 `rotation = Euler(0,180,0)` 时 `right = (-1,0,0)`，角色屏幕水平偏移正比于相机 x；**负值把角色推到画面左侧**，正好落进左侧面板（x=30..606） |
| 修正 | `ViewerCameraX` 改为 **`0.6`**（`pet_config.json` 与 `PetConfig.cs` 默认值同步） |

位置推算（窗口 1280×800、FOV 40、`z=2.4`、`aspect=1.6`）：世界半宽 `z·tan(FOV/2)·aspect ≈ 1.398`，每世界单位 ≈ 458 px。`cx=0.6` → 角色中心约 `x=915`，左缘约 790 > 面板右缘 606，右缘约 1040 < 右上入口条左缘 1086，落在中间空白区。该值仍在配置中，可继续微调。

另外，用户在 exe 同目录把桌宠拖到了 `WindowX=1995 / WindowY=547`，工程根仍是 459/397；本轮已把这两个值同步回工程根，避免构建时被覆盖（两份配置的关系见 §9.2）。

### 13.2 发送按钮绑定 Enter 键

| 项 | 原实现 | 新实现 |
| --- | --- | --- |
| 按键检测 | 仅 `KeyCode.Return` 且要求 `_input.isFocused` | `KeyCode.Return` **或** `KeyCode.KeypadEnter`；用「本帧或上一帧聚焦」判断替代单一 `isFocused` |
| 漏触发原因 | InputField 单行模式会自行消费 Enter 并 `DeactivateInputField()`，若 `PetUI.Update` 在其之后执行，`isFocused` 已为 false | 记录 `_inputFocusedLastFrame`，两种 Update 执行顺序都覆盖 |
| 发送后焦点 | `DeactivateInputField()`，发一条就要重新点输入框 | 去掉失焦，改为 `RefocusInput()` 延迟一帧 `ActivateInputField()`，可连续输入 |

桌宠模式左键呼出的输入界面与查看器模式的常驻面板共用同一个 `PetUI` 实例和同一套 `_input`，因此**两处都生效**，无需分别绑定。

### 13.3 验证

编译 0 个 `error CS`、构建 `Build Finished, Result: Success.`。产物配置已核对：`ViewerCameraX=0.6`、`WindowX=1995`、`WindowY=547`。

Player 冒烟日志（顺带验证靠右自动换向）：

```text
Window: handle ready, size=(160.00, 200.00), pos=(1995.00, 547.00)
Overlay: Bubble, win=784x248, uiRight=False, pos=(1395.00, 523.00)
DIAG: transparent=True, type=Alpha, bg=RGBA(0.000, 0.000, 0.000, 0.000), hdr=False
Character loaded: mini=True, id=1001
```

角色在查看器中的实际位置、以及 Enter 发送在 GUI 下的手感，仍需实机确认。

---

## 14. 第六轮：脚部裁切、查看器交互、换装（2026-12-04）

### 14.1 脚部显示不全（查看器与桌宠）

相机 `Euler(0,180,0)` 为水平观看、无 pitch，垂直可见半高 = `z·tan(FOV/2)`；模型根节点归零、脚在 `y=0`（`chara_data.scale=158`，`SetHeight(-1)` 只改 `Position.localScale`）。

| 模式 | 原参数 | 原可见 y 范围 | 问题 | 新参数 | 新可见 y 范围 |
| --- | --- | --- | --- | --- | --- |
| mini | `y=0.65, z=1.7` | `[0.031, 1.269]` | 脚裁 0.031 m | `CameraMiniY=0.55` | `[-0.069, 1.169]` |
| normal | `y=1.0, z=2.4` | `[0.126, 1.874]` | 脚裁 0.126 m | `CameraNormalY=0.70, CameraNormalZ=2.6` | `[-0.246, 1.646]` |

查看器新下边界让脚落在屏幕约 100 px 处，为底部服装条留出空间；头部 `y≈1.5` 仍在上边界内。第六轮曾用 `ViewerZoomMin=2.45` 保证放大时脚也不出画；第七轮按用户决定放宽，见 §15。

### 14.2 查看器交互（仅查看器模式，新增 `PetViewerInteraction.cs`）

| 能力 | 实现 |
| --- | --- |
| 水平旋转 | 左键在模型上拖动改 `container.transform.rotation.y`（相机固定，避免绕偏移 pivot 摆动，角色始终留在对话面板右侧）；`ViewerYawSpeed=6` |
| 滚轮缩放 | `Input.mouseScrollDelta.y` → 距离在 `[2.45, 3.4]` 内变化，幅度约 ±16%（保守），`ViewerZoomSpeed=0.22`（第六轮值，第七轮放宽为 `[1.8, 3.4]`，见 §15） |
| 点击互动 | `Renderer.bounds.IntersectRay` + 包围盒 8 角屏幕 AABB 兜底拾取（场景无 `PhysicsRaycaster`，模型不保证有 Collider）；点击随机播放 `3d/motion/event/body/type00/anm_eve_type00_{hello\|clap\|happy\|laugh\|good}*_loop`（排除 mirror），`ClickActionSeconds=4.5` 后回到 `anm_eve_chr{id}_00_idle01_loop` |
| 干扰处理 | 模型重建后反射关闭 `SetEyeTracking(false)` 与 `BipedIK`，避免旋转时头/眼追随相机；`PetRuntime.HandleInput` 的窗口拖拽限定为桌宠模式，查看器左键拖动不再带着窗口跑 |

**「以脸部为中心」的取舍（第六轮，已被第七轮 §15 修订）**：严格把 pivot 设在脸部（`y≈1.15`）会把脚压出下边界，与 14.1 直接冲突。第六轮实现为「角色中轴偏下为锚点 + 缩放区间收窄」，`ViewerZoomMin=2.45`。第七轮按用户决定改为「最远端保证全身完整、拉近时镜头抬向脸部，脚允许出画」。

### 14.3 换装（`PetUI` 服装条 + `PetRuntime` 共享状态）

只读资源盘点 `verification/pet_assets_dump.txt`（由 `Assets\DesktopPet\Editor\PetDiagnostics.cs` 导出）：

| 项 | 结果 |
| --- | --- |
| 1001 专属 normal body | `pfb_bdy1001_00 / _02 / _30 / _90` |
| 1001 专属 mini body | `pfb_mbdy1001_00 / _02 / _30`（**无 `_90`**） |
| `dress_data` | 4 行，`90` 的 `have_mini=0`，其余为 1 |
| 通用互动动作 | `anm_eve_type00_hello*/clap*/happy*` 等存在，`reaction/nade/fureai` 无匹配 |
| `chara_data` | `scale=158`、`tail_model_id=1`、`height=1`、`bust=2` |

实现要点：

- 服装条只列 **normal ∩ mini** 的专属 id（`00/02/30`），确保每次换装桌宠 mini 都能同步；通用服装与 `90` 不列入。图中「ミニキャラ」mini 切换按钮按要求**不实现**。
- 按钮文字取 `UmaViewerMain.Costumes[].DressName`（按 `CharaId + BodyTypeSub` 匹配），找不到回退「默认制服 / 服装 XX」。
- 点击 → `PetRuntime.SetCostume(id)`：写入 `pet_config.json` 的 `CurrentCostumeId`（重启保留）→ 清 `Builder.CurrentHead` 与 `UmaViewerUI.CurrentHeadCostumeId`（避免 `IsHeadFix` 沿用旧头）→ 按当前模式重载。
- mini 预载清单按选中 id 重建：`mbdy{id}_{cid}/`、`mchr{id}_{cid}/`，并保留 `_00` 回退目录；`LoadUma(chara, _currentCostumeId, mini, "")`。
- **同步语义**：两个模式不同时显示，`CurrentCostumeId` 是共享持久化状态；查看器换装后切回桌宠即用同一 id 加载 mini，无需额外进程间通信。
- 若某套服装资源缺失，会把 `ERROR: character assembly failed` 写入 `pet_runtime.log`；把 `CurrentCostumeId` 改回 `00` 即可恢复。

> 本节记录第六轮实现。第八轮（§16）已将服装条改为「按当前角色 + 当前体型列出专属服装」，并把共享的 `CurrentCostumeId` 升级为分角色、分体型记忆的 `CharaCostumes`；查看器现在也列出 `90` 等只有 normal 的服装。

### 14.4 验证

编译 0 个 `error CS`、构建 `Build Finished, Result: Success.`。

| 场景 | 日志证据 |
| --- | --- |
| 默认启动 | `Character loaded: mini=True, id=1001, costume=00`、`Preload entries=156` |
| 换到 02（改 exe 同目录配置后重启，无需重建） | `Character loaded: mini=True, id=1001, costume=02`、`Preload entries=164`、**无** `character assembly failed` |

透明、`DIAG alpha=0`、靠右自动换向（`uiRight=False`）均保持正常。查看器中的旋转/缩放/点击手感、服装按钮外观与脚部最终 framing 仍需 GUI 实机确认。

---

## 15. 第七轮：旋转方向与缩放策略修订（实机反馈，2026-12-04）

### 15.1 旋转方向反转

现象：鼠标往左拉，模型反而往右转。

根因：相机 `Euler(0,180,0)` 朝 `-Z` 看，屏幕右方向对应世界 `-X`；模型根节点 `rotation.y` 增大时其正面（`+Z`）转向 `+X`，在屏幕上表现为**向左转**。原实现 `_yaw += dx * speed`，鼠标左移（`dx<0`）使 yaw 减小，模型正面转向 `-X`，即屏幕上向右转，与直觉相反。

修复：`PetViewerInteraction.Update` 改为 `_yaw += dx * ViewerYawSpeed * sign`，默认 `sign=-1`（即 yaw 与 dx 反号）。同时新增配置 `ViewerYawInvert`（默认 `false`），若实机方向仍相反改 `true` 即可回到旧方向，**无需重建**。

### 15.2 缩放约束改为「最小时完整，放大时允许脚出画」

用户决定：不再为保证放大时脚不出画而收窄缩放范围；只要求模型显示最小（相机最远）时全身完整，放大时脚压出画面可以接受，缩放应回到「以脸部为中心」的观感。

实现（`PetViewerInteraction.ComputeCameraY`）：相机 y 随距离在「全身构图」与「脸部构图」之间平滑过渡，而不是恒定值或硬切。

```
t = InverseLerp(ViewerZoomMax, ViewerZoomMin, distance)   // 0=最远(模型最小), 1=最近(模型最大)
k = SmoothStep(0, 1, Clamp01((t - 0.5) * 2))             // 前一半缩放不改变构图
camY = Lerp(CameraNormalY, ViewerFaceY, k)
```

`tan(20°)≈0.364`，可见 y 下界 = `camY − distance×0.364`：

| 距离 | 状态 | k | camY | 可见下界 | 脚 y=0 |
| --- | --- | --- | --- | --- | --- |
| 3.4 | 最远 / 模型最小 | 0 | 0.70 | −0.538 | **完整**，头也在画面内 |
| 2.6 | 默认构图 | 0 | 0.70 | −0.246 | **完整**，与第六轮完全一致 |
| 2.2 | 放大中段 | 0.5 | 0.925 | +0.124 | 开始出画 |
| 1.8 | 最近 / 模型最大 | 1 | 1.15 | +0.495 | 出画，脸部位于屏幕中心 |

这样第六轮修好的脚部 framing 在默认与最远状态不回退，只有用户主动拉近才逐步变成脸部特写。

配置变更：

| 字段 | 原值 | 现值 |
| --- | --- | --- |
| `ViewerZoomMin` | 2.45 | **1.8**（放大幅度由约 ±16% 提升到约 2 倍） |
| `ViewerFaceY` | — | **1.15**（新增，最近端对准的脸部高度） |
| `ViewerYawInvert` | — | **false**（新增，方向保险开关） |
| `ViewerZoomMax` / `ViewerZoomSpeed` | 3.4 / 0.22 | 不变 |

### 15.3 改动文件与一致性处理

| 文件 | 改动 |
| --- | --- |
| `Assets\DesktopPet\PetViewerInteraction.cs` | yaw 符号取反；新增 `ComputeCameraY()`、`CurrentCameraY`、`CurrentCameraZ`；Update 相机 y 改用插值结果 |
| `Assets\DesktopPet\PetRuntime.cs` | `ApplyCharacterLayout()` 在查看器模式下取 `_interaction.CurrentCameraY/Z`，避免切换模式同一帧被默认构图覆盖导致闪跳 |
| `Assets\DesktopPet\PetConfig.cs` / `pet_config.json` | `ViewerZoomMin=1.8`，新增 `ViewerFaceY`、`ViewerYawInvert` |

`ResetRotation()` 只重置 yaw，不重置 `_distance`：切到桌宠再回来保留上次缩放比例，符合「查看器是工作台」的用法。

### 15.4 验证

编译 0 个 `error CS`，Win64 构建 `Build Finished, Result: Success.`，产物 `pet_config.json` 已含新字段（`ViewerZoomMin=1.8`、`ViewerFaceY=1.15`、`ViewerYawInvert=false`），`WindowX/Y=1995/547`、`CurrentCostumeId=00` 保持用户实机值。冒烟日志链路完整：`Boot → Window(160×200 @1995,547) → Overlay: Bubble 784×248 自动换向 → DIAG alpha=0 → Character loaded costume=00`，无异常。

**需 GUI 实机确认**：左拖方向是否符合直觉、放大到最近端时脸部构图与脚部裁切程度。旋转方向若仍反，改 `ViewerYawInvert=true` 重启 exe；放大幅度想更激进可再降 `ViewerZoomMin`，想让镜头更早抬向脸部可调整 `ComputeCameraY` 中的 0.5 阈值（需重建）。

---

## 16. 第八轮：切换模型（2026-12-04）

> 本节数据口径与译名已于 2026-12-05 按 §17 修订，下列数量与规则均以 §17 为准。

将 §7.1 中预留的「切换模型」入口实现为完整功能：角色目录覆盖全部可育成马娘与卫星马娘，排除 NPC 角色与路人马娘；切换角色时服装列表同步替换为该角色的专属服装。

### 16.1 数据口径

收录范围与分组以 `效果演示/可育成马娘及卫星马娘名单.md` 固化的权威表 `PetCharaNames` 为准；本机 `master.mdb` 与加密 `meta` 索引用于服装资源校验和分类交叉核对，不决定收录范围：

| 类别 | 判定依据 | 数量 | 是否进入目录 |
| --- | --- | --- | --- |
| 可育成马娘 | 名单收录，且不在卫星分组 | 136 | 是 |
| 卫星马娘 | 名单「卫星马娘（9名）」分组 | 9 | 是 |
| NPC / 剧情角色 | `chara_data.id ≥ 2000`（2001–2008、9001–9052），以及名单未收录的 1139 カジノドライヴ（赌城大道／娱乐场） | 30 | 否 |
| 路人马娘 | `mob_data` / `UmaViewerMain.MobCharacters` | 1113 | 否 |

`chara_data.chara_category` 不能用作判据：1139 的取值为 1，与多数 NPC 相同；按 `card_data` 有无育成卡推导也会把 1139 误判为卫星马娘。名单分组与 `card_data` 已逐项核对，145 位收录角色无不一致。

9 位卫星马娘：1101 サムソンビッグ（大森逊）、1126 サクラチトセオー（樱花千岁王）、1128 ブラストワンピース（防爆装束）、1138 フォーエバーヤング（青春永驻）、1140 マルシュロレーヌ（洛林军歌）、1142 ロゴタイプ（标志名驹）、1146 エフフォーリア（乐透心）、1148 タイトルホルダー（领衔）、1153 ウインマリリン（玛莲必胜）。

### 16.2 服装发现与校验

`PetCharaCatalog` 只收专属服装目录 `3d/chara/body/bdy{id}_{cid}/` 与 `3d/chara/mini/body/mbdy{id}_{cid}/`，并逐项校验模型组装时以索引器强取的资源，避免选中后抛出 `KeyNotFoundException`：

| 体型 | 必检资源 |
| --- | --- |
| normal | `pfb_bdy{id}_{cid}`、`clothes/pfb_bdy{id}_{cid}_cloth00`、`clothes/pfb_bdy{id}_{cid}_bust_cloth00`、`chr{id}_{cid}/pfb_chr{id}_{cid}`（缺失允许回退 `chr{id}_00`） |
| mini | `pfb_mbdy{id}_{cid}`、`mchr{id}_{cid}/pfb_mchr{id}_{cid}_hair`（非 00 服装允许回退 `mchr{id}_00`）、Q 版尾巴 `cloth00` |

结果：145 位收录角色的 normal 服装全部通过校验，最少 1 套、最多 6 套；138 位具备 Q 版服装，7 位卫星马娘没有 Q 版模型。通用服装（`bdy0xxx_*` / `mbdy0xxx_*`）不进入列表。

默认服装不假设为 `00`：1101 为 `90`，1140、1143、1153 为 `01`。服装显示名取 `dress_data` 与 `text_data(id=14)` 的连接结果；角色名一律取名单指定的主流中文译名，日文原名取 `chara_data` 的 `charaname`。

### 16.3 改动文件

| 文件 | 改动 |
| --- | --- |
| `Assets\DesktopPet\PetCharaCatalog.cs` | 新增。角色目录、分类、服装发现与资源校验、诊断导出 |
| `Assets\DesktopPet\PetUI.cs` | 新增切换模型面板（搜索 / 分类筛选 / 滚动列表 / 当前角色高亮）、右键菜单第三项、服装条按角色显示名称、聊天标题随角色更新 |
| `Assets\DesktopPet\PetRuntime.cs` | 新增目录构建、`SetChara()`、`RequestCharaPanel()`、`EffectiveMini()`；服装列表改为按角色 / 按体型取；桌宠无 Q 版时相机改用 normal 取景 |
| `Assets\DesktopPet\PetConfig.cs` / `pet_config.json` | 新增 `CharaCostumes`（按角色分别记忆 normal 与 Q 版服装）；`MenuOverlayHeight` 116 → 160 |
| `Assets\DesktopPet\PetViewerInteraction.cs` | 新增 `SetCharaId()`，切换后互动动作与 idle 恢复不再沿用上一位角色 |
| `Assets\DesktopPet\Editor\PetDiagnostics.cs` | 新增菜单 `DesktopPet/Dump Chara Catalog`，导出目录到 `verification\chara_catalog_dump.txt` |

`Version2.unity`、`EditorBuildSettings.asset`、`Config.json` 与现有 UmaViewer 源码均未改动；游戏数据目录仍为只读消费。

### 16.4 交互流程

1. 查看器右上「切换模型」，或任意模式下右键菜单「切换模型」。桌宠模式下选择该菜单会先切到查看器，待模型加载完成后自动展开角色面板（桌宠窗口 160×200 无法容纳列表）。
2. 面板支持按主流译名 / 辅助译名别名 / 日文原名 / 角色 ID 搜索，以及「全部 / 可育成 / 卫星马娘」筛选；每行显示主流译名、日文原名、ID、类别、服装套数，无 Q 版模型者标注「无Q版」。辅助译名别名只参与搜索，不展示。
3. 选中后自动收起面板，更新 `_cfg.CharaId`、`CharacterName` 与聊天标题，按角色恢复上次服装（无记录则取该角色默认服装），重建服装条，重新预加载并组装模型，Toast 反馈结果。
4. 加载进行中再次选择会提示「模型加载中」并重新展开面板，不会静默丢弃操作。

### 16.5 服装记忆与 Q 版降级

- `CharaCostumes` 中每位角色分别记录 `CostumeId`（查看器 / normal）与 `MiniCostumeId`（桌宠 / Q 版）。桌宠模式切换到 `00` 不会覆盖查看器里选的 `90`；切回该角色时各自恢复。
- 桌宠模式只列该角色的 Q 版服装；查看器列该角色全部 normal 服装。切换角色或模式时，若当前 id 不在可用集合内，自动回退到该体型下的默认服装并持久化。
- 7 位无 Q 版模型的卫星马娘（1101、1126、1128、1142、1146、1148、1153）在桌宠模式下按 `mini=false` 加载正常体型，并使用 `CameraNormalY/Z` 取景；查看器行为不受影响。此时角色在 160×200 的桌宠窗口中偏小，属于已知取舍。

### 16.6 验证

| 项 | 结果 |
| --- | --- |
| Unity `-batchmode` 编译 | 0 个 `error CS`，日志 `verification\switch_chara_compile.log` |
| Win64 构建 | `Build Finished, Result: Success.`，日志 `verification\switch_chara_build.log` |
| 运行时目录盘点 | `TOTAL=145 / PLAYABLE=136 / SATELLITE=9 / HAS_MINI=138`，`EXCLUDED_NPC_IN_RANGE=1139`、`EXCLUDED_NPC=29`、`EXCLUDED_MOB=1113`，输出 `verification\chara_catalog_dump.txt` |
| 离线资源校验 | 145 位 normal 服装、138 位 Q 版服装、全部 Q 版尾巴物理资源均无缺失；逐角色清单 `verification\chara_catalog_probe.txt` |

**需 GUI 实机确认**：面板内 145 行滚动与搜索手感、切换不同角色后的模型与服装是否匹配、无 Q 版角色在桌宠窗口中的可见度、桌宠右键菜单三项布局（窗口扩到 220×160 后是否仍贴角色）。

### 16.7 已知边界

1. 译名不再依赖 `Gallop.Localize.CN` 内置中文名表；名单未收录的角色不会出现在目录中，即便其资源齐备。
2. 目录按权威名单白名单 + 本机游戏数据快照动态生成；若游戏客户端更新加入新角色，需先更新名单与 `PetCharaNames` 表，再运行 `DesktopPet/Dump Chara Catalog` 核对。
3. 卫星马娘中只有 1138、1140 具备 Q 版模型，其余 7 位在桌宠模式降级为正常体型。
4. 切换模型不改变 `Config.json` 的 `WorkMode`、`Region`、`RegionDetectionPassed`、`DownloadMissingResources` 等红线字段。

---

## 17. 第九轮：名单口径与译名修订（2026-12-05）

用户提供 `效果演示\可育成马娘及卫星马娘名单.md`（日服截至 2026-12-03）作为收录范围与中文译名的权威依据，并明确 1139 カジノドライヴ（赌城大道，常用译名「娱乐场」）属 NPC 马娘而非卫星马娘。本轮据此修订 §16 的口径，不扩展其它功能范围。

### 17.1 收录范围

名单共 145 位，与本机 `chara_data.id ∈ [1000,2000)` 的 146 位逐项比对后，差集恰好只有 1139；名单的「卫星马娘（9名）」分组也恰好等于按 `card_data` 推导的 10 位无育成卡角色减去 1139。因此以名单为唯一收录判据，`card_data` 降级为交叉核对手段：

| 项 | 修订前 | 修订后 |
| --- | --- | --- |
| 目录总数 | 146 | 145 |
| 可育成 | 136 | 136 |
| 卫星马娘 | 10 | 9 |
| 无 Q 版模型、桌宠模式降级 | 8 | 7 |
| 1139 カジノドライヴ | 卫星马娘（误判） | NPC 马娘，不收录 |

`chara_data.chara_category` 与 `card_data` 都无法单独判定 1139 的 NPC 属性，故收录范围不再由数据表推导。启动时若 `CharaId` 不在名单内，自动回退到 1001 并重置服装；目录异常退化分支同样取名单的译名与分类。`PetCharaCatalog.VerifyKindConsistency` 会在名单分组与 `card_data` 不一致时输出警告，但不改变名单口径（本次核对无告警）。

### 17.2 译名规则

| 规则 | 实现 |
| --- | --- |
| 展示与查询统一使用主流译名 | 名单括号中第一个译名，写入 `PetCharaNames.Cn`，用于目录行、聊天标题、面板标题、Toast 与配置 `CharacterName` |
| 其它译名仅作辅助查询 | 名单括号中的其余译名写入 `PetCharaInfo.Aliases`，只参与 `Matches()` 关键词匹配，不出现在任何显示文本 |
| 日文原名 | 取 `chara_data.charaname`（`text_data(id=6)`），作为目录行副标题与搜索关键词 |
| 内置中文名表 | `Gallop.Localize.CN` 不再作为目录角色名来源；若配置残留旧译名，启动时校正并落盘 |

相对内置中文名表共修订 20 处译名（其中 5 处此前无内置译名），13 位角色带辅助查询别名；逐项对照见 `verification\chara_names_diff.txt`。名单中 1126 写作「サクラチトせオー」，数据表与展示采用「サクラチトセオー」。

### 17.3 改动文件

| 文件 | 改动 |
| --- | --- |
| `Assets\DesktopPet\PetCharaNames.cs` | 新增。按 `chara_data.id` 固化 145 位名单：主流译名、辅助别名、日文原名、可育成/卫星分组；`ExcludedNpcId = 1139`。程序集内静态表，运行时不读取外部文件 |
| `Assets\DesktopPet\PetCharaCatalog.cs` | 构建时以名单白名单过滤；译名、别名与分组取名单；`card_data` 改为交叉核对；诊断导出增加来源、名单规模与别名 |
| `Assets\DesktopPet\PetRuntime.cs` | 启动时校正非名单 `CharaId` 与残留旧译名；目录异常退化分支沿用名单译名与分类 |
| `Assets\DesktopPet\PetUI.cs` | 搜索框提示改为「搜索译名 / 别名 / 日文名 / ID」 |
| `pet_config.json` | 保留已记录的 12 位角色服装记忆，移除 1139 的历史记录 |

`Version2.unity`、`EditorBuildSettings.asset`、`Config.json`、现有 UmaViewer 源码与游戏数据目录均未改动。

### 17.4 验证

| 项 | 结果 |
| --- | --- |
| Unity `-batchmode` 编译 | 0 个 `error CS`，日志 `verification\roster_compile.log` |
| 运行时目录盘点 | `TOTAL=145 / PLAYABLE=136 / SATELLITE=9 / HAS_MINI=138`，`ROSTER=145`、`EXCLUDED_NPC_IN_RANGE=1139`、`EXCLUDED_NPC=29`、`EXCLUDED_MOB=1113`，无名单与 `card_data` 不一致告警；日志 `verification\roster_catalog_run.log` |
| 译名核对 | `verification\chara_names_diff.txt`：20 处译名修订、13 位辅助别名、1 处名单日文名笔误 |
| Win64 构建 | 日志 `verification\roster_build.log` |

**需 GUI 实机确认**：以别名搜索是否可命中对应马娘且目录行仍显示主流译名；切换 1003 东海帝王、1045 超级小海湾等修订过译名的角色后，聊天标题与 Toast 是否为名单译名。

---

## 18. 第十轮：切换模型列表滚轮灵敏度（2026-12-05）

切换模型面板的 `ScrollRect` 由 `PetUI.BuildCharaPanel()` 运行时 `AddComponent` 创建，`scrollSensitivity` 保持 Unity 默认值 1，约合 1 像素／滚轮格；而列表行高 54px、145 行内容近 7800px，滚轮几乎无法浏览，只能靠拖拽。

| 项 | 修订前 | 修订后 |
| --- | --- | --- |
| `scrollSensitivity` | 默认 1（约 1px/格） | 取 `CharaScrollSensitivity`，默认 54（一格约一行） |
| `inertia` | 默认 true | false（每格位移固定、可预测，拖拽仍可用） |

新增 `PetConfigData.CharaScrollSensitivity` 与 `pet_config.json` 同名项，改 exe 同目录配置后重启生效，无需重建：调大更快（108 约两行／格），调小更慢（27 约半行／格），下限 1。聊天面板的滚动视图不在本次范围内。

改动文件：`PetConfig.cs`、`PetUI.cs`、`pet_config.json`。编译 0 个 `error CS`、Win64 构建 Success，日志 `verification\{scroll_compile.log, scroll_build.log}`。

**需 GUI 实机确认**：滚轮逐格浏览 145 行的手感；若仍偏慢或偏快，直接改 `CharaScrollSensitivity` 数字微调。

---

## 19. 第十四轮：滚动视图射线接收面与设置页灵敏度（2026-12-05）

实机反馈：进入设置子页面后滚轮不灵、无法上下拖动查看。

根因与射线命中有关，不是 `scrollSensitivity` 数值问题。`PetTheme.Node` 只创建 `RectTransform`；聊天面板、设置子页面、切换模型面板三处 `ScrollRect` 的容器与 viewport 均无 `Graphic`（`RectMask2D` 不是射线目标），而设置面板背景与切换模型面板背景是 `raycastTarget=true`。因此鼠标落在空白区域、段落标题或描述文字上时，滚轮与拖拽事件被背景接收，不会冒泡到 `ScrollRect`；只有落在输入框或按钮上时才生效，表现为「不灵敏且拖不动」。设置页内容约 3500px、窗口可视约 620px，空白区域占比更大，症状最明显。

| 修订 | 内容 |
| --- | --- |
| 射线面 | 新增 `PetTheme.ScrollHitArea`，给三处 `ScrollRect` 所在容器补一层全透明 `Image`（`raycastTarget=true`）；层级高于面板背景、低于 viewport 子控件，不改变视觉与点击语义 |
| 设置页灵敏度 | 由固定 `48f` 改为取 `SettingsScrollSensitivity`，默认 `120f`；内容约 3500px、可视约 620px，一格约 120px，约 24 格到底 |
| 配置 | `PetConfigData.SettingsScrollSensitivity` 与两份 `pet_config.json` 同名项，改 exe 同目录配置后重启生效 |

多行人设输入框仍按 Unity `InputField` 行为优先用于文本选择与光标定位，拖动浏览可在其余区域进行。

改动文件：`PetTheme.cs`、`PetUI.cs`、`PetConfig.cs`、`pet_config.json`。编译 0 个 `error CS`、Win64 构建 Success，日志 `verification\{settings_scroll_compile.log, settings_scroll_build.log}`。

**需 GUI 实机确认**：设置页空白区域滚轮与拖拽、多行文本区域的交互边界；若仍偏慢，调大 `SettingsScrollSensitivity`。

后续输入框内部滚动、查看器等比缩放与资源库见 `7_2_scroll_scale_library_implementation.md`。

---

## 20. 第十八轮：对话 token 显示、菜单让位、自主走动（2026-12-09）

本轮处理三条实机反馈：每句对话下显示 token 消耗；桌宠下已打开聊天面板时再开右键菜单会重叠；让马娘在桌宠模式自主走动 / 跑动。

### 20.1 每句对话下显示 token 消耗

服务端原本已从 OpenAI 兼容响应取到 `usage`，只用于 `token_stack` 的 8192 窗口裁剪，没有回传给客户端。

| 层 | 修订 |
| --- | --- |
| `server/llm.py` | 新增 `_num()` / `_usage()`；`_emotion` / `_translate` 改为返回 `(文本, usage)`；`_handle` 把主对话、情绪回退、翻译三路 usage 汇总为 `PromptTokens / CompletionTokens / Tokens`，并在进程内累计 `SessionTokens`；`token_stack` 仍只按主对话 usage 裁剪 |
| `/v1/chat` 响应 | 新增 `Tokens`、`PromptTokens`、`CompletionTokens`、`SessionTokens` 四个整数；契约其它字段不变，旧客户端忽略即可 |
| `PetChatService.cs` | `ChatReply` 增加同名字段；`RemoteChatService` 无需改动，仍由 `JsonUtility` 整体反序列化 |
| `PetUI.cs` | `FormatTokens` 紧凑格式：`842` / `1.2K` / `443K` / `1.3M`；`AppendMessage(bool, string, string tokenLabel = "")` 返回行 id，气泡下增加 12px 灰色小字；`SetRowTokens(id, label)` 在回复到达后回填该轮用户句 |

展示口径（2026-12-12 修订）：用户句不再显示 token；只在 LLM 回复句下方显示 12px 小字「本轮 1.3K」，数值为服务端 `Tokens`，即该轮主对话（+ 情绪回退 / 翻译，若有）输入与输出 usage 之和。不再展示「输入 / 输出 / 累计」三段。本地桩 / 请求失败 / 未升级的服务端返回 `Tokens=0` 时不显示小字。桌宠与查看器共用同一套消息行逻辑。`PetUI.SetRowTokens(id, label)` 保留为可复用 API，当前流程已不再调用，用户句因此不会回填 token。

历史口径（2026-12-09 首版，已废弃）：用户句「输入 1.1K」，回复句「输出 0.2K · 本轮 1.3K · 累计 443K」。

### 20.2 右键菜单先收起聊天面板

成因：菜单与聊天面板都按 `SetOverlayRect` 贴在同一块 UI 区左上角，`CurrentOverlay` 又优先返回 Chat，窗口保持对话面板的大尺寸，菜单于是压在面板上（实机截图）。

| 修订 | 内容 |
| --- | --- |
| `PetUI.ShowMenu` | 桌宠模式下若 `_chatOpen` 为真，先 `CloseChat()`，再显示菜单；消息行只被隐藏、未销毁，`_rows` 历史完整保留 |
| `PetUI.HideMenu(bool restoreChat = false)` | 点空白 / 失焦 / 屏幕感知开关这类纯关闭传 `true`，把让位的面板恢复；菜单项「切换到查看器 / 切换模型 / 关闭」调用默认 `false`，避免跳转后聊天面板压住目标界面 |
| `PetRuntime` | 三处菜单自动收起（Update 失焦兜底、左键空白处、`OnApplicationFocus`）改为 `HideMenu(true)` |

`CurrentOverlay` 随之从 Chat 变为 Menu，`ApplyOverlay` 把窗口收成菜单尺寸，角色屏幕位置不变（仍以 `_collapsedPos` 为基准）。

### 20.3 桌宠自主走动 / 跑动

资源口径：走跑动作取自 `verification\performance_catalog_dump.txt` 中已核对的 `NORMAL_TYPE00` / `MINI_TYPE00` 循环 clip，均有 normal / mini 两套，未引入新资源或场景改动。

| 项 | 实现 |
| --- | --- |
| 动作 | `PetModelPerformance.PlayHold(动作, Q版动作, 秒数)` 复用 `LoadMotion` 链路；`RestoreIdle()` 立即回当前角色的 `idle01_loop`；新增 `StopMotionRestore()` 只取消动作复位、不打断表情复位协程 |
| 调度 | `PetRuntime.WanderLoop/WanderOnce`：间隔 20–45s，跑步概率 0.35，随机选一条走 / 跑 clip，按 55px/s（走）或 130px/s（跑）在屏幕内平移 ≤360px，结束后回 idle |
| 位移 | 走 / 跑 clip 自带位移曲线；走动期间把 `Animator.applyRootMotion` 置 false，让模型原地踏步，由 `UWC.windowPosition` 承担桌面位移；`_collapsedPos` 每帧同步，保证随后呼出覆盖层时角色仍在原屏幕位置 |
| 让位 | `CanWander()` 要求桌宠模式、模型已加载、窗口句柄就绪、无聊天 / 菜单 / 主动气泡、用户未在拖拽；主动气泡循环也避开 `_wanderActive` |
| 配置 | `pet_config.json` 新增 `WanderEnabled`、`WanderMoveWindow`（false 时只播动作不移动窗口）、`WanderIntervalMin/Max`、`WanderRunChance`、`WanderWalkSpeed/RunSpeed`、`WanderMaxDistance`、`WanderScreenMargin` 与四组动作键；改配置后重启生效 |

改动文件：`server\llm.py`、`Assets\DesktopPet\{PetChatService,PetUI,PetRuntime,PetModelPerformance,PetConfig}.cs`、`pet_config.json`。验证：Unity 批处理编译 0 个 `error CS`、Win64 构建 Success，日志 `verification\{token_wander_compile.log, token_wander_build.log}`；服务端以本地 mock 校验 usage 汇总（主对话 1500 + 情绪回退 12 = 1512，累计随轮次递增）。**服务端代码变更后必须重跑 `scripts\build_server.py` 替换 `server\server.exe`**，仅更新 `_internal` 数据不生效。

**需 GUI 实机确认**：① 小字在两条消息下的对齐与紧凑计数；② 聊天中右键 → 面板收起且菜单不重叠，点空白后面板恢复；③ 桌宠空闲时走跑动作与窗口平移是否同步、结束是否回 idle、拖拽与呼出聊天 / 菜单时是否立即停止。

---

## 21. 走动 / 跑动时改为侧面朝向（实机反馈，2026-12-09）

实机反馈：第十八轮走动时模型仍是正面踏步，与「走动应看到侧面、正常站立应看到正面」的预期不符。参考截图为 Q 版角色脸朝画面右侧的纯侧面（正面截图为双眼正脸）。

### 21.1 朝向映射

沿用查看器 `PetViewerInteraction` 已验证的根节点旋转方案：相机 `rotation=(0,180,0)`、朝 -Z 看，屏幕右方向对应世界 -X；模型 yaw=0 时正面朝相机。

| 移动方向 | yaw | 屏幕观感 |
| --- | --- | --- |
| 窗口 x 增大（向右走） | `-WanderSideYaw`（默认 -90°） | 脸朝屏幕右，纯侧面 |
| 窗口 x 减小（向左走） | `+WanderSideYaw`（默认 +90°） | 脸朝屏幕左，纯侧面 |
| 走动结束 / 被打断 / 切模式 | 恢复进入走动前保存的 rotation（桌宠为 identity） | 正面 |

### 21.2 实现要点

| 项 | 内容 |
| --- | --- |
| `PetRuntime.SetWanderYaw(active, yaw, container)` | 走动前保存 `container.transform.rotation` 并设为 `Quaternion.Euler(0, yaw, 0)`；结束恢复原值。旋转施加在模型根节点，与查看器拖拽旋转同一对象 |
| `PetRuntime.LateUpdate` | `UmaAnimator` 由 `UmaContainerCharacter.Init` 挂在模型根节点上，动画求值在 Update 之后可能写回根节点 rotation；走动期间在 LateUpdate 每帧重压一次侧面朝向，防止被动作曲线覆盖 |
| 生命周期 | `WanderOnce` 开始 → 设侧面；正常结束、被聊天 / 菜单 / 拖拽打断、`StopWanderLoop`（切模式 / 重新加载）→ 全部恢复正面。`_wanderActive` 先置 false 再恢复，避免同帧 LateUpdate 又压回侧面 |
| 配置 | `pet_config.json` 新增 `WanderSideYaw`（默认 90，设 0 即保持正面）、`WanderYawInvert`（实机若发现朝向与移动方向相反改 true） |

走动期间同时保留第十八轮的 `applyRootMotion=false`：模型原地做侧面走 / 跑循环，位移由 `UWC.windowPosition` 承担，不会因 clip 自带位移曲线出画。

改动文件：`Assets\DesktopPet\{PetRuntime,PetConfig}.cs`、`pet_config.json`。Unity 批处理编译 0 个 `error CS`、Win64 构建 Success，日志 `verification\{side_yaw_compile.log, side_yaw_build.log}`。

**需 GUI 实机确认**：向右 / 向左走时侧脸是否朝向对应方向、走动结束是否立即回正面、切换模型或呼出面板时是否残留侧面；若方向反了把 `WanderYawInvert` 改 true，若想保留一点正脸把 `WanderSideYaw` 调小（如 70）。

---

## 22. 右键菜单改版与散步模式开关（实机反馈，2026-12-09）

实机反馈：原菜单四项居中排列，开关状态以「屏幕感知：开 / 关」文字表示。参考样式为细圆角边框、文字统一左对齐、开关项仅用一枚小图标表示状态；本轮按此改版，并新增「散步模式」开关。

### 22.1 版式、文案与状态指示

| 项 | 改版前 | 改版后 |
| --- | --- | --- |
| 外框 | 2px 内衬、16px 圆角 | 1px 内衬、6px 圆角（`PetTheme.RoundedSmall`） |
| 文字对齐 | 居中，起点随字数变化 | 统一左对齐，左内边距 58px，字号 20 |
| 首项文案 | 切换到查看器 / 切换到桌宠 | 查看器 / 桌宠 |
| 开关项文案 | 屏幕感知：开 / 屏幕感知：关 | 屏幕感知、散步模式，不附加状态文字 |
| 状态指示 | 文字 | 虹之蹄铁小图标：开＝彩色不透明，关＝同图淡出（alpha 0.20） |
| 分组 | 无 | 「关闭」前加 1px 浅灰分隔线 |
| 菜单高度 | 230 | 282（`PetUI.MenuContentHeight`）；`PetUI.MenuHeight` 取 `max(配置值, 282)` 兼容旧 `pet_config.json` |

菜单项自上而下：查看器（查看器模式下为桌宠）→ 切换模型 → 散步模式 → 屏幕感知 → 分隔线 → 关闭。开关图标占位 x=20~46、26×26，位于文字左侧。所有菜单项沿用 `PetTheme.Button` 的点击与悬停反馈，仅将按钮底板改为无 sprite 的纯色矩形，避免圆角高亮块。

图标资源：`效果演示\马蹄铁贴图\虹之蹄铁.png`（256×256、RGBA、透明背景）复制到 `Assets\DesktopPet\Resources\horseshoe_rainbow.png`，按 Sprite 导入（不压缩、sRGB、`alphaIsTransparency=1`、`isReadable=1`）。`PetTheme.MenuToggleIcon` 以 `Resources.Load<Sprite>` 读取；若导入设置丢失，依次回退 `Texture2D → Sprite.Create`、程序化圆点占位（染 `Accent` 青绿），保证开关状态始终可见。

### 22.2 散步模式开关

| 项 | 内容 |
| --- | --- |
| 状态存储 | 沿用 `WanderEnabled`（默认 true），`PetUI.ToggleWander` 写入 `pet_config.json`，未新增配置字段 |
| 事件链 | `PetUI.OnToggleWander(bool)` → `PetRuntime.SetWanderEnabled`，`SetupUI` 中绑定 |
| 开启 | `StartWanderLoop()` 重启协程，按 `WanderIntervalMin~Max`（20–45s）间隔播放走 / 跑循环 |
| 关闭 | `StopWanderLoop()` 中止协程（含正在进行的那一段），恢复 idle、正面朝向与 `applyRootMotion`；`CanWander()` 同时返回 false，形成双重禁止 |
| 模式切换 | 关闭状态下切到查看器再切回桌宠不会恢复走动；`StartWanderLoop` 仍以 `_cfg.WanderEnabled` 为准 |

菜单呼出时 `ShowMenu` 调用 `RefreshMenuToggles` 回填两个图标状态；点击开关属纯关闭，沿用 `HideMenu(true)` 恢复此前让位的对话面板。设置页的「屏幕感知：开（点击关闭）」按钮保持文字状态不变，菜单侧不再显示 `: 开 / 关`。

### 22.3 改动文件与验证

| 文件 | 改动 |
| --- | --- |
| `Assets\DesktopPet\PetUI.cs` | 菜单重排、左对齐、细圆角、分隔线、开关图标、`OnToggleWander` 事件、`MenuHeight` 静态方法 |
| `Assets\DesktopPet\PetTheme.cs` | `RoundedSmall` 小圆角底板、`MenuToggleIcon` 资源加载与回退、`MenuSeparator` 配色 |
| `Assets\DesktopPet\PetRuntime.cs` | 绑定 `OnToggleWander`、新增 `SetWanderEnabled`，菜单覆盖层高度改用 `PetUI.MenuHeight` |
| `Assets\DesktopPet\PetConfig.cs` / `pet_config.json`（工程根与发布目录） | `MenuOverlayHeight` 230 → 282 |
| `Assets\DesktopPet\Resources\horseshoe_rainbow.png(.meta)` / `Resources.meta` | 新增开关图标与 Sprite 导入设置 |

验证：Unity 批处理编译 0 个 `error CS`、Win64 构建 Success，日志 `verification\{menu_restyle_compile.log, menu_restyle_build.log}`。

**需 GUI 实机确认**：菜单是否完整显示六行内容（含分隔线）、彩虹马蹄铁是否清晰、开 / 关两态是否易辨、散步模式关闭时马娘是否立即停止并回正面、菜单扩窗后角色位置是否保持。

---

## 23. 第二十一轮：覆盖层扩窗跳变修复（BUG-001，2026-12-12）

用户在桌宠下右键呼出菜单、左键呼出对话面板、模型主动气泡弹出时观察到「位置以及动作突变」，即 BUG-001（§12），本次按用户要求修复。

### 23.1 根因确认

四次历史尝试（位置补偿、相机比例、角色平移、折叠位反推）针对的都是**稳态**，且数值校验正确——稳态下角色屏幕位置确实不变。真正的跳变来自**过渡帧**：

1. `SetWindowPos` 改尺寸当帧起，窗口矩形立即变为新尺寸（如 784×248），但 Unity 后缓冲仍是旧尺寸（160×200），重建需要 1–3 帧；
2. 期间 DWM 把旧一帧**拉伸铺满**新窗口矩形——旧帧里居中的角色被横向拉宽 4–5 倍、瞬时出现在新窗口中心（对用户即「角色跳到别处 + 动作变形」）；
3. 首帧新渲染到达后角色又画回正确位置，形成「闪跳」；缩窗方向同理，旧帧被挤压。

结论：只要窗口在角色可见期间改尺寸，拉伸过渡帧不可避免；修复思路是把这几帧**遮住**，而不是让数学更准。

### 23.2 实现（`PetRuntime.cs`）

| 环节 | 说明 |
| --- | --- |
| 入口 | `ApplyOverlay` 中两处 `_uwc.windowSize` / `windowPosition` 直改改为 `SetPetWindowMasked(size, pos)`；尺寸未变（纯移动）时直接移动、不启动过渡——移动不产生拉伸 |
| 当帧遮罩 | 协程首段同步执行：整窗 `_uwc.alphaValue = 0`（仅 Alpha 透明模式；ColorKey 模式下 LWA_ALPHA 会顶掉颜色键透明，跳过淡入淡出）+ `SetCharacterRenderersHidden(true)` 临时关闭角色渲染器（只记录并恢复本类关闭的那些，不碰模型里原本禁用的部件）→ 再同步 `SetWindowSize` / `SetWindowPosition`（与旧实现同帧、同顺序，拖拽 / 走动语义不变） |
| 等待收敛 | 等 `Screen.width/height` 跟上新尺寸（最长 0.5s / 45 帧超时兜底，绝不卡在隐藏态）；随后隐藏状态再渲一帧，保证恢复显示时的首帧即目标布局 |
| 恢复 | 恢复角色渲染 → 整窗 alpha 按 0.12s 淡入 → 强制置 1；过渡帧写入 `pet_runtime.log`（`Overlay window: ...`）便于实机定位 |
| 打断与收尾 | 新过渡开始前先 `SetCharacterRenderersHidden(false)` 清干净旧状态；`SwitchMode` 入口调用 `ForceOverlayWindowCleanup()`，模式切换直接重设窗口尺寸前先终止协程、恢复渲染与 alpha，避免残留隐藏态 |
| 兜底关系 | alpha 淡入淡出与渲染器关闭互为备份：整窗 alpha 若在个别机器不生效，角色渲染关闭也保证被拉伸的旧帧基本透明（桌宠窗口除角色与面板外全透明）；两者全失效时退化为旧版观感，功能不受影响 |

走动（`CanWander`）、拖拽、气泡 / 菜单 / 面板布局逻辑均未改动；覆盖层开合仅多出约 0.12s 的整窗淡入。

### 23.3 改动文件与验证

| 文件 | 改动 |
| --- | --- |
| `Assets\DesktopPet\PetRuntime.cs` | 新增字段 `_overlayWindowCo` / `_transitionHiddenRenderers`；新增 `SetPetWindowMasked` / `OverlayWindowRoutine` / `SetCharacterRenderersHidden` / `ForceOverlayWindowCleanup`；`ApplyOverlay` 两处窗口直改走遮罩；`SwitchMode` 入口收尾过渡 |

验证：Unity 批处理编译 0 个 `error CS`，日志 `verification\overlay_transition_compile.log`；Win64 构建 `verification\overlay_transition_build.log`。

**需 GUI 实机确认**：气泡 / 菜单 / 对话面板呼出与收起时不再出现角色跳变或拉伸；过渡表现为极短的淡入（约 0.1s）；ColorKey 模式（如有使用）角色不再拉伸但无淡入效果；快速连续呼出 / 收起（如气泡弹出瞬间右键菜单）不残留黑屏或角色消失。

### 23.4 第二次修订：相机高度随扩窗比例抬高（持续性下移与俯视变形，同日实机反馈）

第一版过渡遮罩上线后用户复测：以 IDE 代码行号为统一参照，左键呼出对话面板后角色脚底从 ~1504/1505 行下移到 ~1509/1510 行（约 5–6 行 ≈ 180px），且姿势呈「低头/身体前倾」；大小与水平位置不变。`pet_runtime.log`（21:21:14 `Overlay window: 160x200 -> 844x608, pos=(160, 774)`）证明窗口补偿数值自洽、过渡 `fade=True` 正常执行、开面板前后无任何 `Performance motion` 记录——动画没变，**是相机变了**。

定位：`ApplyCharacterLayout` 在扩窗态把相机 y 与 z 一起乘 `ratio`。z 缩放保证像素大小正确；但 y 把相机从 `petY`（0.55）抬到 `petY·ratio`（chat 约 1.67m）而角色世界高度不变、旋转仍为水平，于是：

- 角色在窗口内落到中心以下 `petY·(ratio−1)·pxPerWorld = 0.55×2.04×161.6 ≈ 181px`（pxPerWorld = `H0/(2·petZ·tan(FOV/2))` 与角色实际高度无关），与实测下移量吻合；
- 相机高于角色头顶约 0.5m 仍水平朝向 → 俯视透视 → 「低头/前倾」的观感（即用户报告的「动作突变」）；
- 窗口位置补偿 `Y1 = Y0+H0/2−H1/2` 假设角色在窗口垂直正中——2026-12-04 的数值校验只验证了这套窗口数学，从未验证相机真的把角色摆在窗口正中。

修复（一行核心改动）：扩窗时相机 y 保持 `petY` 不缩放、只缩放 z。此时两态的相机高度与朝向完全一致，角色窗口内偏移逐像素相同，补偿公式对任意模型高度精确成立（偏移项 ` (h_c−petY)·pxPerWorld` 在两态间相消）；取景角度不变，俯视变形随之消失。菜单（ratio 1.65）、气泡（1.24）的同类下移一并修复。

> 教训：BUG-001 历史上四次「已尝试但未奏效」全部针对稳态窗口数学，而真正的稳态 bug 藏在「补偿公式假设相机把角色摆在窗口正中」这一从未被验证的前提里。验证扩窗正确性的金标准只有一个：**以桌面背景为参照（行号/图标），角色开合覆盖层前后屏幕位置与透视逐像素不变**。

---

## 24. 第二十二轮：开机启动、最小化到系统托盘（2026-12-13）

需求：桌宠右键菜单新增「开机启动」（用彩蹄铁表示开 / 关）与「最小化」；最小化后程序与 3D 模型都藏到系统托盘；托盘左键直接唤出桌宠、右键呼出菜单栏。

### 24.1 菜单版式（282 → 384）

`PetUI.MenuContentHeight` 改为 384，`MenuRowY(i) = -(6 + 52·i)`（行高 48、行距 52）；七行顺序：

| 行 | 文案 | 图标 | 动作 |
| --- | --- | --- | --- |
| 0 | 查看器 / 桌宠 | — | 切模式 |
| 1 | 切换模型 | — | 开面板 |
| 2 | 散步模式 | 蹄铁 | 开关 `WanderEnabled` |
| 3 | 屏幕感知 | 蹄铁 | 开关 `PerceptionEnabled` |
| 4 | **开机启动** | **蹄铁** | 开关 HKCU Run 项 |
| 5 | **最小化** | — | 隐藏到托盘 |
| 分隔线 `-318` | | | |
| 6 | 关闭 | — | 退出 |

分隔线位于 `MenuRowY(6) = -318`，「关闭」在 `-326`，底部留 10px，总高 384。`MenuHeight(cfg) = max(MenuOverlayHeight, 384)` 兼容旧配置；`pet_config.json` 的 `MenuOverlayHeight` 同步改为 384。开机启动与最小化两行在查看器模式下 `SetActive(false)`（`ShowMenu` 依据 `petMode`），符合「桌宠模式下」的口径。

### 24.2 开机启动

`PetAutoStart.cs`：advapi32 的 `RegOpenKeyExW` / `RegQueryValueExW` / `RegSetValueExW` / `RegDeleteValueW` 直接读写 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 下的字符串值 `UmaDesktopPet`，内容为带引号的当前 exe 绝对路径（`Process.GetCurrentProcess().MainModule.FileName`）。选 P/Invoke 而非 `Microsoft.Win32.Registry` 是为了不依赖脚本运行时的 API 兼容级别；HKCU 无需管理员权限，也不写任何游戏资源目录。

- **状态权威是注册表**：`IsEnabled()` 每次菜单弹出（`RefreshMenuToggles`）回读，只要该值存在且非空就算开启，允许 exe 被搬到别的路径；开时重新写入当前路径。
- `pet_config.json` 新增 `AutoStartEnabled`，只是启动时由 `PetRuntime.Start` 同步的镜像，菜单显示不依赖它；`OnToggleAutoStart` 事件负责把状态写回配置。
- 菜单点击走 `ToggleAutoStart`：写/删 → 回读 → 刷蹄铁明暗 → Toast（含「开机启动设置失败」分支）。开＝彩色不透明，关＝alpha 0.20，与散步 / 屏幕感知一致，不附文字状态。
- 编辑器内一律只读返回 false，不改真实注册表。

### 24.3 托盘与最小化

`PetTrayIcon.cs`：后台 `Thread` 上注册窗口类并 `CreateWindowEx` 一个**不带 WS_VISIBLE 的顶层消息窗口**（能收广播消息、不进任务栏），跑 `GetMessage` 循环；`Shell_NotifyIconW(NIM_ADD)` 挂图标，`uCallbackMessage = WM_APP+1`。这样完全不改动 Unity 主窗口过程，也不与 UWC 抢窗口句柄。

- 初版用 `Resources/horseshoe_rainbow.png` 生成 32×32 的 HICON。2026-12-17 起改用 exe 内嵌应用图标，见 §27。
- `MSG` 结构补齐末尾 `lPrivate` 字段，避免 x64 下 `GetMessage` 写越界；`WNDCLASSEX` / `NOTIFYICONDATA` 的 `cbSize` 一律用 `Marshal.SizeOf` 计算。
- 回调分发：`WM_APP+1` 的 `lParam` 低字为 `WM_LBUTTONUP` / `WM_LBUTTONDBLCLK` → `ShowPet`，`WM_RBUTTONUP` → `Menu`；另处理 `WM_CONTEXTMENU` 兼容新版 shell；`WM_TASKBARCREATED` 重新挂图标；`WM_APP+2` 为退出消息（`NIM_DELETE` + `PostQuitMessage`）。
- 事件只进加锁 `Queue<PetTrayAction>`，由 `PetRuntime.Update` 开头消费并调用 Unity API，托盘线程绝不碰 Unity 对象。

`PetRuntime`：

| 路径 | 处理 |
| --- | --- |
| `MinimizeToTray` | `ForceOverlayWindowCleanup` → `HideMenu/HideBubble` + `_ui.Suspended=true` → 清拖拽状态 → 停气泡 / 散步循环 → `SaveWindowPosition` → 关 `Camera.main`（3D 模型不再渲染）→ `ShowWindow(SW_HIDE)` |
| `Update`（隐藏期） | 消费托盘事件后提前返回；每帧 `SetMainWindowVisible(false)` 兜底，抑制一切窗口 / 覆盖层 / 输入处理 |
| `OnTrayAction(ShowPet)` | 恢复相机、收尾过渡、把窗口改回折叠尺寸并放回 `_collapsedPos`、`ApplyCharacterLayout()`、`SetOverlayRect(0…)`、再 `SW_SHOW` + `SetForegroundWindow`、重启气泡 / 散步；若当前是查看器形态则 `SwitchMode(Pet)` |
| `OnTrayAction(Menu)` | 同上恢复窗口，再 `ShowTrayMenu()`：`_ui.ShowMenu(...)` + 1.2s 失焦宽限（`_trayMenuGraceUntil`），避免 `SetForegroundWindow` 后 `isFocused` 未跟上导致菜单被自动收起 |
| 退出 | `Quit()` 与 `OnApplicationQuit()` 都调用 `PetTrayIcon.Shutdown()`（幂等） |

`PetWindowStyle.cs` 增加主窗口句柄缓存：窗口被 `SW_HIDE` 后 `Process.MainWindowHandle` 会变成 `Zero`，必须在 `InitTrayIcon` 里先 `CacheMainWindow()`；`SetResizable` 也改用缓存句柄。新增 `SetMainWindowVisible(bool)` 与 `IsMainWindowVisible()`。

### 24.4 改动文件与验证

| 文件 | 改动 |
| --- | --- |
| `Assets\DesktopPet\PetUI.cs` | 新事件 `OnToggleAutoStart` / `OnRequestMinimize`、`_menuAutoStartIcon` 与两行 GameObject；菜单常量与 `MenuRowY`、`MenuSeparator(parent,y)`；`RefreshMenuToggles` 回读注册表；`ToggleAutoStart`；`BuildMenu` 重排；`ShowMenu` 按模式显隐两行；`Suspended` 与 `Update` 分辨率守卫 |
| `Assets\DesktopPet\PetRuntime.cs` | 托盘状态字段；`InitTrayIcon`；`_ui` 事件接线；`MinimizeToTray` / `OnTrayAction` / `ShowTrayMenu`；`Update` 消费队列 + 隐藏期提前返回 + 失焦宽限；`Quit` / `OnApplicationQuit` 收尾托盘 |
| `Assets\DesktopPet\PetAutoStart.cs` | 新增：HKCU Run 项读写 |
| `Assets\DesktopPet\PetTrayIcon.cs` | 新增：托盘消息线程、HICON、事件队列 |
| `Assets\DesktopPet\PetWindowStyle.cs` | 主窗口句柄缓存、显示 / 隐藏 |
| `Assets\DesktopPet\PetConfig.cs` | `MenuOverlayHeight=384`、新增 `AutoStartEnabled` |
| `pet_config.json`（工程根与构建产物） | `MenuOverlayHeight=384`、新增 `AutoStartEnabled=false` |

验证：Unity 批处理编译退出码 0、0 个 `error CS`（`verification\tray_autostart_compile.log`）；Win64 构建成功（`verification\tray_autostart_build.log`，`Assembly-CSharp.dll` 已更新）。

**需 GUI 实机确认**：菜单七行完整、蹄铁明暗与注册表一致且重启后保留；点「最小化」后窗口与 3D 模型消失、托盘保留应用图标；托盘左键直接恢复桌宠、右键恢复并弹出菜单（不被失焦逻辑立即收起）；开机启动开启后本机重新启动能自动拉起 exe；退出后托盘图标不残留。

### 24.5 BUG 修复：最小化后应用"凭空消失"（2026-12-13 晚）

**现象**：右键菜单点「最小化」后，桌面 / 任务栏 / 托盘都找不到应用，只剩任务管理器后台进程。

**根因**（运行日志直接定位）：`PetTrayIcon.cs` 把 `GetModuleHandle` 声明成了 `[DllImport("user32.dll")]`，但该函数只在 **kernel32.dll** 导出（已用导出表核实：user32 无此符号，kernel32 有 `GetModuleHandleW`）。托盘线程 `ThreadMain` 第一句 WNDCLASSEX 装配就要 `GetModuleHandle(null)`，P/Invoke 入口点解析失败当场抛异常（Unity Mono 下 message 为 `GetModuleHandle assembly:<unknown assembly> type:<unknown type> member:(null)` 格式的 ExecutionEngineException），线程 1ms 内退出、图标从未 `NIM_ADD`。于是「最小化」把主窗口 `SW_HIDE` 后，托盘侧没有任何唤回入口。

日志证据（`pet_runtime.log`，同日晚间两个构建对比）：

```
20:18:02 Tray: thread started, icon=horseshoe
20:18:02 Tray: thread GetModuleHandle assembly:<unknown assembly> ...
20:18:02 Tray: thread stopped          ← 坏构建：线程即崩
20:42:59 Tray: thread started, icon=horseshoe
20:42:59 Tray: icon added, hicon=4720659   ← 修复后：图标成功挂载
```

**修复**：

1. `PetTrayIcon.cs`：`GetModuleHandle` 改为 `[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]`（`RegisterClassEx` 的 hInstance 与 `ExtractIcon` 回退两处调用同时受益）。
2. `PetRuntime.MinimizeToTray`：防御性拒绝——若 `PetTrayIcon.IsRunning == false`（P/Invoke 失败、Explorer 崩溃后重挂失败等任何导致托盘不可用的场景），不再隐藏窗口，弹气泡「托盘图标不可用，暂时无法最小化」，保证用户永远有入口。
3. `PetTrayIcon.AddIcon` 补成功日志（`Tray: icon added`），此后实机验证可直接看日志判断图标是否挂上。

**验证**：Unity 批处理编译退出码 0、0 个 `error CS`；Win64 构建成功（`verification\tray_fix_build.log`）；实机启动 exe 15s 后日志出现 `Tray: icon added, hicon=4720659`，`FindWindow("UmaDesktopPetTrayWindowClass")` 返回有效句柄，托盘消息窗口确在。最小化/唤回的完整交互仍需用户 GUI 实机确认。

#### 24.5.1 连带回归：透明底丢失（同日晚，随上项修复引入后当即修复）

**现象**：kernel32 修复让托盘线程活了，但桌宠主窗口变成不透明（透明底不见）、`Window: handle ready` 日志消失、DIAG 的 `client=(180.00, 0.00)`（应为 `(160.00, 200.00)`）。

**根因**：LibUniWinC（UWC 的 native 层）定位操作目标窗口的方式是 `EnumWindows` 按 PID 取 **Z 序第一个本进程顶层窗口**（`AttachMyOwnerWindow`）。托盘线程用 `CreateWindowEx(parent=NULL)` 新建的隐藏消息窗口进入 Z 序顶端，且无 owner——UWC 枚举时**抓到了这个托盘窗口**当作操作目标：`GetClientSize` 返回托盘窗口尺寸（180×0），PetRuntime 的 `_windowApplied`（要求 `clientSize.y>0`）永不成立，`_uwc.isTransparent = true` 从未设置到主窗口，UWC 侧的透明设置也全部作用在错误窗口上。20:16 首版（托盘线程即崩、窗口从未创建）反而因此"没事"，纯属因祸得福；LibUniWinC 源码（GitHub kirurobo/UniWindowController `libuniwinc.cpp`）确认枚举回调逻辑：遇到有 `GW_OWNER` 的窗口会转而 attach 其 owner。

**修复**：`PetTrayIcon` 创建托盘窗口时把 `hWndParent` 设为 Unity 主窗口（对顶层窗口即 owner，句柄来自 `PetWindowStyle.MainWindow`，`Init` 时缓存）。此后无论枚举顺序是先遇到托盘窗口（→attach 其 owner=主窗口）还是先遇到主窗口（→直接 attach），都落回主窗口；托盘窗口仍是顶层窗口，`TaskbarCreated` 广播与 Shell_NotifyIcon 回调照常可收。owner 主窗口销毁时 Windows 自动销毁 owned 窗口，WndProc 已处理 `WM_DESTROY` 优雅退出。若 Init 时主窗口尚未就绪（`MainWindow` 为 Zero）会写告警日志 `Tray: owner window not resolved yet`。

**验证**：重建后实机启动，日志恢复 `Window: handle ready, size=(160.00, 200.00)` 与 `DIAG: client=(160.00, 200.00)`（即 UWC 的 `GetClientSize` 作用于主窗口，目标定位正确），同时 `Tray: window created, owner=722368` 与主窗口缓存句柄一致；`GetWindow(tray, GW_OWNER)` 实测返回主窗口。视觉上的透明效果请用户实机确认。构建日志 `verification\tray_owner_fix_build.log`。

## 25. 第二十三轮：桌宠免任务栏、托盘菜单贴图标弹出（2026-12-13 晚）

三项实机反馈的整改：

### 25.1 桌宠模式不占任务栏（任务 1）

`PetWindowStyle.SetShowInTaskbar(bool)`：加 / 清 `WS_EX_TOOLWINDOW`（工具窗口不进任务栏与 Alt+Tab），写入后 `SWP_FRAMECHANGED` 通知。`ApplyWindowForMode(pet)` 中调用：桌宠隐藏任务栏图标（系统托盘是唯一常驻入口），查看器（含全屏 `SetResolution` 重建后的默认样式）恢复。时序保障：`InitTrayIcon`（缓存 `MainWindowHandle`）先于 `ApplyWindowForMode` 执行——Tool 窗口不算 `Process.MainWindowHandle`，顺序颠倒会导致句柄解析失败。

### 25.2 托盘右键菜单贴托盘图标弹出（任务 2 / 3）

**旧行为**：托盘右键 → 先恢复桌宠折叠窗口再在**角色旁**弹菜单（未最小化时菜单也跑到了模型处）；最小化时右键则出现"小号模型 + 菜单不展开 / 菜单被裁切"（恢复折叠窗口与菜单扩窗两步过渡互相打架）。

**新行为（托盘菜单模式）**：

- `PetTrayIcon`：右键事件在 WndProc 里当场 `GetCursorPos` 抓鼠标屏幕坐标（此时鼠标正压在托盘图标上），随 `TrayEvent{action,x,y}` 入队；主线程 `TryDequeue(out action, out menuX, out menuY)`。
- `PetRuntime.ShowTrayMenuAt(cursorX, cursorY)`：窗口临时改为菜单尺寸（`MenuWidth + 2×margin` 宽、`MenuHeight + 2×margin` 高），右缘对齐图标右侧 12px、窗口顶在图标上方 6px（坐标从左上原点换算到 UWC 左下原点，主屏内钳制）；`SetPetWindowMasked(size, pos, showCharacterAfter:false)`——扩窗过渡照旧但**过渡后角色保持隐藏**（新增第三参，默认 true 不影响原调用点）；`SetOverlayRect` 让菜单 UI 贴窗口顶部（= 从图标处向下上方展开的托盘菜单习惯）；窗口临时置顶；`SetForegroundWindow` + 1.2s 失焦宽限。
- `Update` 每帧检测 `_trayMenuActive && !IsMenuOpen` → `EndTrayMenu()` 恢复：最小化来的回最小化（`MinimizeToTray`）；桌宠来的收窗回 `_collapsedPos` 折叠形态并恢复气泡 / 散步循环；查看器来的把窗口还原为查看器尺寸居中。菜单项自行转移状态时（最小化已隐藏 / 查看器已切换）不再重复恢复；菜单期间打开的面板（切换模型等）按 `CurrentOverlay` 直接重排避免"先收后开"抖动。
- 菜单打开时托盘左键 = 收菜单恢复原状态，再按常规唤出（从最小化菜单直接左键 → 一路恢复到桌宠显示）。

### 25.3 改动文件与验证

| 文件 | 改动 |
| --- | --- |
| `PetWindowStyle.cs` | `SetShowInTaskbar` / `IsShowInTaskbar`（WS_EX_TOOLWINDOW 开关） |
| `PetTrayIcon.cs` | `TrayEvent` 结构（action + 菜单坐标）；WndProc 右键当场 `GetCursorPos`；`EnqueueMenuAtCursor`；`TryDequeue` 双出参 |
| `PetRuntime.cs` | `ApplyWindowForMode` 调任务栏开关；`OnTrayAction` 重排（右键 → `ShowTrayMenuAt`）；`ShowTrayMenuAt` / `EndTrayMenu` / Update 检测；`SetPetWindowMasked` / `OverlayWindowRoutine` 增 `showCharacterAfter`；托盘菜单期间停气泡 / 散步循环、临时置顶 |

**验证**：编译 0 `error CS`（`verification\tray_menu_compile.log`）、Win64 构建成功（`verification\tray_menu_build.log`）。实机：主窗口 exstyle=0x88（TOPMOST|TOOLWINDOW，任务栏无图标）；模拟托盘右键（向托盘窗口 PostMessage）日志 `Tray: menu at cursor 1927,1035, win=268x432, pos=(1671,139)`（光标上方、右缘对齐）且窗口过渡正常；模拟托盘左键后 `Overlay window: 268x432 -> 160x200, pos=(1995,547)`（回到折叠位置）。视觉观感（菜单贴图标弹出、关闭后桌宠回位、任务栏不出现图标）请用户 GUI 实机确认。

## 26. 第二十四轮：系统代理开启后一键启动失效修复（BUG-002，2026-12-15）

### 26.1 现象与根因（2026-12-15 上午诊断）

开启 Windows 系统代理（127.0.0.1:7897，绕过列表含 `localhost;127.*;<local>`）后，双击发布版 `UmaDesktopPet.exe`「一键启动失效」：服务端看似没被拉起、对话不可用。诊断（`Builds/Win64/DesktopPet/pet_runtime.log`，当时代码未改）结论：

- 服务端进程**确实被 `Process.Start` 拉起**（`Server: launched ... server.exe`），但客户端所有到 `http://127.0.0.1:32679` 的 **UnityWebRequest 请求被代理劫持**，代理节点连不回本机端口，返回 `HTTP/1.1 502 Bad Gateway`（30+ 次 `Settings POST failed` / `Proactive pull failed`，最终 `Server: health check timed out`）。
- 因果链：Health 502 → 误判服务端未就绪并轮询超时；业务请求（对话/设置/角色同步/主动发言）同样 502；退出时 `Shutdown()` 把刚拉起的服务端杀掉 → 用户看到「服务端没被拉起」。
- 关键不对称：UnityWebRequest 遵守 WinINET 系统代理**却不遵守 ProxyOverride 的 localhost / 127.\* 绕过项**，且没有公开的按请求禁用代理的 API；而 `Shutdown()` 用的 .NET `HttpWebRequest` 遵守绕过（无 shutdown 失败日志）——问题精确落在 UnityWebRequest 的代理处理。

### 26.2 修复方案：本地回环请求统一走 HttpWebRequest + Proxy=null

新增 `PetLocalHttp` 统一封装，客户端到本地服务端的**全部** HTTP 请求不再使用 UnityWebRequest：

- `Assets\DesktopPet\PetLocalHttp.cs`（新增）：`Get` / `PostForm` / `PostJson` + `EncodeForm`（UTF-8 percent-encoding，与 WWWForm 等价）。内部 `HttpWebRequest` 且 **`Proxy = null` 强制直连**，`KeepAlive=false`、`AllowAutoRedirect=false`；阻塞请求放 `Task.Run` 线程池，协程每帧 `yield return null` 轮询完成状态，**完成回调仍在 Unity 主线程**，调用方无需考虑线程安全；超时语义沿用原值（Health 2s / GET 8s / POST 12s / Chat 由配置）。
- 四个 UnityWebRequest 调用点全部替换、对外签名不变（UI/调用方零改动）：
  - `PetServerProcess.Health` → `PetLocalHttp.Get`（健康检查不再被 502 骗到超时）；
  - `PetSettingsService.Get/PostJson` → 内部改转发 `PetLocalHttp`（日志前缀 `Settings GET/POST failed` 保持）；
  - `PetChatService.RemoteChatService.Routine` → `PetLocalHttp.PostForm`（WWWForm 改 `EncodeForm`）；
  - `PetRuntime.PullProactive` → `PetLocalHttp.Get`。
- `PetServerProcess.Shutdown` 的 `HttpWebRequest` 显式补 `Proxy = null`（原本靠系统绕过列表能工作，现在不依赖用户代理配置）。
- 约定：**所有到本地服务端的请求一律走 `PetLocalHttp`，禁止再引入 UnityWebRequest**（PetLocalHttp.cs 头注释已写明）。

### 26.3 改动文件与验证

| 文件 | 改动 |
| --- | --- |
| `PetLocalHttp.cs` | 新增：本地回环 HTTP 封装（HttpWebRequest + Proxy=null，线程池 + 协程轮询，主线程回调） |
| `PetSettingsService.cs` | `Get`/`PostJson` 内部改走 PetLocalHttp，签名与日志不变；删 UnityWebRequest using |
| `PetServerProcess.cs` | `Health` 改走 PetLocalHttp；`Shutdown` 补 `Proxy=null`；删 using |
| `PetChatService.cs` | `RemoteChatService.Routine` 改 `PostForm` + `EncodeForm`；删 using |
| `PetRuntime.cs` | `PullProactive` 改走 PetLocalHttp；删 `UnityEngine.Networking` using |

**验证**：编译 0 `error CS`、`Exiting batchmode successfully now!`（`verification\proxy_fix_compile.log`）；Win64 构建成功 `[DesktopPet] 构建完成`（`verification\proxy_fix_build.log`），产物 `Assembly-CSharp.dll` 时间戳已更新、内含 `PetLocalHttp`，`server\server.exe` 随包。待 GUI 实机确认：开系统代理状态下双击 exe，服务端正常拉起、对话可用。

## 27. 任务栏和托盘共用应用图标（2026-12-17 修订）

查看器任务栏、exe 和托盘统一使用原有的 Q 版东海帝皇。Unity 默认应用图标在 `ProjectSettings/ProjectSettings.asset` 中引用 `Assets/Resources/text2D/appUI.png`。右键菜单继续使用虹之蹄铁指示开关状态。

单桌宠和双桌宠都调用 `PetTrayIcon.Init(tooltip)`。托盘线程调用 `ExtractIconExW` 从当前 exe 第 0 组提取系统小图标。资源管理器重启时复用句柄，线程退出时释放。提取失败时使用共享的 `IDI_APPLICATION`。桌宠模式仍隐藏任务栏按钮，查看器模式显示。
