using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using Kirurobo;

namespace DesktopPet
{
    /// <summary>
    /// 发布版 ReleaseLogGate 会关闭 Debug.unityLogger，桌面端排障改写独立的
    /// pet_runtime.log（exe 同目录），便于构建产物实机验证时定位问题。
    /// </summary>
    internal static class PetLog
    {
        private static string FilePath
        {
            get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "pet_runtime.log")); }
        }

        public static void Write(string message)
        {
            try
            {
                File.AppendAllText(FilePath,
                    DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine);
            }
            catch (Exception) { }
        }
    }

    public enum PetMode
    {
        Pet,
        Viewer
    }

    /// <summary>
    /// 运行时注入入口。AfterSceneLoad 保证场景 EventSystem / ViewerMain 已完成 Awake，
    /// 且不会新建第二个 EventSystem。不改变任何场景文件。
    /// </summary>
    public static class DesktopPetBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            PetLog.Write("Boot: AfterSceneLoad");
            if (UnityEngine.Object.FindObjectOfType<PetRuntime>() != null) return;
            var go = new GameObject("[DesktopPet]");
            UnityEngine.Object.DontDestroyOnLoad(go);
            if (EventSystem.current == null)
            {
                var esGo = new GameObject("[DesktopPet]EventSystem");
                esGo.transform.SetParent(go.transform, false);
                esGo.AddComponent<EventSystem>();
                esGo.AddComponent<StandaloneInputModule>();
            }
            var main = UmaViewerMain.Instance;
            if (main != null && main.WaitingForGamePath)
            {
#if !PET_DUAL_P0
                if (!string.IsNullOrWhiteSpace(PetConfig.Load().CustomModelPath))
                {
                    StartRuntime(go);
                    return;
                }
#endif
                PetLog.Write("Game resources unavailable, waiting for folder selection");
                PetGamePathPanel.ShowStartup(go.transform, main, path => StartRuntime(go, path));
                return;
            }
            StartRuntime(go);
        }

        private static void StartRuntime(GameObject go, string modelPath = null)
        {
#if PET_DUAL_P0
            go.AddComponent<PetDualPrototype>();
#else
            go.AddComponent<PetRuntime>().StartupModelPath = modelPath;
#endif
        }
    }

    /// <summary>
    /// 双模式主控制器：窗口、相机、模型加载、输入分发、对话转发。
    /// 桌宠界面在运行时叠加，不改动 Version2 场景。
    /// </summary>
    public class PetRuntime : MonoBehaviour
    {
        private PetConfigData _cfg;
        private PetUI _ui;
        private IChatService _chat;
        /// <summary>本地递增请求编号：角色切换 / 重入时废弃旧回调（§3.2.4）。</summary>
        private int _chatRequestSerial;
        private string _chatRequestChara;
        /// <summary>角色同步协程序号：切换模型后旧协程立即退出（§8.2）。</summary>
        private int _syncCharaSerial;
        private UniWindowController _uwc;
        private PetMode _mode;
        private bool _loading;
        private bool _windowApplied;
        private bool _loaded;
        private bool _expanded;
        private Coroutine _bubbleLoop;

        // 自主走动：窗口平移由 UWC 负责，动作由 PetModelPerformance 播放循环走/跑 clip。
        private Coroutine _wanderCo;
        private bool _wanderActive;
        private bool _rootMotionSaved;
        private bool _rootMotionValue;

        // 走动期间的侧面朝向：保存原 rotation，结束后恢复正面。
        private Transform _wanderContainer;
        private Quaternion _wanderSavedRotation = Quaternion.identity;
        private bool _wanderRotationSaved;
        private float _wanderYaw;

        // 覆盖层布局状态
        private PetOverlayKind _overlayKind = PetOverlayKind.None;
        private float _expandedW;
        private float _expandedH;
        private Vector2 _petCenter;
        private Vector2 _menuWindowOrigin;
        private Vector2 _scaleAnchor;
        private Rect _scaleWorkArea;
        private bool _scaleDirty;
        private bool _overlayProjection;
        private Vector2 _collapsedPos;
        private bool _collapsedPosValid;

        // BUG-001 修复：扩窗过渡协程与过渡期间被临时关闭的角色渲染器
        private Coroutine _overlayWindowCo;
        private readonly List<Renderer> _transitionHiddenRenderers = new List<Renderer>();

        // 系统托盘：最小化时隐藏窗口与相机，靠托盘消息的独立线程唤回。
        private bool _trayHidden;
        private Camera _trayHiddenCamera;
        private float _trayMenuGraceUntil;
        // 托盘右键菜单模式：菜单窗口贴托盘图标弹出、隐藏角色渲染器；
        // 关闭后按进入前的状态（最小化 / 桌宠折叠）恢复。
        private bool _trayMenuActive;
        private bool _trayMenuWasHidden;

        // 拖拽状态（使用屏幕绝对坐标，避免窗口内坐标造成的反馈震荡）
        private Vector2 _dragStartCursor;
        private Vector2 _dragStartWindow;
        private Vector2 _downPos;
        private bool _leftDown;
        private bool _dragging;
        private bool _downOnUI;
        private bool _suppressClick;
        private int _savedFrameRate;
        private float _menuOpenedAt;
        private string _currentCostumeId = "00";
        private PetViewerInteraction _interaction;
        private PetModelPerformance _performance;
        private PetVoice _voice;
        internal PetCustomModel CustomModel { get; private set; }
        internal string StartupModelPath { private get; set; }
        private bool MissingGame => UmaViewerMain.Instance != null && UmaViewerMain.Instance.WaitingForGamePath;

        // 切换模型：角色目录、当前角色、Q 版缺失时的降级标志、跨模式打开面板的挂起请求。
        private List<PetCharaInfo> _catalog = new List<PetCharaInfo>();
        private PetCharaInfo _charaInfo;
        private bool _petUsesNormalBody;
        private bool _charaPanelPending;

        public PetMode Mode { get { return _mode; } }
        public bool IsLoading { get { return _loading; } }

        private bool UseColorKey
        {
            get { return string.Equals(_cfg.TransparentMode, "ColorKey", StringComparison.OrdinalIgnoreCase); }
        }

        private bool UiOnRight
        {
            get { return !string.Equals(_cfg.PetExpandedSide, "Left", StringComparison.OrdinalIgnoreCase); }
        }

        private void Start()
        {
            _cfg = PetConfig.Load();

            // 收录与译名均以权威名单为准：非名单角色（如 1139 NPC）回退到默认马娘，
            // 配置中残留的旧译名在启动时校正并落盘一次。
            bool cfgDirty = false;
            if (!PetCharaNames.IsListed(_cfg.CharaId))
            {
                PetLog.Write("Chara id not in roster, fallback to 1001: " + _cfg.CharaId);
                _cfg.CharaId = 1001;
                _cfg.CurrentCostumeId = "00";
                cfgDirty = true;
            }
            var preset = PetCharaNames.Get(_cfg.CharaId);
            if (preset != null && _cfg.CharacterName != preset.Cn)
            {
                _cfg.CharacterName = preset.Cn;
                cfgDirty = true;
            }
            if (cfgDirty) PetConfig.Save(_cfg);

            // 注册表是开机启动状态权威，启动时把镜像同步进配置（不反向覆盖注册表）。
            _cfg.AutoStartEnabled = PetAutoStart.IsEnabled();

            _mode = _cfg.StartInPetMode ? PetMode.Pet : PetMode.Viewer;
            string savedCostume = _cfg.GetCharaCostume(_cfg.CharaId, _mode == PetMode.Pet);
            _currentCostumeId = !string.IsNullOrEmpty(savedCostume)
                ? savedCostume
                : (string.IsNullOrEmpty(_cfg.CurrentCostumeId) ? "00" : _cfg.CurrentCostumeId);
            _expandedW = _cfg.PetSize.x;
            _expandedH = _cfg.PetSize.y;
            PetLog.Write("Start: mode=" + _mode + ", charaId=" + _cfg.CharaId +
                         ", transparent=" + _cfg.TransparentMode +
                         ", petSize=" + (int)_cfg.PetSize.x + "x" + (int)_cfg.PetSize.y +
                         ", editor=" + Application.isEditor);
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                PetLog.Write("UNHANDLED: " +
                             (e.ExceptionObject != null ? e.ExceptionObject.ToString() : "?"));

            Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
            Cursor.visible = true;

            HideLegacyUI();
            DisableCameraExtras();
            SetupUI();
            SetupInteraction();
            SetupPerformance();

            var stub = new StubChatService(_cfg.StubReplies);
            _chat = _cfg.EnableRemoteChat
                ? (IChatService)new RemoteChatService(_cfg.ChatEndpoint, _cfg.ChatTimeoutSeconds,
                    _cfg.ChatEmotionCsv, () => _cfg.CharacterName)
                : stub;
            PetServerProcess.Ensure(this, _cfg);
            _ui.SyncPerception();
            StartCoroutine(SyncCharaRoutine());

            SetupWindow();
            InitTrayIcon();
            ApplyWindowForMode(_mode == PetMode.Pet);
            ApplyCharacterLayout();
            _ui.SetMode(_mode == PetMode.Pet);
            _ui.SetOverlayRect(new Rect(0, 0, 0, 0), UiOnRight,
                (int)_cfg.PetSize.x, (int)_cfg.PetSize.y);
            if (_mode == PetMode.Pet) { StartBubbleLoop(); StartWanderLoop(); }

            StartCoroutine(LoadInitialModel());
            StartCoroutine(DiagnoseTransparency());
            _ui.SetFullscreenState(_cfg.ViewerFullscreen);
            ApplyViewerFullscreenAtStart();
            if (UmaViewerMain.Instance != null && UmaViewerMain.Instance.GamePathSaveFailed)
                _ui.ShowToast("游戏路径仅本次有效，请检查 Config.json 写入权限");
        }

        // ---------------------------------------------------------------- 初始化

        internal static void HideLegacyUI()
        {
            foreach (var c in Resources.FindObjectsOfTypeAll<Canvas>())
            {
                if (c != null && c.gameObject.scene.IsValid()) c.enabled = false;
            }
            var ground = GameObject.Find("Ground");
            if (ground != null) ground.SetActive(false);
        }

        internal static void DisableCameraExtras()
        {
            var cam = Camera.main;
            if (cam == null) return;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            foreach (var mb in cam.GetComponents<MonoBehaviour>())
            {
                if (mb == null) continue;
                var n = mb.GetType().Name;
                if (n == "CameraOrbit" || n == "TransformGizmo" ||
                    n.Contains("PostProcess") || n.Contains("ImageEffect") ||
                    n.Contains("PostImageEffect"))
                {
                    mb.enabled = false;
                }
            }
        }

        private void SetupUI()
        {
            var uiGo = new GameObject("[DesktopPet]UI");
            uiGo.transform.SetParent(transform, false);
            _ui = uiGo.AddComponent<PetUI>();
            _ui.Build(_cfg);
            _voice = uiGo.AddComponent<PetVoice>();
            _voice.Init(_cfg, _ui);
            _ui.ApplyCustomModel = ChangeCustomModel;
            _ui.OnSubmit += OnChatSubmit;
            _ui.OnRequestViewer += () => SwitchMode(PetMode.Viewer);
            _ui.OnRequestPet += () => SwitchMode(PetMode.Pet);
            _ui.OnRequestQuit += Quit;
            _ui.OnSelectCostume += SetCostume;
            _ui.OnSelectChara += SetChara;
            _ui.OnRequestCharaPanel += RequestCharaPanel;
            _ui.OnPreviewPerformance += item =>
            {
                if (CustomModel != null) CustomModel.Trigger(item.name);
                else if (_performance != null) _performance.Preview(item);
            };
            _ui.OnToggleFullscreen += ToggleFullscreen;
            _ui.OnToggleWander += SetWanderEnabled;
            _ui.OnPetScaleChanged += PreviewPetScale;
            _ui.OnMenuClosed += SavePetScale;
            _ui.OnToggleAutoStart += on => { _cfg.AutoStartEnabled = on; PetConfig.Save(_cfg); };
            _ui.OnRequestMinimize += MinimizeToTray;
        }

        /// <summary>托盘图标常驻：即使处于查看器或最小化状态，左右键动作也能唤回。</summary>
        private void InitTrayIcon()
        {
#if !UNITY_EDITOR
            PetWindowStyle.CacheMainWindow();
            PetTrayIcon.Init("赛马娘桌宠（左键唤出 · 右键菜单）");
#endif
        }

        private void SetupInteraction()
        {
            var go = new GameObject("[DesktopPet]ViewerInteraction");
            go.transform.SetParent(transform, false);
            _interaction = go.AddComponent<PetViewerInteraction>();
            _interaction.Init(_cfg, this);
        }

        private void SetupPerformance()
        {
            var go = new GameObject("[DesktopPet]ModelPerformance");
            go.transform.SetParent(transform, false);
            _performance = go.AddComponent<PetModelPerformance>();
            _performance.Init(_cfg, _cfg.CharaId);
        }

        /// <summary>
        /// 当前模式下该角色真正可加载的专属服装：查看器用 normal 全套；
        /// 桌宠用 Q 版专属服装；没有 Q 版模型的卫星马娘降级用 normal 服装 + 正常体型。
        /// 服装均由 PetCharaCatalog 逐项校验过资源完整性，不会载入通用服装。
        /// </summary>
        private List<string> ListCostumeIds()
        {
            if (_charaInfo == null) return new List<string> { "00" };
            if (_mode == PetMode.Pet && _charaInfo.HasMini)
                return new List<string>(_charaInfo.MiniCostumes);
            return new List<string>(_charaInfo.Costumes);
        }

        /// <summary>桌宠且角色有 Q 版模型时才加载 mini，否则加载正常体型。</summary>
        private bool EffectiveMini()
        {
            return _mode == PetMode.Pet && (_charaInfo == null || _charaInfo.HasMini);
        }

        public void SetCostume(string costumeId)
        {
            if (CustomModel != null || _loading || string.IsNullOrEmpty(costumeId)) return;
            if (!ListCostumeIds().Contains(costumeId)) return;
            if (costumeId == _currentCostumeId) return;
            _currentCostumeId = costumeId;
            _cfg.CurrentCostumeId = costumeId;
            _cfg.SetCharaCostume(_cfg.CharaId, costumeId, EffectiveMini());
            PetConfig.Save(_cfg);
            PetLog.Write("Costume: chara=" + _cfg.CharaId + ", id=" + costumeId);
            if (_ui != null) _ui.SetCostumeSelection(costumeId);
            StartCoroutine(LoadCharacterRoutine(EffectiveMini()));
        }

        /// <summary>切换模型：更新角色、按角色恢复服装、刷新标题与服装条，再重新加载模型。</summary>
        public void SetChara(int id)
        {
            if (_loading)
            {
                _ui.ShowToast("模型加载中，请稍候");
                if (_mode == PetMode.Viewer) _ui.OpenCharaPanel();
                return;
            }
            var info = PetCharaCatalog.Find(_catalog, id);
            if (info == null) { _ui.ShowToast("角色目录中没有该角色"); return; }
            if (id == _cfg.CharaId && _loaded && CustomModel == null)
            {
                _ui.ShowToast("当前已经是「" + info.DisplayName + "」");
                return;
            }

            // 废弃在途对话回调：旧回复不得补入气泡 / 播放动作 / 关闭新一轮等待态（§3.2.4）。
            if (_ui != null) _ui.CancelPending();
            _voice.StopAll();
            ClearCustomModel();

            _cfg.CharaId = id;
            _cfg.CharacterName = info.DisplayName;
            _charaInfo = info;
            _petUsesNormalBody = _mode == PetMode.Pet && !info.HasMini;
            bool useMini = EffectiveMini();

            string saved = _cfg.GetCharaCostume(id, useMini);
            bool savedValid = useMini ? info.HasMiniCostume(saved) : info.HasCostume(saved);
            if (!string.IsNullOrEmpty(saved) && savedValid)
            {
                _currentCostumeId = saved;
            }
            else if (useMini)
            {
                _currentCostumeId = info.DefaultMiniCostumeId;
            }
            else
            {
                _currentCostumeId = info.DefaultCostumeId;
            }

            _cfg.CurrentCostumeId = _currentCostumeId;
            _cfg.SetCharaCostume(id, _currentCostumeId, useMini);
            PetConfig.Save(_cfg);
            StartCoroutine(SyncCharaRoutine());

            _ui.SetCurrentChara(id, info.DisplayName);
            _ui.RefreshSettings();
            _ui.ShowToast("已切换到「" + info.DisplayName + "」 · " + info.KindLabel + " · " +
                          info.Costumes.Count + " 套服装" + (info.HasMini ? "" : "（无 Q 版，桌宠显示正常体型）"));
            if (_interaction != null) _interaction.SetCharaId(id);
            if (_performance != null) _performance.SetCharaId(id);
            RefreshCostumeBar();
            PetLog.Write("Chara: " + id + " " + info.DisplayName +
                         ", kind=" + info.KindLabel + ", costume=" + _currentCostumeId +
                         ", mini=" + EffectiveMini());
            StartCoroutine(LoadCharacterRoutine(EffectiveMini()));
        }

        /// <summary>桌宠模式的右键菜单入口：先切到查看器，加载完成后自动打开角色面板。</summary>
        private void RequestCharaPanel()
        {
            if (MissingGame) { _ui.ShowToast("切换内置角色需要游戏资源"); return; }
            if (CustomModel != null && _catalog.Count == 0)
            {
                EnsureCatalog(UmaViewerMain.Instance);
                if (_catalog.Count == 0) { _ui.ShowToast("内置角色目录尚未就绪"); return; }
            }
            if (_mode == PetMode.Pet)
            {
                if (_loading) { _ui.ShowToast("模型加载中，请稍候"); return; }
                _charaPanelPending = true;
                SwitchMode(PetMode.Viewer);
                return;
            }
            _ui.OpenCharaPanel();
        }

        private void RefreshCostumeBar()
        {
            if (_ui != null) _ui.SetCostumes(_charaInfo,
                CustomModel == null ? ListCostumeIds() : new List<string>(), _currentCostumeId);
        }

        private void SetupWindow()
        {
#if !UNITY_EDITOR
            var go = new GameObject("[DesktopPet]Window");
            go.transform.SetParent(transform, false);
            _uwc = go.AddComponent<UniWindowController>();
            _uwc.isHitTestEnabled = false;
            _uwc.hitTestType = UniWindowController.HitTestType.None;
            _uwc.autoSwitchCameraBackground = true;
            _uwc.keyColor = new Color32(0, 0, 0, 255);
            _uwc.transparentType = UseColorKey
                ? UniWindowController.TransparentType.ColorKey
                : UniWindowController.TransparentType.Alpha;
#endif
        }

        // ---------------------------------------------------------------- 窗口

        /// <summary>窗口模式的固定尺寸；参考分辨率只用于 UI 等比缩放。</summary>
        private Vector2 ViewerWindowedSize()
        {
            int w = _cfg.ViewerReferenceWidth > 0 ? _cfg.ViewerReferenceWidth : 1280;
            int h = _cfg.ViewerReferenceHeight > 0 ? _cfg.ViewerReferenceHeight : 800;
            return new Vector2(w, h);
        }

        private Vector2 CurrentSize()
        {
            if (_mode == PetMode.Viewer) return ViewerWindowedSize();
            return new Vector2(_expandedW, _expandedH);
        }

        private void ForceTransparentBackground()
        {
            var cam = Camera.main;
            if (cam == null) return;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = UseColorKey ? new Color(0f, 0f, 0f, 1f) : Color.clear;
        }

        private void ApplyWindowForMode(bool pet)
        {
#if !UNITY_EDITOR
            if (_uwc == null) return;
            _uwc.isHitTestEnabled = false;
            _uwc.hitTestType = UniWindowController.HitTestType.None;
            _uwc.isTransparent = pet;
            // 桌宠是 UWC 的 borderless 透明窗口，必须保持 WS_THICKFRAME / WS_MAXIMIZEBOX 关闭。
            // 只依赖 UWC 不够：从查看器切回时窗口样式可能已被改写，余下的缩放边框会让
            // Windows 重新绘制白色圆角背景与阴影（即白框），这里同步清一次。
            if (pet) PetWindowStyle.SetResizable(false);
            // 桌宠不在任务栏占位（托盘是唯一常驻入口）；查看器（含全屏重建后的默认样式）有任务栏图标。
            PetWindowStyle.SetShowInTaskbar(!pet);
            if (_windowApplied)
            {
                _uwc.isClickThrough = false;
                _uwc.isTopmost = pet && _cfg.Topmost;
                _uwc.windowSize = CurrentSize();
            }
#endif
            if (pet) ForceTransparentBackground();
        }

        private static Rect ScaledPetRect(Vector2 center, Vector2 size, Rect work)
        {
            Vector2 origin = center - size * 0.5f;
            origin.x = Mathf.Clamp(Mathf.Round(origin.x), work.xMin, Mathf.Max(work.xMin, work.xMax - size.x));
            origin.y = Mathf.Clamp(Mathf.Round(origin.y), work.yMin, Mathf.Max(work.yMin, work.yMax - size.y));
            return new Rect(origin, size);
        }

        private void PreviewPetScale(int percent)
        {
            if (_mode != PetMode.Pet || !_collapsedPosValid || percent == _cfg.PetScalePercent) return;
            if (!_scaleDirty)
            {
                _scaleAnchor = _collapsedPos + _cfg.PetSize * 0.5f;
                _scaleWorkArea = PetWindowStyle.WorkArea(_scaleAnchor);
                _scaleDirty = true;
            }
            _cfg.PetScalePercent = percent;
            var pet = ScaledPetRect(_scaleAnchor, _cfg.PetSize, _scaleWorkArea);
            _collapsedPos = pet.position;
            if (_trayMenuActive || !_expanded) return;
            // 滑动期间仅更新投影，原生窗口与菜单保持静止。
            _petCenter = pet.center - _menuWindowOrigin;
            ApplyCharacterLayout();
        }

        private void SavePetScale()
        {
            if (!_scaleDirty) return;
            _scaleDirty = false;
            SaveWindowPosition();
        }

        /// <summary>
        /// 按覆盖层类型扩展窗口。窗口 = 角色区 + 间距 + 该覆盖层尺寸 + 留白；
        /// 同时补偿窗口位置使角色在屏幕上的绝对位置不变，并依据屏幕剩余空间自动左右换向。
        /// </summary>
        private void ApplyOverlay(PetOverlayKind kind)
        {
            _overlayKind = kind;
            float W0 = _cfg.PetSize.x;
            float H0 = _cfg.PetSize.y;

            if (kind == PetOverlayKind.None)
            {
                _expanded = false;
                _expandedW = W0;
                _expandedH = H0;
                if (_uwc != null && _windowApplied)
                {
                    SetPetWindowMasked(new Vector2(W0, H0),
                        _collapsedPosValid ? _collapsedPos : _uwc.windowPosition);
                }
                ApplyCharacterLayout();
                _ui.SetOverlayRect(new Rect(0, 0, 0, 0), UiOnRight, (int)W0, (int)H0);
                return;
            }

            float uiW, uiH;
            switch (kind)
            {
                case PetOverlayKind.Menu:
                    uiW = Mathf.Max(PetUI.PetMenuWidth, _cfg.MenuOverlayWidth); uiH = PetUI.MenuHeight(_cfg); break;
                case PetOverlayKind.Bubble:
                    uiW = Mathf.Max(240, _cfg.BubbleOverlayWidth); uiH = Mathf.Max(150, _cfg.BubbleOverlayHeight); break;
                default:
                    uiW = Mathf.Max(340, _cfg.ChatOverlayWidth); uiH = Mathf.Max(300, _cfg.ChatOverlayHeight); break;
            }
            if (!_collapsedPosValid)
            {
                _collapsedPos = (_uwc != null && _windowApplied)
                    ? _uwc.windowPosition
                    : new Vector2(Mathf.Max(0, _cfg.WindowX), Mathf.Max(0, _cfg.WindowY));
                _collapsedPosValid = true;
            }

            var pet = new Rect(_collapsedPos, new Vector2(W0, H0));
            var area = PetWindowStyle.WorkArea(pet.center);
            // 菜单一次性预留最大预览范围，贴边时为向屏幕内放大留足空间。
            var bounds = pet;
            if (kind == PetOverlayKind.Menu)
            {
                var largest = ScaledPetRect(pet.center, _cfg.PetSizeAt(PetConfigData.MaxPetScale), area);
                bounds.min = Vector2.Min(pet.min, largest.min);
                bounds.max = Vector2.Max(pet.max, largest.max);
            }
            var layout = PetOverlayLayout.Calculate(bounds, area, new Vector2(uiW, uiH), UiOnRight,
                Mathf.Max(0, _cfg.PetOverlayGap),
                new Vector2(Mathf.Max(0, _cfg.PetOverlayMarginX), Mathf.Max(0, _cfg.PetOverlayMarginY)),
                kind == PetOverlayKind.Menu ? PetUI.PetMenuWidth : 240f);
            _expanded = true;
            _expandedW = layout.Window.width;
            _expandedH = layout.Window.height;
            _petCenter = pet.center - layout.Window.position;
            if (kind == PetOverlayKind.Menu) _menuWindowOrigin = layout.Window.position;

            if (_uwc != null && _windowApplied)
                SetPetWindowMasked(layout.Window.size, layout.Window.position);
            ApplyCharacterLayout();
            _ui.SetOverlayRect(layout.Panel, layout.OnRight, (int)_expandedW, (int)_expandedH);
            PetLog.Write("Overlay: " + kind + ", win=" + layout.Window +
                         ", uiRight=" + layout.OnRight + ", area=" + area);
        }

        // ---------------------------------------------------------------- 扩窗过渡（BUG-001 修复）

        /// <summary>
        /// BUG-001：桌宠覆盖层（气泡 / 菜单 / 对话面板）呼出与收起时窗口尺寸突变，
        /// DWM 在 Unity 后缓冲重建完成前（1–3 帧）会把旧一帧按新窗口矩形拉伸，
        /// 角色被横向拉宽并瞬间出现在错误位置，观感即「位置与动作突变」。
        /// 修复：改尺寸当帧先把整窗 alpha 置 0（仅 Alpha 透明模式），并临时关闭
        /// 角色渲染，等 Screen 尺寸跟上窗口、以目标布局渲出至少一帧后再淡入恢复。
        /// 两道遮罩互为兜底：整窗 alpha 若在个别机器不生效，角色渲染关闭也保证
        /// 被拉伸的旧帧基本是透明的；等待与淡入均带帧数 / 超时上限，任何情况下
        /// 不会停留在隐藏状态。纯移动窗口不会拉伸旧帧，直接移动即可，无需过渡。
        /// </summary>
        private void SetPetWindowMasked(Vector2 size, Vector2 pos, bool showCharacterAfter = true)
        {
            if (_uwc == null || !_windowApplied) return;

            var client = _uwc.clientSize;
            if ((int)client.x == (int)size.x && (int)client.y == (int)size.y)
            {
                _uwc.windowPosition = pos;
                if (!showCharacterAfter) SetCharacterRenderersHidden(true);
                return;
            }

            if (_overlayWindowCo != null) StopCoroutine(_overlayWindowCo);
            _overlayWindowCo = StartCoroutine(OverlayWindowRoutine(size, pos, showCharacterAfter));
        }

        private IEnumerator OverlayWindowRoutine(Vector2 size, Vector2 pos, bool showCharacterAfter)
        {
            // ColorKey 模式下 LWA_ALPHA 会顶掉颜色键透明，禁用整窗淡入淡出，
            // 只靠关闭角色渲染器遮罩；Alpha 模式（当前默认运行模式）两道遮罩并用。
            bool useFade = !UseColorKey;

            // 上一段过渡被打断时先把状态收干净，避免重复隐藏或从脏 alpha 继续淡入。
            SetCharacterRenderersHidden(false);

            if (useFade) _uwc.alphaValue = 0f;
            SetCharacterRenderersHidden(true);

            int beforeW = Screen.width;
            int beforeH = Screen.height;
            _uwc.windowSize = size;
            _uwc.windowPosition = pos;
            PetLog.Write("Overlay window: " + beforeW + "x" + beforeH + " -> " +
                         size.x + "x" + size.y + ", pos=" + pos + ", fade=" + useFade);

            // 等 Unity 后缓冲跟上新窗口尺寸（或尺寸本来一致）；最长 0.5 秒兜底。
            float guard = 0f;
            int frames = 0;
            while (frames < 45)
            {
                if (Screen.width != beforeW || Screen.height != beforeH) break;
                if (Screen.width == (int)size.x && Screen.height == (int)size.y) break;
                guard += Time.unscaledDeltaTime;
                if (guard > 0.5f) break;
                frames++;
                yield return null;
            }
            if (Screen.width != (int)size.x || Screen.height != (int)size.y)
                PetLog.Write("Overlay window: settle timeout, screen=" +
                             Screen.width + "x" + Screen.height);
            // 隐藏状态下再渲一帧，确保恢复显示时看到的首帧已是目标布局。
            yield return null;

            if (showCharacterAfter) SetCharacterRenderersHidden(false);
            if (useFade)
            {
                const float fadeInSeconds = 0.12f;
                frames = 0;
                for (float t = 0f; t < fadeInSeconds && frames < 30;
                     t += Time.unscaledDeltaTime)
                {
                    _uwc.alphaValue = Mathf.Clamp01(t / fadeInSeconds);
                    frames++;
                    yield return null;
                }
                // 只有确用过整窗 alpha 才回写 1；ColorKey 模式全程不触碰
                // LWA_ALPHA，避免顶掉颜色键透明。
                _uwc.alphaValue = 1f;
            }
            _overlayWindowCo = null;
        }

        /// <summary>
        /// 过渡期间临时关闭当前角色渲染器；只恢复由本类关闭的那些，
        /// 不会碰模型里本来就关闭的部件（如隐藏的服装件）。
        /// </summary>
        private void SetCharacterRenderersHidden(bool hidden)
        {
            if (hidden)
            {
                if (_transitionHiddenRenderers.Count > 0) return;
                var builder = UmaViewerBuilder.Instance;
                var container = builder != null ? builder.CurrentUMAContainer : null;
                Transform root = CustomModel != null ? CustomModel.transform : container != null ? container.transform : null;
                if (root == null) return;
                foreach (var r in root.GetComponentsInChildren<Renderer>(false))
                {
                    if (r != null && r.enabled)
                    {
                        r.enabled = false;
                        _transitionHiddenRenderers.Add(r);
                    }
                }
            }
            else
            {
                for (int i = 0; i < _transitionHiddenRenderers.Count; i++)
                {
                    var r = _transitionHiddenRenderers[i];
                    if (r != null) r.enabled = true;
                }
                _transitionHiddenRenderers.Clear();
            }
        }

        /// <summary>
        /// 切换模式等会直接重设窗口尺寸的路径先收尾过渡状态，
        /// 保证角色渲染与窗口 alpha 不残留在隐藏值。
        /// </summary>
        private void ForceOverlayWindowCleanup()
        {
            if (_overlayWindowCo != null)
            {
                StopCoroutine(_overlayWindowCo);
                _overlayWindowCo = null;
            }
            if (_uwc != null && _windowApplied && _uwc.alphaValue < 1f) _uwc.alphaValue = 1f;
            SetCharacterRenderersHidden(false);
        }

        private void SaveWindowPosition()
        {
            if (!_collapsedPosValid) return;
            _cfg.WindowX = Mathf.RoundToInt(_collapsedPos.x);
            _cfg.WindowY = Mathf.RoundToInt(_collapsedPos.y);
            PetConfig.Save(_cfg);
        }

        /// <summary>切换到查看器时强制把窗口放到屏幕正中。</summary>
        private void CenterViewerWindow()
        {
#if !UNITY_EDITOR
            if (_uwc == null || !_windowApplied) return;
            float sw = Screen.currentResolution.width;
            float sh = Screen.currentResolution.height;
            var size = ViewerWindowedSize();
            float w = size.x;
            float h = size.y;
            float x = Mathf.Max(0f, (sw - w) * 0.5f);
            float y = Mathf.Max(0f, (sh - h) * 0.5f);
            _uwc.windowPosition = new Vector2(x, y);
            PetLog.Write("Viewer centered: pos=" + new Vector2(x, y) +
                         ", screen=" + new Vector2(sw, sh));
#endif
        }

        /// <summary>查看器只有两种形态：固定 1280×800 窗口与全屏，均不接受用户拖边缩放。</summary>
        private void ToggleFullscreen()
        {
            if (_mode != PetMode.Viewer || _loading) return;
            StartCoroutine(ApplyFullscreen(!_cfg.ViewerFullscreen));
        }

        private int _fullscreenSerial;

        private IEnumerator ApplyFullscreen(bool fullscreen, bool remember = true)
        {
            int serial = ++_fullscreenSerial;
            if (remember)
            {
                _cfg.ViewerFullscreen = fullscreen;
                PetConfig.Save(_cfg);
                _ui.SetFullscreenState(fullscreen);
            }
            yield return null;
            if (serial != _fullscreenSerial) yield break;
#if !UNITY_EDITOR
            var size = ViewerWindowedSize();
            if (fullscreen)
            {
                PetWindowStyle.SetResizable(true);
                Screen.SetResolution(Screen.currentResolution.width, Screen.currentResolution.height,
                    FullScreenMode.FullScreenWindow);
            }
            else
            {
                Screen.SetResolution((int)size.x, (int)size.y, FullScreenMode.Windowed);
                for (int i = 0; i < 3; i++) yield return null;
                if (serial != _fullscreenSerial || _trayMenuActive) yield break;
                if (_uwc != null && _windowApplied)
                {
                    if (_mode == PetMode.Pet)
                    {
                        // SetResolution 会重建窗口，透明与无边框状态必须在重建后重设，
                        // 否则从全屏查看器切回桌宠同样会留下白色窗口底。
                        ApplyWindowForMode(true);
                        if (_ui.CurrentOverlay != PetOverlayKind.None)
                        {
                            ApplyOverlay(_ui.CurrentOverlay);
                            yield break;
                        }
                        RestorePetWindowPosition();
                    }
                    else
                    {
                        _uwc.windowSize = size;
                        CenterViewerWindow();
                    }
                }
            }
#endif
            PetLog.Write("Viewer fullscreen=" + fullscreen);
            var uiSize = _mode == PetMode.Pet
                ? _cfg.PetSize
                : ViewerWindowedSize();
            _ui.SetOverlayRect(new Rect(0, 0, 0, 0), UiOnRight,
                (int)uiSize.x, (int)uiSize.y);
        }

        private void ApplyViewerFullscreenAtStart()
        {
            // 全屏直接退出后 Unity 可能按上次全屏状态启动，UWC 此时无法设置桌宠尺寸和位置。
            // 按启动目标恢复原生窗口，不覆盖用户下次进入查看器时的偏好。
            bool fullscreen = _mode == PetMode.Viewer && _cfg.ViewerFullscreen;
            if (fullscreen || Screen.fullScreen)
                StartCoroutine(ApplyFullscreen(fullscreen, false));
        }

        /// <summary>从查看器切回桌宠时，回到用户原来摆放的位置。</summary>
        private void RestorePetWindowPosition()
        {
#if !UNITY_EDITOR
            if (_collapsedPosValid && _uwc != null && _windowApplied)
                _uwc.windowPosition = _collapsedPos;
#endif
        }

        // ---------------------------------------------------------------- 相机与角色布局

        private void ApplyCamera(bool mini)
        {
            if (!mini)
            {
                var cam = Camera.main;
                if (cam != null)
                {
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = PetTheme.ViewerBackdrop;
                }
            }
            ApplyCharacterLayout();
        }

        private void ApplyCharacterLayout()
        {
            var cam = Camera.main;
            if (cam == null) return;

            bool pet = _mode == PetMode.Pet;
            bool useInteraction = !pet && _interaction != null;
            // 无 Q 版模型的卫星马娘在桌宠窗口里以正常体型显示，改用 normal 取景参数。
            float petY = _petUsesNormalBody ? _cfg.CameraNormalY : _cfg.CameraMiniY;
            float petZ = _petUsesNormalBody ? _cfg.CameraNormalZ : _cfg.CameraMiniZ;
            // 保持折叠时的相机高度和距离，边缘展开由偏轴投影补偿。
            float y = pet ? petY
                          : (useInteraction ? _interaction.CurrentCameraY : _cfg.CameraNormalY);
            float z = pet ? petZ
                          : (useInteraction ? _interaction.CurrentCameraZ : _cfg.CameraNormalZ);
            float x = pet ? 0f : _cfg.ViewerCameraX;
            cam.transform.position = new Vector3(x, y, z);
            cam.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            cam.fieldOfView = _cfg.CameraFov;
            cam.allowHDR = false;
            cam.allowMSAA = false;

            if (pet) ForceTransparentBackground();
            else
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = PetTheme.ViewerBackdrop;
            }

            if (pet && _expanded)
            {
                cam.projectionMatrix = PetOverlayLayout.Projection(_cfg.CameraFov, cam.nearClipPlane,
                    cam.farClipPlane, _cfg.PetSize.y, _petCenter, CurrentSize());
                _overlayProjection = true;
            }
            else if (_overlayProjection)
            {
                cam.ResetProjectionMatrix();
                _overlayProjection = false;
            }
        }

        // ---------------------------------------------------------------- 模型加载

        private IEnumerator LoadInitialModel()
        {
            string path = StartupModelPath ?? _cfg.CustomModelPath;
            if (!string.IsNullOrWhiteSpace(path))
                yield return LoadCustom(path, StartupModelPath == null);
            if (CustomModel != null) yield break;
            if (!MissingGame) yield return LoadCharacterRoutine(_mode == PetMode.Pet);
            else
            {
                // 没有游戏资源且外部文件失效时仍保留可交互的修复入口。
                SwitchMode(PetMode.Viewer);
                _ui.OpenSettingsPanel();
            }
        }

        private void ChangeCustomModel(string path)
        {
            if (_loading) { _ui.ShowToast("模型加载中，请稍候"); return; }
            if (!string.IsNullOrEmpty(path))
            {
                StartCoroutine(LoadCustom(path, false));
                return;
            }
            if (MissingGame) { _ui.ShowToast("恢复内置角色需要先设置游戏资源路径并重启"); return; }
            if (CustomModel == null && string.IsNullOrEmpty(_cfg.CustomModelPath))
            {
                _ui.ShowToast("正在使用内置角色");
                return;
            }
            StartCoroutine(RestoreBuiltin());
        }

        private IEnumerator RestoreBuiltin()
        {
            // 资源索引或预加载失败时保留仍可用的自定义实例与配置。
            _interaction.SetCharaId(_cfg.CharaId);
            yield return LoadCharacterRoutine(EffectiveMini());
            var builder = UmaViewerBuilder.Instance;
            if (builder == null || builder.CurrentUMAContainer == null ||
                builder.CurrentUMAContainer.GetComponentInChildren<Renderer>() == null)
            {
                if (builder != null && builder.CurrentUMAContainer != null) builder.UnloadUma();
                _petUsesNormalBody = false;
                ApplyCharacterLayout();
                _ui.ShowToast("内置角色加载失败，请检查游戏资源");
                yield break;
            }
            ClearCustomModel();
            RefreshCostumeBar();
            _ui.ShowToast(PetConfig.Save(_cfg) ? "已恢复角色模型" : "恢复仅本次生效，配置写入失败");
        }

        private void ClearCustomModel()
        {
            _cfg.CustomModelPath = "";
            _ui.ModelField("");
            if (CustomModel == null) return;
            CustomModel.Release();
            CustomModel = null;
            Resources.UnloadUnusedAssets();
        }

        private IEnumerator LoadCustom(string path, bool startup)
        {
            _loading = true;
            PetCustomModel model = null;
            string error = null;
            yield return PetCustomModel.Load(path, (result, message) => { model = result; error = message; });
            _loading = false;
            if (model == null)
            {
                _ui.ShowToast(error ?? "模型加载失败");
                PetLog.Write("Custom model load failed: " + error);
                yield break;
            }

            _interaction.SetCharaId(_cfg.CharaId);
            _performance.SetCharaId(_cfg.CharaId);
            var builder = UmaViewerBuilder.Instance;
            if (builder != null && builder.CurrentUMAContainer != null) builder.UnloadUma();
            ClearCustomModel();
            CustomModel = model;
            _cfg.CustomModelPath = path;
            _ui.ModelField(path);
            _petUsesNormalBody = false;
            model.Fit(_cfg, _mode == PetMode.Pet);
            ApplyCharacterLayout();
            RefreshCostumeBar();
            _loaded = true;
            if (!startup) _ui.ShowToast(PetConfig.Save(_cfg) ? "自定义模型已加载" : "模型仅本次生效，配置写入失败");
            PetLog.Write("Custom model loaded");
        }

        private void EnsureCatalog(UmaViewerMain main)
        {
            if (main == null || main.AbList == null || main.AbList.Count == 0) return;
            // 资源索引就绪后构建一次角色目录：只收可育成 + 卫星马娘，排除 NPC 与路人。
            if (_catalog.Count == 0)
            {
                try
                {
                    _catalog = PetCharaCatalog.Build(UmaDatabaseController.Instance, main.AbList,
                        (cid, sub) =>
                        {
                            var costume = main.Costumes != null
                                ? main.Costumes.FirstOrDefault(x => x.CharaId == cid && x.BodyTypeSub == sub)
                                : null;
                            return costume != null ? costume.DressName : string.Empty;
                        });
                    _ui.SetCharaCatalog(_catalog, _cfg.CharaId);
                    var summary = PetCharaCatalog.DumpLines(_catalog);
                    PetLog.Write("Catalog: " + string.Join(" / ", summary.Take(4).ToArray()));
                }
                catch (Exception e)
                {
                    PetLog.Write("ERROR: catalog build failed: " + e);
                }
            }
        }

        private IEnumerator LoadCharacterRoutine(bool mini)
        {
            if (_loading) yield break;
            _loading = true;

            UmaViewerMain main = null;
            UmaViewerBuilder builder = null;
            float waited = 0f;
            const float readyTimeout = 45f;
            while (waited < readyTimeout)
            {
                main = UmaViewerMain.Instance;
                builder = UmaViewerBuilder.Instance;
                if (main != null && main.AbList != null && main.AbList.Count > 0 &&
                    main.Characters != null && main.Characters.Count > 0 &&
                    builder != null && builder.ShaderList != null && builder.ShaderList.Count > 0)
                {
                    break;
                }
                waited += Time.unscaledDeltaTime;
                yield return null;
            }

            if (main == null || main.AbList == null || main.AbList.Count == 0 || builder == null)
            {
                PetLog.Write("ERROR: viewer resource index not ready");
                _loading = false;
                yield break;
            }

            if (builder.ShaderList == null || builder.ShaderList.Count == 0)
            {
                if (main.AbList.TryGetValue("shader", out var shaderEntry))
                {
                    var sb = UmaAssetManager.LoadAssetBundle(shaderEntry, true);
                    if (sb != null) builder.ShaderList = new List<Shader>(sb.LoadAllAssets<Shader>());
                }
            }

            EnsureCatalog(main);

            _charaInfo = PetCharaCatalog.Find(_catalog, _cfg.CharaId);
            if (_charaInfo == null)
            {
                // 目录异常时退化为单角色，保证当前配置的角色仍可按旧路径加载；
                // 译名与分类仍取权威名单。
                var fallbackPreset = PetCharaNames.Get(_cfg.CharaId);
                _charaInfo = new PetCharaInfo
                {
                    Id = _cfg.CharaId,
                    JpName = fallbackPreset != null ? fallbackPreset.Jp : _cfg.CharacterName,
                    CnName = fallbackPreset != null ? fallbackPreset.Cn : string.Empty,
                    Aliases = fallbackPreset != null ? fallbackPreset.Aliases : new string[0],
                    Kind = fallbackPreset != null ? fallbackPreset.Kind : PetCharaKind.Playable,
                    DefaultCostumeId = _currentCostumeId
                };
                _charaInfo.Costumes.Add(_currentCostumeId);
                _charaInfo.CostumeNames[_currentCostumeId] = "默认制服";
            }
            _petUsesNormalBody = _mode == PetMode.Pet && !_charaInfo.HasMini;
            mini = EffectiveMini();
            _ui.SetCurrentChara(_cfg.CharaId, _charaInfo.DisplayName);

            // 服装必须属于当前角色 / 当前体型的可用集合，避免沿用上一位角色的服装 id。
            var available = ListCostumeIds();
            if (available.Count > 0 && !available.Contains(_currentCostumeId))
            {
                _currentCostumeId = mini
                    ? _charaInfo.DefaultMiniCostumeId
                    : _charaInfo.DefaultCostumeId;
                if (!available.Contains(_currentCostumeId)) _currentCostumeId = available[0];
                _cfg.CurrentCostumeId = _currentCostumeId;
                _cfg.SetCharaCostume(_cfg.CharaId, _currentCostumeId, mini);
                PetConfig.Save(_cfg);
                PetLog.Write("Costume fallback: " + _currentCostumeId);
            }

            var chara = main.Characters.FirstOrDefault(c => c.Id == _cfg.CharaId)
                        ?? new CharaEntry { Id = _cfg.CharaId };
            if (string.IsNullOrEmpty(chara.Name)) chara.Name = _charaInfo.DisplayName;
            var preload = BuildPreloadList(main, chara, mini, _currentCostumeId);
            PetLog.Write("Preload: mini=" + mini + ", entries=" + preload.Count +
                         ", shaderList=" + (builder.ShaderList != null ? builder.ShaderList.Count : 0));

            builder.UnloadUma();
            builder.CurrentHead = null;
            // 换装时避免沿用上一套头模：IsHeadFix 会读取 Builder.CurrentHead，
            // CurrentHeadCostumeId 则会作为 haedCostumeId 传进 LoadNormalUma。
            var uiRef = UmaViewerUI.Instance;
            if (uiRef != null) uiRef.CurrentHeadCostumeId = string.Empty;

            float guard = 0f;
            while (UmaAssetManager.LoadCoroutine != null && guard < 30f)
            {
                guard += Time.unscaledDeltaTime;
                yield return null;
            }

            bool done = false;
            UmaAssetManager.PreLoadAndRun(preload, () =>
            {
                try
                {
                    StartCoroutine(builder.LoadUma(chara, _currentCostumeId, mini, string.Empty));
                    ApplyCharacterLayout();
                    RefreshCostumeBar();
                    _loaded = true;
                    PetLog.Write("Character loaded: mini=" + mini + ", id=" + _cfg.CharaId +
                                 ", name=" + _charaInfo.DisplayName +
                                 ", kind=" + _charaInfo.KindLabel +
                                 ", costume=" + _currentCostumeId +
                                 ", normalBodyInPet=" + _petUsesNormalBody);
                }
                catch (Exception e)
                {
                    PetLog.Write("ERROR: character assembly failed: " + e);
                }
                done = true;
            });

            guard = 0f;
            while (!done && guard < 45f)
            {
                guard += Time.unscaledDeltaTime;
                yield return null;
            }
            if (!done) PetLog.Write("WARN: preload timed out");

            _loading = false;
            if (_charaPanelPending && _mode == PetMode.Viewer)
            {
                _charaPanelPending = false;
                _ui.OpenCharaPanel();
            }
        }

        internal static List<UmaDatabaseEntry> BuildPreloadList(UmaViewerMain main, CharaEntry chara, bool mini, string costumeId)
        {
            var list = new List<UmaDatabaseEntry>();
            int id = chara.Id;

            if (mini)
            {
                string cid = costumeId;
                AddByPrefix(list, main.AbChara, $"3d/chara/mini/body/mbdy{id}_{cid}/");
                AddByPrefix(list, main.AbChara, $"3d/chara/mini/head/mchr{id}_{cid}/");
                if (cid != "00")
                    AddByPrefix(list, main.AbChara, $"3d/chara/mini/body/mbdy{id}_00/");
                AddByPrefix(list, main.AbChara, $"3d/chara/mini/head/mchr{id}_00/");
                AddByPrefix(list, main.AbChara, "3d/chara/mini/head/mchr0001_00/");
                try
                {
                    var data = UmaDatabaseController.ReadCharaData(chara);
                    int tailId = data != null ? Convert.ToInt32(data["tail_model_id"]) : 0;
                    if (tailId > 0)
                        AddByPrefix(list, main.AbChara, $"3d/chara/mini/tail/mtail{tailId:0000}_00/");
                }
                catch (Exception) { }

                if (main.AbList.TryGetValue(
                    $"3d/motion/mini/event/body/chara/chr{id}_00/anm_min_eve_chr{id}_00_idle01_loop",
                    out var miniIdle)) list.Add(miniIdle);
            }
            else
            {
                AddByPrefix(list, main.AbChara, UmaDatabaseController.BodyPath, id.ToString());
                AddByPrefix(list, main.AbChara, UmaDatabaseController.HeadPath, id.ToString());
                try
                {
                    var ui = UmaViewerUI.Instance;
                    var tailPath = ui != null ? ui.getCharaTailPath(chara) : string.Empty;
                    if (!string.IsNullOrEmpty(tailPath)) AddByPrefix(list, main.AbChara, tailPath);
                }
                catch (Exception) { }

                if (main.AbList.TryGetValue("3d/animator/drivenkeylocator", out var dkl)) list.Add(dkl);
                if (main.AbList.TryGetValue(
                    $"3d/motion/event/body/chara/chr{id}_00/anm_eve_chr{id}_00_idle01_loop",
                    out var idle)) list.Add(idle);
            }

            return list.Where(e => e != null).Distinct().ToList();
        }

        private static void AddByPrefix(List<UmaDatabaseEntry> list, List<UmaDatabaseEntry> source, string prefix)
        {
            if (source == null || string.IsNullOrEmpty(prefix)) return;
            list.AddRange(source.Where(e => e != null && e.Name != null && e.Name.StartsWith(prefix)));
        }

        private static void AddByPrefix(List<UmaDatabaseEntry> list, List<UmaDatabaseEntry> source,
            string prefix, string contains)
        {
            if (source == null || string.IsNullOrEmpty(prefix)) return;
            list.AddRange(source.Where(e => e != null && e.Name != null &&
                                            e.Name.StartsWith(prefix) && e.Name.Contains(contains)));
        }

        // ---------------------------------------------------------------- 诊断

        private IEnumerator DiagnoseTransparency()
        {
            yield return new WaitForSeconds(3f);
            yield return new WaitForEndOfFrame();
            var cam = Camera.main;
#if !UNITY_EDITOR
            PetLog.Write("DIAG: transparent=" + (_uwc != null && _uwc.isTransparent) +
                         ", type=" + (_uwc != null ? _uwc.transparentType.ToString() : "none") +
                         ", client=" + (_uwc != null ? _uwc.clientSize.ToString() : "none") +
                         ", clear=" + (cam != null ? cam.clearFlags.ToString() : "none") +
                         ", bg=" + (cam != null ? cam.backgroundColor.ToString() : "none") +
                         ", hdr=" + (cam != null && cam.allowHDR));
#endif
        }

        // ---------------------------------------------------------------- 模式切换

        public void SwitchMode(PetMode mode)
        {
            if (_loading) return;
            if (mode == PetMode.Pet && MissingGame && CustomModel == null)
            {
                _ui.ShowToast("请先在设置中加载可用模型");
                return;
            }
            if (_loaded && _mode == mode) return;
            // 模式切换会直接重设窗口尺寸，先收尾可能仍在进行的扩窗过渡，
            // 避免协程拿着旧尺寸 / 旧窗口句柄状态继续等待或残留隐藏 alpha。
            ForceOverlayWindowCleanup();
            if (_mode == PetMode.Viewer && mode == PetMode.Pet && _cfg.ViewerFullscreen)
                StartCoroutine(ApplyFullscreen(false));

            _mode = mode;
            _expanded = false;
            _overlayKind = PetOverlayKind.None;
            _expandedW = _cfg.PetSize.x;
            _expandedH = _cfg.PetSize.y;
            PetLog.Write("SwitchMode: " + mode);
            bool pet = mode == PetMode.Pet;
            ApplyWindowForMode(pet);
            if (pet) RestorePetWindowPosition();
            else if (_cfg.ViewerFullscreen) StartCoroutine(ApplyFullscreen(true));
            else CenterViewerWindow();
            ApplyCamera(pet);
            _ui.SetMode(pet);
            if (_interaction != null) _interaction.ResetRotation();
            RefreshCostumeBar();
            _ui.SetOverlayRect(new Rect(0, 0, 0, 0), UiOnRight,
                pet ? (int)_cfg.PetSize.x : (int)ViewerWindowedSize().x,
                pet ? (int)_cfg.PetSize.y : (int)ViewerWindowedSize().y);
            if (pet) { StartBubbleLoop(); StartWanderLoop(); }
            else { StopBubbleLoop(); StopWanderLoop(); }
            if (CustomModel != null)
            {
                CustomModel.Fit(_cfg, pet);
                if (_charaPanelPending && !pet)
                {
                    _charaPanelPending = false;
                    _ui.OpenCharaPanel();
                }
            }
            else if (!MissingGame) StartCoroutine(LoadCharacterRoutine(pet));
        }

        private void Quit()
        {
            SaveWindowPosition();
            PetTrayIcon.Shutdown();
            PetServerProcess.Shutdown();
            Application.Quit();
        }

        // ---------------------------------------------------------------- 系统托盘

        /// <summary>
        /// 菜单「最小化」：隐藏窗口到系统托盘。窗口隐藏后 3D 模型自然不可见，
        /// 同时关掉主相机停止渲染与主动发言 / 散步循环，让后台只保留托盘消息线程。
        /// </summary>
        private void MinimizeToTray()
        {
            if (_trayHidden) return;
            // 防御：托盘图标线程不在运行（如 P/Invoke 失败、Explorer 崩溃后未能重挂）时
            // 禁止最小化——否则窗口隐藏后没有任何入口能唤回，应用会"凭空消失"。
            if (!PetTrayIcon.IsRunning)
            {
                PetLog.Write("Tray: minimize rejected, tray icon not running");
                if (_ui != null) _ui.ShowBubble("托盘图标不可用，暂时无法最小化", 3f);
                return;
            }
            _trayHidden = true;
            _voice.StopAll();
            ForceOverlayWindowCleanup();
            if (_ui != null)
            {
                _ui.Suspended = true;
                _ui.HideMenu();
                _ui.HideBubble();
            }
            // 清掉可能残留的拖拽 / 点击状态，隐藏期间 Update 会提前返回。
            if (_dragging) Application.targetFrameRate = _savedFrameRate > 0 ? _savedFrameRate : 60;
            _leftDown = false;
            _dragging = false;
            _suppressClick = false;
            StopBubbleLoop();
            StopWanderLoop();
            SaveWindowPosition();
            var cam = Camera.main;
            if (cam != null && cam.enabled)
            {
                cam.enabled = false;
                _trayHiddenCamera = cam;
            }
            PetWindowStyle.CacheMainWindow();
            PetWindowStyle.SetMainWindowVisible(false);
            PetLog.Write("Tray: minimized, window hidden");
        }

        /// <summary>
        /// 托盘左键＝直接呼出桌宠；右键＝进入托盘菜单模式：窗口贴托盘图标弹出菜单、
        /// 隐藏角色渲染器，菜单关闭后按进入前的状态（最小化 / 桌宠折叠）恢复。
        /// </summary>
        private void OnTrayAction(PetTrayAction action, int menuX, int menuY)
        {
            bool withMenu = action == PetTrayAction.Menu;
            PetLog.Write("Tray: action=" + action + ", hidden=" + _trayHidden +
                         ", cursor=" + menuX + "," + menuY);

            if (withMenu)
            {
                ShowTrayMenuAt(menuX, menuY);
                return;
            }

            // 菜单还开着时左键＝收起菜单并恢复原状态，再按常规唤出流程处理。
            if (_trayMenuActive)
            {
                _trayMenuActive = false;
                if (_ui != null) _ui.HideMenu();
                EndTrayMenu();
            }

            if (_trayHidden)
            {
                _trayHidden = false;
                if (_trayHiddenCamera != null)
                {
                    _trayHiddenCamera.enabled = true;
                    _trayHiddenCamera = null;
                }
                ForceOverlayWindowCleanup();
                if (_ui != null) _ui.Suspended = false;
                _expanded = false;
                _overlayKind = PetOverlayKind.None;
                _expandedW = _cfg.PetSize.x;
                _expandedH = _cfg.PetSize.y;
                if (_uwc != null && _windowApplied)
                {
                    _uwc.windowSize = CurrentSize();
                    if (_collapsedPosValid) _uwc.windowPosition = _collapsedPos;
                    _uwc.isTopmost = (_mode == PetMode.Pet) && _cfg.Topmost;
                }
                ApplyCharacterLayout();
                if (_ui != null)
                    _ui.SetOverlayRect(new Rect(0, 0, 0, 0), UiOnRight,
                        (int)_expandedW, (int)_expandedH);
                PetWindowStyle.SetMainWindowVisible(true);
                if (_mode == PetMode.Pet) { StartBubbleLoop(); StartWanderLoop(); }
            }
            else
            {
                PetWindowStyle.SetMainWindowVisible(true);
            }

            // 左键「直接呼出桌宠」：若当前停在查看器形态，切回桌宠。
            if (_mode != PetMode.Pet) SwitchMode(PetMode.Pet);
        }

        /// <summary>
        /// 托盘右键：菜单在托盘图标上方弹出（而非角色旁）。窗口临时改为菜单尺寸并
        /// 移到图标附近，角色渲染器隐藏；进入前的窗口状态（最小化 / 桌宠折叠位置）
        /// 由 EndTrayMenu 在菜单关闭后恢复。
        /// </summary>
        private void ShowTrayMenuAt(int cursorX, int cursorY)
        {
            if (_ui == null) return;
            if (_trayMenuActive) return;

            _trayMenuActive = true;
            _trayMenuWasHidden = _trayHidden;
            bool wasHidden = _trayHidden;

            ForceOverlayWindowCleanup();
            if (wasHidden)
            {
                // 最小化中呼出：恢复相机与显示状态（窗口即将承载菜单）。
                _trayHidden = false;
                if (_trayHiddenCamera != null)
                {
                    _trayHiddenCamera.enabled = true;
                    _trayHiddenCamera = null;
                }
            }
            else
            {
                // 桌宠正常状态呼出：记录折叠位置，停掉会移动窗口的循环。
                if (_collapsedPosValid) SaveWindowPosition();
            }
            StopBubbleLoop();
            StopWanderLoop();
            if (_ui != null) { _ui.Suspended = false; _ui.HideBubble(); }
            _leftDown = false;
            _dragging = false;
            _suppressClick = false;

            // 托盘靠屏幕右侧，桌宠大小面板向左展开。
            float menuW = _mode == PetMode.Pet ? PetUI.PetMenuWidth : PetUI.MenuWidth;
            float menuH = _mode == PetMode.Pet ? PetUI.MenuHeight(_cfg) : PetUI.ViewerMenuHeight;
            float mx = Mathf.Max(0, _cfg.PetOverlayMarginX);
            float my = Mathf.Max(0, _cfg.PetOverlayMarginY);
            float W = menuW + 2f * mx;
            float H = menuH + 2f * my;
            float screenW = Screen.currentResolution.width;
            float screenH = Screen.currentResolution.height;

            // 光标坐标是左上原点、Unity 窗口坐标是左下原点。
            // 窗口右缘贴图标右侧 12px、窗口顶在图标上方 6px，菜单恰好从图标处向上展开；
            // 越界（多屏 / 溢出区折叁）时钳制在主屏内。
            const float edge = 8f;
            float winRight = cursorX + 12f;
            float winTop = screenH - cursorY + 6f;
            float X = Mathf.Clamp(winRight - W, edge, Mathf.Max(edge, screenW - W - edge));
            float Y = Mathf.Clamp(winTop - H, edge, Mathf.Max(edge, screenH - H - edge));

            _expanded = false;
            _overlayKind = PetOverlayKind.Menu;   // 与即将打开的菜单一致，防止 Update 重新 ApplyOverlay
            _expandedW = W;
            _expandedH = H;
            // 菜单窗口临时置顶（查看器窗口平时不置顶，托盘菜单必须压在其它窗口上）。
            if (_uwc != null && _windowApplied) _uwc.isTopmost = true;

            // 窗口跳到托盘处并过渡显示；角色保持隐藏（菜单期间不显示模型）。
            if (_uwc != null && _windowApplied)
                SetPetWindowMasked(new Vector2(W, H), new Vector2(X, Y), false);
            ApplyCharacterLayout();
            _ui.SetOverlayRect(new Rect(mx, my, menuW, H - 2f * my), false, (int)W, (int)H);

            PetWindowStyle.SetMainWindowVisible(true);
            _ui.ShowMenu(fromTray: true);
            _menuOpenedAt = Time.unscaledTime;
            // SetForegroundWindow 后 Unity 的 isFocused 要过几帧才跟上，短暂屏蔽失焦收起。
            _trayMenuGraceUntil = Time.unscaledTime + 1.2f;
            PetLog.Write("Tray: menu at cursor " + cursorX + "," + cursorY +
                         ", win=" + W + "x" + H + ", pos=" + X + "," + Y);
        }

        /// <summary>托盘菜单关闭后恢复进入前的状态（由 Update 每帧检测菜单已收起触发）。</summary>
        private void EndTrayMenu()
        {
            SetCharacterRenderersHidden(false);
            // 菜单项（最小化）已自行转移状态时不再恢复。
            if (_trayHidden) return;
            if (_mode != PetMode.Pet)
            {
                // 查看器模式：把被改成菜单尺寸的窗口还原为查看器窗口并居中。
                if (_uwc != null && _windowApplied)
                {
                    var size = ViewerWindowedSize();
                    _uwc.windowSize = size;
                    _uwc.isTopmost = false;
                    CenterViewerWindow();
                    _ui.SetOverlayRect(new Rect(0, 0, 0, 0), UiOnRight,
                        (int)size.x, (int)size.y);
                }
                return;
            }
            if (_trayMenuWasHidden)
            {
                MinimizeToTray();
                return;
            }
            // 按当前 UI 状态重排（菜单刚关→收窗回桌宠折叠；点了「切换模型」等
            // 已打开面板→直接按面板 kind 从折叠位置扩窗，避免先收后开的抖动）。
            var kind = _ui != null ? _ui.CurrentOverlay : PetOverlayKind.None;
            if (_uwc != null && _windowApplied) _uwc.isTopmost = _cfg.Topmost;
            ApplyOverlay(kind);
            StartBubbleLoop();
            StartWanderLoop();
        }

        // ---------------------------------------------------------------- 对话

        private void OnChatSubmit(string text)
        {
            _voice.StopSpeech();
            // 一次提交只追加一次用户句；序号在 PetUI.Submit 中已递增并进入等待态（§3.2.4）。
            _ui.AppendMessage(true, text);
            int serial = _ui.CurrentRequestSerial;
            string charaAtSubmit = _cfg != null ? _cfg.CharacterName : string.Empty;
            _ui.SetThinking(true);
            _chat.Send(this, text, reply =>
            {
                // 请求已过期（角色切换 / 新一轮）或角色已变：不补入回复、不播放动作、不改等待态。
                if (serial != _ui.CurrentRequestSerial || charaAtSubmit != (_cfg != null ? _cfg.CharacterName : string.Empty))
                    return;
                _ui.SetThinking(false);
                _ui.EndWait(serial);
                var shown = reply != null ? reply.DisplayText : "（界面演示）没有收到回复。";
                bool isError = reply != null && !string.IsNullOrEmpty(reply.Code);
                if (!isError && reply != null && reply.Tokens > 0)
                    // 用户句不显示 token；只在 LLM 回复句下方显示本轮输入 + 输出总用量（12px 小字）。
                    _ui.AppendMessage(false, shown, "本轮 " + PetUI.FormatTokens(reply.Tokens));
                else
                    _ui.AppendMessage(false, shown);
                // 错误只形成一条提示，不播放动作。
                if (!isError && reply != null) PresentReply(reply);
            });
        }

        private void PresentReply(ChatReply reply)
        {
            if (CustomModel != null)
            {
                CustomModel.Trigger(reply.Action);
                CustomModel.Trigger(reply.Face);
            }
            else if (_performance != null) _performance.Play(reply);
            if (!_trayHidden) _voice.Speak(reply.DisplayText);
        }

        private void StartBubbleLoop()
        {
            StopBubbleLoop();
            _bubbleLoop = StartCoroutine(BubbleLoop());
        }

        private void StopBubbleLoop()
        {
            if (_bubbleLoop == null) return;
            StopCoroutine(_bubbleLoop);
            _bubbleLoop = null;
            if (_ui != null) _ui.HideBubble();
        }

        private IEnumerator BubbleLoop()
        {
            yield return new WaitForSeconds(Mathf.Max(0f, _cfg.BubbleDelaySeconds));
            while (_mode == PetMode.Pet)
            {
                if (_ui.CanPullProactive && !_ui.IsChatOpen && !_ui.IsMenuOpen && !_wanderActive)
                {
                    int revision = _ui.PerceptionRevision;
                    ChatReply reply = null;
                    yield return PullProactive(r => reply = r);
                    // 拉取期间可能已打开聊天、菜单或切换形态，显示与动作一起重新判断。
                    if (reply != null && string.IsNullOrEmpty(reply.Code) && !string.IsNullOrEmpty(reply.DisplayText) &&
                        _ui.CanPullProactive && revision == _ui.PerceptionRevision &&
                        _mode == PetMode.Pet && !_ui.Suspended && !_ui.IsChatOpen && !_ui.IsMenuOpen && !_wanderActive)
                    {
                        float stay = UnityEngine.Random.Range(_cfg.BubbleMinSeconds, _cfg.BubbleMaxSeconds);
                        _ui.ShowBubble(reply.DisplayText, stay);
                        PresentReply(reply);
                    }
                }
                yield return new WaitForSeconds(
                    UnityEngine.Random.Range(_cfg.BubbleIntervalMin, _cfg.BubbleIntervalMax));
            }
        }

        /// <summary>主动发言通路：按既有节流节奏轮询服务端待播报队列，空响应则本轮不弹。
        /// 走 PetLocalHttp 直连，不受系统代理影响（同 BUG-002 修复）。</summary>
        private IEnumerator PullProactive(Action<ChatReply> done)
        {
            ChatReply reply = null;
            string url = PetSettingsService.ServiceBase(_cfg.ChatEndpoint) + "/v1/proactive/pull";
            string body = null;
            yield return PetLocalHttp.Get(url, 8, b => body = b,
                e => PetLog.Write("Proactive pull failed: " + e));
            if (body != null)
            {
                reply = JsonUtility.FromJson<ChatReply>(body);
            }
            if (done != null) done(reply);
        }

        /// <summary>
        /// 同步当前素材包角色名到服务端：服务端据此选取该角色的默认人设，
        /// 屏幕感知后台生成的主动发言也使用同一角色。启动期服务端可能尚未就绪，故短间隔重试。
        /// </summary>
        private IEnumerator SyncCharaRoutine()
        {
            int serial = ++_syncCharaSerial;
            string chara = _cfg != null ? _cfg.CharacterName : string.Empty;
            string url = PetSettingsService.ServiceBase(_cfg.ChatEndpoint) + "/v1/config/chara";
            string body = JsonUtility.ToJson(new CharaPayload { chara = chara });
            for (int i = 0; i < 20; i++)
            {
                if (serial != _syncCharaSerial) yield break;  // 角色已切换，旧协程退出
                bool ok = false;
                yield return StartCoroutine(PetSettingsService.PostJson(
                    url, body, _ => { ok = true; }, _ => { }));
                if (serial != _syncCharaSerial) yield break;
                if (ok)
                {
                    PetLog.Write("Chara synced: " + chara);
                    yield break;
                }
                yield return new WaitForSeconds(0.5f);
            }
            if (serial == _syncCharaSerial)
                PetLog.Write("WARN: chara sync failed: " + chara);
        }

        // ---------------------------------------------------------------- 自主走动

        /// <summary>
        /// 走动只在桌宠空闲时进行：聊天面板 / 菜单 / 主动气泡任一展开、用户正在拖拽、
        /// 模型加载中或窗口句柄未就绪时都不动，避免与覆盖层扩窗互相打架。
        /// </summary>
        private bool CanWander()
        {
            return _cfg.WanderEnabled && _mode == PetMode.Pet && _loaded && !_loading &&
                   _windowApplied && _uwc != null && !_leftDown && !_dragging &&
                   (_ui == null || !_ui.HasOverlay);
        }

        private void StartWanderLoop()
        {
            StopWanderLoop();
            if (_cfg.WanderEnabled && _mode == PetMode.Pet)
                _wanderCo = StartCoroutine(WanderLoop());
        }

        private void StopWanderLoop()
        {
            if (_wanderCo != null) { StopCoroutine(_wanderCo); _wanderCo = null; }
            _wanderActive = false;
            SetWanderYaw(false, 0f, null);
            SetWanderRootMotion(false);
            if (CustomModel != null) CustomModel.Trigger("Idle");
            else if (_performance != null) _performance.RestoreIdle();
        }

        /// <summary>
        /// 右键菜单「散步模式」开关：配置由 PetUI 持久化，这里只负责运行时立即生效。
        /// 关闭时连正在进行的那一段走 / 跑也一并中止，恢复 idle、正面朝向与 root motion。
        /// </summary>
        private void SetWanderEnabled(bool on)
        {
            _cfg.WanderEnabled = on;
            if (_mode != PetMode.Pet) return;
            if (on) StartWanderLoop();
            else StopWanderLoop();
        }

        /// <summary>
        /// 走动时把模型根节点转到侧面（角度跟随移动方向），走动结束恢复正面。
        /// 与查看器交互一致，旋转施加在 container.transform 上；相机朝 -Z，
        /// 屏幕右为世界 -X，因此向右走用 -angle、向左走用 +angle。
        /// </summary>
        private void SetWanderYaw(bool active, float yaw, Transform container)
        {
            if (active)
            {
                if (container == null) return;
                if (!_wanderRotationSaved)
                {
                    _wanderSavedRotation = container.rotation;
                    _wanderRotationSaved = true;
                }
                _wanderContainer = container;
                _wanderYaw = yaw;
                container.rotation = Quaternion.Euler(0f, yaw, 0f);
            }
            else if (_wanderRotationSaved)
            {
                if (_wanderContainer != null) _wanderContainer.rotation = _wanderSavedRotation;
                _wanderContainer = null;
                _wanderRotationSaved = false;
                _wanderYaw = 0f;
            }
        }

        /// <summary>
        /// Animator 在 Update 之后求值，可能写回根节点 rotation；
        /// 走动期间在 LateUpdate 里再压一次侧面朝向，避免被动作曲线覆盖。
        /// </summary>
        private void LateUpdate()
        {
            if (CustomModel != null) CustomModel.Speaking(_voice.Speaking);
            if (!_wanderActive || _wanderContainer == null) return;
            _wanderContainer.rotation = Quaternion.Euler(0f, _wanderYaw, 0f);
        }

        /// <summary>
        /// 走 / 跑 clip 自带位移曲线，但桌宠窗口只有 160×200，角色一旦按 root motion 前移就会出画。
        /// 走动期间关闭 applyRootMotion 让模型原地踏步，位移改由窗口平移承担。
        /// </summary>
        private void SetWanderRootMotion(bool active)
        {
            var builder = UmaViewerBuilder.Instance;
            var container = builder != null ? builder.CurrentUMAContainer : null;
            var animator = container != null ? container.UmaAnimator : null;
            if (animator == null) return;
            if (active)
            {
                if (!_rootMotionSaved)
                {
                    _rootMotionValue = animator.applyRootMotion;
                    _rootMotionSaved = true;
                }
                animator.applyRootMotion = false;
            }
            else if (_rootMotionSaved)
            {
                animator.applyRootMotion = _rootMotionValue;
                _rootMotionSaved = false;
            }
        }

        private IEnumerator WanderLoop()
        {
            yield return new WaitForSeconds(Mathf.Max(2f, _cfg.WanderIntervalMin));
            while (_mode == PetMode.Pet)
            {
                if (CanWander()) yield return WanderOnce();
                else yield return new WaitForSeconds(1f);
                float lo = Mathf.Max(2f, _cfg.WanderIntervalMin);
                float hi = Mathf.Max(lo, _cfg.WanderIntervalMax);
                yield return new WaitForSeconds(UnityEngine.Random.Range(lo, hi));
            }
            _wanderCo = null;
        }

        private bool PickWanderMotion(bool run, bool mini, out string normal, out string miniAsset)
        {
            normal = string.Empty;
            miniAsset = string.Empty;
            var na = run ? _cfg.WanderRunAssets : _cfg.WanderWalkAssets;
            var ma = run ? _cfg.WanderRunMiniAssets : _cfg.WanderWalkMiniAssets;
            if (na == null || na.Length == 0) return false;
            int i = UnityEngine.Random.Range(0, na.Length);
            normal = na[i];
            if (ma != null && ma.Length > 0) miniAsset = ma[Mathf.Min(i, ma.Length - 1)];
            // 没有对应 Q 版动作时本次不走动，避免用 normal 骨架的 clip 打在 mini 模型上。
            if (mini && string.IsNullOrEmpty(miniAsset)) return false;
            return true;
        }

        private IEnumerator WanderOnce()
        {
            var builder = UmaViewerBuilder.Instance;
            var container = builder != null ? builder.CurrentUMAContainer : null;
            Transform root = CustomModel != null ? CustomModel.transform : container != null ? container.transform : null;
            if (root == null || _uwc == null) yield break;
            bool mini = container != null && container.IsMini;
            bool run = UnityEngine.Random.value < Mathf.Clamp01(_cfg.WanderRunChance);
            string normal = null, miniAsset = null;
            if (CustomModel == null && !PickWanderMotion(run, mini, out normal, out miniAsset)) yield break;
            string motion = CustomModel != null ? (run ? "Run" : "Walk") : (mini ? miniAsset : normal);
            if (string.IsNullOrEmpty(motion)) yield break;

            // UWC windowPosition 以主屏左下为原点、向上为正；窗口左下角即角色区左下角。
            Vector2 start = _uwc.windowPosition;
            float sw = Screen.currentResolution.width;
            float sh = Screen.currentResolution.height;
            float w = _cfg.PetSize.x;
            float h = _cfg.PetSize.y;
            float margin = Mathf.Max(0f, _cfg.WanderScreenMargin);
            float minX = margin, maxX = Mathf.Max(margin, sw - w - margin);
            float minY = margin, maxY = Mathf.Max(margin, sh - h - margin);
            float dist = UnityEngine.Random.Range(0.5f, 1f) * Mathf.Max(40f, _cfg.WanderMaxDistance);
            float vertical = UnityEngine.Random.Range(-0.25f, 0.25f) * dist;
            Vector2 targetA = new Vector2(Mathf.Clamp(start.x + dist, minX, maxX),
                                          Mathf.Clamp(start.y + vertical, minY, maxY));
            Vector2 targetB = new Vector2(Mathf.Clamp(start.x - dist, minX, maxX),
                                          Mathf.Clamp(start.y - vertical, minY, maxY));
            Vector2 target = Vector2.Distance(targetA, start) >= Vector2.Distance(targetB, start)
                ? targetA : targetB;
            if (Vector2.Distance(target, start) < 8f) yield break;

            float speed = Mathf.Max(20f, run ? _cfg.WanderRunSpeed : _cfg.WanderWalkSpeed);
            float seconds = Mathf.Max(1f, Vector2.Distance(target, start) / speed);

            // 侧面朝向跟随移动方向：向右走 yaw=-angle（脸朝屏幕右），向左走 yaw=+angle。
            float dir = target.x >= start.x ? 1f : -1f;
            float yawSign = dir > 0f ? -1f : 1f;
            if (_cfg.WanderYawInvert) yawSign = -yawSign;
            float yaw = yawSign * Mathf.Abs(_cfg.WanderSideYaw);

            _wanderActive = true;
            SetWanderYaw(true, yaw, root);
            SetWanderRootMotion(true);
            if (CustomModel != null) CustomModel.Trigger(motion);
            else if (_performance != null) _performance.PlayHold(normal, miniAsset, seconds + 0.4f);
            PetLog.Write("Wander: " + (run ? "run" : "walk") + ", yaw=" + yaw + ", motion=" + motion +
                         ", from=" + start + ", to=" + target + ", seconds=" + seconds);

            float elapsed = 0f;
            Vector2 pos = start;
            while (elapsed < seconds)
            {
                if (!CanWander()) break;
                elapsed += Time.deltaTime;
                float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / seconds));
                pos = Vector2.Lerp(start, target, t);
                if (_cfg.WanderMoveWindow && _uwc != null) _uwc.windowPosition = pos;
                // 覆盖层扩窗以 _collapsedPos 为基准，走动过程中必须同步更新。
                _collapsedPos = _cfg.WanderMoveWindow ? pos : start;
                _collapsedPosValid = true;
                yield return null;
            }
            // 若这一帧已经被覆盖层扩窗接管，就不要再回写位置，否则会把扩窗后的窗口挪回折叠位。
            if (_cfg.WanderMoveWindow && _uwc != null && (_ui == null || !_ui.HasOverlay))
                _uwc.windowPosition = pos;
            _collapsedPos = _cfg.WanderMoveWindow ? pos : start;
            _collapsedPosValid = true;
            _wanderActive = false;
            SetWanderYaw(false, 0f, null);
            SetWanderRootMotion(false);
            if (CustomModel != null) CustomModel.Trigger("Idle");
            else if (_performance != null) _performance.RestoreIdle();
        }

        // ---------------------------------------------------------------- 输入

        /// <summary>
        /// 屏幕绝对光标坐标。Input.mousePosition 是窗口客户区坐标，窗口移动时会反向变化，
        /// 用它做 windowPosition 增量会产生反馈震荡（拖拽抖动与残影），必须改用绝对坐标。
        /// </summary>
        private Vector2 ScreenCursor()
        {
            Vector2 c;
#if !UNITY_EDITOR
            if (_uwc != null) c = _uwc.cursorPosition;
            else c = new Vector2(Input.mousePosition.x, Input.mousePosition.y);
#else
            c = new Vector2(Input.mousePosition.x, Input.mousePosition.y);
#endif
            // 少数环境下原生光标 y 与 windowPosition 的 y 方向相反，可用配置反转。
            if (_cfg != null && _cfg.DragInvertY) c.y = -c.y;
            return c;
        }

        private void Update()
        {
            // 托盘消息来自独立线程，Unity API 只在主线程消费。
            PetTrayAction trayAction;
            int menuX, menuY;
            while (PetTrayIcon.TryDequeue(out trayAction, out menuX, out menuY))
                OnTrayAction(trayAction, menuX, menuY);

            // 托盘菜单已收起（失焦 / 点菜单项 / 点空白）：按进入前状态恢复。
            // 必须先于失焦收起逻辑之外的窗口重排（ApplyOverlay）执行，避免先把窗口搬回角色旁。
            if (_trayMenuActive && _ui != null && !_ui.IsMenuOpen)
            {
                _trayMenuActive = false;
                EndTrayMenu();
            }

            // 最小化期间抑制一切窗口 / 覆盖层 / 输入处理，并防止 UWC 等把窗口重新显示。
            if (_trayHidden)
            {
                PetWindowStyle.SetMainWindowVisible(false);
                return;
            }

#if !UNITY_EDITOR
            if (_uwc != null && !_windowApplied && _uwc.clientSize.x > 0 && _uwc.clientSize.y > 0)
            {
                _windowApplied = true;
                _uwc.isHitTestEnabled = false;
                _uwc.hitTestType = UniWindowController.HitTestType.None;
                _uwc.isClickThrough = false;
                _uwc.isTopmost = (_mode == PetMode.Pet) && _cfg.Topmost;
                _uwc.isTransparent = (_mode == PetMode.Pet);
                _uwc.windowSize = CurrentSize();
                // 副屏可能位于主屏左侧或下方，负坐标也有效。仅 (-1, -1) 表示尚未保存。
                bool saved = _cfg.WindowX != -1 || _cfg.WindowY != -1;
                var anchor = saved ? new Vector2(_cfg.WindowX, _cfg.WindowY) : _uwc.windowPosition;
                var petSize = _cfg.PetSize;
                var work = PetWindowStyle.WorkArea(anchor + petSize * 0.5f);
                _collapsedPos = work.Overlaps(new Rect(anchor, petSize)) ? anchor : work.center - petSize * 0.5f;
                if (_mode == PetMode.Pet) _uwc.windowPosition = _collapsedPos;
                else if (!_cfg.ViewerFullscreen) CenterViewerWindow();
                _collapsedPosValid = true;
                PetLog.Write("Window: handle ready, size=" + CurrentSize() +
                             ", pos=" + _uwc.windowPosition);
            }
#endif
            if (_windowApplied)
            {
                // 桌宠（UWC 无边框透明窗口）与查看器固定窗口都必须保持缩放边框关闭：
                // 桌宠一旦被加回 WS_THICKFRAME，Windows 会重新绘制白色圆角底与阴影；
                // 查看器固定窗口则用它禁止用户拖边缩放。全屏形态由 Unity 管理样式，不干预。
                bool keepBorderless = _mode == PetMode.Pet ||
                                      (_mode == PetMode.Viewer && !_cfg.ViewerFullscreen);
                if (keepBorderless) PetWindowStyle.SetResizable(false);
            }
            if (_windowApplied && _mode == PetMode.Pet)
            {
                var kind = _ui.CurrentOverlay;
                if (kind != _overlayKind) ApplyOverlay(kind);

                if (!UseColorKey)
                {
                    var cam = Camera.main;
                    if (cam != null && cam.backgroundColor.a > 0.01f) ForceTransparentBackground();
                }
            }

            // 点击窗口外的桌面或其它应用时 Unity 收不到左键，但会失焦：菜单自动收起。
            if (_ui.IsMenuOpen && !Application.isFocused &&
                Time.unscaledTime - _menuOpenedAt > 0.3f &&
                Time.unscaledTime > _trayMenuGraceUntil)
            {
                _ui.HideMenu(true);
            }
            HandleInput();
        }

        private void HandleInput()
        {
            // 原查看器也会处理 Esc，保持按钮、窗口固定尺寸与配置同步。
            if (_mode == PetMode.Viewer && _cfg.ViewerFullscreen && Input.GetKeyDown(KeyCode.Escape))
                StartCoroutine(ApplyFullscreen(false));
            var mp = new Vector2(Input.mousePosition.x, Input.mousePosition.y);
            var cur = ScreenCursor();

            if (_mode == PetMode.Pet && !_trayMenuActive && Input.GetMouseButtonDown(1))
            {
                _ui.ShowMenu();
                _menuOpenedAt = Time.unscaledTime;
                return;
            }

            if (Input.GetMouseButtonDown(0))
            {
                _leftDown = true;
                _dragging = false;
                _downPos = cur;
                _dragStartCursor = cur;
                _dragStartWindow = (_uwc != null && _windowApplied)
                    ? _uwc.windowPosition : Vector2.zero;
                _downOnUI = _ui.IsPointerOnMenu(mp) ||
                            (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject());

                if (_ui.IsMenuOpen && !_ui.IsPointerOnMenu(mp))
                {
                    _ui.HideMenu(true);
                    _suppressClick = true;
                }
            }

            // 查看器模式的左键拖动交给 PetViewerInteraction 旋转模型，不移动窗口。
            if (_mode == PetMode.Pet && _leftDown && !_downOnUI && Input.GetMouseButton(0))
            {
                if (!_dragging && (cur - _downPos).sqrMagnitude > 100f)
                {
                    _dragging = true;
                    _savedFrameRate = Application.targetFrameRate;
                    Application.targetFrameRate = 120;
                }
                if (_dragging && _uwc != null && _windowApplied)
                {
                    _uwc.windowPosition = _dragStartWindow + (cur - _dragStartCursor);
                }
            }

            if (Input.GetMouseButtonUp(0))
            {
                if (_leftDown && !_dragging && !_downOnUI && !_suppressClick && _mode == PetMode.Pet)
                {
                    _ui.ToggleChat();
                }
                if (_dragging) EndDrag();
                _leftDown = false;
                _dragging = false;
                _suppressClick = false;
            }
        }

        private void EndDrag()
        {
            Application.targetFrameRate = _savedFrameRate > 0 ? _savedFrameRate : 60;
            if (_uwc == null || !_windowApplied) return;

            var p = _uwc.windowPosition;
            float W0 = _cfg.PetSize.x;
            float H0 = _cfg.PetSize.y;
            if (_expanded)
            {
                // 由扩展窗口位置反推折叠窗口位置，保证下次呼出时角色还在同一屏幕位置。
                _collapsedPos = p + _petCenter - new Vector2(W0, H0) * 0.5f;
            }
            else
            {
                _collapsedPos = p;
            }
            _collapsedPosValid = true;
            if (_expanded && !_trayMenuActive) ApplyOverlay(_ui.CurrentOverlay);
            SaveWindowPosition();
        }

        /// <summary>窗口失焦（点到别的应用 / 桌面）时立即收起右键菜单。</summary>
        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus && _ui != null && _ui.IsMenuOpen &&
                Time.unscaledTime > _trayMenuGraceUntil) _ui.HideMenu(true);
        }

        private void OnApplicationQuit()
        {
            SaveWindowPosition();
            PetTrayIcon.Shutdown();
            // 窗口 X / Alt+F4 / 任务栏关闭等系统退出路径不会走右键菜单的 Quit()，
            // 统一在此收口服务端关闭，避免服务端残留占用端口。Quit() 中已调用，
            // Shutdown 幂等，重复调用无副作用。
            PetServerProcess.Shutdown();
        }
    }
}
