#if PET_DUAL_P0 || UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using Kirurobo;
using UnityEngine;
using UnityEngine.UI;

namespace DesktopPet
{
    // 两个独立构建共用桌面宿主。只有多档案版创建会话服务。
    internal sealed partial class PetDualPrototype : MonoBehaviour
    {
        private readonly PetDualRegion _region = new PetDualRegion();
        private readonly PetDualActor[] _actors = new PetDualActor[PetRoster.Capacity];
        private readonly RectTransform[] _bubbles = new RectTransform[PetRoster.Capacity];
        private readonly float[] _until = new float[PetRoster.Capacity];
        private readonly StubChatService _stub = new StubChatService(new[] { "收到啦！", "今天也一起加油吧！" });
        private UniWindowController _window;
        private Canvas _controls;
        private RectTransform _canvas, _menu, _preview;
        private Rect _work, _menuRect;
        private PetDualActor _held, _selected, _viewer;
        private Vector2 _press, _origin;
        private PetAgentDesktop _agents;
#if PET_AGENTS
        private const string Edition = "P3";
#else
        private const string Edition = "P0";
#endif
        private bool _overloaded;
        private float _frameSum;
        private int _samples, _archives;
        private bool _ready, _hidden, _dragged, _probe;
        private float _deadline, _interactiveUntil;

