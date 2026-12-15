# UmaAIChat 项目交接说明

适用范围：后续开发任务的初始上下文。所有路径为 Windows 绝对路径，所述状态均已在本机验证。  
最后更新：2026-12-05（第九轮：名单口径与译名修订；第十轮：切换模型列表滚轮灵敏度；第十一轮：登记 7.2 / 7.5 合并实施方案；第十二轮：S1–S4 全部实现；第十三轮：提示词拼接、自定义设定、动作与表情；第十四轮：滚动视图射线接收面与设置页灵敏度；第十五轮：输入框内滚动、查看器等比缩放、全量动作表情库；第十六轮：输入框事件修复、查看器全屏/固定窗口双形态；第十七轮：145 位角色默认人设库）；2026-12-08（进程收尾：修复窗口 X 等系统关闭路径未关闭服务端；白框回归：修复从查看器切回桌宠时窗口白色圆角边框）；2026-12-09（第十八轮：每句对话下显示 token 消耗、右键菜单先收起聊天面板、桌宠自主走动跑动；同日晚修订：走动 / 跑动时模型转侧面、正常时正面；第十九轮：右键菜单改版（左对齐、虹之蹄铁图标开关、查看器文案、分隔线）与散步模式开关）；2026-12-12（第二十轮：人设输入框长文本无法滚动的根因修复——全量测高 + 拖动滚动；同日晚修订：全屏 scaleFactor=2 下测高翻倍导致输入框下方大量空白，`Measure`/`RevealCaret` 统一除以 `Text.pixelsPerUnit`；第二十一轮：BUG-001 修复——覆盖层扩窗时角色位置/动作突变：第一版过渡遮罩（整窗 alpha + 角色渲染器遮 DWM 拉伸帧）+ 同日二次修订定位主因（相机 y 误乘 ratio 造成持续下移与俯视变形，改为 y 不缩放、只缩放 z），见 `7_1_desktop_pet_implementation.md` §23 / §23.4；同日晚修订：对话 token 小字改为只显示在 LLM 回复下，数值为该轮输入+输出总用量，用户句不再显示）；2026-12-13（第二十二轮：开机启动开关、最小化到系统托盘、托盘左键唤出桌宠 / 右键呼出菜单，见 `7_1_desktop_pet_implementation.md` §24；同日晚修复：最小化后应用凭空消失——`GetModuleHandle` 误声明在 user32（实为 kernel32 导出），托盘线程 P/Invoke 解析失败即崩、图标从未挂上；改为 kernel32 声明 + `MinimizeToTray` 在托盘不可用时拒绝最小化并弹气泡，见 §24.5；随即修复连带回归：透明底丢失——托盘消息窗口无 owner 进入 Z 序顶端，被 LibUniWinC 的 EnumWindows 误认成操作目标，`isTransparent` 未设到主窗口；托盘窗口改挂 owner=主窗口后定位恢复，见 §24.5.1；同日更晚第二十三轮：桌宠模式免任务栏（WS_EX_TOOLWINDOW，托盘为唯一常驻入口，查看器恢复任务栏）、托盘右键菜单改为贴托盘图标弹出（右键事件带鼠标坐标、窗口临时改为菜单尺寸移到图标上方、角色渲染器隐藏，关闭后按进入前状态恢复），见 §25）；2026-12-15（第二十四轮：BUG-002 修复——开启系统代理后一键启动失效：UnityWebRequest 遵守系统代理却不遵守 ProxyOverride 的 localhost 绕过，到 127.0.0.1:32679 的请求被代理转发成 502、健康检查超时且退出时误杀刚拉起的服务端；新增 `PetLocalHttp` 统一封装（HttpWebRequest + `Proxy=null` 强制直连，线程池执行 + 协程轮询、回调仍在主线程），健康检查 / 设置读写 / 对话 / 主动发言四个 UnityWebRequest 调用点全部替换、对外签名不变，`Shutdown` 补 `Proxy=null`；约定本地回环请求一律走 `PetLocalHttp`，见 `7_1_desktop_pet_implementation.md` §26）。项目状态变更时需同步更新本文件。

---

## 1. 项目定位

「赛马娘 3D 桌面宠物 + AI 对话」项目，由三部分构成：

| 组成        | 技术栈                            | 职责                                        |
| --------- | ------------------------------ | ----------------------------------------- |
| Unity 客户端 | C# / Unity 2022.3.62f3c1 / URP | 加载《赛马娘》游戏资源，显示 3D 角色、动作与表情，提供交互界面         |
| 服务端       | Python 3.11 / FastAPI（conda `backend`） | 代理 OpenAI 兼容大模型与 TTS，负责提示词拼接、屏幕感知、主动发言，对外暴露 `/v1/*` HTTP 接口 |
| 游戏资源      | 本地 DMM 版《赛马娘》客户端缓存             | 角色模型、贴图、动作、音频、静态数据表；**只读消费**              |

