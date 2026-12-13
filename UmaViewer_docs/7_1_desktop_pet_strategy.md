# 7.1 桌面宠物（MVP）实现策略 · 评审稿

| 项 | 值 |
| --- | --- |
| 文档状态 | 历史评审稿；**第一阶段已于 2026-12-04 实现**，实现结果与偏差以 `7_1_desktop_pet_implementation.md` 为准 |
| 适用范围 | `D:\UmaAIChat\UmaAIChat`（新版官方 UmaViewer 内核，Unity 2022.3.62f3c1） |
| 对应条目 | `D:\UmaAIChat\AGENTS.md` §7.1 |
| 日期 | 2026-12-03（评审） / 2026-12-04（实施） |
| 事实依据 | 主工程、`UmaAIChat_legacy`、`backup\UmaAIChat` 三处源码与场景文件逐项核对；标注「待实测」者为构建后验证项 |

---

## 0. 结论

采用**复用 + 运行时注入 + 单场景双模式**路线：把已归档的 UniWindowController v0.9.3 原样搬回 `Assets` 承担窗口能力，不重建渲染链路，不改 `Version2.unity` 场景文件；新增一层运行时启动器，在构建产物中把现有查看器场景切成「桌宠模式」。查看器模式与桌宠模式由外部配置开关切换，互不破坏。

三条原则：

1. **优先复用既有资产，不重写窗口与模型加载链路**。窗口能力、模型加载能力均已存在且已验证可用。
2. **新增代码与既有内核物理隔离**。全部新增文件置于 `Assets/Scripts/DesktopPet/`，现有 C# 源码零改动；场景、`EditorBuildSettings`、`Config.json` 零改动。
3. **以构建产物为唯一验收对象**。透明窗口依赖原生窗口句柄，Unity 编辑器内不可见，Editor Play 结果不作为验收依据。

---

## 1. 范围界定

### 1.1 本次交付（P0）

| 编号 | 能力 | 验收口径 |
| --- | --- | --- |
| P0-1 | 透明无边框悬浮窗口 | 构建后 exe 无标题栏、无边框，窗口背景完全透明，仅 3D 角色可见 |
| P0-2 | 窗口置顶 | 覆盖其他应用窗口；失焦后仍保持显示 |
| P0-3 | 鼠标左键拖动窗口 | 按住角色或窗口区域拖动，松开即停，无跳跃、无焦点丢失 |
| P0-4 | 显示一个 3D 角色 | 启动时自动加载默认角色并播放待机动作，不出现洋红/不可见/缺部件 |
| P0-5 | 隐藏查看器 UI | 顶部绿色按钮组、右侧设置面板等全部不可见 |
| P0-6 | 最小退出通道 | 无边框窗口下可退出进程，无残留 |
| P0-7 | 窗口位置/尺寸持久化 | 重启后回到上次位置与大小 |

### 1.2 本次明确不做

| 类别 | 排除内容 | 归属 |
| --- | --- | --- |
| 对话 | AI 对话层、Go 服务端、`/v1/*`、TTS、ASR | §7.2、§7.4 |
| 感知 | 截图、OCR、可访问性读屏、主动说话 | §7.2 |
| 记忆 | RAG、长期记忆、定时抽取 | §7.3 |
| 人设/模型 | 提示词模板、角色切换 UI、自定义模型资源 | §7.4 |
| 整合 | 进程守护、一键启动包、安装脚本 | §7.5 |
| 窗口 | 鼠标穿透（自动 hit test）、系统托盘完整实现、多显示器适配、右键菜单 | §7.1 P1，见 §9 待决策 |

### 1.3 对 §7.1 原需求项的裁剪对照

| 原需求项 | 本次处理 | 理由 |
| --- | --- | --- |
| 独立桌宠场景/UI 层 | 改为「同场景 + 运行时注入切换」 | 独立场景会触发 `UmaViewerUI.Instance` 硬引用空异常；场景副本带来双份维护成本 |
| 透明无边框、置顶 | P0 交付 | 归档插件直接提供 |
| 鼠标穿透 | 降为配置开关，默认关闭 | 与拖拽共用命中判定，且 Opacity 命中检测每帧读像素；先稳定拖拽，后开穿透 |
| 窗口位置与尺寸 | P0 交付 | 由 UWC `windowPosition` / `windowSize` 运行时设置并持久化 |
| 托盘与退出 | 仅保留最小退出通道；完整托盘列 P1 | 旧版无任何托盘资产，需引入 Win32/WinForms 新依赖 |
| 构建后 exe 的透明验证 | P0 强制验收 | 编辑器内无法验证 |