        private IEnumerator Start()
        {
            _probe = Environment.GetCommandLineArgs().Contains("-dualProbe");
            bool interactiveTest = Environment.GetCommandLineArgs().Contains("-dualInteractiveProbe");
            _deadline = Time.realtimeSinceStartup + 100;
            PetLog.Write("Dual " + Edition + " starting, probe=" + _probe);
            Application.runInBackground = true;
            Application.targetFrameRate = 60;
            Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
            Cursor.visible = true;
            PetRuntime.HideLegacyUI();
            PetRuntime.DisableCameraExtras();
            var cfg = _config = PetConfig.Load();
            if (_probe) cfg.PerformanceActionSeconds = 4;
            var mainCamera = Camera.main;
            mainCamera.clearFlags = CameraClearFlags.SolidColor;
            mainCamera.backgroundColor = Color.clear;
            mainCamera.cullingMask = 0;
            _work = PetDualRegion.WorkArea();
            _window = gameObject.AddComponent<UniWindowController>();
            _window.autoSwitchCameraBackground = false;
            _window.isHitTestEnabled = false;
            _window.hitTestType = UniWindowController.HitTestType.None;
            _window.transparentType = UniWindowController.TransparentType.Alpha;
            while (_window.clientSize.x <= 0) yield return null;
            PetWindowStyle.CacheMainWindow();
            _multi = Edition == "P3" && !_probe;
            PetDisplays.Refresh(_multi);
            _work = PetDisplays.Desktop;
            _window.isTransparent = true;
            _window.isTopmost = cfg.Topmost;
            _window.isClickThrough = false;
            PetWindowStyle.SetResizable(false);

            _canvas = PetTheme.Node(transform, "Desktop");
            _canvas.gameObject.AddComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.gameObject.AddComponent<GraphicRaycaster>();
            _controls = PetDisplays.CreatePlane(transform, "DesktopControls", 120);
            var status = PetTheme.Panel(_canvas, "Loading", PetTheme.PanelBg);
            PetTheme.Label(status.transform, "Title", "正在准备桌宠…", 16, PetTheme.TextMain, TextAnchor.MiddleCenter);
            Rect loading = new Rect(_work.size * 0.5f - new Vector2(115, 26), new Vector2(230, 52));
            Place(status.rectTransform, loading);
            _region.Add(loading, (int)_work.height);
            if (!_region.Apply()) { Fail("initial region"); yield break; }
            _window.windowSize = _work.size;
            _window.windowPosition = _work.position;
            PetTrayIcon.Init("桌宠 " + Edition + " · 右键菜单", _multi);
            PetWindowStyle.SetShowInTaskbar(interactiveTest || !PetTrayIcon.IsRunning);

            while (UmaViewerMain.Instance == null || UmaViewerMain.Instance.Characters.Count == 0 ||
                   UmaViewerBuilder.Instance == null || UmaViewerBuilder.Instance.ShaderList == null ||
                   UmaViewerBuilder.Instance.ShaderList.Count == 0) yield return null;
            // 无边框窗口请求整屏时，实测 2560 宽可能得到 2559 宽的客户区。
            // 布局和区域换算都使用最终客户区，仍校验后缓冲一致性及工作区覆盖。
            float settle = Time.realtimeSinceStartup + 3;
            while (!SyncDesktopSize())
            {
                if (Time.realtimeSinceStartup >= settle)
                {
                    if (!_multi) { Fail("client size " + _window.clientSize); yield break; }
                    _multi = false;
                    PetDisplays.Refresh(false);
                    _work = PetDisplays.Desktop;
                    _window.windowSize = _work.size;
                    _window.windowPosition = _work.position;
                    settle = Time.realtimeSinceStartup + 3;
                }
                yield return null;
            }
            var catalog = _catalog = PetCharaCatalog.Build(UmaDatabaseController.Instance, UmaViewerMain.Instance.AbList, null);
            var first = _probe ? catalog.First(c => c.MiniCostumes.Count > 1 && c.Costumes.Count > 0) :
                catalog.FirstOrDefault(c => c.Id == cfg.CharaId) ?? catalog.First();
            var second = catalog.First(c => c.Id != first.Id && c.HasMini);
#if PET_AGENTS
            if (Environment.GetCommandLineArgs().Contains("-agentProbe"))
            {
                first = catalog.First(c => c.Id == 1001 && c.HasMini);
                second = first;
                cfg.WanderEnabled = false;
            }
            else if (!_probe && cfg.AgentSecondCharaId > 0)
                second = catalog.FirstOrDefault(c => c.Id == cfg.AgentSecondCharaId && c.HasMini) ?? second;
            if (!_probe)
            {
                try { _book = PetRoster.Read(first, second, cfg, _work.size); }
                catch (Exception ex) { Fail("读取名单失败，保留原文件 " + ex.Message); yield break; }
            }
#endif
            if (_book != null)
            {
                foreach (var m in _book.records.Where(r => r.active).OrderBy(r => r.number))
                    yield return Spawn(m);
            }
            else
            {
                for (int i = 0; i < 2; i++)
                {
                    var actor = new PetDualActor(i == 0 ? first : second, i, cfg, _canvas);
                    actor.Wander &= !_probe && !interactiveTest;
                    actor.MoveTo(new Vector2(_work.width * (i == 0 ? 0.22f : 0.78f) - actor.Size.x / 2, 60), _work.size);
                    yield return actor.Load(true);
                    if (!actor.Model) { Fail("model " + actor.Info.Id); yield break; }
                    Mount(i, actor);
                }
            }
            Destroy(status.gameObject);
            _preview = PetTheme.Panel(_canvas, "Preview", PetTheme.ViewerBackdrop).rectTransform;
            _preview.SetAsFirstSibling();
            _preview.gameObject.SetActive(false);
            var back = PetTheme.Button(_preview, "Back", "返回桌面   Esc", PetTheme.PanelBg, PetTheme.TextMain, 15, () => View(null));
            PetTheme.Place((RectTransform)back.transform, Vector2.right * 0.5f, Vector2.right * 0.5f,
                new Vector2(188, 36), new Vector2(0, 9));
            _selected = _actors.FirstOrDefault(a => a != null);
#if PET_AGENTS
            if (!_probe)
            {
                _agents = new PetAgentDesktop(this, cfg, _actors, _book);
                _agents.BeforeOpen = Interrupt;
                SaveRoster();
                if (_selected == null || !string.IsNullOrEmpty(_notice)) Members();
                if (_agents.Testing)
                    StartCoroutine(Environment.GetCommandLineArgs().Contains("-capacityProbe") ?
                        CapacityProbe() : _agents.Probe());
            }
#endif
            _ready = true;
            PetLog.Write("Display count=" + PetDisplays.Count + " main=" + PetDisplays.Main.area +
                " uiScale=" + PetDisplays.Main.scale);
            if (interactiveTest) _interactiveUntil = Time.realtimeSinceStartup + 120;
            PetLog.Write("Dual ready: screen=" + Screen.width + "x" + Screen.height + " work=" + _work +
                         " window=" + _window.windowPosition + " client=" + _window.clientSize);
            if (_probe) yield return Probe();
        }

