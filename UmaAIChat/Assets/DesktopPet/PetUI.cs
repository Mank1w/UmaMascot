using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DesktopPet
{
    /// <summary>桌宠模式下的覆盖层类型，决定窗口需要扩展到多大。</summary>
    public enum PetOverlayKind
    {
        None,
        Menu,
        Bubble,
        Chat
    }

    /// <summary>
    /// 桌宠 / 查看器两套界面的动态构建与状态管理。
    /// 所有控件在运行时创建，不修改任何 .unity 场景文件。
    /// </summary>
    public class PetUI : MonoBehaviour
    {
        public event Action<string> OnSubmit;
        public event Action OnRequestViewer;
        public event Action OnRequestPet;
        public event Action OnRequestQuit;
        public event Action<string> OnSelectCostume;
        public event Action<int> OnSelectChara;
        public event Action OnRequestCharaPanel;
        public event Action<PerformanceItem> OnPreviewPerformance;
        public event Action OnToggleFullscreen;
        /// <summary>右键菜单「散步模式」开关；由 PetRuntime 立即启停走动协程。</summary>
        public event Action<bool> OnToggleWander;
        /// <summary>右键菜单「开机启动」开关；由 PetRuntime 把状态镜像进 pet_config.json。</summary>
        public event Action<bool> OnToggleAutoStart;
        /// <summary>右键菜单「最小化」：隐藏窗口到系统托盘。</summary>
        public event Action OnRequestMinimize;

        private enum CharaFilter { All, Playable, Satellite }

        private sealed class CharaRow
        {
            public GameObject go;
            public Button button;
            public Image image;
            public Text name;
            public Text meta;
            public int id;
        }

        private PetConfigData _cfg;
        private RectTransform _root;
        private CanvasScaler _scaler;

        private RectTransform _bubbleRoot;
        private CanvasGroup _bubbleGroup;
        private GameObject _bubbleDots;
        private Text _bubbleText;
        private RectTransform _bubbleTail;
        private Coroutine _bubbleCo;

        private RectTransform _chatRoot;
        private Text _chatTitle;
        private GameObject _chatClose;
        private ScrollRect _scroll;
        private RectTransform _content;
        private InputField _input;
        private GameObject _thinking;
        private readonly List<MessageRow> _rows = new List<MessageRow>();

        private RectTransform _menuRoot;
        private Text _menuPrimaryLabel;
        private Image _menuWanderIcon;
        private Image _menuPerceptionIcon;
        private Image _menuAutoStartIcon;
        private GameObject _menuAutoStartRow;
        private GameObject _menuMinimizeRow;

        private RectTransform _viewerBar;
        private RectTransform _toastRoot;
        private RectTransform _costumeBar;
        private readonly List<Button> _costumeButtons = new List<Button>();
        private List<string> _costumeIds = new List<string>();
        private PetCharaInfo _costumeChara;

        // 切换模型面板
        private RectTransform _charaPanel;
        private RectTransform _charaListContent;
        private InputField _charaSearch;
        private Text _charaCountLabel;
        private Text _fullscreenLabel;
        private Text _charaHeaderLabel;
        private readonly List<CharaRow> _charaRows = new List<CharaRow>();
        private readonly List<Button> _charaFilterButtons = new List<Button>();
        private List<PetCharaInfo> _catalog = new List<PetCharaInfo>();
        private CharaFilter _charaFilter = CharaFilter.All;
        private int _currentCharaId;

        private Text _toastText;
        private Coroutine _toastCo;

        // 设置子页面
        private RectTransform _settingsPanel;
        private RectTransform _settingsContent;
        private ScrollRect _settingsScroll;
        private readonly Dictionary<string, InputField> _settingInputs = new Dictionary<string, InputField>();
        private ServerConfigData _serverConfig;
        private PerceptionView _perceptionView;
        private PersonaView _personaView;
        private PerformanceView _performanceView;
        private RectTransform _libraryPanel;
        private RectTransform _libraryContent;
        private InputField _librarySearch;
        private Text _libraryStatus;
        private Text _libraryKindLabel;
        private Text _libraryPageLabel;
        private PerformanceLibraryView _libraryView;
        private string _libraryKind = "action";
        private string _libraryQuery = "";
        private int _libraryPage;
        private bool _settingsSeparate;
        private float _settingsHeight;
        private float _sy;

        // 记忆管理面板
        private RectTransform _memoryPanel;
        private RectTransform _memoryContent;
        private ScrollRect _memoryScroll;
        private Text _memoryCountLabel;
        private Text _memoryScopeLabel;
        private InputField _memoryInput;
        private MemoryView _memoryView;
        private bool _memoryAllRoles;
        private int _memoryTtlDays;
        private int _memoryRequestSerial;
        private bool _memoryBusy;
        private float _settingsScrollBeforeMemory;

        private bool _petMode;
        private bool _chatOpen;
        private bool _inputFocusedLastFrame;
        private bool _expanded;
        private bool _uiOnRight = true;
        private int _layoutW;
        private int _layoutH;
        private int _expandedW;
        private int _expandedH;
        private float _menuY;
        private Rect _uiRect;
        private int _lastW;
        private int _lastH;

        /// <summary>消息数据：只存文本与布局，不持有任何 Unity 对象（§3.1）。</summary>
        private class MessageRow
        {
            public int id;
            public bool fromUser;
            public string text;
            public string tokenLabel;
            public float top;
            public float height;
        }

        /// <summary>可复用的气泡视图：与消息数据分离，按可见范围绑定。</summary>
        private sealed class RowView
        {
            public GameObject go;
            public RectTransform rt;
            public RectTransform bubble;
            public Text label;
            public Text token;
            public int boundId;   // 当前绑定的消息 id，0 表示空闲
        }

        private const float TokenLineHeight = 16f;
        private int _rowSeq;
        private readonly List<RowView> _rowViews = new List<RowView>();
        private readonly Stack<RowView> _rowViewPool = new Stack<RowView>();
        private bool _restoreChatAfterMenu;

        // 滚动锚点（§3.2）：上翻时按行 id + 行内偏移恢复，不用 normalizedPosition。
        private int _anchorRowId;
        private float _anchorInset;
        private bool _followBottom = true;
        private PetChatHistory _history;
        private Text _measureProbe;
        private float _chatHeight;
        private float _chatScale;
        private float _chatWidth;

        public bool IsBuilt { get { return _root != null; } }
        public bool IsChatOpen { get { return _chatOpen; } }
        public bool IsMenuOpen { get { return _menuRoot != null && _menuRoot.gameObject.activeSelf; } }
        /// <summary>最小化到系统托盘期间暂停分辨率 / 布局响应，避免隐藏窗口报告 0 尺寸。</summary>
        public bool Suspended { get; set; }

        /// <summary>当前最上层覆盖层。优先级：对话面板 &gt; 右键菜单 &gt; 主动气泡。</summary>
        public PetOverlayKind CurrentOverlay
        {
            get
            {
                if (_chatOpen && _petMode) return PetOverlayKind.Chat;
                if (IsMenuOpen) return PetOverlayKind.Menu;
                if (_bubbleRoot != null && _bubbleRoot.gameObject.activeSelf) return PetOverlayKind.Bubble;
                return PetOverlayKind.None;
            }
        }

        public bool HasOverlay { get { return CurrentOverlay != PetOverlayKind.None; } }
        public bool IsPointerOnMenu(Vector2 screenPos)
        {
            return IsMenuOpen && RectTransformUtility.RectangleContainsScreenPoint(_menuRoot, screenPos, null);
        }

        public void Build(PetConfigData cfg, PetChatHistory history = null)
        {
            _cfg = cfg;

            var go = new GameObject("[DesktopPet]Canvas",
                typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(transform, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;
            _scaler = scaler;
            ApplyScale();
            _root = go.GetComponent<RectTransform>();

            BuildBubble();
            BuildChat();
            BuildMenu();
            BuildViewerBar();
            BuildCostumeBar();
            BuildCharaPanel();
            BuildSettingsPanel();
            BuildLibraryPanel();
            BuildMemoryPanel();
            BuildToast();
            _history = history ?? new PetChatHistory();
            if (!_history.Load(item => _rows.Add(new MessageRow {
                id = ++_rowSeq, fromUser = item.fromUser, text = item.text, tokenLabel = item.tokenLabel ?? ""
            })))
                PetLog.Write("Chat history: some entries could not be loaded.");

            _expandedW = cfg.PetExpandedWidth;
            _expandedH = cfg.PetExpandedHeight;
            _uiRect = new Rect(0f, 0f, 220f, 200f);
            _layoutW = Screen.width;
            _layoutH = Screen.height;
            _lastW = Screen.width;
            _lastH = Screen.height;
        }

        private void Update()
        {
            if (Suspended) return;
            if ((Screen.width != _lastW || Screen.height != _lastH) &&
                Screen.width > 0 && Screen.height > 0)
            {
                _lastW = Screen.width;
                _lastH = Screen.height;
                _layoutW = Screen.width;
                _layoutH = Screen.height;
                ApplyScale();
                ApplyLayout();
            }

            // 回车发送。InputField 单行模式会自行消费 Enter 并失焦，因此不能只依赖当前 isFocused：
            // 用「本帧或上一帧聚焦」覆盖两种 Update 执行顺序，同时兼容小键盘 Enter。
            // 桌宠呼出的输入界面与查看器常驻面板共用此逻辑。
            bool focused = _input != null && _input.isFocused;
            bool enterPressed = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
            if (_chatOpen && _input != null && enterPressed && (focused || _inputFocusedLastFrame))
            {
                Submit();
            }
            _inputFocusedLastFrame = focused;
        }

        // ---------------------------------------------------------------- 气泡

        private void BuildBubble()
        {
            _bubbleRoot = PetTheme.Node(_root, "ProactiveBubble");
            PetTheme.Place(_bubbleRoot, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(520, 120), new Vector2(0, -70));
            _bubbleGroup = _bubbleRoot.gameObject.AddComponent<CanvasGroup>();

            var bg = PetTheme.Panel(_bubbleRoot, "Bg", PetTheme.BubbleBg);
            PetTheme.Stretch(bg.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            var dots = PetTheme.Label(bg.transform, "Dots", "●   ●   ●", 22, PetTheme.Accent, TextAnchor.MiddleCenter);
            PetTheme.Stretch(dots.rectTransform, Vector2.zero, Vector2.one, new Vector2(16, 10), new Vector2(-16, -10));
            _bubbleDots = dots.gameObject;

            _bubbleText = PetTheme.Label(bg.transform, "Text", string.Empty, 24, PetTheme.TextMain, TextAnchor.MiddleCenter);
            PetTheme.Stretch(_bubbleText.rectTransform, Vector2.zero, Vector2.one, new Vector2(24, 16), new Vector2(-24, -16));

            var tail = PetTheme.Label(_bubbleRoot, "Tail", "▼", 22, PetTheme.BubbleBg, TextAnchor.MiddleCenter);
            PetTheme.Place(tail.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 1f),
                new Vector2(32, 22), new Vector2(0, -14));
            _bubbleTail = tail.rectTransform;

            _bubbleRoot.gameObject.SetActive(false);
        }

        public void ShowBubble(string text, float seconds)
        {
            if (_bubbleRoot == null || string.IsNullOrEmpty(text)) return;
            if (_bubbleCo != null) StopCoroutine(_bubbleCo);
            _bubbleCo = StartCoroutine(BubbleRoutine(text, Mathf.Max(1f, seconds)));
        }

        private IEnumerator BubbleRoutine(string text, float seconds)
        {
            _bubbleRoot.gameObject.SetActive(true);
            _bubbleDots.SetActive(true);
            _bubbleText.gameObject.SetActive(false);
            _bubbleGroup.alpha = 0f;

            const float fade = 0.2f;
            for (float t = 0f; t < fade; t += Time.unscaledDeltaTime)
            {
                _bubbleGroup.alpha = Mathf.Clamp01(t / fade);
                yield return null;
            }
            _bubbleGroup.alpha = 1f;

            _bubbleRoot.sizeDelta = new Vector2(_bubbleRoot.sizeDelta.x, 110);
            yield return new WaitForSeconds(0.7f);

            _bubbleDots.SetActive(false);
            _bubbleText.text = text;
            _bubbleText.gameObject.SetActive(true);
            float h = Mathf.Clamp(_bubbleText.preferredHeight + 40f, 90f, 220f);
            _bubbleRoot.sizeDelta = new Vector2(_bubbleRoot.sizeDelta.x, h);

            yield return new WaitForSeconds(seconds);

            for (float t = 0f; t < fade; t += Time.unscaledDeltaTime)
            {
                _bubbleGroup.alpha = 1f - Mathf.Clamp01(t / fade);
                yield return null;
            }
            _bubbleRoot.gameObject.SetActive(false);
            _bubbleCo = null;
        }

        public void HideBubble()
        {
            if (_bubbleCo != null)
            {
                StopCoroutine(_bubbleCo);
                _bubbleCo = null;
            }
            if (_bubbleRoot != null) _bubbleRoot.gameObject.SetActive(false);
        }

        // ---------------------------------------------------------------- 聊天面板

        private void BuildChat()
        {
            _chatRoot = PetTheme.Node(_root, "ChatPanel");
            var bg = PetTheme.Panel(_chatRoot, "Bg", PetTheme.PanelBg, true);
            PetTheme.Stretch(bg.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            var header = PetTheme.Panel(_chatRoot, "Header", PetTheme.PanelHeader);
            header.rectTransform.anchorMin = new Vector2(0f, 1f);
            header.rectTransform.anchorMax = new Vector2(1f, 1f);
            header.rectTransform.pivot = new Vector2(0.5f, 1f);
            header.rectTransform.offsetMin = new Vector2(0f, -64f);
            header.rectTransform.offsetMax = new Vector2(0f, 0f);

            var title = PetTheme.Label(header.transform, "Title", _cfg.CharacterName, 22, PetTheme.TextMain);
            PetTheme.Place(title.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(260, 48), new Vector2(18, 0));
            _chatTitle = title;

            var close = PetTheme.Button(header.transform, "Close", "×", PetTheme.InputBg, PetTheme.TextMain, 26,
                () => { if (_petMode) CloseChat(); });
            PetTheme.Place(close.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(44, 44), new Vector2(-12, 0));
            _chatClose = close.gameObject;

            var scrollGo = PetTheme.Node(_chatRoot, "Scroll");
            scrollGo.anchorMin = Vector2.zero;
            scrollGo.anchorMax = Vector2.one;
            scrollGo.offsetMin = new Vector2(14f, 84f);
            scrollGo.offsetMax = new Vector2(-14f, -72f);
            PetTheme.ScrollHitArea(scrollGo);
            _scroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            _scroll.horizontal = false;
            _scroll.vertical = true;
            _scroll.movementType = ScrollRect.MovementType.Clamped;
            _scroll.onValueChanged.AddListener(_ => OnChatScroll());

            var viewport = PetTheme.Node(scrollGo, "Viewport");
            PetTheme.Stretch(viewport, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            viewport.gameObject.AddComponent<RectMask2D>();
            _scroll.viewport = viewport;

            _content = PetTheme.Node(viewport, "Content");
            _content.anchorMin = new Vector2(0f, 1f);
            _content.anchorMax = new Vector2(1f, 1f);
            _content.pivot = new Vector2(0f, 1f);
            _content.sizeDelta = new Vector2(0f, 0f);
            _content.anchoredPosition = Vector2.zero;
            _scroll.content = _content;

            var thinking = PetTheme.Label(_chatRoot, "Thinking", "对方正在输入…", 17, PetTheme.TextHint);
            thinking.rectTransform.anchorMin = new Vector2(0f, 0f);
            thinking.rectTransform.anchorMax = new Vector2(1f, 0f);
            thinking.rectTransform.pivot = new Vector2(0f, 0f);
            thinking.rectTransform.offsetMin = new Vector2(20f, 66f);
            thinking.rectTransform.offsetMax = new Vector2(-20f, 86f);
            _thinking = thinking.gameObject;
            _thinking.SetActive(false);

            var inputArea = PetTheme.Node(_chatRoot, "InputArea");
            inputArea.anchorMin = Vector2.zero;
            inputArea.anchorMax = new Vector2(1f, 0f);
            inputArea.pivot = new Vector2(0.5f, 0f);
            inputArea.offsetMin = new Vector2(14f, 14f);
            inputArea.offsetMax = new Vector2(-14f, 62f);

            _input = PetTheme.Input(inputArea, "Input", "和她说点什么", 20);
            PetTheme.Stretch(_input.GetComponent<RectTransform>(), Vector2.zero, Vector2.one,
                Vector2.zero, new Vector2(-96f, 0f));

            var send = PetTheme.Button(inputArea, "Send", "发送", PetTheme.UserBubble, PetTheme.TextMain, 18, Submit);
            PetTheme.Place(send.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(84, 46), Vector2.zero);

            _chatRoot.gameObject.SetActive(false);
        }

        /// <summary>token 数紧凑显示：842 / 1.2K / 443K / 1.3M。</summary>
        public static string FormatTokens(int tokens)
        {
            long n = Math.Max(0, (long)tokens);
            if (n < 1000L) return n.ToString(CultureInfo.InvariantCulture);
            if (n < 1000000L)
            {
                float k = n / 1000f;
                return k.ToString(k >= 100f ? "0" : "0.0", CultureInfo.InvariantCulture) + "K";
            }
            float m = n / 1000000f;
            return m.ToString(m >= 10f ? "0" : "0.0", CultureInfo.InvariantCulture) + "M";
        }

        /// <summary>以当前 viewport 的实际逻辑宽度测量一条消息的气泡尺寸与行高。</summary>
        private Vector2 MeasureRow(string text, string tokenLabel)
        {
            float containerW = _chatWidth > 10f ? _chatWidth : 480f;
            float maxW = Mathf.Max(160f, containerW * 0.74f);
            // 重载整个聊天记录时也只创建一个测量对象。
            if (_measureProbe == null)
            {
                _measureProbe = PetTheme.Label(_content, "Measure", "", 20, PetTheme.TextMain, TextAnchor.UpperLeft);
                _measureProbe.rectTransform.anchorMin = _measureProbe.rectTransform.anchorMax = new Vector2(0f, 1f);
                _measureProbe.canvasRenderer.SetAlpha(0f);
            }
            var probe = _measureProbe;
            probe.text = text;
            probe.rectTransform.sizeDelta = new Vector2(maxW - 28f, 0f);
            float w = Mathf.Clamp(probe.preferredWidth + 28f, 80f, maxW);
            float h = Mathf.Max(46f, probe.preferredHeight + 24f);
            probe.text = "";
            float rowH = h + 12f + (string.IsNullOrEmpty(tokenLabel) ? 0f : TokenLineHeight);
            return new Vector2(w, rowH);
        }

        /// <summary>追加一条消息（仅写数据），返回行 id，供回复到达后回填 token。</summary>
        public int AppendMessage(bool fromUser, string text, string tokenLabel = "")
        {
            if (_content == null || string.IsNullOrEmpty(text)) return 0;
            EnsureChatLayout();
            CaptureChatAnchor();
            if (!_history.Append(fromUser, text, tokenLabel))
                ShowToast("聊天记录保存失败，本条仅在本次运行中显示");

            int id = ++_rowSeq;
            float top = ContentHeight();
            var size = MeasureRow(text, tokenLabel);
            _rows.Add(new MessageRow
            {
                id = id, fromUser = fromUser, text = text,
                tokenLabel = string.IsNullOrEmpty(tokenLabel) ? "" : tokenLabel,
                top = top, height = size.y,
            });
            // 行数据不持有 Unity 对象；气泡尺寸在绑定时按 w 复算。
            _rowWidths[id] = size.x;
            ApplyContentHeight();
            RestoreChatAnchor();
            BindVisibleRows();
            return id;
        }

        private readonly Dictionary<int, float> _rowWidths = new Dictionary<int, float>();

        /// <summary>回复到达后，在对应消息下补上本轮 token（仅改数据 + 从受影响行起重算）。</summary>
        public void SetRowTokens(int id, string label)
        {
            if (id <= 0 || string.IsNullOrEmpty(label)) return;
            for (int i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                if (r.id != id || !string.IsNullOrEmpty(r.tokenLabel)) continue;
                CaptureChatAnchor();
                r.tokenLabel = label;
                r.height += TokenLineHeight;
                ReflowFrom(i);
                RestoreChatAnchor();
                BindVisibleRows(true);
                return;
            }
        }

        private float ContentHeight()
        {
            if (_rows.Count == 0) return 0f;
            var last = _rows[_rows.Count - 1];
            return last.top + last.height;
        }

        private void ReflowFrom(int index)
        {
            float y = index > 0 ? _rows[index - 1].top + _rows[index - 1].height : 0f;
            for (int i = index; i < _rows.Count; i++)
            {
                _rows[i].top = y;
                y += _rows[i].height;
            }
            ApplyContentHeight();
        }

        private void ApplyContentHeight()
        {
            if (_content == null) return;
            _content.sizeDelta = new Vector2(0f, Mathf.Max(ContentHeight(), 10f));
        }

        // ------------------------------------------------------------ 滚动锚点（§3.2）
        private float ViewportHeight()
        {
            return _scroll != null && _scroll.viewport.rect.height > 0f
                ? _scroll.viewport.rect.height : 400f;
        }

        private float MaxOffset()
        {
            return Mathf.Max(0f, ContentHeight() - ViewportHeight());
        }

        private void CaptureChatAnchor()
        {
            if (_content == null || !_chatOpen || Suspended || _chatWidth <= 10f) return;
            float offset = Mathf.Clamp(_content.anchoredPosition.y, 0f, MaxOffset());
            _followBottom = (MaxOffset() - offset) <= 24f;
            if (_followBottom)
            {
                _anchorRowId = 0;
                _anchorInset = 0f;
                return;
            }
            // 上翻中：记录首个可见行 id 与行内偏移。
            var row = FindRowAtOffset(offset);
            _anchorRowId = row != null ? row.id : 0;
            _anchorInset = row != null ? offset - row.top : 0f;
        }

        private MessageRow FindRowAtOffset(float offset)
        {
            int lo = 0, hi = _rows.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (_rows[mid].top + _rows[mid].height <= offset) lo = mid + 1;
                else hi = mid;
            }
            return lo < _rows.Count ? _rows[lo] : null;
        }

        private void RestoreChatAnchor()
        {
            if (_content == null) return;
            if (_followBottom)
            {
                _content.anchoredPosition = new Vector2(_content.anchoredPosition.x, MaxOffset());
                return;
            }
            var row = _anchorRowId > 0 ? _rows[_anchorRowId - 1] : null;
            float target = row == null ? 0f : row.top + Mathf.Clamp(_anchorInset, 0f, row.height - 1f);
            _content.anchoredPosition = new Vector2(
                _content.anchoredPosition.x, Mathf.Clamp(target, 0f, MaxOffset()));
        }

        private void OnChatScroll()
        {
            if (!_chatOpen || Suspended || _content == null || _scaler == null) return;
            if (EnsureChatLayout()) return;
            CaptureChatAnchor();
            BindVisibleRows();
        }

        // ------------------------------------------------------------ 可见行虚拟绑定（§3.1）
        private RowView CreateRowView()
        {
            var go = PetTheme.Node(_content, "Row");
            go.anchorMin = new Vector2(0f, 1f);
            go.anchorMax = new Vector2(1f, 1f);
            go.pivot = new Vector2(0f, 1f);
            var bubble = PetTheme.Panel(go, "Bubble", PetTheme.CharaBubble);
            var brt = bubble.rectTransform;
            brt.pivot = new Vector2(0f, 1f);
            brt.anchoredPosition = Vector2.zero;
            var label = PetTheme.Label(bubble.transform, "Text", "", 20, PetTheme.TextMain, TextAnchor.UpperLeft);
            PetTheme.Stretch(label.rectTransform, Vector2.zero, Vector2.one,
                new Vector2(14f, 12f), new Vector2(-14f, -12f));

            float ax = 0f;
            var token = PetTheme.Label(go, "Tokens", "", 12, PetTheme.TextHint, TextAnchor.MiddleLeft);
            PetTheme.Place(token.rectTransform, new Vector2(ax, 1f), new Vector2(ax, 1f),
                new Vector2(260f, TokenLineHeight), new Vector2(0f, -46f));
            return new RowView { go = go.gameObject, rt = go, bubble = brt, label = label, token = token };
        }

        private void BindRowView(RowView view, MessageRow row)
        {
            view.boundId = row.id;
            view.rt.anchoredPosition = new Vector2(0f, -row.top);
            view.rt.sizeDelta = new Vector2(0f, row.height);
            bool user = row.fromUser;
            // 重置左右锚点、背景色、文本、宽高、token 显隐。
            view.bubble.anchorMin = view.bubble.anchorMax = new Vector2(user ? 1f : 0f, 1f);
            view.bubble.pivot = new Vector2(user ? 1f : 0f, 1f);
            view.bubble.GetComponent<Image>().color = user ? PetTheme.UserBubble : PetTheme.CharaBubble;
            float w = _rowWidths.TryGetValue(row.id, out var width) ? width : 320f;
            float bubbleH = row.height - 12f - (string.IsNullOrEmpty(row.tokenLabel) ? 0f : TokenLineHeight);
            view.bubble.sizeDelta = new Vector2(w, Mathf.Max(46f, bubbleH));
            view.label.text = row.text ?? "";
            view.label.alignment = TextAnchor.UpperLeft;
            bool showToken = !string.IsNullOrEmpty(row.tokenLabel);
            view.token.gameObject.SetActive(showToken);
            if (showToken)
            {
                view.token.text = row.tokenLabel;
                view.token.alignment = user ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
                float ax = user ? 1f : 0f;
                view.token.rectTransform.anchorMin = view.token.rectTransform.anchorMax = new Vector2(ax, 1f);
                view.token.rectTransform.anchoredPosition = new Vector2(0f, -bubbleH - 2f);
            }
            view.go.SetActive(true);
        }

        private void BindVisibleRows(bool force = false)
        {
            if (!_chatOpen || _content == null || _scroll == null || _chatWidth <= 10f) return;
            float offset = Mathf.Clamp(_content.anchoredPosition.y, 0f, MaxOffset());
            float vh = ViewportHeight();
            float top = offset - 2f * 60f;
            float bottom = offset + vh + 2f * 60f;

            // 二分找到首个 top+height >= top 的行。
            int lo = 0, hi = _rows.Count, start = _rows.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                var r = _rows[mid];
                if (r.top + r.height >= top) { start = mid; hi = mid; }
                else lo = mid + 1;
            }

            var needed = new HashSet<int>();
            for (int i = start; i < _rows.Count; i++)
            {
                var r = _rows[i];
                if (r.top > bottom) break;
                needed.Add(r.id);
            }

            // 回收不再可见的视图。
            for (int i = _rowViews.Count - 1; i >= 0; i--)
            {
                var v = _rowViews[i];
                if (v.boundId != 0 && !needed.Contains(v.boundId))
                {
                    v.go.SetActive(false);
                    v.boundId = 0;
                    _rowViewPool.Push(v);
                    _rowViews.RemoveAt(i);
                }
            }

            // 绑定新可见行。
            foreach (var id in needed)
            {
                var existing = _rowViews.Find(v => v.boundId == id);
                var row = _rows[id - 1];
                if (existing != null)
                {
                    if (force) BindRowView(existing, row);
                    continue;
                }
                var view = _rowViewPool.Count > 0 ? _rowViewPool.Pop() : CreateRowView();
                BindRowView(view, row);
                _rowViews.Add(view);
            }
        }

        // 仅在可见且尺寸有效时测量。首页恢复与窗口切换都使用上一次有效的滚动锚点。
        private bool EnsureChatLayout()
        {
            if (!_chatOpen || Suspended || _scroll == null) return false;
            var rect = _scroll.viewport.rect;
            if (rect.width <= 10f || rect.height <= 0f) return false;
            float scale = _scaler.scaleFactor;
            if (_chatWidth == rect.width && _chatHeight == rect.height && _chatScale == scale) return false;
            _chatWidth = rect.width;
            _chatHeight = rect.height;
            _chatScale = scale;
            float y = 0f;
            for (int i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                var size = MeasureRow(r.text, r.tokenLabel);
                _rowWidths[r.id] = size.x;
                r.top = y;
                r.height = size.y;
                y += r.height;
            }
            ApplyContentHeight();
            RestoreChatAnchor();
            BindVisibleRows(true);
            return true;
        }

        private void LateUpdate()
        {
            EnsureChatLayout();
        }

        public void SetThinking(bool on)
        {
            if (_thinking != null) _thinking.SetActive(on);
        }

        private bool _waitingReply;
        private int _requestSerial;

        /// <summary>一次提交只触发一次；等待回复时保留草稿，重复回车不重复提交（§3.2.4）。</summary>
        private void Submit()
        {
            if (_input == null) return;
            var text = _input.text;
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(text.Trim())) return;
            if (_waitingReply) return;  // 等待回复时保留输入，重复点击 / 回车不清草稿。
            string trimmed = text.Trim();
            _input.text = string.Empty;
            BeginWait();
            if (OnSubmit != null) OnSubmit(trimmed);
            // 发送后保持输入焦点，便于连续输入；延迟一帧以覆盖 InputField 单行回车自动失焦。
            StartCoroutine(RefocusInput());
        }

        /// <summary>提交开始时进入等待态；由 PetRuntime 在收到回复 / 失败回调时结束。</summary>
        public int BeginWait()
        {
            _waitingReply = true;
            return ++_requestSerial;
        }

        /// <summary>只有匹配当前请求序号的回调才能结束等待，避免旧回调关闭新一轮等待。</summary>
        public void EndWait(int serial)
        {
            if (serial != _requestSerial) return;
            _waitingReply = false;
        }

        public bool IsWaitingReply { get { return _waitingReply; } }
        public int CurrentRequestSerial { get { return _requestSerial; } }

        /// <summary>角色切换 / 重入时废弃在途请求：递增序号使旧回调失效并结束等待态。</summary>
        public int CancelPending()
        {
            SetThinking(false);
            _requestSerial++;
            _waitingReply = false;
            return _requestSerial;
        }

        private IEnumerator RefocusInput()
        {
            yield return null;
            if (_input != null && _chatOpen) _input.ActivateInputField();
        }

        public void OpenChat()
        {
            _chatOpen = true;
            if (_chatRoot != null) _chatRoot.gameObject.SetActive(true);
            HideBubble();
            EnsureChatLayout();
            RestoreChatAnchor();
            BindVisibleRows();
        }

        public void CloseChat()
        {
            CaptureChatAnchor();
            _chatOpen = false;
            if (_chatRoot != null) _chatRoot.gameObject.SetActive(false);
        }

        public void ToggleChat()
        {
            if (_chatOpen) CloseChat(); else OpenChat();
        }

        // ---------------------------------------------------------------- 右键菜单

        // 菜单排版：文字统一左对齐（x=58），开关图标位于 x=20~46；
        // 七行菜单项 + 一条分隔线合计 384px，配置中的 MenuOverlayHeight 只可更大。
        public const float MenuWidth = 220f;
        public const float MenuContentHeight = 384f;
        private const float MenuItemHeight = 48f;
        private const float MenuRowStep = 52f;
        private const float MenuTop = 6f;

        /// <summary>第 i 行菜单项的顶部 y（相对菜单顶端，向下为负）。</summary>
        private static float MenuRowY(int i) { return -(MenuTop + i * MenuRowStep); }

        /// <summary>兼容旧 pet_config.json：菜单高度不小于新排版所需高度。</summary>
        public static float MenuHeight(PetConfigData cfg)
        {
            return Mathf.Max(MenuContentHeight, cfg != null ? cfg.MenuOverlayHeight : 0f);
        }

        /// <summary>菜单行：细圆角边框 + 左对齐文字；withIcon 时左侧预留开关图标位。</summary>
        private Button MenuButton(Transform parent, string name, string text, float y,
            bool withIcon, Action onClick)
        {
            var btn = PetTheme.Button(parent, name, text, PetTheme.MenuBg, PetTheme.MenuText, 20, onClick);
            var bg = btn.GetComponent<Image>();
            bg.sprite = null;
            bg.type = Image.Type.Simple;
            PetTheme.Place(btn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(MenuWidth - 4f, MenuItemHeight), new Vector2(2f, y));

            var label = btn.GetComponentInChildren<Text>();
            if (label != null)
            {
                label.alignment = TextAnchor.MiddleLeft;
                PetTheme.Stretch(label.rectTransform, Vector2.zero, Vector2.one,
                    new Vector2(58f, 4f), new Vector2(-12f, -4f));
            }

            if (withIcon)
            {
                var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(btn.transform, false);
                var icon = iconGo.GetComponent<Image>();
                icon.sprite = PetTheme.MenuToggleIcon;
                icon.preserveAspect = true;
                icon.raycastTarget = false;
                PetTheme.Place(iconGo.GetComponent<RectTransform>(),
                    new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(26f, 26f), new Vector2(20f, -11f));
            }
            return btn;
        }

        private static Image MenuIcon(Button btn)
        {
            var t = btn != null ? btn.transform.Find("Icon") : null;
            return t != null ? t.GetComponent<Image>() : null;
        }

        private void MenuSeparator(Transform parent, float y)
        {
            var go = new GameObject("Separator", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = null;
            img.color = PetTheme.MenuSeparator;
            img.raycastTarget = false;
            PetTheme.Place(go.GetComponent<RectTransform>(),
                new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(MenuWidth - 28f, 1f), new Vector2(14f, y));
        }

        /// <summary>开：彩色马蹄铁；关：同图标淡出，只用图标表示状态、不附加文字。</summary>
        private static void SetToggleIcon(Image icon, bool on)
        {
            if (icon == null) return;
            if (PetTheme.MenuToggleIconIsFallback)
            {
                var c = PetTheme.Accent;
                icon.color = new Color(c.r, c.g, c.b, on ? 1f : 0.20f);
            }
            else
            {
                icon.color = on ? Color.white : new Color(1f, 1f, 1f, 0.20f);
            }
        }

        private void RefreshMenuToggles()
        {
            SetToggleIcon(_menuWanderIcon, _cfg != null && _cfg.WanderEnabled);
            SetToggleIcon(_menuPerceptionIcon, _cfg != null && _cfg.PerceptionEnabled);
            // 开机启动以 HKCU Run 注册表项为权威，不只读配置镜像，避免外部改动后状态不一致。
            SetToggleIcon(_menuAutoStartIcon, PetAutoStart.IsEnabled());
        }

        /// <summary>散步模式：持久化配置，并通知运行时立即启停走动循环。</summary>
        private void ToggleWander(bool on)
        {
            if (_cfg == null) return;
            _cfg.WanderEnabled = on;
            PetConfig.Save(_cfg);
            SetToggleIcon(_menuWanderIcon, on);
            if (OnToggleWander != null) OnToggleWander(on);
            ShowToast(on ? "散步模式已开启" : "散步模式已关闭");
        }

        /// <summary>开机启动：写 / 删 HKCU Run 项，状态以注册表回读为准，并镜像到配置。</summary>
        private void ToggleAutoStart(bool on)
        {
            bool ok = PetAutoStart.SetEnabled(on);
            bool state = PetAutoStart.IsEnabled();
            SetToggleIcon(_menuAutoStartIcon, state);
            if (OnToggleAutoStart != null) OnToggleAutoStart(state);
            ShowToast(!ok ? "开机启动设置失败"
                : (on ? "开机启动已开启" : "开机启动已关闭"));
        }

        private void BuildMenu()
        {
            _menuRoot = PetTheme.Node(_root, "ContextMenu");
            PetTheme.Place(_menuRoot, Vector2.zero, new Vector2(0f, 1f),
                new Vector2(MenuWidth, MenuHeight(_cfg)), Vector2.zero);

            var border = PetTheme.Panel(_menuRoot, "Border", PetTheme.MenuBorder, true);
            border.sprite = PetTheme.RoundedSmall;
            PetTheme.Stretch(border.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var inner = PetTheme.Panel(border.transform, "Inner", PetTheme.MenuBg, true);
            inner.sprite = PetTheme.RoundedSmall;
            PetTheme.Stretch(inner.rectTransform, Vector2.zero, Vector2.one,
                new Vector2(1, 1), new Vector2(-1, -1));

            var primary = MenuButton(inner.transform, "Primary", "查看器", MenuRowY(0), false, () =>
            {
                HideMenu();
                if (_petMode)
                {
                    if (OnRequestViewer != null) OnRequestViewer();
                }
                else
                {
                    if (OnRequestPet != null) OnRequestPet();
                }
            });
            _menuPrimaryLabel = primary.GetComponentInChildren<Text>();

            MenuButton(inner.transform, "SwitchChara", "切换模型", MenuRowY(1), false, () =>
            {
                HideMenu();
                if (OnRequestCharaPanel != null) OnRequestCharaPanel();
            });

            var wander = MenuButton(inner.transform, "Wander", "散步模式", MenuRowY(2), true, () =>
            {
                HideMenu(true);
                ToggleWander(_cfg != null && !_cfg.WanderEnabled);
            });
            _menuWanderIcon = MenuIcon(wander);

            var perception = MenuButton(inner.transform, "Perception", "屏幕感知", MenuRowY(3), true, () =>
            {
                // 只是切个开关，菜单收起后把刚才让位的对话面板还回去。
                HideMenu(true);
                TogglePerception(_cfg != null && !_cfg.PerceptionEnabled);
            });
            _menuPerceptionIcon = MenuIcon(perception);

            var autoStart = MenuButton(inner.transform, "AutoStart", "开机启动", MenuRowY(4), true, () =>
            {
                HideMenu(true);
                ToggleAutoStart(!PetAutoStart.IsEnabled());
            });
            _menuAutoStartIcon = MenuIcon(autoStart);
            _menuAutoStartRow = autoStart.gameObject;

            var minimize = MenuButton(inner.transform, "Minimize", "最小化", MenuRowY(5), false, () =>
            {
                HideMenu();
                if (OnRequestMinimize != null) OnRequestMinimize();
            });
            _menuMinimizeRow = minimize.gameObject;

            MenuSeparator(inner.transform, MenuRowY(6));

            MenuButton(inner.transform, "Quit", "关闭", MenuRowY(6) - 8f, false, () =>
            {
                HideMenu();
                if (OnRequestQuit != null) OnRequestQuit();
            });

            _menuRoot.gameObject.SetActive(false);
        }

        public void ShowMenu(Vector2 screenPos, bool petMode)
        {
            if (_menuRoot == null) return;
            _petMode = petMode;
            // 桌宠下菜单与对话面板共用同一块 UI 区。先收起面板再弹菜单，
            // 否则菜单会压在面板左上角（实机反馈的重叠问题）；历史消息仍保留在滚动容器中。
            _restoreChatAfterMenu = petMode && _chatOpen;
            if (_restoreChatAfterMenu) CloseChat();
            if (_menuPrimaryLabel != null) _menuPrimaryLabel.text = petMode ? "查看器" : "桌宠";
            // 开机启动 / 最小化是桌宠模式的菜单项；查看器里不显示。
            if (_menuAutoStartRow != null) _menuAutoStartRow.SetActive(petMode);
            if (_menuMinimizeRow != null) _menuMinimizeRow.SetActive(petMode);
            RefreshMenuToggles();
            _menuRoot.gameObject.SetActive(true);
            HideBubble();
            // 位置由 ApplyLayout 依据 UI 区矩形统一放置，紧贴角色而非固定在窗口远端。
            ApplyLayout();
        }

        /// <summary>
        /// restoreChat=true 用于「点空白处 / 失焦」这类纯关闭：把因让位而收起的对话面板恢复，
        /// 菜单项触发的跳转（切换模式、切换模型、退出）不恢复。
        /// </summary>
        public void HideMenu(bool restoreChat = false)
        {
            if (_menuRoot != null) _menuRoot.gameObject.SetActive(false);
            bool pending = _restoreChatAfterMenu;
            _restoreChatAfterMenu = false;
            if (restoreChat && pending && _petMode) OpenChat();
        }

        // ---------------------------------------------------------------- 查看器入口 / 提示

        private void BuildViewerBar()
        {
            var names = _cfg.ViewerEntryNames ?? new string[0];
            int count = names.Length + 2;
            _viewerBar = PetTheme.Node(_root, "ViewerEntries");
            PetTheme.Place(_viewerBar, new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(170, count * 48 + 16), new Vector2(-24, -24));

            for (int i = 0; i < names.Length; i++)
            {
                var label = names[i];
                int index = i;
                var b = PetTheme.Button(_viewerBar, "Entry" + i, label,
                    PetTheme.PanelHeader, PetTheme.TextMain, 18,
                    () =>
                    {
                        if (index == 0) OpenCharaPanel();
                        else if (index == 1) OpenSettingsPanel();
                        else ShowToast("「" + label + "」功能开发中，已预留入口");
                    });
                PetTheme.Place(b.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(170, 44), new Vector2(0, -8 - i * 48));
            }

            var back = PetTheme.Button(_viewerBar, "BackToPet", "返回桌宠",
                PetTheme.UserBubble, PetTheme.TextMain, 18,
                () => { if (OnRequestPet != null) OnRequestPet(); });
            PetTheme.Place(back.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(170, 44), new Vector2(0, -8 - names.Length * 48));

            var full = PetTheme.Button(_viewerBar, "FullscreenToggle", "全屏模式",
                PetTheme.InputBg, PetTheme.TextMain, 18,
                () => { if (OnToggleFullscreen != null) OnToggleFullscreen(); });
            PetTheme.Place(full.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(170, 44), new Vector2(0, -8 - (names.Length + 1) * 48));
            _fullscreenLabel = full.GetComponentInChildren<Text>();

            _viewerBar.gameObject.SetActive(false);
        }

        private void BuildToast()
        {
            _toastRoot = PetTheme.Node(_root, "Toast");
            PetTheme.Place(_toastRoot, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(420, 54), new Vector2(0, 28));
            var bg = PetTheme.Panel(_toastRoot, "Bg", PetTheme.BubbleBg);
            PetTheme.Stretch(bg.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _toastText = PetTheme.Label(bg.transform, "Text", string.Empty, 18, PetTheme.TextMain, TextAnchor.MiddleCenter);
            PetTheme.Stretch(_toastText.rectTransform, Vector2.zero, Vector2.one,
                new Vector2(14, 8), new Vector2(-14, -8));
            _toastRoot.gameObject.SetActive(false);
        }

        // ---------------------------------------------------------------- 换装条（仅查看器）

        private void BuildCostumeBar()
        {
            _costumeBar = PetTheme.Node(_root, "CostumeBar");
            PetTheme.Place(_costumeBar, new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(560, 56), new Vector2(-24, 16));
            var bg = PetTheme.Panel(_costumeBar, "Bg", PetTheme.PanelBg);
            PetTheme.Stretch(bg.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _costumeBar.gameObject.SetActive(false);
        }

        /// <summary>按当前角色的可用服装重建按钮条；名称取自角色目录（dress_data）。</summary>
        public void SetCostumes(PetCharaInfo chara, List<string> ids, string current)
        {
            if (_costumeBar == null || ids == null) return;
            foreach (var b in _costumeButtons)
            {
                if (b != null) Destroy(b.gameObject);
            }
            _costumeButtons.Clear();
            _costumeIds = new List<string>(ids);
            _costumeChara = chara;

            float width = Mathf.Min(760f, Mathf.Max(240f, ids.Count * 140f + 16f));
            _costumeBar.sizeDelta = new Vector2(width, 56f);
            float bw = Mathf.Max(80f, Mathf.Min(150f,
                (width - 16f) / Mathf.Max(1, ids.Count) - 8f));

            for (int i = 0; i < ids.Count; i++)
            {
                var id = ids[i];
                var btn = PetTheme.Button(_costumeBar, "Costume" + i, CostumeLabel(id),
                    PetTheme.PanelHeader, PetTheme.TextMain, 15,
                    () => { if (OnSelectCostume != null) OnSelectCostume(id); });
                PetTheme.Place(btn.GetComponent<RectTransform>(),
                    new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                    new Vector2(bw, 40f), new Vector2(8f + i * (bw + 8f), 0f));
                _costumeButtons.Add(btn);
            }
            SetCostumeSelection(current);
        }

        public void SetCostumeSelection(string id)
        {
            for (int i = 0; i < _costumeIds.Count && i < _costumeButtons.Count; i++)
            {
                var btn = _costumeButtons[i];
                if (btn == null) continue;
                var img = btn.GetComponent<Image>();
                if (img != null)
                    img.color = _costumeIds[i] == id ? PetTheme.UserBubble : PetTheme.PanelHeader;
            }
        }

        private string CostumeLabel(string id)
        {
            if (_costumeChara != null) return _costumeChara.CostumeLabel(id);
            return id == "00" ? "默认制服" : "服装 " + id;
        }

        // ---------------------------------------------------------------- 切换模型面板（仅查看器）

        // ---------------------------------------------------------------- 设置子页面

        private void BuildSettingsPanel()
        {
            _settingsPanel = PetTheme.Node(_root, "SettingsPanel");
            // 贴在左侧对话区上方，避免遮住位于画面偏右的 3D 模型。
            PetTheme.Place(_settingsPanel, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(520, 700), new Vector2(24, -24));
            var bg = PetTheme.Panel(_settingsPanel, "Bg", PetTheme.PanelBg, true);
            PetTheme.Stretch(bg.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var title = PetTheme.Label(_settingsPanel, "Title", "设置", 24, PetTheme.TextMain);
            PetTheme.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(340, 40), new Vector2(18, -12));
            var close = PetTheme.Button(_settingsPanel, "Close", "×", PetTheme.InputBg, PetTheme.TextMain, 24,
                CloseSettingsPanel);
            PetTheme.Place(close.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(44, 40), new Vector2(-12, -12));

            var scrollGo = PetTheme.Node(_settingsPanel, "SettingsScroll");
            scrollGo.anchorMin = Vector2.zero;
            scrollGo.anchorMax = Vector2.one;
            scrollGo.offsetMin = new Vector2(18f, 16f);
            scrollGo.offsetMax = new Vector2(-18f, -64f);
            PetTheme.ScrollHitArea(scrollGo);
            _settingsScroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            var scroll = _settingsScroll;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = _cfg != null ? Mathf.Max(1f, _cfg.SettingsScrollSensitivity) : 120f;
            scroll.inertia = false;
            var viewport = PetTheme.Node(scrollGo, "Viewport");
            PetTheme.Stretch(viewport, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            viewport.gameObject.AddComponent<RectMask2D>();
            scroll.viewport = viewport;
            _settingsContent = PetTheme.Node(viewport, "Content");
            _settingsContent.anchorMin = new Vector2(0f, 1f);
            _settingsContent.anchorMax = new Vector2(1f, 1f);
            _settingsContent.pivot = new Vector2(0f, 1f);
            _settingsContent.sizeDelta = Vector2.zero;
            _settingsContent.anchoredPosition = Vector2.zero;
            scroll.content = _settingsContent;
            _settingsPanel.gameObject.SetActive(false);
        }

        private void SetRow(RectTransform rt, float x, float w, float h, float y)
        {
            PetTheme.Place(rt, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(w, h), new Vector2(x, -y));
        }

        private void Section(string name)
        {
            _sy += 14;
            var bar = PetTheme.Panel(_settingsContent, "Sec", PetTheme.PanelHeader);
            SetRow(bar.rectTransform, 0, 480, 34, _sy);
            var t = PetTheme.Label(bar.transform, "Text", name, 17, PetTheme.TextMain);
            PetTheme.Stretch(t.rectTransform, Vector2.zero, Vector2.one, new Vector2(12, 4), new Vector2(-12, -4));
            _sy += 40;
        }

        private Text SLabel(string text, int size, Color color, float h = 26)
        {
            var t = PetTheme.Label(_settingsContent, "L", text, size, color);
            SetRow(t.rectTransform, 0, 480, h, _sy);
            _sy += h;
            return t;
        }

        private void InputRow(string key, string hint, string value)
        {
            var f = PetTheme.Input(_settingsContent, key, hint, 15);
            SetRow(f.GetComponent<RectTransform>(), 0, 480, 38, _sy);
            f.text = value ?? string.Empty;
            _settingInputs[key] = f;
            _sy += 46;
        }

        private void TextAreaRow(string key, string hint, string value, float height)
        {
            // 嵌套 ScrollRect 必须挂在 InputField 的祖先上：滚轮事件从 pointerEnter 向上找
            // IScrollHandler，挂子节点会被 InputField 的 IPointerEnterHandler 绕过。
            var box = PetTheme.Node(_settingsContent, key + "Scroll");
            SetRow(box, 0, 480, height, _sy);
            var hit = box.gameObject.AddComponent<Image>();
            hit.sprite = PetTheme.Rounded;
            hit.color = new Color(0f, 0f, 0f, 0f);
            hit.raycastTarget = true;
            var scroll = box.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = false;
            scroll.scrollSensitivity = 42f;
            var viewport = PetTheme.Node(box, "Viewport");
            PetTheme.Stretch(viewport, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            viewport.gameObject.AddComponent<RectMask2D>();
            scroll.viewport = viewport;

            var content = PetTheme.Node(viewport, "Content");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0f, 1f);
            content.sizeDelta = new Vector2(0f, height);
            content.anchoredPosition = Vector2.zero;
            scroll.content = content;

            PetScrollInputHit inputHit;
            var f = PetTheme.ScrollInput(content, key, hint, 14, out inputHit);
            inputHit.clipRect = viewport;
            f.textComponent.alignment = TextAnchor.UpperLeft;
            var hintText = f.placeholder as Text;
            if (hintText != null) hintText.alignment = TextAnchor.UpperLeft;
            PetTheme.Stretch(f.GetComponent<RectTransform>(), Vector2.zero, Vector2.one,
                Vector2.zero, Vector2.zero);
            f.Init(scroll, _settingsScroll);

            var track = PetTheme.Panel(box, "Scrollbar", PetTheme.PanelHeader, true);
            PetTheme.Place(track.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(12, height), Vector2.zero);
            var bar = track.gameObject.AddComponent<Scrollbar>();
            var handle = PetTheme.Panel(track.transform, "Handle", PetTheme.TextHint, true);
            PetTheme.Stretch(handle.rectTransform, Vector2.zero, Vector2.one,
                new Vector2(2, 2), new Vector2(-2, -2));
            bar.handleRect = handle.rectTransform;
            bar.targetGraphic = handle;
            bar.direction = Scrollbar.Direction.BottomToTop;
            scroll.verticalScrollbar = bar;

            var updater = box.gameObject.AddComponent<PetTextScrollArea>();
            updater.Init(content, f, scroll, bar, height, _settingsScroll);

            f.text = value ?? string.Empty;
            _settingInputs[key] = f;
            _sy += height + 8;
        }

        private void ButtonAt(string name, string label, float x, float w, float y, Color bg, Action act)
        {
            var b = PetTheme.Button(_settingsContent, name, label, bg, PetTheme.TextMain, 16, act);
            SetRow(b.GetComponent<RectTransform>(), x, w, 36, y);
        }

        private string Val(string key)
        {
            InputField f;
            return _settingInputs.TryGetValue(key, out f) && f != null ? f.text.Trim() : string.Empty;
        }

        private string ApiBase()
        {
            return PetSettingsService.ServiceBase(_cfg != null ? _cfg.ChatEndpoint : null);
        }

        /// <summary>人设相关端点统一附带当前素材包角色名，服务端据此选取该角色的默认人设。</summary>
        private string CharaQuery()
        {
            string name = _cfg != null ? _cfg.CharacterName : string.Empty;
            return string.IsNullOrEmpty(name) ? string.Empty : "?chara=" + Uri.EscapeDataString(name);
        }

        private void BuildSettingsContent()
        {
            if (_settingsContent == null) return;
            for (int i = _settingsContent.childCount - 1; i >= 0; i--)
            {
                var child = _settingsContent.GetChild(i);
                child.gameObject.SetActive(false);
                Destroy(child.gameObject);
            }
            _settingInputs.Clear();
            _sy = 0;

            Section("她的设定 · " + (_cfg != null ? _cfg.CharacterName : string.Empty));
            SLabel("名字 · 留空用素材包里的名字", 14, PetTheme.TextHint, 22);
            InputRow("p_name", "留空用素材包里的名字", _personaView != null ? _personaView.name : "");
            SLabel("她怎么叫你 · 留空就不特别称呼", 14, PetTheme.TextHint, 22);
            InputRow("p_title", "留空就不特别称呼", _personaView != null ? _personaView.user_title : "");
            SLabel("人设：她是谁、怎么说话（性格、身份、说话方式都写在这里）", 14, PetTheme.TextHint, 24);
            string body = _personaView != null && !string.IsNullOrEmpty(_personaView.text)
                ? _personaView.text
                : (_personaView != null ? _personaView.default_text : "");
            TextAreaRow("p_text", "人设正文，可用 {name} 与 {user_title} 占位符", body, 300);
            ButtonAt("PersonaSave", "保存设定", 0, 160, _sy, PetTheme.UserBubble, SavePersona);
            ButtonAt("PersonaReset", "恢复默认", 172, 160, _sy, PetTheme.InputBg, ResetPersona);
            _sy += 46;

            Section("动作与表情");
            BuildPerformanceRows();

            Section("自定义 LLM");
            ButtonAt("LlmMode", _settingsSeparate ? "模式：分别配置" : "模式：三套共用",
                0, 220, _sy, PetTheme.InputBg, () =>
                {
                    _settingsSeparate = !_settingsSeparate;
                    BuildSettingsContent();
                });
            _sy += 44;
            if (_settingsSeparate)
            {
                string[] groups = { "chat", "emotion", "translate" };
                string[] names = { "对话", "情绪", "翻译" };
                for (int i = 0; i < groups.Length; i++)
                {
                    var c = ClientConfig(groups[i]);
                    SLabel(names[i], 15, PetTheme.TextMain, 22);
                    LlmInputs(groups[i], c);
                }
            }
            else
            {
                LlmInputs("s", _serverConfig != null ? _serverConfig.chat : null);
            }
            ButtonAt("LlmSave", "保存 LLM 设置", 0, 200, _sy, PetTheme.UserBubble, SaveLlm);
            _sy += 44;

            Section("禁止读取的应用");
            InputRow("bl_new", "输入进程名或标题关键字", string.Empty);
            ButtonAt("BlAdd", "添加", 0, 120, _sy, PetTheme.UserBubble, AddBlacklist);
            _sy += 44;
            var list = _perceptionView != null && _perceptionView.blacklist != null
                ? _perceptionView.blacklist : new string[0];
            foreach (var item in list)
            {
                string captured = item;
                var t = PetTheme.Label(_settingsContent, "Item", item, 15, PetTheme.TextMain);
                SetRow(t.rectTransform, 0, 420, 30, _sy);
                ButtonAt("Del", "×", 430, 46, _sy, PetTheme.InputBg, () => RemoveBlacklist(captured));
                _sy += 36;
            }

            Section("屏幕感知与隐私");
            bool on = _cfg != null && _cfg.PerceptionEnabled;
            ButtonAt("PerceptionToggle", "屏幕感知：" + (on ? "开（点击关闭）" : "关（点击开启）"),
                0, 300, _sy, on ? PetTheme.UserBubble : PetTheme.InputBg, () => TogglePerception(!on));
            _sy += 44;
            string reason = _perceptionView != null && !string.IsNullOrEmpty(_perceptionView.last_reason)
                ? _perceptionView.last_reason : "未知";
            SLabel("状态：" + reason, 14, PetTheme.TextHint);
            int interval = _perceptionView != null ? _perceptionView.sample_interval : 60;
            InputRow("sample_interval", "采样间隔（秒）", interval > 0 ? interval.ToString() : "60");
            ButtonAt("IntervalSave", "保存感知参数", 0, 200, _sy, PetTheme.UserBubble, SaveInterval);
            _sy += 56;

            Section("记忆系统");
            bool memOn = _memoryView != null && _memoryView.settings != null && _memoryView.settings.enabled;
            int memCount = _memoryView != null ? _memoryView.count : 0;
            _memorySummary = SLabel("已保存 " + memCount + " / 99 条记忆，保存在本机", 14, PetTheme.TextHint);
            ButtonAt("OpenMemory", "管理记忆", 0, 140, _sy,
                memOn ? PetTheme.UserBubble : PetTheme.InputBg, OpenMemoryPanel);
            _sy += 42;
            Section("自定义模型 · 预留（3D 资源）");
            SLabel("功能开发中，已预留入口", 14, PetTheme.TextHint);
            ButtonAt("ReservedModel", "查看", 0, 100, _sy, PetTheme.InputBg,
                () => ShowToast("「自定义模型」功能开发中，已预留入口"));
            _sy += 42;

            _settingsContent.sizeDelta = new Vector2(0, Mathf.Max(_sy, 700));
            _settingsContent.anchoredPosition = Vector2.zero;
            _settingsHeight = _sy;
        }

        private LlmClientConfig ClientConfig(string group)
        {
            if (_serverConfig == null) return null;
            if (group == "emotion") return _serverConfig.emotion;
            if (group == "translate") return _serverConfig.translate;
            return _serverConfig.chat;
        }

        private void LlmInputs(string key, LlmClientConfig c)
        {
            InputRow(key + "_api_url", "API 地址（OpenAI 兼容）", c != null ? c.api_url : "");
            InputRow(key + "_api_key", "API Key（留空或掩码表示不修改）", c != null ? c.api_key : "");
            InputRow(key + "_model", "模型名", c != null ? c.model : "");
            InputRow(key + "_proxy", "代理（可空）", c != null ? c.proxy : "");
        }

        private LlmClientConfig ReadLlm(string key)
        {
            return new LlmClientConfig
            {
                api_url = Val(key + "_api_url"),
                api_key = Val(key + "_api_key"),
                model = Val(key + "_model"),
                proxy = Val(key + "_proxy")
            };
        }

        private void SaveLlm()
        {
            var payload = new LlmPayload();
            if (_settingsSeparate)
            {
                payload.chat = ReadLlm("chat");
                payload.emotion = ReadLlm("emotion");
                payload.translate = ReadLlm("translate");
            }
            else
            {
                payload.shared = ReadLlm("s");
            }
            StartCoroutine(PetSettingsService.PostJson(ApiBase() + "/v1/config/llm",
                JsonUtility.ToJson(payload),
                ok => { ShowToast("已保存 LLM 设置"); RefreshSettings(); },
                err => ShowToast("保存 LLM 设置失败")));
        }

        private void BuildPerformanceRows()
        {
            var items = _performanceView != null && _performanceView.items != null
                ? _performanceView.items : new PerformanceItem[0];
            int limit = _performanceView != null && _performanceView.limit > 0 ? _performanceView.limit : 12;
            var counts = _performanceView != null ? _performanceView.enabled_count : null;
            SLabel("设置页共 " + items.Length + " 项；每类最多启用 " + limit + " 项，▶ 立即在模型上预览",
                14, PetTheme.TextHint);
            ButtonAt("OpenLibrary", "从全部动作/表情添加", 0, 240, _sy, PetTheme.UserBubble, OpenLibraryPanel);
            _sy += 44;
            foreach (var kind in new[] { "action", "face" })
            {
                int used = counts != null ? (kind == "action" ? counts.action : counts.face) : 0;
                SLabel((kind == "action" ? "动作" : "表情") + "（已启用 " + used + "/" + limit + "）",
                    16, PetTheme.TextMain, 26);
                foreach (var raw in items)
                {
                    if (raw == null || raw.kind != kind) continue;
                    var captured = raw;
                    var name = PetTheme.Label(_settingsContent, "Name", captured.name, 15, PetTheme.TextMain);
                    SetRow(name.rectTransform, 0, 250, 24, _sy);
                    ButtonAt("Preview", "▶", 260, 44, _sy, PetTheme.InputBg, () =>
                    {
                        if (OnPreviewPerformance != null) OnPreviewPerformance(captured);
                        ShowToast("预览：" + captured.name);
                    });
                    ButtonAt("Switch", captured.enabled ? "已开启" : "已关闭", 312, 94, _sy,
                        captured.enabled ? PetTheme.UserBubble : PetTheme.InputBg,
                        () => TogglePerformance(captured.id, !captured.enabled));
                    if (captured.custom)
                        ButtonAt("Remove", "×", 414, 56, _sy, PetTheme.InputBg,
                            () => RemoveFromSettings(captured.id));
                    _sy += 28;
                    var desc = PetTheme.Label(_settingsContent, "Desc", captured.desc, 13, PetTheme.TextHint);
                    SetRow(desc.rectTransform, 0, 480, 22, _sy);
                    _sy += 30;
                }
            }
            _sy += 10;
        }

        private void SavePersona()
        {
            var payload = new PersonaPayload
            {
                name = Val("p_name"),
                user_title = Val("p_title"),
                text = Val("p_text")
            };
            StartCoroutine(PetSettingsService.PostJson(ApiBase() + "/v1/config/persona" + CharaQuery(),
                JsonUtility.ToJson(payload),
                ok => { ShowToast("已保存她的设定，上下文已清空"); RefreshSettings(); },
                err => ShowToast("保存设定失败")));
        }

        private void ResetPersona()
        {
            StartCoroutine(PetSettingsService.PostJson(ApiBase() + "/v1/config/persona" + CharaQuery(),
                JsonUtility.ToJson(new PersonaResetPayload()),
                ok => { ShowToast("已恢复默认人设"); RefreshSettings(); },
                err => ShowToast("恢复默认失败")));
        }

        private void TogglePerformance(string id, bool enabled)
        {
            StartCoroutine(PetSettingsService.PostJson(ApiBase() + "/v1/config/actions",
                JsonUtility.ToJson(new PerformanceTogglePayload { id = id, enabled = enabled }),
                ok =>
                {
                    var ack = JsonUtility.FromJson<ActionAck>(ok);
                    if (ack == null || !ack.ok)
                    {
                        ShowToast(ack != null && !string.IsNullOrEmpty(ack.reason)
                            ? ack.reason : "开关保存失败");
                        return;
                    }
                    ApplyPerformanceAck(ack);
                    ShowToast(enabled ? "已开启" : "已关闭");
                },
                err => ShowToast("开关保存失败")));
        }

        private void RemoveFromSettings(string id)
        {
            StartCoroutine(PetSettingsService.PostJson(ApiBase() + "/v1/config/actions",
                JsonUtility.ToJson(new PerformanceRemovePayload { remove = id }),
                ok =>
                {
                    var ack = JsonUtility.FromJson<ActionAck>(ok);
                    ShowToast(ack != null && ack.ok ? "已从设置页移除" : "移除失败");
                    if (ack != null && ack.ok) ApplyPerformanceAck(ack);
                },
                err => ShowToast("移除失败")));
        }

        private void ApplyPerformanceAck(ActionAck ack)
        {
            if (_performanceView == null) _performanceView = new PerformanceView();
            _performanceView.items = ack.items;
            _performanceView.selected = ack.selected;
            _performanceView.disabled = ack.disabled;
            _performanceView.enabled_count = ack.enabled_count;
            _performanceView.limit = ack.limit;
            if (IsSettingsPanelOpen) BuildSettingsContent();
        }

        [Serializable]
        private class ActionAck
        {
            public bool ok;
            public string reason;
            public PerformanceItem[] items;
            public string[] selected;
            public string[] disabled;
            public PerformanceCounts enabled_count;
            public int limit;
        }

        private void AddBlacklist()
        {
            string value = Val("bl_new");
            if (string.IsNullOrEmpty(value)) return;
            var list = new List<string>(_perceptionView != null && _perceptionView.blacklist != null
                ? _perceptionView.blacklist : new string[0]);
            if (!list.Contains(value)) list.Add(value);
            SaveBlacklist(list.ToArray());
        }

        private void RemoveBlacklist(string item)
        {
            var list = new List<string>(_perceptionView != null && _perceptionView.blacklist != null
                ? _perceptionView.blacklist : new string[0]);
            list.Remove(item);
            SaveBlacklist(list.ToArray());
        }

        private void SaveBlacklist(string[] items)
        {
            StartCoroutine(PetSettingsService.PostJson(ApiBase() + "/v1/perception",
                JsonUtility.ToJson(new BlacklistPayload { blacklist = items }),
                ok => { ShowToast("已更新禁止读取的应用"); RefreshSettings(); },
                err => ShowToast("更新黑名单失败")));
        }

        private void SaveInterval()
        {
            int v;
            if (!int.TryParse(Val("sample_interval"), out v)) v = 60;
            v = Mathf.Clamp(v, 5, 3600);
            StartCoroutine(PetSettingsService.PostJson(ApiBase() + "/v1/perception",
                JsonUtility.ToJson(new IntervalPayload { sample_interval = v }),
                ok => { ShowToast("已保存感知参数"); RefreshSettings(); },
                err => ShowToast("保存感知参数失败")));
        }

        private void TogglePerception(bool on)
        {
            if (_cfg != null)
            {
                _cfg.PerceptionEnabled = on;
                PetConfig.Save(_cfg);
            }
            SetToggleIcon(_menuPerceptionIcon, on);
            StartCoroutine(PetSettingsService.PostJson(ApiBase() + "/v1/perception",
                JsonUtility.ToJson(new TogglePayload { enabled = on }),
                ok => { ShowToast(on ? "屏幕感知已开启" : "屏幕感知已关闭"); RefreshSettings(); },
                err => ShowToast("切换屏幕感知失败")));
        }

        /// <summary>设置页与右键菜单共用的配置回填；切换模型后也调用以刷新当前角色的人设正文。</summary>
        public void RefreshSettings()
        {
            string url = ApiBase();
            RefreshMemory();
            StartCoroutine(PetSettingsService.Get(url + "/v1/config", text =>
            {
                _serverConfig = JsonUtility.FromJson<ServerConfigData>(text);
                _perceptionView = _serverConfig != null ? _serverConfig.perception : null;
                StartCoroutine(PetSettingsService.Get(url + "/v1/perception/status", statusText =>
                {
                    var view = JsonUtility.FromJson<PerceptionView>(statusText);
                    if (view != null) _perceptionView = view;
                    StartCoroutine(PetSettingsService.Get(url + "/v1/config/persona" + CharaQuery(), personaText =>
                    {
                        _personaView = JsonUtility.FromJson<PersonaView>(personaText);
                        StartCoroutine(PetSettingsService.Get(url + "/v1/config/actions", actionText =>
                        {
                            _performanceView = JsonUtility.FromJson<PerformanceView>(actionText);
                            if (IsSettingsPanelOpen) BuildSettingsContent();
                        }, err => { if (IsSettingsPanelOpen) BuildSettingsContent(); }));
                    }, err => { if (IsSettingsPanelOpen) BuildSettingsContent(); }));
                }, err => { if (IsSettingsPanelOpen) BuildSettingsContent(); }));
            }, err =>
            {
                ShowToast("读取服务端配置失败");
                if (IsSettingsPanelOpen) BuildSettingsContent();
            }));
        }

        public bool IsSettingsPanelOpen
        {
            get { return _settingsPanel != null && _settingsPanel.gameObject.activeSelf; }
        }

        public void OpenSettingsPanel()
        {
            if (_petMode || _settingsPanel == null) return;
            CloseCharaPanel();
            CloseLibraryPanel();
            CloseMemoryPanel();
            _settingsPanel.gameObject.SetActive(true);
            RefreshSettings();
        }

        public void CloseSettingsPanel()
        {
            if (_settingsPanel != null) _settingsPanel.gameObject.SetActive(false);
        }

        // ---------------------------------------------------------------- 全部动作与表情资源库

        private const int LibraryPageSize = 7;

        private void BuildLibraryPanel()
        {
            _libraryPanel = PetTheme.Node(_root, "LibraryPanel");
            PetTheme.Place(_libraryPanel, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(520, 700), new Vector2(24, -24));
            var bg = PetTheme.Panel(_libraryPanel, "Bg", PetTheme.PanelBg, true);
            PetTheme.Stretch(bg.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var title = PetTheme.Label(_libraryPanel, "Title", "全部动作与表情", 24, PetTheme.TextMain);
            PetTheme.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(340, 40), new Vector2(18, -12));
            var close = PetTheme.Button(_libraryPanel, "Close", "×", PetTheme.InputBg, PetTheme.TextMain, 24,
                CloseLibraryPanel);
            PetTheme.Place(close.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(44, 40), new Vector2(-12, -12));

            var kind = PetTheme.Button(_libraryPanel, "Kind", "类别：动作", PetTheme.InputBg,
                PetTheme.TextMain, 16, LibraryKindToggle);
            PetTheme.Place(kind.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(160, 36), new Vector2(18, -64));
            _libraryKindLabel = kind.GetComponentInChildren<Text>();

            _librarySearch = PetTheme.Input(_libraryPanel, "Search", "按名称、编号或类别搜索", 15);
            PetTheme.Place(_librarySearch.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(340, 38), new Vector2(18, -108));
            var searchBtn = PetTheme.Button(_libraryPanel, "SearchBtn", "搜索", PetTheme.UserBubble,
                PetTheme.TextMain, 16, LibrarySearch);
            PetTheme.Place(searchBtn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(130, 36), new Vector2(368, -108));

            var status = PetTheme.Label(_libraryPanel, "Status", "共 0 项", 14, PetTheme.TextHint);
            PetTheme.Place(status.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(480, 26), new Vector2(18, -154));
            _libraryStatus = status;

            _libraryContent = PetTheme.Node(_libraryPanel, "LibraryContent");
            PetTheme.Stretch(_libraryContent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _libraryContent.offsetMin = new Vector2(18f, 80f);
            _libraryContent.offsetMax = new Vector2(-18f, -186f);

            var prev = PetTheme.Button(_libraryPanel, "Prev", "上一页", PetTheme.InputBg,
                PetTheme.TextMain, 16, () => LibraryTurn(-1));
            PetTheme.Place(prev.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(150, 36), new Vector2(18, 16));
            var next = PetTheme.Button(_libraryPanel, "Next", "下一页", PetTheme.InputBg,
                PetTheme.TextMain, 16, () => LibraryTurn(1));
            PetTheme.Place(next.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(150, 36), new Vector2(176, 16));
            _libraryPageLabel = PetTheme.Label(_libraryPanel, "PageLabel", "1 / 1", 14, PetTheme.TextHint,
                TextAnchor.MiddleRight);
            PetTheme.Place(_libraryPageLabel.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(160, 36), new Vector2(336, 16));
            var back = PetTheme.Button(_libraryPanel, "BackSettings", "返回设置", PetTheme.UserBubble,
                PetTheme.TextMain, 16, () => { CloseLibraryPanel(); OpenSettingsPanel(); });
            PetTheme.Place(back.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(130, 36), new Vector2(-12, -64));
            _libraryPanel.gameObject.SetActive(false);
        }

        public void OpenLibraryPanel()
        {
            if (_petMode || _libraryPanel == null) return;
            CloseCharaPanel();
            CloseSettingsPanel();
            CloseMemoryPanel();
            _libraryPanel.gameObject.SetActive(true);
            RefreshLibrary();
        }

        public void CloseLibraryPanel()
        {
            if (_libraryPanel != null) _libraryPanel.gameObject.SetActive(false);
        }

        private void LibraryKindToggle()
        {
            _libraryKind = _libraryKind == "action" ? "face" : "action";
            _libraryPage = 0;
            RefreshLibrary();
        }

        private void LibrarySearch()
        {
            _libraryQuery = _librarySearch != null ? _librarySearch.text.Trim() : "";
            _libraryPage = 0;
            RefreshLibrary();
        }

        private void LibraryTurn(int delta)
        {
            int pages = _libraryView != null && _libraryView.pages > 0 ? _libraryView.pages : 1;
            int next = Mathf.Clamp(_libraryPage + delta, 0, pages - 1);
            if (next == _libraryPage) return;
            _libraryPage = next;
            RefreshLibrary();
        }

        private void RefreshLibrary()
        {
            string url = ApiBase() + "/v1/config/actions/library?kind=" + _libraryKind
                + "&q=" + Uri.EscapeDataString(_libraryQuery) + "&page=" + _libraryPage
                + "&size=" + LibraryPageSize;
            StartCoroutine(PetSettingsService.Get(url, text =>
            {
                _libraryView = JsonUtility.FromJson<PerformanceLibraryView>(text);
                BuildLibraryRows();
            }, err => ShowToast("读取资源库失败")));
        }

        private void BuildLibraryRows()
        {
            if (_libraryContent == null) return;
            for (int i = _libraryContent.childCount - 1; i >= 0; i--)
            {
                var child = _libraryContent.GetChild(i);
                child.gameObject.SetActive(false);
                Destroy(child.gameObject);
            }
            int pages = _libraryView != null && _libraryView.pages > 0 ? _libraryView.pages : 1;
            int count = _libraryView != null ? _libraryView.total : 0;
            int limit = _performanceView != null && _performanceView.limit > 0 ? _performanceView.limit : 12;
            int used = _performanceView != null && _performanceView.enabled_count != null
                ? (_libraryKind == "action" ? _performanceView.enabled_count.action : _performanceView.enabled_count.face) : 0;
            if (_libraryStatus != null)
                _libraryStatus.text = $"{(_libraryKind == "action" ? "动作" : "表情")} 共 {count} 项 · 已启用 {used}/{limit}";
            if (_libraryKindLabel != null)
                _libraryKindLabel.text = _libraryKind == "action" ? "类别：动作" : "类别：表情";
            if (_libraryPageLabel != null)
                _libraryPageLabel.text = (_libraryPage + 1) + " / " + pages;
            if (_libraryView == null || _libraryView.items == null) return;
            for (int i = 0; i < _libraryView.items.Length; i++)
            {
                var captured = _libraryView.items[i];
                if (captured == null) continue;
                float y = i * 58f;
                var name = PetTheme.Label(_libraryContent, "Name", captured.name, 15, PetTheme.TextMain);
                PetTheme.Place(name.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(320, 24), new Vector2(0, -y));
                var prev = PetTheme.Button(_libraryContent, "Preview", "▶", PetTheme.InputBg,
                    PetTheme.TextMain, 15, () =>
                    {
                        if (OnPreviewPerformance != null) OnPreviewPerformance(captured);
                        ShowToast("预览：" + captured.name);
                    });
                PetTheme.Place(prev.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(44, 30), new Vector2(330, -y));
                var add = PetTheme.Button(_libraryContent, "Add", captured.in_settings ? "已添加" : "添加",
                    captured.in_settings ? PetTheme.InputBg : PetTheme.UserBubble,
                    PetTheme.TextMain, 14, () => AddLibraryItem(captured.id));
                PetTheme.Place(add.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(94, 30), new Vector2(382, -y));
                var desc = PetTheme.Label(_libraryContent, "Desc", captured.desc, 13, PetTheme.TextHint);
                PetTheme.Place(desc.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(480, 22), new Vector2(0, -y - 26));
            }
        }

        private void AddLibraryItem(string id)
        {
            StartCoroutine(PetSettingsService.PostJson(ApiBase() + "/v1/config/actions",
                JsonUtility.ToJson(new PerformanceAddPayload { add = id }),
                ok =>
                {
                    var ack = JsonUtility.FromJson<ActionAck>(ok);
                    ShowToast(ack != null && ack.ok ? "已添加（默认关闭）" :
                        (ack != null && !string.IsNullOrEmpty(ack.reason) ? ack.reason : "添加失败"));
                    if (ack != null) ApplyPerformanceAck(ack);
                    RefreshLibrary();
                },
                err => ShowToast("添加失败")));
        }

        // ---------------------------------------------------------------- 记忆管理面板（§7.2）
        private Button _memoryAdd;
        private string _confirmMemoryId;
        private float _confirmUntil;
        private Text _memorySummary;

        private bool IsMemoryPanelOpen { get { return _memoryPanel != null && _memoryPanel.gameObject.activeSelf; } }

        private void BuildMemoryPanel()
        {
            _memoryPanel = PetTheme.Node(_root, "MemoryPanel");
            PetTheme.Place(_memoryPanel, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(520, 700), new Vector2(24, -24));
            var bg = PetTheme.Panel(_memoryPanel, "Bg", PetTheme.PanelBg, true);
            PetTheme.Stretch(bg.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            var title = PetTheme.Label(_memoryPanel, "Title", "管理记忆", 24, PetTheme.TextMain);
            PetTheme.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(300, 40), new Vector2(18, -12));
            _memoryCountLabel = PetTheme.Label(_memoryPanel, "Count", "0 / 99", 15, PetTheme.TextHint,
                TextAnchor.MiddleRight);
            PetTheme.Place(_memoryCountLabel.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(120, 34), new Vector2(-70, -14));
            var close = PetTheme.Button(_memoryPanel, "Close", "×", PetTheme.InputBg, PetTheme.TextMain, 24,
                CloseMemoryPanel);
            PetTheme.Place(close.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(44, 40), new Vector2(-12, -12));

            // 三个开关
            AddMemoryToggle("MemEnabled", "使用长期记忆", "enabled", 56);
            AddMemoryToggle("MemChat", "从对话自动提取", "auto_chat", 96);
            AddMemoryToggle("MemScreen", "从屏幕自动提取", "auto_screen", 136);
            _memoryHint = PetTheme.Label(_memoryPanel, "Hint", "", 12, PetTheme.TextHint);
            PetTheme.Place(_memoryHint.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(484, 40), new Vector2(18, -172));

            // 添加区
            _memoryInput = PetTheme.Input(_memoryPanel, "MemInput", "输入一条要记住的事", 15);
            PetTheme.Place(_memoryInput.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(484, 38), new Vector2(18, -222));
            var scopeBtn = PetTheme.Button(_memoryPanel, "MemScope", "作用域：当前角色",
                PetTheme.InputBg, PetTheme.TextMain, 14, ToggleMemoryScope);
            PetTheme.Place(scopeBtn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(160, 34), new Vector2(18, -266));
            _memoryScopeLabel = scopeBtn.GetComponentInChildren<Text>();
            var ttlBtn = PetTheme.Button(_memoryPanel, "MemTtl", "期限：长期",
                PetTheme.InputBg, PetTheme.TextMain, 14, ToggleMemoryTtl);
            PetTheme.Place(ttlBtn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(120, 34), new Vector2(184, -266));
            _memoryTtlLabel = ttlBtn.GetComponentInChildren<Text>();
            var addBtn = _memoryAdd = PetTheme.Button(_memoryPanel, "MemAdd", "添加", PetTheme.UserBubble,
                PetTheme.TextMain, 15, AddMemory);
            PetTheme.Place(addBtn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(90, 34), new Vector2(412, -266));

            _memoryListScopeBtn = PetTheme.Button(_memoryPanel, "MemListScope", "列表：当前角色及通用",
                PetTheme.InputBg, PetTheme.TextMain, 14, ToggleMemoryListScope);
            PetTheme.Place(_memoryListScopeBtn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(240, 34), new Vector2(18, -306));
            var refreshBtn = PetTheme.Button(_memoryPanel, "MemRefresh", "刷新", PetTheme.InputBg,
                PetTheme.TextMain, 14, () => RefreshMemory());
            PetTheme.Place(refreshBtn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(80, 34), new Vector2(430, -306));

            // 列表视口 + ScrollRect
            var listGo = PetTheme.Node(_memoryPanel, "ListScroll");
            PetTheme.Stretch(listGo, Vector2.zero, Vector2.one,
                new Vector2(18f, 88f), new Vector2(-18f, -356f));
            PetTheme.ScrollHitArea(listGo);
            _memoryScroll = listGo.gameObject.AddComponent<ScrollRect>();
            _memoryScroll.horizontal = false;
            _memoryScroll.vertical = true;
            _memoryScroll.movementType = ScrollRect.MovementType.Clamped;
            var viewport = PetTheme.Node(listGo, "Viewport");
            PetTheme.Stretch(viewport, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            viewport.gameObject.AddComponent<RectMask2D>();
            _memoryScroll.viewport = viewport;
            _memoryContent = PetTheme.Node(viewport, "Content");
            _memoryContent.anchorMin = new Vector2(0f, 1f);
            _memoryContent.anchorMax = new Vector2(1f, 1f);
            _memoryContent.pivot = new Vector2(0f, 1f);
            _memoryScroll.content = _memoryContent;

            var back = PetTheme.Button(_memoryPanel, "MemBack", "返回设置", PetTheme.UserBubble,
                PetTheme.TextMain, 15, () => { CloseMemoryPanel(); _settingsPanel.gameObject.SetActive(true); });
            PetTheme.Place(back.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(140, 36), new Vector2(18, 16));
            _memoryPanel.gameObject.SetActive(false);
        }

        private Text _memoryHint;
        private Text _memoryTtlLabel;
        private Button _memoryListScopeBtn;
        private readonly Dictionary<string, Button> _memoryToggleButtons = new Dictionary<string, Button>();

        private void AddMemoryToggle(string name, string label, string field, float y)
        {
            var btn = PetTheme.Button(_memoryPanel, name, label, PetTheme.InputBg,
                PetTheme.TextMain, 15, () => ToggleMemorySetting(field));
            PetTheme.Place(btn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(484, 34), new Vector2(18, -y));
            _memoryToggleButtons[field] = btn;
        }

        public void OpenMemoryPanel()
        {
            if (_petMode || _memoryPanel == null) return;
            if (!(_cfg != null && _cfg.EnableRemoteChat))
            {
                ShowToast("本地桩模式不支持远程记忆管理");
                return;
            }
            CloseLibraryPanel();
            _settingsScrollBeforeMemory = _settingsScroll != null ? _settingsScroll.verticalNormalizedPosition : 0f;
            CloseSettingsPanel();
            _memoryPanel.gameObject.SetActive(true);
            BuildMemoryRows();
            RefreshMemory();
        }

        public void CloseMemoryPanel()
        {
            if (!IsMemoryPanelOpen) return;
            _confirmMemoryId = null;
            _memoryPanel.gameObject.SetActive(false);
            if (_settingsScroll != null) _settingsScroll.verticalNormalizedPosition = _settingsScrollBeforeMemory;
        }

        private void RefreshMemory()
        {
            if (!(_cfg != null && _cfg.EnableRemoteChat)) return;
            int serial = ++_memoryRequestSerial;
            StartCoroutine(PetSettingsService.Get(ApiBase() + "/v1/memory", text =>
            {
                if (serial != _memoryRequestSerial) return;
                var view = JsonUtility.FromJson<MemoryView>(text);
                if (view == null || !view.ok || view.settings == null)
                {
                    if (IsMemoryPanelOpen) ShowToast("记忆库暂不可用");
                    return;
                }
                _memoryView = view;
                if (_memorySummary != null) _memorySummary.text = "已保存 " + view.count + " / 99 条记忆，保存在本机";
                if (IsMemoryPanelOpen) BuildMemoryRows();
            }, err => { if (serial == _memoryRequestSerial && IsMemoryPanelOpen) ShowToast("读取记忆失败"); }));
        }

        private void ToggleMemorySetting(string field)
        {
            if (_memoryBusy || _memoryView == null || _memoryView.settings == null) return;
            bool current;
            if (field == "enabled") current = _memoryView.settings.enabled;
            else if (field == "auto_chat") current = _memoryView.settings.auto_chat;
            else current = _memoryView.settings.auto_screen;
            bool next = !current;
            _memoryBusy = true;
            ++_memoryRequestSerial;
            StartCoroutine(PetSettingsService.PostJson(ApiBase() + "/v1/config/memory",
                PetSettingsService.MemoryToggleJson(field, next), ok =>
                {
                    _memoryBusy = false;
                    var ack = JsonUtility.FromJson<MemoryAck>(ok);
                    if (ack == null || !ack.ok) { ShowToast("开关保存失败"); return; }
                    if (ack.settings != null) _memoryView.settings = ack.settings;
                    if (IsMemoryPanelOpen) BuildMemoryRows();
                    RefreshMemory();
                }, err => { _memoryBusy = false; ShowToast("开关保存失败"); }));
        }

        private void ToggleMemoryScope()
        {
            _memoryAllRoles = !_memoryAllRoles;
            if (_memoryScopeLabel != null) _memoryScopeLabel.text = _memoryAllRoles ? "作用域：所有角色" : "作用域：当前角色";
        }

        private void ToggleMemoryTtl()
        {
            // 0 → 7 → 30 → 90 → 0
            if (_memoryTtlDays == 0) _memoryTtlDays = 7;
            else if (_memoryTtlDays == 7) _memoryTtlDays = 30;
            else if (_memoryTtlDays == 30) _memoryTtlDays = 90;
            else _memoryTtlDays = 0;
            if (_memoryTtlLabel != null)
                _memoryTtlLabel.text = _memoryTtlDays == 0 ? "期限：长期"
                    : "期限：" + _memoryTtlDays + " 天";
        }

        private void ToggleMemoryListScope()
        {
            _memoryAllRolesView = !_memoryAllRolesView;
            if (_memoryListScopeBtn != null)
            {
                var t = _memoryListScopeBtn.GetComponentInChildren<Text>();
                if (t != null) t.text = _memoryAllRolesView ? "列表：全部角色" : "列表：当前角色及通用";
            }
            BuildMemoryRows();
        }
        private bool _memoryAllRolesView;

        private void AddMemory()
        {
            if (_memoryBusy || _memoryView?.settings?.enabled != true) return;
            string text = _memoryInput != null ? _memoryInput.text.Trim() : "";
            // 以 Unicode 码点计数，避免拆开表情符号。
            int cp = 0;
            for (int i = 0; i < text.Length; i++)
            {
                cp++;
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
            }
            if (string.IsNullOrEmpty(text) || cp > 160)
            {
                ShowToast("内容需为 1–160 字");
                return;
            }
            string scope = _memoryAllRoles ? "*" : (_memoryView != null ? _memoryView.chara : "");
            if (string.IsNullOrEmpty(scope)) { ShowToast("尚无法确定当前角色"); return; }
            _memoryBusy = true;
            var payload = new MemoryAddPayload { scope = scope, text = text, ttl_days = _memoryTtlDays };
            StartCoroutine(PetSettingsService.PostJson(ApiBase() + "/v1/memory/add",
                JsonUtility.ToJson(payload), ok =>
                {
                    _memoryBusy = false;
                    var ack = JsonUtility.FromJson<MemoryAck>(ok);
                    if (ack == null || !ack.ok)
                    {
                        ShowToast(ack != null && !string.IsNullOrEmpty(ack.message) ? ack.message : "添加失败");
                        return; // 失败保留输入
                    }
                    if (_memoryInput != null && _memoryInput.text.Trim() == text) _memoryInput.text = "";
                    ShowToast(ack.result == "duplicate" ? "已存在相同记忆"
                        : (ack.result == "promoted" ? "已提升为手动记忆" : "已添加"));
                    RefreshMemory();
                }, err => { _memoryBusy = false; ShowToast("网络异常，请刷新后确认"); }));
        }

        private void DeleteMemory(string id)
        {
            if (_memoryBusy) return;
            _memoryBusy = true;
            var payload = new MemoryDeletePayload { id = id };
            StartCoroutine(PetSettingsService.PostJson(ApiBase() + "/v1/memory/delete",
                JsonUtility.ToJson(payload), ok =>
                {
                    _memoryBusy = false;
                    var ack = JsonUtility.FromJson<MemoryAck>(ok);
                    if (ack == null || !ack.ok) { ShowToast("删除失败"); return; }
                    ShowToast("已从长期记忆中删除。当前聊天中的原话仍会保留。");
                    RefreshMemory();
                }, err => { _memoryBusy = false; ShowToast("删除失败"); }));
        }

        private void BuildMemoryRows()
        {
            if (_memoryContent == null) return;
            for (int i = _memoryContent.childCount - 1; i >= 0; i--)
            {
                var child = _memoryContent.GetChild(i);
                child.gameObject.SetActive(false);
                Destroy(child.gameObject);
            }
            _memoryAdd.interactable = _memoryView?.settings?.enabled == true;
            if (_memoryView?.settings == null) return;
            if (_memoryCountLabel != null)
                _memoryCountLabel.text = _memoryView.count + " / " + (_memoryView.limit > 0 ? _memoryView.limit : 99);
            bool memOn = _memoryView.settings != null && _memoryView.settings.enabled;
            foreach (var kv in _memoryToggleButtons)
            {
                var img = kv.Value.GetComponent<Image>();
                bool on = kv.Key == "enabled" ? memOn
                    : (kv.Key == "auto_chat" ? _memoryView.settings.auto_chat : _memoryView.settings.auto_screen);
                if (img != null) img.color = on ? PetTheme.UserBubble : PetTheme.InputBg;
                kv.Value.interactable = kv.Key == "enabled" || memOn;
                string name = kv.Key == "enabled" ? "使用长期记忆" :
                    (kv.Key == "auto_chat" ? "从对话自动提取" : "从屏幕自动提取");
                kv.Value.GetComponentInChildren<Text>().text = name + (on ? " · 开" : " · 关");
            }
            if (_memoryHint != null)
            {
                string hint = "启用后会定时把筛选后的内容发送给当前聊天模型，结果保存在本机。";
                if (!(_memoryView.perception_enabled)) hint += "\n屏幕感知已关闭，暂停提取和使用屏幕记忆";
                if (!string.IsNullOrEmpty(_memoryView.settings.warning)) hint += "\n配置提示：" + _memoryView.settings.warning;
                if (!(_cfg != null && _cfg.EnableRemoteChat)) hint = "本地桩模式不支持远程记忆管理";
                _memoryHint.text = hint;
            }
            var items = _memoryView.items != null ? _memoryView.items : new MemoryItem[0];
            string role = _memoryView.chara;
            var shown = new List<MemoryItem>();
            foreach (var it in items)
            {
                if (it == null) continue;
                if (!_memoryAllRolesView && it.scope != "*" && it.scope != role) continue;
                shown.Add(it);
            }
            if (shown.Count == 0)
            {
                var empty = PetTheme.Label(_memoryContent, "Empty", "还没有记忆", 16, PetTheme.TextHint);
                SetRow(empty.rectTransform, 0, 480, 40, 8);
                _memoryContent.sizeDelta = new Vector2(0, 60);
                return;
            }
            float y = 0f;
            foreach (var it in shown)
            {
                string captured = it.id;
                var text = PetTheme.Label(_memoryContent, "Text", it.text, 14, PetTheme.TextMain);
                SetRow(text.rectTransform, 0, 400, 44, y);
                text.alignment = TextAnchor.UpperLeft;
                float textH = Mathf.Max(44f, Mathf.Ceil(text.preferredHeight) + 4f);
                SetRow(text.rectTransform, 0, 400, textH, y);
                string meta = FormatMemoryMeta(it);
                var metaLabel = PetTheme.Label(_memoryContent, "Meta", meta, 12, PetTheme.TextHint);
                SetRow(metaLabel.rectTransform, 0, 400, 20, y + textH);
                var del = PetTheme.Button(_memoryContent, "Del", "删除", PetTheme.InputBg,
                    PetTheme.TextMain, 13, () => ConfirmDeleteMemory(captured));
                PetTheme.Place(del.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(56, 30), new Vector2(410, -(y + 8)));
                y += textH + 30f;
            }
            _memoryContent.sizeDelta = new Vector2(0, Mathf.Max(y, 60));
        }

        private string FormatMemoryMeta(MemoryItem it)
        {
            string src = it.source == "manual" ? "用户添加" : it.source == "chat" ? "用户原话"
                : it.source == "screen" ? "近期活动" : it.source == "legacy" ? "旧配置" : it.source;
            string scope = it.scope == "*" ? "所有角色" : it.scope;
            string expire = it.expires_at == 0 ? "长期"
                : DateTimeOffset.FromUnixTimeSeconds(it.expires_at).LocalDateTime.ToString("yyyy-MM-dd");
            string updated = it.updated_at > 0
                ? DateTimeOffset.FromUnixTimeSeconds(it.updated_at).LocalDateTime.ToString("yyyy-MM-dd")
                : "-";
            return src + " · " + scope + " · 更新 " + updated + " · 到期 " + expire;
        }

        private void ConfirmDeleteMemory(string id)
        {
            if (_confirmMemoryId == id && Time.unscaledTime <= _confirmUntil)
            {
                _confirmMemoryId = null;
                DeleteMemory(id);
                return;
            }
            _confirmMemoryId = id;
            _confirmUntil = Time.unscaledTime + 5f;
            ShowToast("5 秒内再次点击删除以确认。已显示的聊天记录会保留。");
        }

        private void BuildCharaPanel()
        {
            _charaPanel = PetTheme.Node(_root, "CharaPanel");
            PetTheme.Place(_charaPanel, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(520, 700), new Vector2(24, -24));

            var bg = PetTheme.Panel(_charaPanel, "Bg", PetTheme.PanelBg, true);
            PetTheme.Stretch(bg.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            _charaHeaderLabel = PetTheme.Label(_charaPanel, "Title", "切换模型", 24, PetTheme.TextMain);
            PetTheme.Place(_charaHeaderLabel.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(340, 40), new Vector2(18, -12));

            var close = PetTheme.Button(_charaPanel, "Close", "×", PetTheme.InputBg, PetTheme.TextMain, 24,
                CloseCharaPanel);
            PetTheme.Place(close.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(44, 40), new Vector2(-12, -12));

            _charaCountLabel = PetTheme.Label(_charaPanel, "Count", string.Empty, 14, PetTheme.TextHint);
            PetTheme.Place(_charaCountLabel.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(484, 24), new Vector2(18, -54));

            _charaSearch = PetTheme.Input(_charaPanel, "Search", "搜索译名 / 别名 / 日文名 / ID", 17);
            PetTheme.Place(_charaSearch.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(484, 42), new Vector2(18, -86));
            _charaSearch.onValueChanged.AddListener(_ => RefreshCharaRows());

            string[] filterLabels = { "全部", "可育成", "卫星马娘" };
            for (int i = 0; i < filterLabels.Length; i++)
            {
                int index = i;
                var b = PetTheme.Button(_charaPanel, "Filter" + i, filterLabels[i],
                    PetTheme.PanelHeader, PetTheme.TextMain, 16,
                    () => SetCharaFilter((CharaFilter)index));
                PetTheme.Place(b.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(152, 34), new Vector2(18 + i * 162, -136));
                _charaFilterButtons.Add(b);
            }

            var scrollGo = PetTheme.Node(_charaPanel, "CharaScroll");
            scrollGo.anchorMin = Vector2.zero;
            scrollGo.anchorMax = Vector2.one;
            scrollGo.offsetMin = new Vector2(18f, 16f);
            scrollGo.offsetMax = new Vector2(-18f, -180f);
            PetTheme.ScrollHitArea(scrollGo);
            var scroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            // AddComponent 的默认值 1 约为 1px/格，145 行列表几乎滚不动；
            // 按行高设置固定位移并关闭惯性，使每格滚轮的行数可预测；拖拽仍可用。
            scroll.scrollSensitivity = _cfg != null ? Mathf.Max(1f, _cfg.CharaScrollSensitivity) : 54f;
            scroll.inertia = false;

            var viewport = PetTheme.Node(scrollGo, "Viewport");
            PetTheme.Stretch(viewport, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            viewport.gameObject.AddComponent<RectMask2D>();
            scroll.viewport = viewport;

            _charaListContent = PetTheme.Node(viewport, "Content");
            _charaListContent.anchorMin = new Vector2(0f, 1f);
            _charaListContent.anchorMax = new Vector2(1f, 1f);
            _charaListContent.pivot = new Vector2(0f, 1f);
            _charaListContent.sizeDelta = Vector2.zero;
            _charaListContent.anchoredPosition = Vector2.zero;
            scroll.content = _charaListContent;

            _charaPanel.gameObject.SetActive(false);
        }

        /// <summary>由 PetRuntime 在资源索引就绪后注入角色目录。</summary>
        public void SetCharaCatalog(List<PetCharaInfo> catalog, int currentId)
        {
            _catalog = catalog ?? new List<PetCharaInfo>();
            _currentCharaId = currentId;
            var cur = PetCharaCatalog.Find(_catalog, currentId);
            if (_charaHeaderLabel != null)
                _charaHeaderLabel.text = cur == null ? "切换模型" : "切换模型 · 当前：" + cur.DisplayName;
            SetCharaFilter(CharaFilter.All);
        }

        public void SetCurrentChara(int id, string name)
        {
            _currentCharaId = id;
            if (_chatTitle != null && !string.IsNullOrEmpty(name)) _chatTitle.text = name;
            var cur = PetCharaCatalog.Find(_catalog, id);
            if (_charaHeaderLabel != null)
                _charaHeaderLabel.text = cur == null ? "切换模型" : "切换模型 · 当前：" + cur.DisplayName;
            if (_charaPanel != null && _charaPanel.gameObject.activeSelf) RefreshCharaRows();
        }

        public bool IsCharaPanelOpen
        {
            get { return _charaPanel != null && _charaPanel.gameObject.activeSelf; }
        }

        public void OpenCharaPanel()
        {
            if (_petMode || _charaPanel == null) return;
            CloseSettingsPanel();
            CloseLibraryPanel();
            CloseMemoryPanel();
            _charaPanel.gameObject.SetActive(true);
            RefreshCharaRows();
        }

        public void CloseCharaPanel()
        {
            if (_charaPanel != null) _charaPanel.gameObject.SetActive(false);
        }

        public void ToggleCharaPanel()
        {
            if (IsCharaPanelOpen) CloseCharaPanel(); else OpenCharaPanel();
        }

        private void SetCharaFilter(CharaFilter filter)
        {
            _charaFilter = filter;
            for (int i = 0; i < _charaFilterButtons.Count; i++)
            {
                var img = _charaFilterButtons[i].GetComponent<Image>();
                if (img != null)
                    img.color = (int)filter == i ? PetTheme.UserBubble : PetTheme.PanelHeader;
            }
            RefreshCharaRows();
        }

        private void RefreshCharaRows()
        {
            if (_charaListContent == null) return;
            // 面板未展开时不实例化 145 行控件，避免启动阶段多出一次主线程开销。
            if (_charaPanel == null || !_charaPanel.gameObject.activeSelf) return;
            string keyword = _charaSearch != null ? _charaSearch.text : string.Empty;
            var visible = _catalog.Where(c =>
            {
                if (_charaFilter == CharaFilter.Playable && c.Kind != PetCharaKind.Playable) return false;
                if (_charaFilter == CharaFilter.Satellite && c.Kind != PetCharaKind.Satellite) return false;
                return c.Matches(keyword);
            }).ToList();

            for (int i = 0; i < visible.Count; i++)
            {
                var row = GetCharaRow(i);
                ConfigureCharaRow(row, visible[i], i);
                row.go.SetActive(true);
            }
            for (int i = visible.Count; i < _charaRows.Count; i++) _charaRows[i].go.SetActive(false);

            _charaListContent.sizeDelta = new Vector2(0f, visible.Count * 54f + 8f);
            if (_charaCountLabel != null)
            {
                int playable = _catalog.Count(c => c.Kind == PetCharaKind.Playable);
                int satellite = _catalog.Count - playable;
                _charaCountLabel.text = $"目录 {_catalog.Count} 位 · 可育成 {playable} · 卫星 {satellite}　|　当前列出 {visible.Count} 位（不含 NPC / 路人）";
            }
        }

        private CharaRow GetCharaRow(int index)
        {
            while (_charaRows.Count <= index)
            {
                var btn = PetTheme.Button(_charaListContent, "CharaRow" + _charaRows.Count, string.Empty,
                    PetTheme.PanelHeader, PetTheme.TextMain, 16, null);
                var rt = btn.GetComponent<RectTransform>();
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(1f, 1f);
                rt.pivot = new Vector2(0f, 1f);
                rt.sizeDelta = new Vector2(0f, 48f);
                rt.anchoredPosition = new Vector2(0f, -_charaRows.Count * 54f);

                // 移除工厂创建的居中标签，改为主标题 / 副标题 / 右侧信息三块。
                foreach (var t in btn.GetComponentsInChildren<Text>(true)) Destroy(t.gameObject);

                var name = PetTheme.Label(btn.transform, "Name", string.Empty, 17, PetTheme.TextMain);
                PetTheme.Place(name.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(280, 26), new Vector2(14, -3));
                var sub = PetTheme.Label(btn.transform, "Sub", string.Empty, 13, PetTheme.TextHint);
                PetTheme.Place(sub.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(280, 20), new Vector2(14, -27));
                var meta = PetTheme.Label(btn.transform, "Meta", string.Empty, 14, PetTheme.Accent,
                    TextAnchor.MiddleRight);
                PetTheme.Place(meta.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                    new Vector2(180, 40), new Vector2(-12, 0));

                int captured = _charaRows.Count;
                btn.onClick.AddListener(() =>
                {
                    var row = _charaRows[captured];
                    // 先收起面板，让切换后的模型立刻可见；若运行时拒绝（加载中）会自行重新打开。
                    CloseCharaPanel();
                    if (row != null && OnSelectChara != null) OnSelectChara(row.id);
                });
                _charaRows.Add(new CharaRow
                {
                    go = btn.gameObject, button = btn, image = btn.GetComponent<Image>(),
                    name = name, meta = meta
                });
            }
            return _charaRows[index];
        }

        private void ConfigureCharaRow(CharaRow row, PetCharaInfo c, int index)
        {
            row.id = c.Id;
            // 行位置由筛选后的序号决定，过滤后重排，避免留白。
            var rt = row.button.GetComponent<RectTransform>();
            rt.anchoredPosition = new Vector2(0f, -index * 54f);
            rt.sizeDelta = new Vector2(0f, 48f);

            row.name.text = c.DisplayName;
            var sub = row.button.transform.Find("Sub");
            if (sub != null)
            {
                var t = sub.GetComponent<Text>();
                if (t != null)
                {
                    t.text = string.IsNullOrEmpty(c.CnName)
                        ? $"ID {c.Id} · {c.Costumes.Count} 套服装"
                        : $"{c.JpName} · ID {c.Id}";
                }
            }
            row.meta.text = $"{c.KindLabel} · {c.Costumes.Count} 套" + (c.HasMini ? "" : " · 无Q版");
            row.image.color = c.Id == _currentCharaId ? PetTheme.UserBubble : PetTheme.PanelHeader;
        }

        public void ShowToast(string message)
        {
            if (_toastRoot == null) return;
            if (_toastCo != null) StopCoroutine(_toastCo);
            _toastCo = StartCoroutine(ToastRoutine(message));
        }

        private IEnumerator ToastRoutine(string message)
        {
            _toastText.text = message;
            _toastRoot.gameObject.SetActive(true);
            yield return new WaitForSeconds(2.2f);
            _toastRoot.gameObject.SetActive(false);
            _toastCo = null;
        }

        // ---------------------------------------------------------------- 模式 / 布局

        /// <summary>查看器按参考分辨率等比放大 UI；桌宠窗口尺寸不随之缩放。</summary>
        private void ApplyScale()
        {
            if (_scaler == null) return;
            if (_petMode) { _scaler.scaleFactor = 1f; return; }
            float refW = _cfg != null && _cfg.ViewerReferenceWidth > 0 ? _cfg.ViewerReferenceWidth : 1280f;
            float w = Screen.width > 0 ? Screen.width : refW;
            _scaler.scaleFactor = Mathf.Max(0.1f, w / refW);
        }

        public void SetFullscreenState(bool fullscreen)
        {
            if (_fullscreenLabel != null)
                _fullscreenLabel.text = fullscreen ? "窗口模式" : "全屏模式";
        }

        public void SetMode(bool petMode)
        {
            _petMode = petMode;
            _chatClose.SetActive(petMode);
            _viewerBar.gameObject.SetActive(!petMode);
            if (_costumeBar != null) _costumeBar.gameObject.SetActive(!petMode);
            if (petMode) { CloseCharaPanel(); CloseSettingsPanel(); CloseLibraryPanel(); CloseMemoryPanel(); }
            HideMenu();
            ApplyScale();
            ApplyLayout();

            if (petMode) CloseChat(); else OpenChat();
        }

        /// <summary>
        /// 由 PetRuntime 在窗口扩展 / 收回时调用。uiRect 为窗口内坐标（左下原点、像素），
        /// 所有覆盖层都紧贴该矩形摆放，菜单与气泡因此不会离角色很远。
        /// </summary>
        public void SetOverlayRect(Rect uiRect, bool uiOnRight, int windowW, int windowH)
        {
            _uiRect = uiRect;
            _uiOnRight = uiOnRight;
            _layoutW = windowW;
            _layoutH = windowH;
            _expanded = uiRect.width > 0;
            ApplyLayout();
        }

        private void ApplyLayout()
        {
            if (_chatRoot == null) return;
            int w = _petMode ? (_layoutW > 0 ? _layoutW : Screen.width)
                             : (_cfg != null && _cfg.ViewerReferenceWidth > 0 ? _cfg.ViewerReferenceWidth : 1280);
            int h = _petMode ? (_layoutH > 0 ? _layoutH : Screen.height)
                             : Mathf.RoundToInt((Screen.height > 0 ? Screen.height : 800) /
                                 Mathf.Max(0.1f, _scaler != null ? _scaler.scaleFactor : 1f));

            if (!_petMode)
            {
                PetTheme.Place(_chatRoot, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                    new Vector2(Mathf.Min(w * 0.45f, 600), h - 60), new Vector2(30, 0));
                PetTheme.Place(_bubbleRoot, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                    new Vector2(Mathf.Min(w - 80, 520), _bubbleRoot.sizeDelta.y), new Vector2(0, -70));
                float panelH = Mathf.Clamp(700f, 300f, h - 48f);
                if (_settingsPanel != null) _settingsPanel.sizeDelta = new Vector2(520f, panelH);
                if (_charaPanel != null) _charaPanel.sizeDelta = new Vector2(520f, panelH);
                if (_memoryPanel != null) _memoryPanel.sizeDelta = new Vector2(520f, panelH);
                if (_libraryPanel != null) _libraryPanel.sizeDelta = new Vector2(520f, panelH);
                return;
            }

            float rw = Mathf.Max(120f, _uiRect.width);
            float rh = Mathf.Max(100f, _uiRect.height);
            float rx = _uiRect.x;
            float ry = _uiRect.y;

            // 对话面板填满 UI 区。
            PetTheme.Place(_chatRoot, Vector2.zero, Vector2.zero,
                new Vector2(rw, rh), new Vector2(rx, ry));

            // 主动气泡：宽度跟随 UI 区，高度按文字内容，贴 UI 区顶部。
            float bh = _bubbleRoot.sizeDelta.y > 0 ? _bubbleRoot.sizeDelta.y : 120f;
            PetTheme.Place(_bubbleRoot, Vector2.zero, new Vector2(0f, 1f),
                new Vector2(rw, bh), new Vector2(rx, ry + rh));
            if (_bubbleTail != null)
            {
                PetTheme.Place(_bubbleTail,
                    new Vector2(_uiOnRight ? 0.12f : 0.88f, 0f), new Vector2(0.5f, 1f),
                    new Vector2(32, 22), new Vector2(0, -14));
            }

            // 右键菜单：220×MenuHeight，贴 UI 区顶部，与角色只隔 PetOverlayGap。
            PetTheme.Place(_menuRoot, Vector2.zero, new Vector2(0f, 1f),
                new Vector2(MenuWidth, MenuHeight(_cfg)),
                new Vector2(rx, ry + rh));
        }
    }
}