来源关系：客户端基于开源项目 [UmaViewer](https://github.com/katboi01/UmaViewer) 二次开发（仓库 `KLXLjun/UmaAIChat`），服务端为配套仓库 `KLXLjun/UmaAIChatServer`。2026-12-03 起客户端内核已替换为新版官方 UmaViewer。

---

## 2. 当前状态

| 项      | 状态                                                     |
| ------ | ------------------------------------------------------ |
| 客户端内核  | 已由旧版 UmaViewer 替换为新版官方 UmaViewer（2026-12-03）           |
| AI 对话层 | 旧实现仍归档；**已接入 Python 服务端真实 LLM 对话**（2026-12-05，`RemoteChatService`），`EnableRemoteChat=false` 可回退本地桩 |
| 桌宠窗口   | **已实现**：透明无边框、置顶、可拖动、Q 版小人、主动气泡、右键菜单；第二轮已修黑框/光标/侧面呼出（2026-12-04） |
| 查看器模式  | **已实现**：正常体型、常驻对话界面；入口条收缩为「切换模型 / 设置 / 返回桌宠」，其余入口收入设置子页面（2026-12-05） |
| 模型查看器  | 可用，Unity 编译与运行时数据库读取均已验证通过                             |
| 切换模型    | **已实现**：145 位可育成 + 卫星马娘目录（权威名单口径），按角色切换专属服装，排除 NPC / 路人；译名以名单为准（2026-12-05 修订） |
| 服务端    | **已替换为 Python（FastAPI）**，conda `backend` 运行；`/v1/*` 契约与端口 32679 不变；Go 源码冻结保留；发布包含 PyInstaller onedir（2026-12-05） |
| 屏幕感知   | **已实现**：L1/L2 采集、触发节流、主动发言、隐私开关与黑名单，默认关闭（2026-12-05）      |
| 进程整合   | **已实现**：Unity exe 拉起/复用/收尾服务端，单一分发包一键启动（2026-12-05）；修复窗口 X / Alt+F4 / 任务栏关闭等系统退出路径未关服务端的问题——`Shutdown()` 收口到 `PetRuntime.OnApplicationQuit()`，右键菜单 `Quit()` 保留调用（幂等）（2026-12-08） |
| 提示词     | **已实现**：人设正文 + 当前设定 + 回复格式 + 记忆槽位四段拼接，用户问题独立追加；按当前角色选取默认人设（2026-12-06 第十七轮修订） |
| 角色默认人设 | **已实现**：通用骨架 + 官方设定译文导出 145 位角色默认正文，按主流译名/别名/日文名解析，未命中回退特别周模板；切换模型与主动发言同步角色（2026-12-06） |
| 自定义设定  | **已实现**：设置页「她的设定」编辑名字/称呼/人设正文，支持恢复默认；`server.toml [persona]` 持久化；自定义项全局有效，切换角色不改动（2026-12-06 第十七轮修订） |
| 人设输入框滚动 | **已修复（2026-12-12 第二十轮）**：长文本无法滚动查看/拖动。根因是 `InputField.UpdateLabel` 只把可见切片写进标签，`preferredHeight` 测高死循环卡在视口高度；改用独立 `TextGenerator` 按全文测高 + `PetScrollInputField.RefreshLabel()` 重切标签，内容溢出时拖拽转发内层 `ScrollRect`（拖动滚动）、不溢出或到边界转发外层设置页；输入框底图 `PetScrollInputHit` 按可视窗口裁剪射线，避免抢占下方控件。同日晚修订：全屏（scaleFactor=2）测高翻倍导致输入框下方大量空白，测高统一除以 `Text.pixelsPerUnit`（与官方 `Text.preferredHeight` 同式）。详见 `UmaViewer_docs\7_2_scroll_scale_library_implementation.md` §8 |
| 动作与表情  | **已实现**：24 项资产目录（12 动作 + 12 表情）、中文简述、开关与预览；LLM 标记驱动 3D 模型，结束回 idle（2026-12-05） |
| 查看器形态  | **已实现**：禁止用户拖边缩放；只有全屏模式与固定 1280×800 窗口模式，入口条新增切换按钮（`ViewerFullscreen` 持久化）；UI 按参考分辨率等比缩放，面板改左侧浮层不遮模型（2026-12-06 第十六轮修订）；2026-12-08 修复切回桌宠时残留缩放边框导致的白色窗口底，桌宠与固定窗口现在都保持无边框 |
| 资源库      | **已实现**：全量 3103 动作 + 115 表情可从额外面板搜索添加，添加默认关闭，每类最多启用 12 项（2026-12-06） |
| 对话 token 显示 | **已实现（2026-12-12 修订）**：服务端汇总主对话+情绪回退+翻译 usage，返回 `Tokens/PromptTokens/CompletionTokens/SessionTokens`；用户消息不再显示 token，只在 LLM 回复下以 12px 小字显示该轮输入+输出总用量「本轮 1.3K」（紧凑计数 842 / 1.2K / 443K / 1.3M）（2026-12-09 首版、12-12 修订） |
| 右键菜单让位 | **已修复**：桌宠下弹出菜单前先收起聊天面板，纯关闭（点空白 / 失焦 / 感知开关 / 散步开关）自动恢复面板；菜单项跳转不恢复（2026-12-09） |
| 右键菜单改版 | **已实现**：细圆角边框、文字统一左对齐、「查看器 / 桌宠」文案、屏幕感知与散步模式改用虹之蹄铁图标表示开 / 关（不附文字）、「关闭」前分隔线；菜单高度 230→282，兼容旧配置（2026-12-09，§22） |
| 散步模式开关 | **已实现**：右键菜单第三项可开关 `WanderEnabled`，关时立即中止走 / 跑并回 idle 与正面朝向，状态持久化到 `pet_config.json`（2026-12-09，§22） |
| 自主走动      | **已实现**：桌宠空闲时每隔 20–45s 随机播放 Q 版 / 正常体型的行走或跑步循环动作，并让透明窗口在屏幕内平移；关闭 root motion 使模型原地踏步，动作结束回 idle；走动期间模型转纯侧面且朝向跟随移动方向，结束回正面；由右键菜单「散步模式」实时启停（2026-12-09，§21 / §22） |
| 开机启动 / 系统托盘 | **已实现（2026-12-13 第二十二轮；同日晚修复托盘最小化后消失 BUG 与透明底回归，图标挂载已实机验证；第二十三轮：桌宠模式免任务栏 + 托盘菜单贴图标弹出）**：右键菜单新增「开机启动」（虹之蹄铁表示状态，写/删 HKCU Run 项 `UmaDesktopPet`）与「最小化」（隐藏窗口到托盘、关主相机、停气泡/散步）；托盘图标用虹之蹄铁 32×32 HICON，独立消息线程收左/右键，左键唤出桌宠、右键在托盘图标旁弹出菜单（窗口临时改为菜单尺寸、隐藏角色，关闭后按进入前状态恢复）；桌宠模式不占任务栏（WS_EX_TOOLWINDOW），查看器恢复；托盘不可用时最小化被拒绝并弹气泡，杜绝窗口隐藏后无唤回入口。详见 `7_1_desktop_pet_implementation.md` §24 / §24.5 / §25 |
| 覆盖层扩窗跳变（BUG-001） | **已修复（2026-12-12 第二十一轮，同日二次修订，待 GUI 实机确认）**：两个叠加成因——① 扩窗时相机高度 y 误乘 ratio（应只乘 z），角色在窗口内落到中心以下约 181px 与位置补偿假设矛盾 → 屏幕持续下移 5–6 行 + 俯视「低头」变形（用户按 IDE 行号实测定位）；② DWM 拉伸旧过渡帧。修复：相机 y 不缩放 + 整窗 alpha 置 0 + 临时关闭角色渲染器遮罩过渡帧，0.12s 淡入、超时兜底防卡隐藏态；详见 §12 / §23.4（`7_1_desktop_pet_implementation.md`） |
| 系统代理下一键启动失效（BUG-002） | **已修复（2026-12-15 第二十四轮，待 GUI 实机确认）**：UnityWebRequest 遵守 WinINET 系统代理却不遵守 ProxyOverride 的 localhost/127.\* 绕过，本地请求被代理转发成 502 → 健康检查超时 + 业务请求全挂 + 退出时误杀刚拉起的服务端。修复：新增 `PetLocalHttp`（HttpWebRequest + `Proxy=null` 强制直连；线程池执行 + 协程每帧轮询，回调仍在主线程），健康检查 / 设置读写 / 对话 / 主动发言四个调用点全部替换、对外签名不变；`Shutdown` 补 `Proxy=null`；本地回环请求一律走 `PetLocalHttp`、禁止再引入 UnityWebRequest。详见 `7_1_desktop_pet_implementation.md` §26 |

> 桌宠为「单 exe 双模式」，运行时由右键菜单切换；透明效果只在构建后 exe 生效，需实机验证。详见 §7.1 与 `UmaViewer_docs\7_1_desktop_pet_implementation.md`。
>
> **BUG-001（FIXED / 待 GUI 实机确认，2026-12-12 第二十一轮，同日二次修订）**：覆盖层（气泡 / 菜单 / 对话面板）呼出/收起时角色位置与动作突变。根因有两个、叠加生效：① 主因（持续性）——`ApplyCharacterLayout` 扩窗时把相机高度 y 与距离 z 一起乘 `ratio`，y 把相机从 0.55m 抬到 1.67m 而角色世界高度不变，角色在窗口内落到中心以下约 181px（chat），窗口位置补偿 `Y1=Y0+H0/2−H1/2` 却假设角色位于窗口垂直正中，两者矛盾 → 角色屏幕位置持续下移约 5–6 行（用户按 IDE 行号实测）；相机高出头顶仍水平朝向还产生「低头/前倾」俯视透视（被误认为动作突变，实机日志证明动画未变）。② 次因（过渡帧）——Win32 改窗口尺寸当帧 Unity 后缓冲仍旧尺寸，DWM 把旧帧按新窗口矩形拉伸 1–3 帧。修复：相机 y 保持 `petY` 不缩放、只缩放 z（取景角度两态一致，补偿对任意模型高度精确成立）；窗口尺寸变化当帧整窗 `alphaValue=0`（仅 Alpha 透明模式）+ 临时关闭角色渲染器遮罩过渡帧，等后缓冲跟上后 0.12s 淡入，0.5s 超时兜底；纯移动不过渡，`SwitchMode` 入口 `ForceOverlayWindowCleanup()` 防残留隐藏态。改动 `Assets\DesktopPet\PetRuntime.cs`（`ApplyCharacterLayout` 去 y×ratio；新增 `SetPetWindowMasked`/`OverlayWindowRoutine`/`SetCharacterRenderersHidden`/`ForceOverlayWindowCleanup`；`ApplyOverlay` 两处窗口直改走遮罩）。编译 0 `error CS`、Win64 构建成功，日志 `verification\{overlay_transition_compile.log, overlay_transition_build.log}`；成因、行号实测与教训见 `7_1_desktop_pet_implementation.md` §12 / §23（含 23.4）。
>
> **已修复回归（2026-12-08，白色边框）**：从查看器切回桌宠后角色周围出现白色圆角底与阴影。成因为第十六轮 `PetWindowStyle` 的「桌宠形态恢复一次」`SetResizable(true)` 把 `WS_THICKFRAME/WS_MAXIMIZEBOX` 加回 UWC 的 borderless 透明窗口，且发生在 UWC 应用透明之后，Windows 因此重绘窗口背景；再切回查看器时每帧清边框，白框消失，故只在切回桌宠一侧复现。修复：`PetRuntime.Update` 让桌宠与查看器固定窗口都保持无缩放边框（删除 `_resizeLocked` 及恢复分支），`ApplyWindowForMode(true)` 同步清一次，`ApplyFullscreen(false)` 在 `SetResolution` 重建窗口后重设透明与位置、`SetOverlayRect` 按当前模式取参考尺寸。改动文件 `Assets\DesktopPet\PetRuntime.cs`、`PetWindowStyle.cs`（注释）。Unity Win64 构建成功、0 个 `error CS`，日志 `UmaViewer_docs\verification\white_border_build.log`；成因与修订见 `UmaViewer_docs\7_2_scroll_scale_library_implementation.md` §「白框回归」。仍需 GUI 实机确认切回桌宠不再出现白框。

关键事实：

1. 替换前完整备份保存在 `D:\UmaAIChat\backup\UmaAIChat`（25,338 个文件）。
2. 旧版独有资产已移出 `Assets` 并归档至 `D:\UmaAIChat\UmaAIChat\UmaAIChat_legacy\`，Unity 不编译该目录，源码完整保留。
3. 替换后主项目等价于「纯净的新版 UmaViewer 查看器」，`Assets/Scenes/Version2.unity` 为新版场景（2,483,649 字节），不再包含 AI 对话 UI 与透明窗口组件。
4. 历史问题已消除：旧内核把加密的 `meta` 当明文 SQLite 读取，失败后被无参数 `catch` 统一显示为 `Database not found at: ...`；新版内核具备加密数据库回退能力。
5. 验证结果（Unity `-batchmode`，退出码 0）：
   - 编译：`0` 个 `error CS`，日志 `Exiting batchmode successfully now!`
   - 运行时：`VERIFY_ENTRIES=376048`、`VERIFY_CHARA=175`、`VERIFY_REGION=Jp`、`VERIFY_WORKMODE=Default`
   - 日志：`D:\UmaAIChat\UmaAIChat\UmaViewer_docs\verification\{compile_check.log, runtime_check.log}`
6. 桌宠实现（2026-12-04）：新增 `Assets\DesktopPet\`（6 个脚本）与工程根 `pet_config.json`，归档 UWC 整包复制回 `Assets\Kirurobo\`；`Version2.unity`、`EditorBuildSettings.asset`、`Config.json` 与全部现有 C# 源码**均未改动**。编译 0 个 `error CS`，Win64 构建成功，日志 `verification\{desktoppet_compile.log, desktoppet_build.log}`。
7. 切换模型（2026-12-04，2026-12-05 按第九轮修订）：收录范围与译名以 `效果演示\可育成马娘及卫星马娘名单.md` 为权威，固化于 `PetCharaNames`：145 位（136 可育成 + 9 卫星）。`chara_data` 中 id ∈ [1000,2000) 共 146 位，唯一差集 1139 カジノドライヴ（赌城大道／娱乐场）属 NPC 马娘，不收录；id ≥ 2000 的 29 位 NPC 与 `mob_data` 的 1113 位路人同样排除。138 位有 Q 版模型，7 位卫星马娘在桌宠模式降级为正常体型。名单分组与 `card_data` 交叉核对无不一致。详见实现说明 §16、§17 与 `verification\{chara_catalog_dump.txt, chara_names_diff.txt}`。

---

## 3. 重要资源路径

### 3.0 版本管理（2026-12-13 建立基线）

工作区采用**两层本地仓库**，均打有标签 `baseline-2026-12-13`（指向当前回退后状态），未 push：

| 仓库根 | 管理范围 | 说明 |
| --- | --- | --- |
| `D:\UmaAIChat\UmaAIChat` | Unity 工程源码、`Assets/DesktopPet`、`ProjectSettings`、`UmaViewer_docs`、`pet_config.json` | 沿用原有仓库与上游历史（`origin=https://github.com/KLXLjun/UmaAIChat.git`，此前最后提交 `e3c97bf 合并前归档`）；本次基线提交 `b85ec4a` 收录其后 22 轮全部开发成果，共 1006 个文件。忽略 `Library/`、`Builds/`、`Logs/`、`*.log`、IDE 缓存等本机产物 |
| `D:\UmaAIChat` | `AGENTS.md`、`.workbuddy/memory/` 工作日志、`效果演示/` 权威名单、`UmaAIChatServerPy/` 源码与 `.example` 模板、`_upgrade_umaviewer.py` | 新建 `main` 分支；`.gitignore` 排除已有独立仓库的目录、`backup/`、`UmaViewer/` 大体积归档、`UmaAIChatServerPy/build/` 打包产物及含真实凭据的 `效果演示/api_key.md`、`UmaAIChatServerPy/server.toml` |

两仓库均设 `core.autocrlf=false`（保持工作区原有 LF，避免检出时行尾大面积变化）与仓库级 `user.name=UmaAIChat Dev` / `user.email=dev@localhost`（可按需要改）。后续改动先在对应仓库提交；回退优先用 `git diff` / `git revert` / `git checkout <tag>`，不再手工还原。

### 3.1 工程与工具

| 类别                | 路径                                                   | 说明                                                            |
| ----------------- | ---------------------------------------------------- | ------------------------------------------------------------- |
| 工作区根              | `D:\UmaAIChat`                                       | 本文件所在目录                                                       |
| 主项目（当前开发对象）       | `D:\UmaAIChat\UmaAIChat`                             | 已替换为新版 UmaViewer 内核                                           |
| 新版 UmaViewer 原始源码 | `D:\UmaAIChat\UmaViewer`                             | 下载的完整新版项目，未改动，可作对照/重新复制源                                      |
| Go 服务端（冻结对照）    | `D:\UmaAIChat\UmaAIChatServer`                       | `app.go`、`API/`、`Config/`、`Utils/`、`go.mod`；未改动                |
| Python 服务端        | `D:\UmaAIChat\UmaAIChatServerPy`                     | `server\{app,main,config,llm,tts,prompt,catalog,persona_library}.py`、`server\perception\`、`server\persona\`、`server\data\`、`scripts\`、`server.toml.example`；`llm.py` 汇总 usage 并在 `/v1/chat` 返回 `Tokens/PromptTokens/CompletionTokens/SessionTokens`（2026-12-09） |
| 服务端本机配置         | `D:\UmaAIChat\UmaAIChatServerPy\server.toml`          | 由 `scripts\init_server_config.py` 生成，含密钥，不入库                   |
| 发布版服务端          | `Builds\Win64\DesktopPet\server`                     | `server.exe` + `_internal`（约 239 MB）、`server.toml`（密钥留空）、模板；PyInstaller 的 PYZ 内嵌于 `server.exe`，服务端代码变更必须替换 exe 并重启进程，仅更新 `_internal` 数据不生效 |
| 替换前完整备份           | `D:\UmaAIChat\backup\UmaAIChat`                      | 回滚来源                                                          |
| 旧版资产归档            | `D:\UmaAIChat\UmaAIChat\UmaAIChat_legacy`            | `Chat/`、`Prompt/`、`CharacterAnimation/`、`Kirurobo/`、`Font/` 等 |
| 项目配置              | `D:\UmaAIChat\UmaAIChat\Config.json`                 | 已预置，见 3.3                                                     |
| 替换脚本              | `D:\UmaAIChat\_upgrade_umaviewer.py`                 | 记录本次替换逻辑，可复现                                                  |
| 验证日志              | `D:\UmaAIChat\UmaAIChat\UmaViewer_docs\verification` | 编译与运行时验证输出                                                    |
| 桌宠脚本              | `D:\UmaAIChat\UmaAIChat\Assets\DesktopPet`          | 原有 8 个脚本；历轮新增 `PetServerProcess.cs`、`PetSettingsService.cs`、`PetModelPerformance.cs`，并改 `PetChatService / PetRuntime / PetUI / PetConfig` + `Editor\{PetBuild, PetDiagnostics}.cs` |
| 桌宠窗口插件           | `D:\UmaAIChat\UmaAIChat\Assets\Kirurobo\UniWindowController` | 由 `UmaAIChat_legacy` 整包复制，含 x86/x64 原生 DLL |
| 桌宠配置              | `D:\UmaAIChat\UmaAIChat\pet_config.json`             | 独立配置，不触碰 `Config.json` 红线字段；构建后复制到 exe 同目录 |
| 桌宠运行日志           | `Builds\Win64\DesktopPet\pet_runtime.log`            | 发布版 `ReleaseLogGate` 关闭 `Debug.unityLogger`，排障看此文件 |
| 桌宠构建产物           | `D:\UmaAIChat\UmaAIChat\Builds\Win64\DesktopPet`     | `UmaDesktopPet.exe` + `Config.json` + `pet_config.json`（169 MB） |
| 实现说明              | `UmaViewer_docs\7_1_desktop_pet_implementation.md`   | 范围、决策、接口契约、验收清单、回滚 |
| 7.2/7.5 评审与实现说明 | `UmaViewer_docs\7_2_7_5_integration_{strategy,implementation}.md` | 合并实施策略（评审通过稿）与实现说明、验收结果、偏差 |
| 提示词与动作表情实现说明 | `UmaViewer_docs\7_2_prompt_performance_implementation.md` | 拼接结构、目录口径、接口增补、3D 驱动、验收与回滚 |
| 动作表情目录与资源导出 | `server\catalog.py` / `UmaViewer_docs\verification\performance_catalog_dump.txt` | 24 项中文名、简述、normal/mini 资源键；资产只读盘点原始清单 |
| 全量资源库 | `server\data\performance_library.json` / `scripts\build_performance_library.py` | 3103 动作 + 115 表情，按盘点导出，供资源库面板添加 |
| 第十六轮实现说明 | `UmaViewer_docs\7_2_scroll_scale_library_implementation.md` | 输入框滚动、等比缩放、资源库与 12 项约束 |
| 官方设定人设表 | `效果演示\赛马娘官方设定_中文翻译.md` | 145 位角色官方设定中文译文，标题 `**日文名（中文译名）**` |
| 角色默认人设库 | `server\data\persona_library.json` / `scripts\build_persona_library.py` / `server\persona_library.py` | 145 条完整默认正文、导出脚本与运行时解析层；模板在 `server\persona\{template.md,samples_1001.md,default.md}` |
| 第十七轮实现说明 | `UmaViewer_docs\7_2_persona_library_implementation.md` | 数据与生成链路、按角色拼接、角色同步契约、验收与回滚 |
| 第十八轮实现说明 | `UmaViewer_docs\7_1_desktop_pet_implementation.md` §20 | 对话 token 显示、菜单让位、桌宠自主走动；验证日志 `verification\{token_wander_compile.log, token_wander_build.log}` |
| 侧面朝向修订 | `UmaViewer_docs\7_1_desktop_pet_implementation.md` §21 | 走动 / 跑动转侧面、结束回正面；验证日志 `verification\{side_yaw_compile.log, side_yaw_build.log}` |
| 第十九轮实现说明 | `UmaViewer_docs\7_1_desktop_pet_implementation.md` §22 | 右键菜单改版（左对齐 / 图标开关 / 查看器文案 / 分隔线）与散步模式开关；验证日志 `verification\{menu_restyle_compile.log, menu_restyle_build.log}` |
| 第二十轮实现说明 | `UmaViewer_docs\7_2_scroll_scale_library_implementation.md` §8 | 人设输入框滚动的根因修复（全量测高、拖动滚动、射线裁剪、打字跟随；同日晚修订 §8.4：全屏测高除以 `pixelsPerUnit`，否则 scaleFactor=2 下高度翻倍）；探针与日志 `Editor\PetUiScrollProbe.cs`、`verification\{persona_scroll_red.log, persona_scroll_green.log, persona_scroll_build.log, persona_scroll_scale_green.log, persona_scroll_scale_build.log}` |
| 菜单开关图标 | `Assets\DesktopPet\Resources\horseshoe_rainbow.png` | 源自 `效果演示\马蹄铁贴图\虹之蹄铁.png`，256×256 RGBA 透明背景，按 Sprite 导入（不压缩）；`PetTheme.MenuToggleIcon` 读取 |
| 人设库核对清单 | `UmaViewer_docs\verification\persona_library_check.txt` | 145 条覆盖率、译名一致性、占位符与解析校验结果 |
| 角色目录模块            | `Assets\DesktopPet\PetCharaCatalog.cs`              | 名单白名单过滤、专属服装发现与资源校验、默认服装、诊断导出                       |
| 权威名单与译名表        | `效果演示\可育成马娘及卫星马娘名单.md` / `Assets\DesktopPet\PetCharaNames.cs` | 145 位收录范围、主流译名、辅助查询别名与可育成/卫星分组的固化表                |
| 资源盘点              | `Assets\DesktopPet\Editor\PetDiagnostics.cs`         | 菜单 `DesktopPet/Dump Character Assets`、`DesktopPet/Dump Chara Catalog`、`DesktopPet/Dump Performance Catalog`（动作/表情） |
| 角色目录盘点            | `UmaViewer_docs\verification\chara_catalog_dump.txt` | 145 位角色逐行清单，含类别、别名、默认服装与 Q 版服装                         |
| 译名核对清单            | `UmaViewer_docs\verification\chara_names_diff.txt`   | 名单主流译名 vs 内置中文名表的 20 处修订与 13 位辅助别名                       |

### 3.2 Unity 引擎

| 项           | 值                                                                       |
| ----------- | ----------------------------------------------------------------------- |
| Unity 可执行文件 | `E:\Software\Unity\Editor\2022.3.62f3c1\2022.3.62f3c1\Editor\Unity.exe` |
| 项目 Unity 版本 | `2022.3.62f3c1`（`ProjectSettings/ProjectVersion.txt` 已与本机同步）            |
| 主场景         | `D:\UmaAIChat\UmaAIChat\Assets\Scenes\Version2.unity`                   |
| 运行方式        | Unity Hub 打开主项目 → 打开 `Assets/Scenes/Version2` → ▶ Play；配置已预置，无需改动       |
| 脚本后端        | `scriptingBackend.Standalone = Mono`（2026-12-04 由 IL2CPP 改；本机未安装 IL2CPP 模块） |
| 透明相关        | `preserveFramebufferAlpha=1`；运行时禁用主相机 `PostProcessLayer`/HDR 并强制 `backgroundColor.a=0` |
| 光标            | `defaultCursor: {fileID: 0}`；运行时 `Cursor.SetCursor(null, ...)` 复位为系统样式 |
| 侧边 UI        | 覆盖层呼出时按类型扩展窗口，角色保持视觉大小并移到一侧；靠屏幕边缘自动左右换向 |
| 查看器角色      | `ViewerCameraX = 0.6`（正值把角色放到右侧空白区，避开左侧对话面板） |
| 对话输入        | 发送按钮支持主键盘 / 小键盘 Enter；发送后自动保持输入焦点 |
| 相机取景        | `CameraMiniY=0.55`、`CameraNormalY=0.70 / Z=2.6`，保证脚 y=0 完整可见 |
| 查看器交互      | `PetViewerInteraction.cs`：左键拖动旋转模型（左拖→模型左转）、滚轮在 `[1.8,3.4]` 缩放（最远全身完整，拉近镜头抬向脸部、脚允许出画）、点击模型播放互动动作并回 idle |
| 换装            | 服装条按当前角色 + 当前体型列专属服装（查看器列 normal 全套，桌宠列 Q 版全套）；`CharaCostumes` 分角色、分体型持久化 |
| 切换模型          | 查看器右上入口 / 右键菜单；面板支持主流译名·辅助别名·日文名·ID 搜索与「全部 / 可育成 / 卫星」筛选；展示只用名单主流译名；桌宠下选择会自动切到查看器 |
| 角色列表滚轮      | `CharaScrollSensitivity=54`（行高 54px，一格约一行），`ScrollRect.inertia=false`；改 exe 同目录 `pet_config.json` 后重启生效；详见实现说明 §18 |
| 设置页滚轮        | `SettingsScrollSensitivity=120`（内容约 3500px、可视约 620px）；三处 `ScrollRect` 容器均由 `PetTheme.ScrollHitArea` 补透明射线面，空白区域也能滚轮与拖拽；详见 §19 |
| 查看器形态与缩放 | `ViewerReferenceWidth/Height=1280/800` 为固定窗口尺寸与 UI 参考分辨率；`ViewerFullscreen` 切换全屏；`PetWindowStyle` 移除 `WS_THICKFRAME/WS_MAXIMIZEBOX`：查看器固定窗口禁止拖边缩放，桌宠透明窗口必须保持无边框（2026-12-08 白框回归后修订，任何形态都不得再恢复该位）；`PetUI.ApplyScale` 设 `CanvasScaler.scaleFactor`，桌宠模式不缩放 |
| 人设输入框        | 嵌套 `ScrollRect` 挂在 `InputField` 祖先上（滚轮事件从 `pointerEnter` 向上找 `IScrollHandler`），右侧原生 `Scrollbar` 拖动，`PetTextScrollArea` 维护内容高度并在边界转发滚轮 |
| 查看器设置子页面      | 入口条仅「切换模型 / 设置 / 返回桌宠」；设置页容纳「她的设定」「动作与表情」、记忆系统、预留的自定义模型与自定义 LLM、禁止读取的应用、屏幕感知与隐私；`ViewerEntryNames` 两项 |
| 右键菜单版式        | 220×384；1px 细圆角青绿边框（`RoundedSmall`）、文字左对齐（内边距 58px）、「关闭」前 1px 分隔线；七行顺序：查看器 / 桌宠 → 切换模型 → 散步模式 → 屏幕感知 → 开机启动 → 最小化 → 分隔线 → 关闭；`MenuRowY(i)` 步长 52、行高 48；`PetUI.MenuHeight` 取 `max(MenuOverlayHeight, 384)` 兼容旧配置；开机启动 / 最小化两行仅桌宠模式显示 |
| 菜单开关图标        | 「散步模式」「屏幕感知」「开机启动」左侧 26×26 虹之蹄铁：开＝彩色不透明，关＝淡出 alpha 0.20；菜单文案不带 `: 开 / 关`；`PetTheme.MenuToggleIcon` 有 Sprite → Texture2D → 圆点占位三级回退 |
| 散步模式开关        | 右键菜单第三项；`PetUI.ToggleWander` 持久化 `WanderEnabled` 并经 `OnToggleWander` 通知 `PetRuntime.SetWanderEnabled`；关闭立即 `StopWanderLoop()` 中止协程、恢复 idle / 正面 / root motion，默认开 |
| 屏幕感知开关        | 右键菜单第四项「屏幕感知」；状态由图标表示，与 `PerceptionEnabled` 同步，默认关；设置页仍保留文字状态按钮                  |
| 对话 token 小字     | `PetUI.FormatTokens` 紧凑计数；`AppendMessage` 返回行 id，回复到达后 `SetRowTokens` 回填该轮输入；用户句显示「输入 x」，回复句显示「输出 x · 本轮 x · 累计 x」；服务端 `llm.py` 汇总 usage，字段见 `/v1/chat` 响应 |
| 菜单与面板互斥       | `PetUI.ShowMenu` 在桌宠模式先 `CloseChat()`；`HideMenu(restoreChat=true)` 用于纯关闭时恢复，切换模式 / 切换模型 / 退出 / 最小化等菜单项调用 `HideMenu()` 不恢复 |
| 开机启动开关        | `PetAutoStart`：advapi32 P/Invoke 读写 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 的 `UmaDesktopPet`（值为带引号的 exe 绝对路径），无需管理员权限、不碰 HKLM；注册表为状态权威，`pet_config.json` 的 `AutoStartEnabled` 只是启动时同步的镜像；菜单在 `RefreshMenuToggles` 里回读注册表决定蹄铁明暗 |
| 最小化 / 系统托盘    | `PetTrayIcon`：后台线程建不可见顶层消息窗口 + `Shell_NotifyIconW`，32×32 虹之蹄铁 BGRA → `CreateIconIndirect`（失败回退 exe 图标 / `IDI_APPLICATION`）；`WM_APP_TRAY` 收左/右键、`WM_TASKBARCREATED` 重挂图标；事件经加锁队列交给 `PetRuntime.Update`。`PetWindowStyle` 缓存主窗口句柄（隐藏后 `MainWindowHandle` 会变 Zero）并提供 `SetMainWindowVisible`；最小化时 `ShowWindow(SW_HIDE)` + 关主相机 + 停气泡/散步 + `PetUI.Suspended`，恢复时先改回折叠尺寸/位置再显示 |
| 自主走动            | `PetRuntime.WanderLoop/WanderOnce` + `PetModelPerformance.PlayHold/RestoreIdle`；默认 `WanderEnabled=true`、`WanderMoveWindow=true`、间隔 20–45s、跑步概率 0.35、走 55px/s、跑 130px/s、单段 ≤360px；走动期间 `Animator.applyRootMotion=false`，位移由 `UWC.windowPosition` 承担并同步 `_collapsedPos`；覆盖层 / 拖拽 / 加载中自动让位。配置见 `pet_config.json` 的 `Wander*` 项；走跑动作键取自 `verification\performance_catalog_dump.txt` 的 `NORMAL_TYPE00` / `MINI_TYPE00` |
| 走动侧面朝向        | `WanderSideYaw=90`（0=保持正面）、`WanderYawInvert=false`；向右走 yaw=-90 脸朝屏幕右、向左走 yaw=+90 脸朝屏幕左，结束 / 打断恢复正面；`PetRuntime.SetWanderYaw` 保存并恢复 `container.transform.rotation`，`LateUpdate` 每帧重压以对抗 Animator 写回。详见实现说明 §21 |
| 服务端进程托管       | `PetServerProcess`：发布期优先 `server\server.exe`，开发期用 `ServerExecutable/ServerArgs/ServerWorkDir`（backend 解释器）；编辑器跳过 |
| Q 版降级          | 7 位无 mini 资源的卫星马娘在桌宠模式加载正常体型并改用 `CameraNormalY/Z` 取景                      |
| 桌宠运行        | 直接运行 `Builds\Win64\DesktopPet\UmaDesktopPet.exe`；编辑器内看不到透明效果 |
| 桌宠构建        | `Unity.exe -quit -batchmode -projectPath "D:\UmaAIChat\UmaAIChat" -executeMethod DesktopPet.Editor.PetBuild.BuildWin64 -logFile <path>` |

### 3.3 马娘模型与游戏资源（只读红线）

资源根目录：`C:\Users\27556\AppData\LocalLow\Cygames\umamusume`

| 相对路径                                               | 内容                                                                                                                                                                      |
| -------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `meta`                                             | 167,247,872 字节，**加密数据库**（SQLite3MultipleCiphers）。前 16 字节为 salt，偏移 16 起为标准 SQLite 头（页大小 4096、保留字节 32）。`a` 表含 376,048 条资源索引，其中 `3d/chara/` 39,512 条、`3d/motion/` 98,613 条 |
| `master\master.mdb`                                | 46,075,904 字节，明文 SQLite，644 张表，`chara_data` 含 175 个角色                                                                                                                   |
| `dat\<哈希前两位>\<32位哈希>`                              | **角色模型本体**。1024 个子目录，文件无扩展名，明文 `UnityFS` / `AFS2` AssetBundle；由 `meta` 的 `n → h` 映射定位                                                                                   |
| `d\SaveData.db`                                    | 账号/存档数据，**绝对禁止读写**                                                                                                                                                      |
| `meta-journal`、`Player.log`、`Race\`、`screenimage\` | 客户端运行产物，不要修改或清理                                                                                                                                                         |

加密数据库读取机制（新版内核已内置，无需第三方工具）：

- `Assets/Scripts/UmaDatabase/UmaDatabaseController.cs`：先尝试明文 `metaDb.Open()`，失败则回退 `ReadMetaFromEncryptedDb()`。
- `Assets/Scripts/UmaDatabase/Sqlite3MC.cs` + `Assets/Plugins/sqlite3mc_x64.dll`：`cipher=3` + `sqlite3_key`。
- `Assets/Scripts/Config.cs`：内置 `DBBaseKey / DBKey / GlobalDBKey / ABKey`，`GenFinalKey()` 异或派生最终密钥。
- 数据路径拼接：`UmaDatabaseEntry.cs` 生成 `MainPath/dat/{哈希前2位}/{哈希}`；资源前缀常量在 `UmaDatabaseController.cs`（`3d/chara/body/`、`3d/chara/head/`、`3d/motion/` 等）。

已预置的 `Config.json` 关键项（**不要随意改动**）：

| 字段                         | 值                                                   | 原因                                                                      |
| -------------------------- | --------------------------------------------------- | ----------------------------------------------------------------------- |
| `MainPath`                 | `C:\Users\27556\AppData\LocalLow\Cygames\umamusume` | 活跃游戏数据目录                                                                |
| `WorkMode`                 | `0` (Default)                                       | README 明确目前只支持 Default；切 Standalone 会报 `Only Default mode is supported` |
| `Region`                   | `1` (Jp)                                            | 实测可解密的是日服 `DBKey`；若误判为 Global 会换用 `GlobalDBKey` 导致解密失败                  |
| `RegionDetectionPassed`    | `true`                                              | 跳过 `text_data` 自动地区检测，避免误判                                              |
| `DownloadMissingResources` | `false`                                             | 关闭自动下载，杜绝运行时向游戏数据目录写入文件                                                 |

**红线**：不得修改、删除、重命名、清理该目录下的任何文件，不得启动游戏客户端做验证，不得引入需要改动游戏客户端的第三方解密器或修改器（存在账号风险）。工程侧只以只读方式消费资源。

---

## 4. 关键代码索引（新版内核）

| 文件                                                           | 作用                                            |
| ------------------------------------------------------------ | --------------------------------------------- |
| `Assets/Scripts/UmaDatabase/UmaDatabaseController.cs`        | 资源索引加载、加密回退、master 表读取                        |
| `Assets/Scripts/UmaDatabase/Sqlite3MC.cs`                    | 加密库 P/Invoke 封装                               |
| `Assets/Plugins/sqlite3mc_x64.dll`                           | SQLite3MultipleCiphers 原生库（Editor/Win64 均已启用） |
| `Assets/Scripts/Config.cs`                                   | 数据路径、工作模式、地区、解密密钥                             |
| `Assets/Scripts/UmaAssetManager.cs`                          | AssetBundle 加载、缓存与依赖解析                        |
| `Assets/Scripts/UmaViewerMain.cs`                            | 启动时初始化配置、按前缀分类资源列表                            |
| `Assets/Scripts/UmaViewerBuilder.cs`                         | 角色模型（身体/头部/服装）组装                              |
| `Assets/Scripts/UmaViewerUI.cs`、`Assets/Scripts/Settings/`   | 查看器界面与设置面板                                    |
| `Assets/Scripts/AssetBundleDecryptor.cs`                     | 资源包解密（当前 `dat/` 为明文，暂不触发）                     |
| `Assets/StandaloneFileBrowser/`、`Assets/Plugins/RootMotion/` | 目录选择与 IK 依赖                                   |

### 4.1 桌宠层代码索引（2026-12-04 新增）

| 文件 | 作用 |
| --- | --- |
| `Assets/DesktopPet/PetRuntime.cs` | `AfterSceneLoad` 注入入口、双模式切换、窗口/相机/输入、mini 与 normal 角色加载 |
| `Assets/DesktopPet/PetCharaCatalog.cs` | 145 位马娘目录：名单白名单过滤、专属服装发现与资源校验、默认服装、诊断导出 |
| `Assets/DesktopPet/PetCharaNames.cs` | 名单固化的权威表：主流译名、辅助查询别名、日文原名、可育成/卫星分组 |
| `Assets/DesktopPet/PetUI.cs` | 动态创建主动气泡、聊天面板、右键菜单（左对齐版式、图标开关、散步模式 / 屏幕感知 / 开机启动 / 最小化）、查看器入口条、切换模型面板、设置子页面（含「她的设定」「动作与表情」）、服装条与 Toast |
| `Assets/DesktopPet/PetModelPerformance.cs` | 把回复中的动作/表情资源键落到 3D 模型，结束后回 idle 与复位表情；含全部 36 个 mini 表情索引 |
| `Assets/DesktopPet/PetTextScrollArea.cs` | 多行输入框内容高度、滚动条显隐与边界滚轮转发 |
| `Assets/DesktopPet/PetWindowStyle.cs` | Win32 窗口样式：查看器窗口模式禁用拖动缩放、主窗口句柄缓存与显示 / 隐藏（托盘） |
| `Assets/DesktopPet/PetAutoStart.cs` | 开机自启动：HKCU Run 注册表项读写（advapi32 P/Invoke） |
| `Assets/DesktopPet/PetTrayIcon.cs` | 系统托盘：消息线程、虹之蹄铁 HICON、`Shell_NotifyIconW`、左/右键事件队列 |
| `Assets/DesktopPet/PetTheme.cs` | 配色、程序化圆角 9-slice Sprite、中文字体、控件工厂 |
| `Assets/DesktopPet/PetChatService.cs` | `IChatService`、本地桩、`RemoteChatService` 真实 HTTP 实现与契约注释 |
| `Assets/DesktopPet/PetServerProcess.cs` | 服务端进程托管：端口探测、健康检查、拉起/复用、优雅收尾 |
| `Assets/DesktopPet/PetSettingsService.cs` | 设置页与右键菜单的 HTTP 协程封装及配置数据类 |
| `Assets/DesktopPet/PetConfig.cs` | `pet_config.json` 读写 |
| `Assets/DesktopPet/Editor/PetBuild.cs` | Win64 一键构建并复制 `Config.json` / `pet_config.json` |
| `Assets/DesktopPet/Editor/PetDiagnostics.cs` | 只读盘点：角色资产、切换模型目录导出 |
| `Assets/Kirurobo/UniWindowController/` | 透明/置顶/无边框/窗口位置尺寸（v0.9.3） |

---

## 5. 服务端与归档的 AI 对话层

### 5.1 服务端现状

**当前服务端为 `D:\UmaAIChat\UmaAIChatServerPy`（Python 3.11 / FastAPI，conda `backend`）**，2026-12-05 整体替换 Go 版并保留 `/v1/*` 契约与端口 32679；Go 源码冻结作对照。新增模块与端点详见 `UmaViewer_docs\7_2_7_5_integration_implementation.md`。

| 类别 | 端点 |
| --- | --- |
| 保留 | `POST /v1/chat`、`/v1/setSystemPrompt`、`/v1/clear`、GET/POST `/v1/vits-fast` 与 `/v1/gpt-sovits`、`GET /` |
| 新增 | `GET /v1/health`、`GET /v1/proactive/pull`、`POST` 与 `GET /v1/perception/status`、`GET /v1/config`、`POST /v1/config/llm`、`POST /v1/shutdown` |
| 提示词与设定 | `GET/POST /v1/config/persona`（可选 `?chara=`）、`GET/POST /v1/config/actions`；`POST /v1/chat` 增加可选 `chara` 与返回 `Action/Face` 等资源键 |
| 角色同步 | `POST /v1/config/chara`，JSON `{"chara":"主流译名"}`；同步当前角色给默认人设与后台主动发言，角色变化时清上下文 |
| 资源库 | `GET /v1/config/actions/library?kind=&q=&page=&size=`；`POST /v1/config/actions` 支持 `add/remove/toggle`，每类启用上限 12 |
| 配置 | `server.toml` 单一入口（合并原两份 toml），追加 `[persona]`、`[performance]`（含 `selected`、`disabled`）；密钥经 `scripts\init_server_config.py` 或设置页写入，`GET /v1/config` 掩码回显 |

原版 `D:\UmaAIChat\UmaAIChatServer`，Go 1.23 + Echo，`app.go` 注册：

| 路由 | 功能 |
| --- | --- |
| `POST /v1/chat` | 提问 + 情绪列表 + 目标语言，返回 `Message / Emotion / Translate` |
| `POST /v1/setSystemPrompt`、`POST /v1/clear` | 系统提示词与上下文管理 |
| `GET` 与 `POST /v1/vits-fast`、`GET` 与 `POST /v1/gpt-sovits` | TTS 探活与 wav 合成 |

`API/OpenAI`、`VITS-fast`、`GPT-Sovits/`、`Config/`、`Utils/` 为对应实现。配置文件 `config.toml` 在首次运行时生成，Go 版未运行故当前不存在。依赖 OpenAI 兼容 API（聊天/情绪/翻译三套配置）与本地 TTS。

### 5.2 归档的客户端 AI 层

位于 `UmaAIChat_legacy\Assets\Scripts\Chat\`，按**旧版** UmaViewer API 编写，直接放回新版内核不保证可编译，需先做接口适配。

| 文件                       | 职责                                                        |
| ------------------------ | --------------------------------------------------------- |
| `WebClient.cs`           | 固定端点 `http://127.0.0.1:32679/v1`                          |
| `Main.cs`                | 发送流程、情绪列表拼装、返回分发（文字/语音/动作）                                |
| `Prompt.cs`              | 读取 `StreamingAssets/Prompt/{角色ID}.txt`                    |
| `CharacterInfo.cs`       | 读取 `StreamingAssets/CharacterAnimation/{角色ID}.json` 动作表情表 |
| `AnimationController.cs` | 情绪 → 面部 morph / 动作 / 眨眼切换                                 |
| `VoicePlayer.cs`         | TTS 请求排队与播放                                               |

归档配置：`Prompt/` 6 个角色提示词（1001、1011、1015、1025、1059、1085），`CharacterAnimation/` 4 个角色动作表 + `Default.json`（1025、1059 会回退默认表），`CharacterDefault/1011.json`，`AnimationMap.json`。

归档桌宠窗口：`Kirurobo\UniWindowController`（透明、置顶、鼠标穿透，含 Windows x86/x64 原生 DLL）。旧场景曾配置 `_isTransparent=1`，但透明窗口依赖原生窗口句柄，**仅在构建后的 exe 生效，Unity 编辑器内看不到**。

---

## 6. 运行与回滚

| 操作      | 方法                                                                                  |
| ------- | ----------------------------------------------------------------------------------- |
| 启动查看器   | Unity 2022.3.62f3c1 打开 `D:\UmaAIChat\UmaAIChat` → `Assets/Scenes/Version2` → ▶ Play |
| 回滚到替换前  | 删除 `D:\UmaAIChat\UmaAIChat`，将 `D:\UmaAIChat\backup\UmaAIChat` 复制回原位                 |
| 恢复 AI 层 | 从 `UmaAIChat_legacy` 取回源码后，需适配新版内核 API 并重新接入场景                                      |
| 编译验证    | `Unity.exe -batchmode -quit -projectPath "D:\UmaAIChat\UmaAIChat" -logFile <path>`  |
| 桌宠构建    | 见 3.2；或 Unity 菜单 `DesktopPet/Build Win64`                                    |
| 桌宠回滚    | 删除 `Assets\DesktopPet\` 与 `Assets\Kirurobo\`、删除工程根 `pet_config.json`；还原 `ProjectSettings.asset` 的 5 个字段（见实现说明 §2.3） |

---

## 7. 后续开发需求（Backlog）

目标是将项目开发为完整产品。§7.1 第一阶段、§7.2、§7.3 与 §7.5 已实现（实现说明见 `UmaViewer_docs\`）；§7.4 部分功能待实现。

### 7.1 真正的桌面宠物（第一阶段已实现，2026-12-04）

| 模式 | 已交付 |
| --- | --- |
| 桌宠 | 透明无边框、置顶、左键拖动、Q 版小人自动加载并待机、主动对话气泡（停留 5–15 s 后消失）、左键单击呼出聊天面板、右键菜单（查看器 / 切换模型 / 散步模式 / 屏幕感知 / 关闭）；明确不做穿透 |
| 查看器 | 正常体型、常驻对话面板、用户发送与模型回复展示（本地桩）、**切换模型已实现**（§16 / §17，名单 145 位马娘 + 按角色服装）、记忆系统 / 自定义人设 / 自定义模型 3 个预留入口、隐藏原场景复杂 UI |

约束与边界：

- 第八轮「切换模型」已实现，第九轮按权威名单修订收录范围与译名：分类口径、服装校验、按角色记忆与 Q 版降级见实现说明 §16 / §17；目录盘点 `UmaViewer_docs\verification\chara_catalog_dump.txt`，译名核对 `chara_names_diff.txt`。
- **对话层已接通（2026-12-05）**：界面仍只依赖 `IChatService`，默认注册 `RemoteChatService`；后端契约（表单 `prompt/emotion/language`，响应 `Message/Emotion/Translate`）保持不变，`EnableRemoteChat=false` 回退本地桩。
- 采用「复用归档 UniWindowController + 运行时注入 + 单 exe 双模式」；不改 `Version2.unity`、`EditorBuildSettings.asset`、`Config.json` 与现有 C# 源码。
- 第二轮修复（实机反馈）：黑框（framebuffer alpha + 相机后处理）、自定义光标、UI 侧面呼出（动态扩展窗口）。`TransparentMode=Alpha`，若仍有底色框可改 `ColorKey` 后重启 exe，无需重建。
- 第四轮：右键菜单失焦自动收起（`OnApplicationFocus` + `Application.isFocused` 兜底）；切换到查看器时窗口强制屏幕居中、切回桌宠恢复原位置；启动画面改 Static、清空 3.5 s 自定义 logo 并尝试关闭官方 splash 开关（2022 Personal 下能否彻底删除需实机确认）。详见实现说明 §11。
- 剩余 P1：鼠标穿透、系统托盘、多显示器适配、拖拽残影复核、启动开销优化、语音输入按钮、Unity 启动画面彻底删除（需 Unity 6 或 Pro 许可）。
- 第三轮修复：拖拽改用屏幕绝对光标坐标（原用窗口内坐标导致反馈震荡）；菜单/气泡/对话按类型分配窗口尺寸并紧贴角色；靠屏幕边缘自动左右换向；扩窗时补偿窗口位置使角色屏幕坐标不变。详见实现说明 §10。
- 文档：策略评审稿 `UmaViewer_docs\7_1_desktop_pet_strategy.md`；实现说明与验收清单 `UmaViewer_docs\7_1_desktop_pet_implementation.md`。

### 7.2 屏幕感知与双向对话（已实现，2026-12-05）

- 读取当前屏幕内容（截图 / OCR / 可访问性信息），据此**主动向用户说话**。
- 同时支持**用户主动发消息**给桌宠。
- 需覆盖：触发策略与节流、主动/被动两条对话通路、屏幕内容的隐私边界与用户可控开关。
- 实现：Python 服务端 L1/L2 采集 + 变化检测/稳定确认/冷却/每日上限；主动通路轮询 `GET /v1/proactive/pull`；默认关闭、右键菜单开关、设置页黑名单与采样间隔；允许云端 LLM，自定义 LLM 与禁止读取应用两类接口已开放。提示词拼接、自定义设定与动作表情见 `UmaViewer_docs\7_2_prompt_performance_implementation.md`。

### 7.3 记忆系统

- 已实施（2026-12-15）。[7.3 记忆系统技术方案](UmaAIChat/UmaViewer_docs/7_3_memory_strategy.md) 含接口、轮换算法和验收。默认 `[memory].context_window=65536`，输入按 UTF-8 字节保守估算。取消 16 轮硬限制，按预算或空闲 6 小时自动轮换，用户无新建会话入口。
- 客户端 `PetChatHistory` 逐条保存本机展示记录，发布版为 `%LOCALAPPDATA%\UmaAIChat\chat-history.jsonl` 明文，编辑器文件名加 `-dev`。重启恢复消息顺序和用量，默认显示末尾。历史仅供显示，不重发给模型。服务端短期状态驻内存。
- 长期记忆存放在同目录的 `memory.sqlite3`，全库最多 99 条，按当前角色和通用项检索。设置页支持添加、查看和确认删除。对话及屏幕两条定时提取通路默认关闭。屏幕提取仅传标准活动词。主动搭话不带聊天原文。
- 验证命令见方案 §9，Unity 探针及构建日志 `UmaViewer_docs/verification/history_{probe,build,server_build}.log`。PyInstaller 需保持 conda 版 sqlite3.dll 覆盖。

### 7.4 语音、自定义人设、自定义模型

- 语音：TTS 输出，可选 ASR 输入；现有 `/v1/vits-fast`、`/v1/gpt-sovits` 接口可复用。
- 自定义人设：**已实现**（2026-12-05，2026-12-06 第十七轮修订）：145 位角色默认正文由官方设定译文导出，按当前角色选取；`[persona].name/user_title/text` 为全局自定义项，非空时优先于角色默认正文，切换角色不改动；设置页「她的设定」可编辑与恢复默认（回到当前角色默认）；名字留空取素材包角色名，称呼留空不特别称呼。归档的 `Prompt/{id}.txt` 仍可作自定义起点。
- 自定义模型：LLM 后端可配置（OpenAI 兼容 API、Ollama 等，已实现 `POST /v1/config/llm`）；替换/扩展 3D 角色模型资源仍为预留。

### 7.5 客户端与服务端整合（已实现，2026-12-05）

- 原现状：Unity 客户端与 Go 服务端为两个独立程序，需分别启动，服务端另有 `config.toml`；客户端硬编码端口 `32679`。
- 目标：合并为单一进程或单一分发包；至少实现一键启动、统一配置、统一生命周期与退出管理。
- 需覆盖：进程拉起与守护、端口与配置统一、打包/安装脚本、发布产物结构。
- 实现方案与结果：`UmaAIChat\UmaViewer_docs\7_2_7_5_integration_{strategy,implementation}.md`；决策结论见评审稿 §8。
- 实现：Unity exe 内托管 Python 后台进程（健康检查、复用、优雅收尾），单分发包一键启动；服务端配置合并为 `server.toml` 并由启动层校正端点；PyInstaller onedir 打包与发布目录组装脚本已完成。严格单进程未做，按原文口径落到单分发包。

---

## 8. 开发约束

1. **只读红线**：游戏数据目录（见 3.3）只读，尤其 `d\SaveData.db`。任何写入、清理、解密工具引入都需单独确认。
2. **变更前备份**：结构性改动前先确认备份可用，保留可回滚路径。
3. **配置保护**：`Config.json` 的 `WorkMode`、`Region`、`RegionDetectionPassed`、`DownloadMissingResources` 为已验证的正确值，改动前需重新验证解密结果。
4. **文档维护**：项目状态、路径或需求发生变化时，就地更新本文件。