        private bool _multi, _settling;
        private float _nextDisplayCheck, _resizeDeadline;
        private void RefreshDesktop()
        {
            float now = Time.realtimeSinceStartup;
            if (!_settling && now < _nextDisplayCheck) return;
            _nextDisplayCheck = now + 1;
            if (_settling)
            {
                if (SyncDesktopSize()) { _settling = false; return; }
                if (now < _resizeDeadline) return;
                if (!_multi) { Fail("cannot fit desktop"); return; }
                _multi = false;
                PetLog.Write("Desktop span unsupported, falling back to primary display");
            }
            var previous = _work.position;
            if (!PetDisplays.Refresh(_multi) && !_settling) return;
            _work = PetDisplays.Desktop;
            EndMeeting();
            CloseMenu();
            _window.windowSize = _work.size;
            _window.windowPosition = _work.position;
            foreach (var actor in _actors)
            {
                if (actor == null) continue;
                actor.Stop();
                actor.MoveTo(actor.Position + previous - _work.position, _work.size);
            }
            if (_members) PositionMembers();
            _settling = true;
            _resizeDeadline = now + 3;
        }

        private bool SyncDesktopSize()
        {
            var actual = new Vector2(Screen.width, Screen.height);
            if (actual != _window.clientSize || Mathf.Abs(actual.x - _work.width) > 1 ||
                Mathf.Abs(actual.y - _work.height) > 1) return false;
            _work.size = actual;
            return true;
        }

        private void Fail(string reason)
        {
            PetLog.Write("DUAL_FAIL " + reason);
            _ready = false;
            _deadline = float.PositiveInfinity;
            if (_window) _window.isClickThrough = true;
            Application.Quit(1);
        }

        private static void Place(RectTransform rt, Rect r)
        {
            PetTheme.Place(rt, Vector2.zero, Vector2.zero, r.size, r.position);
        }

        private void Update()
        {
            if ((!_ready || _probe) && Time.realtimeSinceStartup > _deadline) { Fail("timeout"); return; }
            if (!_ready || _probe) return;
            if (_interactiveUntil > 0 && Time.realtimeSinceStartup > _interactiveUntil) { Application.Quit(); return; }
            PetTrayAction action;
            int x, y;
            while (PetTrayIcon.TryDequeue(out action, out x, out y))
            {
                if (action == PetTrayAction.Hide) { Hide(true); continue; }
                if (action == PetTrayAction.Quit) { Application.Quit(); return; }
                Hide(false);
                if (_agents != null && (_selected == null || action == PetTrayAction.Menu)) { Members(); continue; }
                if (action == PetTrayAction.Menu) Menu(_selected);
                else { CloseMenu(); View(null); }
            }
            RefreshDesktop();
            if (_hidden) return;
            if (Input.GetKeyDown(KeyCode.Escape)) { CloseMenu(); CloseMembers(); View(null); return; }
            if (_agents != null) SocialTick();
        }

        // 快速拖动可能在一帧内完成。保留按下与松开事件各自的坐标，
        // 不能用 Update 的同一份 Input.mousePosition 推断整次手势。
        private void OnGUI()
        {
            if (!_ready || _hidden || _probe || _settling) return;
            var e = Event.current;
            if (e.rawType != EventType.MouseDown && e.rawType != EventType.MouseDrag &&
                e.rawType != EventType.MouseUp) return;
            Pointer(e.rawType, e.button, new Vector2(e.mousePosition.x, Screen.height - e.mousePosition.y));
        }

        private void Pointer(EventType type, int button, Vector2 point)
        {
            if (type == EventType.MouseDown)
            {
                if (_members)
                {
                    if (!_membersRect.Contains(point)) CloseMembers();
                    return;
                }
                if (_agents != null && _agents.Hit(point)) return;
                if (button > 1 || (_menu && _menuRect.Contains(point))) return;
                CloseMenu();
                var actor = Hit(point);
                if (actor == null) return;
                Interrupt(actor);
                _selected = actor;
                actor.Stop();
                actor.Image.rectTransform.SetAsLastSibling();
                if (button == 1) { Menu(actor); return; }
                _held = actor;
                _press = point;
                _origin = actor.Position;
                _dragged = false;
            }
            if (_held == null || button != 0) return;
            if (_viewer == null && Vector2.Distance(point, _press) >= 4) _dragged = true;
            if (_dragged) _held.MoveTo(_origin + point - _press, _work.size);
            if (type == EventType.MouseUp)
            {
                var actor = _held;
                _held = null;
                if (_dragged) SaveRoster();
                if (_dragged) PetLog.Write("Dual drag " + actor.Info.Id + ": " + _origin + " -> " + actor.Position);
                if (!_dragged && !actor.Loading)
                {
                    actor.Greet(actor == _actors[1]);
                    if (_agents != null) _agents.Open(actor);
                    else _stub.Send(this, "", reply => Bubble(actor, reply.Message));
                }
            }
        }

