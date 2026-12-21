#if PET_DUAL_P0 || UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace DesktopPet
{
    internal sealed partial class PetAgentDesktop
    {
        private readonly PetAgentSession[] _slots = new PetAgentSession[2];
        private readonly MonoBehaviour _host;
        private readonly RectTransform _root;
        private readonly Button[] _tabs = new Button[2];
        private readonly Text[] _tabTitles = new Text[2];
        private readonly int[] _tabStates = { int.MinValue, int.MinValue };
        private PetAgentSession _focus;
        private RectTransform _page;
        private Rect _bounds;
        private Vector2 _screen;
        private int _revision;
        private bool _busy, _starting = true;
        private Text _status;
        public readonly bool Testing = Environment.GetCommandLineArgs().Contains("-agentProbe");

        public PetAgentDesktop(MonoBehaviour host, PetConfigData cfg, RectTransform canvas, PetDualActor[] actors)
        {
            _host = host;
            string url = "http://127.0.0.1:" + (Testing ? "32681" : "32680") + "/v1/agents/";
            string folder = Testing ? Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N")) :
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UmaAIChat", "agents");
            if (!Testing)
            {
                cfg.ChatEndpoint = url + "chat";
                cfg.PerceptionEnabled = false;
                PetServerProcess.Ensure(host, cfg, true);
            }
            _root = PetTheme.Node(canvas, "AgentPanel");
            var bar = PetTheme.Panel(_root, "Sessions", PetTheme.PanelBg, true).rectTransform;
            Place(bar, 0, 0, 540, 52);
            for (int i = 0; i < 2; i++)
            {
                var member = _slots[i] = new PetAgentSession(host, actors[i], i, folder, url);
                _tabs[i] = ButtonAt(bar, member.Name, 8 + 151 * i, 8, 144, () => Open(member.Actor));
                _tabTitles[i] = _tabs[i].GetComponentInChildren<Text>();
            }
            ButtonAt(bar, "记忆", 316, 8, 76, () => Settings(false));
            ButtonAt(bar, "人设", 400, 8, 76, () => Settings(true));
            ButtonAt(bar, "×", 484, 8, 48, Close);
            _root.gameObject.SetActive(false);
            host.StartCoroutine(Connect());
        }

        private IEnumerator Connect()
        {
            // 首次创建时，保证同角色的 A 档案优先认领旧库。
            yield return _slots[0].Connect();
            yield return _slots[1].Connect();
            _starting = false;
        }

        private PetAgentSession For(PetDualActor actor) => actor == _slots[0].Actor ? _slots[0] : _slots[1];
        public int Unread(PetDualActor actor) => For(actor).Unread;
        public bool Hit(Vector2 point) => _focus != null && _bounds.Contains(point);
        public bool Focused(PetDualActor actor) => _focus != null && _focus.Actor == actor;

        public void Open(PetDualActor actor)
        {
            if (!actor.Present) return;
            Close();
            _focus = For(actor);
            _focus.Unread = 0;
            _root.gameObject.SetActive(true);
            _root.SetAsLastSibling();
            if (!_starting && !_focus.Ready) _host.StartCoroutine(_focus.Connect());
            Position(new Vector2(Screen.width, Screen.height));
            _focus.UI.OpenChat();
        }

        public void Remove(PetDualActor actor)
        {
            if (Focused(actor)) Close();
            For(actor).Remove();
        }

        public void Restore(PetDualActor actor) => For(actor).Restore();

        public void Close()
        {
            if (_focus == null) return;
            _focus.UI.CloseChat();
            _root.gameObject.SetActive(false);
            _focus = null;
            ResetPage();
        }

        private void ResetPage()
        {
            ++_revision;
            if (_page) UnityEngine.Object.Destroy(_page.gameObject);
            _page = null;
            _busy = false;
        }

        public void Shutdown()
        {
            foreach (var member in _slots) member.Disconnect();
            if (!Testing) PetServerProcess.Shutdown();
        }

        private void Position(Vector2 size)
        {
            _screen = size;
            float h = Mathf.Min(574, size.y);
            _bounds = new Rect(Mathf.Round((size.x - 540) / 2), Mathf.Round((size.y - h) / 2), 540, h);
            PetTheme.Place(_root, Vector2.zero, Vector2.zero, _bounds.size, _bounds.position);
            var chat = _bounds;
            chat.height -= 52;
            _focus.UI.SetOverlayRect(chat, true, (int)size.x, (int)size.y);
        }

        public void Layout(PetDualRegion region, Vector2 size)
        {
            if (_focus == null) return;
            if (!_page && !_focus.UI.IsChatOpen) { Close(); return; }
            if (_screen != size) Position(size);
            for (int i = 0; i < _slots.Length; i++)
            {
                var s = _slots[i];
                var tab = _tabs[i];
                tab.interactable = s.Active;
                tab.image.color = _focus == s ? PetTheme.UserBubble : PetTheme.PanelHeader;
                int display = !s.Active ? -2 : s.Unread > 0 ? s.Unread : s.UI.IsWaitingReply ? -1 : 0;
                if (_tabStates[i] == display) continue;
                _tabStates[i] = display;
                _tabTitles[i].text = s.Name + (!s.Active ? "  已移出" : s.Unread > 0 ? "  • " + s.Unread :
                    s.UI.IsWaitingReply ? "  …" : "");
            }
            region.Add(_bounds, (int)size.y);
        }

        private static void Place(RectTransform rt, float x, float y, float w, float h)
        {
            PetTheme.Place(rt, Vector2.up, Vector2.up, new Vector2(w, h), new Vector2(x, -y));
        }

        private static Text Label(Transform root, string value, float x, float y, float w, float h)
        {
            var label = PetTheme.Label(root, "Text", value, 15, PetTheme.TextMain);
            Place(label.rectTransform, x, y, w, h);
            PetTheme.FitLabel(label);
            return label;
        }

        private static Button ButtonAt(Transform root, string value, float x, float y, float w,
            Action action, bool accent = false)
        {
            var btn = PetTheme.Button(root, "Button", value, accent ? PetTheme.UserBubble :
                PetTheme.PanelHeader, PetTheme.TextMain, 15, action);
            Place((RectTransform)btn.transform, x, y, w, 36);
            return btn;
        }

        private InputField Input(string hint, float x, float y, float w, float h, int max)
        {
            var field = PetTheme.Input(_page, "Value", hint, 16);
            Place((RectTransform)field.transform, x, y, w, h);
            field.characterLimit = max;
            if (h > 50)
            {
                field.lineType = InputField.LineType.MultiLineNewline;
                field.textComponent.alignment = TextAnchor.UpperLeft;
                field.textComponent.horizontalOverflow = HorizontalWrapMode.Wrap;
                field.textComponent.verticalOverflow = VerticalWrapMode.Truncate;
            }
            return field;
        }

        private void Settings(bool persona)
        {
            if (_focus == null || !_focus.Ready) return;
            _focus.UI.CloseChat();
            ResetPage();
            _page = PetTheme.Panel(_root, "Profile", PetTheme.PanelBg, true).rectTransform;
            Place(_page, 0, 52, 540, _bounds.height - 52);
            _status = Label(_page, "", 18, 8, 504, 32);
            _status.color = PetTheme.Accent;
            Change("state", new PetAgentSession.Identity(), state =>
            {
                if (persona) Persona(state);
                else Memory(state);
            });
        }

        private void Change(string path, PetAgentSession.Identity data, Action<PetAgentSession.State> show)
        {
            if (_busy) return;
            _busy = true;
            int revision = _revision;
            _status.text = "正在同步…";
            _host.StartCoroutine(_focus.Change(path, data, result =>
            {
                if (revision != _revision) return;
                _busy = false;
                if (result == null || !result.ok)
                    _status.text = result?.message ?? "同步失败，请重新打开当前页";
                else show(result);
            }));
        }

        private void Persona(PetAgentSession.State state)
        {
            _status.text = _focus.Name + "   /   仅此档案生效";
            var name = Input("角色名（留空随模型）", 18, 50, 244, 42, 64);
            var title = Input("对你的称呼", 278, 50, 244, 42, 64);
            var body = Input("留空使用默认人设", 18, 108, 504, _page.rect.height - 234, 16384);
            name.text = state.persona.name ?? "";
            title.text = state.persona.user_title ?? "";
            body.text = state.persona.text ?? "";
            float y = _page.rect.height - 58;
            Label(_page, "保存人设会清空短期上下文，聊天记录与长期记忆保留。", 18, y - 52, 504, 40);
            ButtonAt(_page, "恢复默认", 18, y, 108, () => { name.text = title.text = body.text = ""; });
            ButtonAt(_page, "清空短期上下文", 144, y, 158, () =>
                Change("clear", new PetAgentSession.Identity(), _ => Open(_focus.Actor)));
            ButtonAt(_page, "保存人设", 390, y, 132, () =>
                Change("persona", new PetAgentSession.Persona
                { name = name.text, user_title = title.text, text = body.text }, _ => Open(_focus.Actor)), true);
        }

        private void Memory(PetAgentSession.State state)
        {
            _status.text = string.Format("私有 {0}/{2}   ·   共享 {1}/{2}   ·   {3}", state.private_count,
                state.shared_count, state.limit, !state.enabled ? "检索已关闭" :
                state.auto_chat ? "自动提取已开启" : "仅手动记录");
            var input = Input("写一条记忆，最多 160 字", 18, 48, 504, 44, 160);
            bool confirm = false;
            void Add(string scope)
            {
                if (string.IsNullOrWhiteSpace(input.text)) return;
                Change("memory/add", new PetAgentSession.Add { text = input.text, scope = scope },
                    _ => Settings(false));
            }
            ButtonAt(_page, "仅当前档案", 18, 104, 162, () => Add("private"), true);
            var share = ButtonAt(_page, "共享给所有档案", 310, 104, 212, null);
            input.onValueChanged.AddListener(_ =>
            {
                confirm = false;
                share.GetComponentInChildren<Text>().text = "共享给所有档案";
            });
            share.onClick.AddListener(() =>
            {
                if (confirm) { Add("*"); return; }
                confirm = true;
                share.GetComponentInChildren<Text>().text = "再次点击确认共享";
            });

            var viewport = PetTheme.Node(_page, "Memories");
            Place(viewport, 14, 156, 512, _page.rect.height - 174);
            PetTheme.ScrollHitArea(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.scrollSensitivity = 46;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.viewport = viewport;
            var content = scroll.content = PetTheme.Node(viewport, "Content");
            Place(content, 0, 0, 512, 0);
            float top = 0;
            if (state.items.Length == 0) Label(content, "暂无记忆", 8, 8, 490, 40);
            foreach (var item in state.items)
            {
                var text = PetTheme.Label(content, "Entry", item.text, 15, PetTheme.TextMain);
                Place(text.rectTransform, 78, top, 344, 44);
                float height = Mathf.Max(48, text.preferredHeight + 20);
                Place(text.rectTransform, 78, top, 344, height);
                Label(content, item.scope == "*" ? "共享" : "私有", 6, top, 68, height).color =
                    item.scope == "*" ? PetTheme.Accent : PetTheme.TextHint;
                var del = ButtonAt(content, "删除", 434, top + (height - 36) / 2, 72, null);
                bool pending = false;
                del.onClick.AddListener(() =>
                {
                    if (!pending) { pending = true; del.GetComponentInChildren<Text>().text = "确认"; return; }
                    Change("memory/delete", new PetAgentSession.Delete { id = item.id, scope = item.scope },
                        _ => Settings(false));
                });
                top += height;
            }
            content.sizeDelta = new Vector2(512, Mathf.Max(60, top));
        }
    }
}
#endif