---

## 2. 现状盘点

### 2.1 可直接复用（零开发）

| 资产 | 路径 | 提供能力 | 复用方式 |
| --- | --- | --- | --- |
| UniWindowController v0.9.3 | `UmaAIChat_legacy\Assets\Kirurobo\UniWindowController\` | 透明（Alpha）、置顶、穿透、窗口位置/尺寸、命中检测 | 连同 `.meta`、`.asmdef`、原生 DLL 原样复制回 `Assets\Kirurobo\` |
| `UniWindowController.prefab` | 上述 `Runtime\Prefabs\` | 控制器实例 | 运行时 `Instantiate` |
| `DragMoveCanvas.prefab` | 同上 | 全屏拖动句柄（旧版桌宠**未启用**） | 运行时 `Instantiate`，补足「可拖动」 |
| `LibUniWinC.dll` x86/x64 | 上述 `Runtime\Plugins\Windows\` | 原生窗口句柄操作 | 随包复制，保留 `.meta` 平台设置 |
| `UmaViewerBuilder.LoadUma` | `Assets\Scripts\UmaViewerBuilder.cs:86` | 按角色 ID 组装完整模型 + 待机动作 | 桌宠启动器调用 |
| `UmaAssetManager.PreLoadAndRun` | `Assets\Scripts\UmaAssetManager.cs:103` | 预载 body/head/motion/shader | 复制 `UmaViewerUI.cs:1084-1088` 的 6 行预载清单 |
| `Config` / `UmaDatabaseController` | `Assets\Scripts\Config.cs`、`UmaDatabase\` | 加密 `meta`、`master.mdb` 只读解析 | 现有单例自动初始化 |
| 相机与角色数值 | `Chat\CameraController.cs`（归档） | FOV 40、相机 `(0,1,2.4)` / `Euler(0,180,0)` | 照搬作为桌宠初始视角 |

### 2.2 缺口

| 缺口 | 说明 |
| --- | --- |
| 窗口能力未接入 | 归档插件不在 `Assets` 下，Unity 不编译；`Version2.unity` 无 UWC 组件 |
| 无拖拽 | 旧版 `Version2*.unity` 对 `DragMoveCanvas` / `UniWindowMoveHandle` 零引用；旧版只能拖动 3D 角色本体，不能拖窗口 |
| 无桌宠模式入口 | 启动即完整查看器 UI，需人工点选角色 |
| 无托盘 | 全工程无 `NotifyIcon` / `Shell_NotifyIcon` 实现；旧版退出靠 UI 按钮 |
| PlayerSettings 不满足透明窗口 | 现值 `fullscreenMode: 2`(MaximizedWindow)、`allowFullscreenSwitch: 1`、`useFlipModelSwapchain: 1`、`defaultScreenWidth/Height: 2560/1440`；官方 `UniWindowControllerEditor.cs:170-256` 推荐 Windowed / false / false / runInBackground=true / resizableWindow=true |

### 2.3 关键约束（已核实）

`UmaViewerBuilder.LoadUma` 链路存在 6 处以上无空值保护的 `UmaViewerUI.Instance` 硬引用（`UmaViewerBuilder.cs:38,316-317,772-779`；`UmaContainerCharacter.cs:295,1516,1958,2340`；`UIHandle.cs:41-44`）。因此**新建仅含 Camera + Light 的极简场景并直接调用 `LoadUma` 必然空引用异常**；纯逻辑层（`Config`、`UmaDatabaseController`、`UmaAssetManager`、`UmaContainerCharacter` 的加载方法）本身不依赖 UI。此约束决定方案选型。

---

## 3. 方案选型

| 方案 | 做法 | 改动量 | 稳定性 | 判定 |
| --- | --- | --- | --- | --- |
| A 极简新场景 + 直连纯逻辑 | 自写脚本逐个调用 `UmaContainerCharacter.LoadBody/LoadHead/...`，绕过 Builder | 大；需重做模型合并、shader 替换、动画、物理 | 低，遗漏任一环节即渲染异常 | 否决 |
| B 极简新场景 + UI 存根 | 造 `UmaViewerUI` 隐形存根，补齐 8+ 个序列化字段后走 `LoadUma` | 中；存根脆弱，随内核升级易失效 | 中低，未实测 | 备选 |
| C 复制 Version2 场景 + 删显示层 | 保留 `ViewerMain`/`GlobalManager`/`GlobalShaderController`，删除 Canvas | 中；2.48 MB 场景双份维护，删引用易触发空异常 | 中 | 备选 |
| **D 运行时注入（推荐）** | **不改场景、不改现有源码；`RuntimeInitializeOnLoadMethod` 注入桌宠启动器，运行时隐藏 UI 显示层并自动加载角色** | **小；全部为新增文件 + PlayerSettings 4 个字段** | **高，全部单例与序列化引用原样保留** | **推荐** |

推荐 D 的依据：

1. 完全绕开 §2.3 的 UI 硬引用问题——`UmaViewerUI` 实例及其全部序列化字段原样存在，只是显示层被隐藏。
2. 零场景改动、零 `EditorBuildSettings` 改动，构建入口不变；一份产物，配置开关即可切回查看器模式。
3. 与工程「纯净新版内核」的现状一致，后续内核升级不产生合并冲突。
4. 归档 UWC 提供全部窗口能力，无需新依赖。

---

## 4. 技术设计

### 4.1 分层与职责

| 层 | 组件 | 职责 | 禁止事项 |
| --- | --- | --- | --- |
| 注入层 | `DesktopPetBootstrap` | 读 `pet_config.json`；按 `PetMode` 决定是否启用；编辑器内自动跳过 | 不修改任何现有脚本、场景、构建配置 |
| 窗口层 | `PetWindowController` + UWC 预制体 + DragMoveCanvas | 透明、置顶、尺寸/位置、拖拽、穿透开关、位置持久化 | 不自行实现 Win32 窗口 API |
| 视图层 | `PetView` | 隐藏 UI 显示层、设置相机、预载资源、调用 `Builder.LoadUma`、设定角色缩放与位置 | 不重做模型加载链路，不调用服务端 |
| 配置层 | `PetConfig` | 读写工程根 `pet_config.json` | 不写 `Config.json`，不写游戏数据目录 |
| 内核层（既有） | `Version2.unity` 全部对象 | 提供单例、序列化引用、资源索引、shader 环境、URP | 不删除对象、不禁用被 `LoadUma` 直接引用的组件 |
| 资源层（既有） | `umamusume` 目录 | 只读提供模型、贴图、动作、数据表 | 严守只读红线 |

### 4.2 启动时序

1. `RuntimeInitializeOnLoadMethod(AfterSceneLoad)` → `DesktopPetBootstrap` 读取 `pet_config.json`。
2. `PetMode == false` 或 `UNITY_EDITOR` → 直接返回，行为等同当前查看器。
3. `PetMode == true` → 创建 `DesktopPet` GameObject，挂 `PetWindowController` 与 `PetView`。
4. `PetView` 隐藏 UI 显示层：**优先禁用 Canvas 组件 / 关闭渲染，不使用 `SetActive(false)` 删除引用**（避开 `GetComponentInChildren` 对 inactive 对象的失效）。
5. 等待 `UmaViewerMain.Instance.AbList != null` 且 `UmaViewerBuilder.Instance != null`，避开 `UmaViewerMain.Start()` 协程跨帧时序。
6. 按 `UmaViewerUI.cs:1084-1088` 清单 `PreLoadAndRun`（body/head/drivenkeylocator/idle motion），回调中 `StartCoroutine(Builder.LoadUma(new CharaEntry { Id = PetCharaId }, "00", false))`。
7. 设置相机：`MainCamera` 标签、`SolidColor`、FOV 40、`(0,1,2.4)` / `Euler(0,180,0)`；UWC `autoSwitchCameraBackground` 在透明开启时自动将背景改为 `Color.clear`。
8. `PetWindowController` 实例化 UWC + DragMoveCanvas，设 `isTransparent=true`、`transparentType=Alpha`、`isTopmost=true`、`forceWindowed=true`、`isHitTestEnabled=false`（P0 不开穿透），应用持久化的 `windowSize` / `windowPosition`。
9. 拖拽结束时写回窗口位置；Esc 触发 `Application.Quit()`。

### 4.3 计划变更文件清单（当前均未创建/未修改）

| 类型 | 路径 | 说明 |
| --- | --- | --- |
| 复制 | `Assets\Kirurobo\UniWindowController\**` | 从 `UmaAIChat_legacy` 原样复制，含 `.meta`/`.asmdef`/DLL/预制体/Samples 可选 |
| 新增 | `Assets\Scripts\DesktopPet\PetConfig.cs` | 配置模型与读写 |
| 新增 | `Assets\Scripts\DesktopPet\DesktopPetBootstrap.cs` | 运行时注入入口 |
| 新增 | `Assets\Scripts\DesktopPet\PetWindowController.cs` | UWC 封装与持久化 |
| 新增 | `Assets\Scripts\DesktopPet\PetView.cs` | UI 隐藏、相机、角色加载 |
| 新增 | `pet_config.json`（工程根） | 桌宠模式配置，独立于 `Config.json` |
| 修改 | `ProjectSettings\ProjectSettings.asset` | 仅 4 字段：`fullscreenMode=3`(Windowed)、`allowFullscreenSwitch=0`、`useFlipModelSwapchain=0`、`visibleInBackground=1` |
| 新增 | `Assets\Editor\PetBuild.cs`（可选） | 一键 Win64 构建 + 编译校验，复用 `UniWindowControllerBatch.cs` 思路 |
| 不改 | `Version2.unity`、`EditorBuildSettings.asset`、`Config.json`、全部现有 C# 源码 | 保持内核纯净 |

### 4.4 `pet_config.json` 字段

| 字段 | 建议值 | 说明 |
| --- | --- | --- |
| `PetMode` | `true` | 总开关；`false` 时行为等同当前查看器 |
| `PetCharaId` | `1001` | 默认角色 ID；需确认 `3d/chara/body/bdy1001_00` 存在（待实测） |
| `PetWindowWidth` / `PetWindowHeight` | `480` / `640` | 运行时经 UWC 设置，不改 PlayerSettings 默认分辨率 |
| `PetWindowX` / `PetWindowY` | 运行时写回 | 主显示器左下为原点 |
| `PetTopmost` | `true` | 置顶开关 |
| `PetClickThrough` | `false` | P0 默认关；P1 开启后需连同 `hitTestType` 一并验证 |
| `PetModelScale` | `1.0` | 角色缩放，微调视角用 |

---

## 5. 关键风险与对策

| 编号 | 风险 | 等级 | 对策 |
| --- | --- | --- | --- |
| R1 | 透明仅在构建后 exe 生效，编辑器内看不到 | 高 | 全部验收以构建产物为准；Bootstrap 在 `UNITY_EDITOR` 下自动跳过，避免 UWC 抢占 Game 视图句柄 |
| R2 | 隐藏 UI 显示层触发 `UmaViewerUI` 空引用 | 高 | 只禁用 Canvas 渲染、不删除/停用对象；若实测仍有异常，退化为「Canvas 移出视口或缩放为 0」 |
| R3 | 启动协程跨帧，Bootstrap 早于资源初始化 | 中 | 显式等待 `AbList` 与 `Builder` 就绪；禁止依赖固定帧延迟 |
| R4 | 拖拽与鼠标穿透冲突 | 中 | P0 关闭自动命中检测；P1 开启时改为 Raycast 命中或限定拖拽热区，并复测 UWC 拖拽期间自动关闭 hitTest 的行为 |
| R5 | PlayerSettings 为全局设置，影响查看器模式 | 低 | 仅 4 字段，窗口化对查看器无害；改前备份 `ProjectSettings.asset`，改后复跑编译与运行时校验 |
| R6 | 触碰游戏数据只读红线 | 高 | 配置写入工程根；`DownloadMissingResources` 保持 `false`；不启动游戏客户端 |
| R7 | shader 未预载导致角色洋红/不可见 | 中 | `UmaViewerMain.Start` 现有 `shader.a` 预载保持执行；隐藏 UI 不得中断该协程 |
| R8 | 高 DPI / 多显示器坐标偏移 | 低 | P0 仅主显示器验证；多屏列为 P1 |
| R9 | 归档 UWC 的 `.meta` / `.asmdef` 平台设置丢失 | 中 | 整目录复制，不逐文件挑选；编译后确认 `LibUniWinC` x64 已启用 |

---

## 6. 实施阶段

| 阶段 | 动作 | 阶段验收 | 回滚点 |
| --- | --- | --- | --- |
| 0 备份 | 备份主工程关键文件（场景、ProjectSettings、Config.json） | 备份可还原 | — |
| 1 窗口层 | 复制 UWC 包；修正 4 个 PlayerSettings 字段；Bootstrap 仅实例化 UWC + DragMoveCanvas，**保留查看器 UI 不动** | 构建 exe 后：透明、置顶、可拖动；此时窗口内仍是完整查看器 UI，说明窗口层独立可用 | 删除 `Assets\Kirurobo\`、还原 ProjectSettings |
| 2 视图层 | `PetView` 隐藏 UI 显示层、设相机、自动加载默认角色 | 构建 exe 后：仅 3D 角色可见、无查看器 UI、角色渲染正常 | 置 `PetMode=false` |
| 3 配置与生命周期 | 窗口位置/尺寸持久化、Esc 退出、开关默认值 | 重启位置保持、进程干净退出 | 同上 |
| 4 联合验收 | 编译校验 + 运行时校验 + §7 全部条目 | 见 §7 | 全量回滚 |

阶段 1 与阶段 2 分离的目的：窗口透明与角色渲染互不干扰，任一环节失败可单独立即定位，不需要同时怀疑两条链路。

---

## 7. 验收标准（构建后 exe）

| 编号 | 条目 |
| --- | --- |
| A1 | 编译 `0` 个 `error CS`，`-batchmode` 退出码 0 |
| A2 | `meta` 解密与资源索引保持正常（对照 `VERIFY_ENTRIES=376048`、`VERIFY_CHARA=175`、`VERIFY_REGION=Jp`） |
| A3 | 窗口无边框无标题栏，背景完全透明，仅 3D 角色可见，无洋红/缺部件 |
| A4 | 窗口置顶，切换焦点到其他应用后仍显示 |
| A5 | 左键拖动窗口平滑跟随，松开即停；不出现窗口跳跃、拖不动、拖后失焦 |
| A6 | 顶部绿色按钮组、右侧设置面板等查看器 UI 全部不可见 |
| A7 | 关闭后重启，窗口位置与尺寸保持；Esc 可退出且无残留进程 |
| A8 | `PetMode=false` 时行为与当前查看器一致 |

---

## 8. 回滚

| 层级 | 操作 |
| --- | --- |
| 即时 | `pet_config.json` 置 `PetMode=false`，产物即回到查看器模式 |
| 代码 | 删除 `Assets\Scripts\DesktopPet\` 与 `Assets\Kirurobo\` |
| 配置 | 还原 `ProjectSettings.asset` 备份 |
| 全量 | 删除 `D:\UmaAIChat\UmaAIChat`，将 `D:\UmaAIChat\backup\UmaAIChat` 复制回原位（回到替换前旧内核，非必要不用） |

---

## 9. 待决策项

| 编号 | 决策 | 建议 | 影响 |
| --- | --- | --- | --- |
| D1 | 是否与查看器模式共存（单 exe 双模式） | 是 | 决定采用 §3 方案 D；若要求「只能桌宠」，可改为启动时强制 `PetMode=true` |
| D2 | P0 是否启用鼠标穿透 | 否，做成开关默认关 | 影响 R4 与拖拽手感；开启需额外一轮构建验证 |
| D3 | 退出方式 | Esc 退出；完整托盘列 P1 | 托盘需新增 Win32/WinForms 依赖，属额外范围 |
| D4 | 默认角色与窗口尺寸 | `1001`，`480×640` | 角色 ID 需先确认资源存在；尺寸可按实测微调 |
| D5 | 是否允许修改 `UmaViewerMain.Start` 做桌宠模式早退 | 否（P0） | 当前方案无需改现有源码；若启动耗时不可接受，P1 再评估（需保留 shader 预载段） |
| D6 | 构建产物输出目录 | `D:\UmaAIChat\UmaAIChat\Builds\Win64\DesktopPet\` | 不覆盖现有构建，便于 A/B 对照 |