        private PetDualActor Hit(Vector2 point)
        {
            PetDualActor result = null;
            foreach (var actor in _actors)
                if (actor != null && actor.Visible && RectTransformUtility.RectangleContainsScreenPoint(actor.Image.rectTransform, point) &&
                    (result == null || actor.Image.transform.GetSiblingIndex() > result.Image.transform.GetSiblingIndex()))
                    result = actor;
            return result;
        }

        private void LateUpdate()
        {
            if (!_ready || _hidden) return;
            if (_settling && !SyncDesktopSize()) return;
            PetWindowStyle.SetResizable(false);
            if (_agents != null)
            {
                _frameSum += Mathf.Min(.1f, Time.unscaledDeltaTime);
                if (++_samples >= 120)
                {
                    float ms = 1000 * _frameSum / _samples;
                    bool reduce = ms > 32 || (_overloaded && ms > 24);
                    if (reduce != _overloaded)
                    {
                        _overloaded = reduce;
                        if (_members) DrawRows();
                    }
                    _samples = 0;
                    _frameSum = 0;
                }
            }
            for (int i = 0; i < _actors.Length; i++)
            {
                var actor = _actors[i];
                if (actor == null) continue;
                if (!actor.Visible) continue;
                actor.Tick(_work.size, InMeeting(actor) || (_agents != null && _agents.Focused(actor)) || _viewer != null || actor == _held || (_menu && actor == _selected) || Time.time < _until[i]);
                if (InMeeting(actor)) FacePair(actor);
                if (_agents != null)
                    actor.ScheduleRender(_viewer != null || actor == _held || InMeeting(actor) ||
                        _agents.Focused(actor) || Time.time < _until[i], _overloaded);
                Rect area = actor.Area;
                if (_viewer != null)
                {
                    var work = PetDisplays.At(area.center).area;
                    Vector2 size = actor.Size * Mathf.Min(3, (work.height - 90) / actor.Size.y, (work.width - 30) / actor.Size.x);
                    area = new Rect(work.center - size / 2 + Vector2.up * 20, size);
                    var panel = Rect.MinMaxRect(area.xMin - 15, area.yMin - 55, area.xMax + 15, area.yMax + 15);
                    Place(_preview, panel);
                    _region.Add(panel, (int)_work.height);
                }
                area.position = new Vector2(Mathf.Round(area.x), Mathf.Round(area.y));
                actor.Place(area);
                _region.Add(area, (int)_work.height);
                int unread = _agents != null ? _agents.Unread(actor) : 0;
                bool show = Time.time < _until[i] || unread > 0;
                if (unread > 0 && Time.time >= _until[i])
                    _bubbles[i].GetComponentInChildren<Text>(true).text = actor.Info.DisplayName + "  ·  " + unread + " 条未读";
                _bubbles[i].gameObject.SetActive(show);
                if (show)
                {
                    float width = InMeeting(actor) ? 314 : 226;
                    float h = InMeeting(actor) ? 76 : 50;
                    Rect bubble;
                    var d = PetDisplays.At(area.center);
                    float k = d.ScaleFor(width, h);
                    bubble = d.Fit(new Rect(area.center.x - width * k / 2,
                        area.yMax + h * k + 4 < d.area.yMax ? area.yMax + 4 : area.y - h * k - 4, width * k, h * k));
                    Place(_bubbles[i], new Rect(bubble.position, new Vector2(width, h)));
                    _bubbles[i].localScale = Vector3.one * k;
                    _region.Add(bubble, (int)_work.height);
                }
            }
            _agents?.Layout(_region, _work.size);
            if (_members) _region.Add(_membersRect, (int)_work.height);
            if (_menu) _region.Add(_menuRect, (int)_work.height);
            if (!_region.Apply()) Fail("window region");
        }

        private Rect Fit(Rect r)
        {
            return PetDisplays.At(r.center).Fit(r);
        }

        private void Bubble(PetDualActor actor, string message)
        {
            if (!actor.Visible || _hidden) return;
            int i = Array.IndexOf(_actors, actor);
            _bubbles[i].GetComponentInChildren<Text>(true).text = actor.Info.DisplayName + "  ·  " + message;
            _until[i] = Time.time + 3;
        }

