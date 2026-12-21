#if PET_DUAL_P0 || UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using Kirurobo;
using UnityEngine;
using UnityEngine.UI;

namespace DesktopPet
{
    // 两个独立构建共用桌面宿主。只有 P1 创建会话服务。
    internal sealed partial class PetDualPrototype : MonoBehaviour
    {
        private readonly PetDualRegion _region = new PetDualRegion();
        private readonly PetDualActor[] _actors = new PetDualActor[2];
        private readonly RectTransform[] _bubbles = new RectTransform[2];
        private readonly float[] _until = new float[2];
        private readonly StubChatService _stub = new StubChatService(new[] { "收到啦！", "今天也一起加油吧！" });
        private UniWindowController _window;
        private RectTransform _canvas, _menu, _preview;
        private Rect _work, _menuRect;
        private PetDualActor _held, _selected, _viewer;
        private Vector2 _press, _origin;
        private PetAgentDesktop _agents;
#if PET_AGENTS
        private const string Edition = "P1";
#else
        private const string Edition = "P0";
#endif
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
            var cfg = PetConfig.Load();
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
            _window.isTransparent = true;
            _window.isTopmost = cfg.Topmost;
            _window.isClickThrough = false;
            PetWindowStyle.SetResizable(false);

            _canvas = PetTheme.Node(transform, "Desktop");
            _canvas.gameObject.AddComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.gameObject.AddComponent<GraphicRaycaster>();
            var status = PetTheme.Panel(_canvas, "Loading", PetTheme.PanelBg);
            PetTheme.Label(status.transform, "Title", "正在准备两位桌宠…", 16, PetTheme.TextMain, TextAnchor.MiddleCenter);
            Rect loading = new Rect(_work.size * 0.5f - new Vector2(115, 26), new Vector2(230, 52));
            Place(status.rectTransform, loading);
            _region.Add(loading, (int)_work.height);
            if (!_region.Apply()) { Fail("initial region"); yield break; }
            _window.windowSize = _work.size;
            _window.windowPosition = _work.position;
            PetTrayIcon.Init("双桌宠 " + Edition + " · 右键菜单");
            PetWindowStyle.SetShowInTaskbar(interactiveTest || !PetTrayIcon.IsRunning);