        private void Menu(PetDualActor actor)
        {
            CloseMenu();
            _agents?.Close();
            _selected = actor;
            actor.Stop();
            var other = _actors[actor == _actors[0] ? 1 : 0];
            _menu = PetTheme.Panel(_controls.transform, "Member", PetTheme.PanelBg, true).rectTransform;
            int row = 0;
            void Add(string label, Action callback)
            {
                var button = PetTheme.Button(_menu, "Action", label, PetTheme.PanelHeader, PetTheme.TextMain, 15,
                    () => { CloseMenu(); callback(); });
                PetTheme.Place((RectTransform)button.transform, Vector2.up, Vector2.up,
                    new Vector2(200, 33), new Vector2(7, -39 - 36 * row++));
            }
            var title = PetTheme.Label(_menu, "Name", actor.Info.DisplayName + "   /   " + Edition, 16, PetTheme.Accent);
            PetTheme.Place(title.rectTransform, Vector2.up, Vector2.up, new Vector2(180, 34), new Vector2(15, -3));
            if (_viewer != null) Add("返回桌面", () => View(null));
            else
            {
                if (_agents != null)
                {
                    Add("桌面成员", Members);
                    Add("打开私聊", () => _agents.Open(actor));
                }
                Add("查看器预览", () => View(actor));
                Add(actor.Wander ? "关闭散步" : "开启散步", () => { actor.Wander = !actor.Wander; SaveRoster(); });
                Add("立即走一段", () => actor.Walk(_work.size, false));
                Add("立即跑一段", () => actor.Walk(_work.size, true));
                if (_agents != null)
                {
                    if (!actor.Loading) Add("移出这位", () => Archive(actor));
                }
                else
                {
                    if (other.Present) Add("移出这位", () => Remove(actor));
                    Add(other.Present ? "定位另一位" : "恢复另一位", () => Locate(other));
                }
            }
            if (!actor.Loading)
            {
                if ((actor.Mini ? actor.Info.MiniCostumes : actor.Info.Costumes).Count > 1)
                    Add("切换服装", () => StartCoroutine(ChangeModel(actor, actor.Mini, true)));
                if (actor.Info.HasMini) Add(actor.Mini ? "切换普通体型" : "切换 Q 版", () => StartCoroutine(ChangeModel(actor, !actor.Mini, false)));
            }
            if (PetTrayIcon.IsRunning) Add("最小化到托盘", () => Hide(true));
            Add("退出", () => Application.Quit());
            float x;
            var display = PetDisplays.At(actor.Area.center);
            var menuSize = new Vector2(214, 44 + 36 * row);
            float scale = display.ScaleFor(menuSize.x, menuSize.y);
            float width = menuSize.x * scale;
            x = _viewer != null ? display.area.center.x + actor.Size.x * 1.5f + 20 :
                actor.Area.xMax + 8 + width <= display.area.xMax ? actor.Area.xMax + 8 : actor.Area.x - width - 8;
            _menuRect = display.Fit(new Rect(new Vector2(x, _viewer != null ? display.area.center.y - 150 :
                actor.Area.y), menuSize * scale));
            _controls.scaleFactor = scale;
            Place(_menu, new Rect(_menuRect.position / scale, menuSize));
        }

        private void CloseMenu()
        {
            if (_menu) Destroy(_menu.gameObject);
            _menu = null;
            _held = null;
        }

        private void View(PetDualActor target)
        {
            _agents?.Close();
            EndMeeting();
            _viewer = target;
            _preview.gameObject.SetActive(target != null);
            for (int i = 0; i < _actors.Length; i++)
            {
                var actor = _actors[i];
                if (actor == null) continue;
                actor.Stop();
                actor.Show(!_hidden && (target == null || actor == target));
                _until[i] = 0;
                _bubbles[i].gameObject.SetActive(false);
            }
        }

        private void Remove(PetDualActor actor)
        {
            int i = Array.IndexOf(_actors, actor);
            _selected = _actors[1 - i];
            _until[i] = 0;
            _bubbles[i].gameObject.SetActive(false);
            _agents?.Remove(actor);
            actor.SetPresent(false);
        }

        private void Locate(PetDualActor actor)
        {
            if (!actor.Present) _agents?.Restore(actor);
            actor.SetPresent(true);
            _selected = actor;
            actor.Image.rectTransform.SetAsLastSibling();
            Bubble(actor, "我在这里！");
        }

        private void Hide(bool hidden)
        {
            if (hidden && !PetTrayIcon.IsRunning) return;
            CloseMenu();
            if (hidden) CloseMembers();
            _hidden = hidden;
            View(null);
            PetWindowStyle.SetMainWindowVisible(!hidden);
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) CloseMenu();
        }

        private void OnApplicationQuit()
        {
            if (_ready) SaveRoster();
            _agents?.Shutdown();
            PetTrayIcon.Shutdown();
            foreach (var actor in _actors) actor?.Dispose();
        }
    }
}
#endif