            while (UmaViewerMain.Instance == null || UmaViewerMain.Instance.Characters.Count == 0 ||
                   UmaViewerBuilder.Instance == null || UmaViewerBuilder.Instance.ShaderList == null ||
                   UmaViewerBuilder.Instance.ShaderList.Count == 0) yield return null;
            // 无边框窗口请求整屏时，实测 2560 宽可能得到 2559 宽的客户区。
            // 布局和区域换算都使用最终客户区，仍校验后缓冲一致性及工作区覆盖。
            float settle = Time.realtimeSinceStartup + 3;
            while (!SyncDesktopSize())
            {
                if (Time.realtimeSinceStartup >= settle) { Fail("client size " + _window.clientSize); yield break; }
                yield return null;
            }
            var catalog = PetCharaCatalog.Build(UmaDatabaseController.Instance, UmaViewerMain.Instance.AbList, null);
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
#endif
            for (int i = 0; i < 2; i++)
            {
                var actor = _actors[i] = new PetDualActor(i == 0 ? first : second, i, cfg, _canvas);
                actor.Wander &= !_probe && !interactiveTest;
                actor.MoveTo(new Vector2(_work.width * (i == 0 ? 0.22f : 0.78f) - actor.Size.x / 2, 60), _work.size);
                yield return actor.Load(true);
                if (!actor.Model) { Fail("model " + actor.Info.Id); yield break; }
                actor.Show(true);
                _bubbles[i] = PetTheme.Panel(_canvas, "Reply", PetTheme.PanelBg).rectTransform;
                PetTheme.Label(_bubbles[i], "Text", "", 15, PetTheme.TextMain, TextAnchor.MiddleCenter);
                _bubbles[i].gameObject.SetActive(false);
            }
            Destroy(status.gameObject);
            _preview = PetTheme.Panel(_canvas, "Preview", PetTheme.ViewerBackdrop).rectTransform;
            _preview.SetAsFirstSibling();
            _preview.gameObject.SetActive(false);
            var back = PetTheme.Button(_preview, "Back", "返回双桌宠   Esc", PetTheme.PanelBg, PetTheme.TextMain, 15, () => View(null));
            PetTheme.Place((RectTransform)back.transform, Vector2.right * 0.5f, Vector2.right * 0.5f,
                new Vector2(188, 36), new Vector2(0, 9));
            _selected = _actors[0];
#if PET_AGENTS
            if (!_probe)
            {
                _agents = new PetAgentDesktop(this, cfg, _canvas, _actors);
                if (_agents.Testing) StartCoroutine(_agents.Probe());
            }
#endif
            _ready = true;
            if (interactiveTest) _interactiveUntil = Time.realtimeSinceStartup + 120;
            PetLog.Write("Dual ready: screen=" + Screen.width + "x" + Screen.height + " work=" + _work +
                         " window=" + _window.windowPosition + " client=" + _window.clientSize);
            if (_probe) yield return Probe();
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
                Hide(false);
                if (action == PetTrayAction.Menu) Menu(_selected);
                else { CloseMenu(); View(null); }
            }
            if (_hidden) return;
            if (Input.GetKeyDown(KeyCode.Escape)) { CloseMenu(); View(null); return; }
        }

        // 快速拖动可能在一帧内完成。保留按下与松开事件各自的坐标，
        // 不能用 Update 的同一份 Input.mousePosition 推断整次手势。
        private void OnGUI()
        {
            if (!_ready || _hidden || _probe) return;
            var e = Event.current;
            if (e.rawType != EventType.MouseDown && e.rawType != EventType.MouseDrag &&
                e.rawType != EventType.MouseUp) return;
            Pointer(e.rawType, e.button, new Vector2(e.mousePosition.x, Screen.height - e.mousePosition.y));
        }

        private void Pointer(EventType type, int button, Vector2 point)
        {
            if (type == EventType.MouseDown)
            {
                if (_agents != null && _agents.Hit(point)) return;
                if (button > 1 || (_menu && _menuRect.Contains(point))) return;
                CloseMenu();
                var actor = Hit(point);
                if (actor == null) return;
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
                if (actor.Visible && RectTransformUtility.RectangleContainsScreenPoint(actor.Image.rectTransform, point) &&
                    (result == null || actor.Image.transform.GetSiblingIndex() > result.Image.transform.GetSiblingIndex()))
                    result = actor;
            return result;
        }

        private void LateUpdate()
        {
            if (!_ready || _hidden) return;
            if (Screen.width != _work.width || Screen.height != _work.height) SyncDesktopSize();
            PetWindowStyle.SetResizable(false);
            for (int i = 0; i < 2; i++)
            {
                var actor = _actors[i];
                if (!actor.Visible) continue;
                actor.Tick(_work.size, (_agents != null && _agents.Focused(actor)) || _viewer != null || actor == _held || (_menu && actor == _selected) || Time.time < _until[i]);
                Rect area = actor.Area;
                if (_viewer != null)
                {
                    Vector2 size = actor.Size * Mathf.Min(3, (_work.height - 90) / actor.Size.y);
                    area = new Rect((_work.size - size) / 2 + Vector2.up * 20, size);
                    var panel = Rect.MinMaxRect(area.xMin - 15, area.yMin - 55, area.xMax + 15, area.yMax + 15);
                    Place(_preview, panel);
                    _region.Add(panel, (int)_work.height);
                }
                area.position = new Vector2(Mathf.Round(area.x), Mathf.Round(area.y));
                actor.Place(area);
                _region.Add(area, (int)_work.height);
                int unread = _agents != null ? _agents.Unread(actor) : 0;
                bool show = Time.time < _until[i] || unread > 0;
                if (unread > 0)
                    _bubbles[i].GetComponentInChildren<Text>(true).text = actor.Info.DisplayName + "  ·  " + unread + " 条未读";
                _bubbles[i].gameObject.SetActive(show);
                if (show)
                {
                    Rect bubble = Fit(new Rect(area.center.x - 113, area.yMax + 55 < _work.height ?
                        area.yMax + 4 : area.y - 54, 226, 50));
                    Place(_bubbles[i], bubble);
                    _region.Add(bubble, (int)_work.height);
                }
            }
            _agents?.Layout(_region, _work.size);
            if (_menu) _region.Add(_menuRect, (int)_work.height);
            if (!_region.Apply()) Fail("window region");
        }

        private Rect Fit(Rect r)
        {
            r.x = Mathf.Round(Mathf.Clamp(r.x, 0, _work.width - r.width));
            r.y = Mathf.Round(Mathf.Clamp(r.y, 0, _work.height - r.height));
            return r;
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
            _menu = PetTheme.Panel(_canvas, "Member", PetTheme.PanelBg, true).rectTransform;
            int row = 0;
            void Add(string label, Action callback)
            {
                var button = PetTheme.Button(_menu, "Action", label, PetTheme.PanelHeader, PetTheme.TextMain, 15,
                    () => { CloseMenu(); callback(); });
                PetTheme.Place((RectTransform)button.transform, Vector2.up, Vector2.up,
                    new Vector2(190, 33), new Vector2(7, -39 - 36 * row++));
            }
            var title = PetTheme.Label(_menu, "Name", actor.Info.DisplayName + "   /   " + Edition, 16, PetTheme.Accent);
            PetTheme.Place(title.rectTransform, Vector2.up, Vector2.up, new Vector2(180, 34), new Vector2(15, -3));
            if (_viewer != null) Add("返回双桌宠", () => View(null));
            else
            {
                if (_agents != null) Add("打开私聊", () => _agents.Open(actor));
                Add("查看器预览", () => View(actor));
                Add(actor.Wander ? "关闭散步" : "开启散步", () => actor.Wander = !actor.Wander);
                Add("立即走一段", () => actor.Walk(_work.size, false));
                Add("立即跑一段", () => actor.Walk(_work.size, true));
                if (other.Present) Add("移出这位", () => Remove(actor));
                Add(other.Present ? "定位另一位" : "恢复另一位", () => Locate(other));
            }
            if (!actor.Loading)
            {
                if ((actor.Mini ? actor.Info.MiniCostumes : actor.Info.Costumes).Count > 1)
                    Add("切换服装", () => StartCoroutine(actor.Load(actor.Mini, true)));
                if (actor.Info.HasMini) Add(actor.Mini ? "切换普通体型" : "切换 Q 版", () => StartCoroutine(actor.Load(!actor.Mini)));
            }
            if (PetTrayIcon.IsRunning) Add("最小化到托盘", () => Hide(true));
            Add("退出原型", () => Application.Quit());
            float x = _viewer != null ? _work.width / 2 + actor.Size.x * 1.5f + 20 :
                (actor.Area.xMax + 212 < _work.width ? actor.Area.xMax + 8 : actor.Area.x - 212);
            _menuRect = Fit(new Rect(x, _viewer != null ? _work.height / 2 - 150 : actor.Area.y, 204, 44 + 36 * row));
            Place(_menu, _menuRect);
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
            _viewer = target;
            _preview.gameObject.SetActive(target != null);
            for (int i = 0; i < 2; i++)
            {
                var actor = _actors[i];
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
            _agents?.Shutdown();
            PetTrayIcon.Shutdown();
            foreach (var actor in _actors) actor?.Dispose();
        }
    }
}
#endif
