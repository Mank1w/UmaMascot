#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

namespace DesktopPet.Editor
{
    // 在临时历史和人工构造的目录上验证布局，不启动服务端、不写入用户配置。
    public static class PetUiLayoutProbe
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly List<string> Errors = new List<string>();
        private static void Check(bool ok, string detail)
        {
            if (!ok) Errors.Add(detail);
        }

        private static object Call(object obj, string method, params object[] args)
        {
            return obj.GetType().GetMethod(method, Flags).Invoke(obj, args);
        }

        private static void Inject(PetUI ui, string key, object data)
        {
            typeof(PetUI).GetField(key, Flags).SetValue(ui, data);
        }

        private static void VerifyText(Transform panel)
        {
            var gen = new TextGenerator();
            foreach (var t in panel.GetComponentsInChildren<Text>())
            {
                if (!t.isActiveAndEnabled || t.text.Length == 0) continue;
                var rect = t.rectTransform.rect;
                var settings = t.GetGenerationSettings(rect.size);
                gen.Populate(t.text, settings);
                string info = $"{panel.name}/{t.transform.parent.name}/{t.name} scale={t.pixelsPerUnit} size={rect.size} length={t.text.Length}";
                Check(gen.characterCountVisible >= t.text.Length, $"cut {info} visible={gen.characterCountVisible}");
                if (!t.resizeTextForBestFit)
                    Check(t.preferredHeight <= rect.height + 1f, $"overflow {info} preferred={t.preferredHeight}");
            }
        }

        private static void VerifyBounds(RectTransform root, Transform child)
        {
            var rt = (RectTransform)child;
            Vector3[] corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            var bounds = root.rect;
            bounds.min -= Vector2.one;
            bounds.max += Vector2.one;
            Check(corners.All(p => bounds.Contains(root.InverseTransformPoint(p))), $"{child.name} outside {root.name}");
        }

        private static void Resize(PetUI ui, RectTransform root, int w, int h)
        {
            Call(ui, "ApplyScale", w, h);
            float scale = root.GetComponent<Canvas>().scaleFactor;
            root.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = scale;
            root.sizeDelta = new Vector2(w / scale, h / scale);
            Call(ui, "ApplyLayout");
            Pump(ui);
        }

        private static void Pump(PetUI ui)
        {
            foreach (var area in ui.GetComponentsInChildren<PetTextScrollArea>()) Call(area, "LateUpdate");
            Call(ui, "LateUpdate");
            Canvas.ForceUpdateCanvases();
        }

        private static void VerifyPages(PetUI ui, RectTransform root)
        {
            var screens = new[] { (1280, 800), (2560, 1600), (1920, 1080), (3440, 1440), (1366, 768), (1024, 768) };
            var chat = (RectTransform)root.Find("ChatPanel");
            var costumes = (RectTransform)root.Find("CostumeBar");
            var menu = (RectTransform)root.Find("ContextMenu");
            var catalog = PetCharaNames.All().Select(e => new PetCharaInfo
                { Id = e.Id, JpName = e.Jp, CnName = e.Cn, Kind = e.Kind }).ToList();
            var c = catalog.OrderByDescending(x => x.CnName.Length).First();
            ui.SetCharaCatalog(catalog, c.Id);
            c.Costumes = Enumerable.Range(0, 6).Select(i => i.ToString()).ToList();
            foreach (var id in c.Costumes) c.CostumeNames[id] = "私服（スペシャルウィーク）";
            ui.SetCostumes(c, c.Costumes, "0");
            foreach (var (w,h) in screens)
            {
                ui.SetMode(false);
                Resize(ui, root, w, h);
                VerifyBounds(root, chat);
                VerifyChatTimes(chat);
                VerifyBounds(root, costumes);
                VerifyBounds(root, root.Find("ViewerEntries"));
                foreach (var b in costumes.GetComponentsInChildren<Button>()) VerifyBounds(costumes, b.transform);
                VerifyText(root);
                ui.ShowMenu();
                Check(!ui.IsMenuOpen && ui.IsChatOpen, "viewer right click");
                ui.SetMode(true);
                ui.SetOverlayRect(new Rect(200, 24, 620, 560), true, 844, 608);
                Resize(ui, root, 844, 608);
                ui.OpenChat();
                ui.ShowBubble("迟到的主动消息", 1f);
                Check(!root.Find("ProactiveBubble").gameObject.activeSelf, "proactive during chat");
                VerifyBounds(root, chat);
                VerifyChatTimes(chat);
                VerifyText(chat);
                ui.ShowMenu();
                ui.ShowMenu();
                Check(!ui.IsChatOpen, "menu and chat visible together");
                var panel = menu.Find("SizePanel");
                var sizeButton = menu.Find("Border/Inner/PetSize").GetComponent<Button>();
                int preview = 0;
                void RecordScale(int percent) => preview = percent;
                ui.OnPetScaleChanged += RecordScale;
                foreach (bool right in new[] { false, true })
                {
                    ui.SetOverlayRect(new Rect(24, 24, PetUI.PetMenuWidth, PetUI.MenuContentHeight), right, 380, 484);
                    Resize(ui, root, 380, 484);
                    VerifyBounds(root, menu);
                    Check(!panel.gameObject.activeSelf, "size panel starts closed");
                    sizeButton.onClick.Invoke();
                    Pump(ui);
                    VerifyBounds(root, panel);
                    VerifyText(menu);
                    var slider = panel.GetComponentInChildren<Slider>();
                    Check(slider.value == 100 && slider.direction == Slider.Direction.BottomToTop, "scale default");
                    slider.value = 140;
                    Check(preview == 120, "scale upper bound");
                    slider.value = 40;
                    Check(preview == 80, "scale lower bound");
                    panel.Find("Inner/Reset").GetComponent<Button>().onClick.Invoke();
                    Check(preview == 100 && ui.IsMenuOpen, "scale reset");
                    sizeButton.onClick.Invoke();
                }
                ui.OnPetScaleChanged -= RecordScale;
                ui.HideMenu(true);
                Check(ui.IsChatOpen, "menu failed to restore chat");
            }
            ui.SetMode(false);
            Resize(ui, root, 1280, 800);
            ui.SetOverlayRect(new Rect(24, 24, 220, 280), true, 268, 328);
            Resize(ui, root, 268, 328);
            ui.ShowMenu(fromTray: true);
            Check(!chat.gameObject.activeSelf && menu.rect.width == 220, "viewer tray");
            Check(!menu.Find("Border/Inner/PetSize").gameObject.activeSelf, "viewer size row");
            VerifyBounds(root, menu);
            VerifyText(menu);
            ui.HideMenu();
            ui.SetOverlayRect(Rect.zero, true, 1280, 800);
            Resize(ui, root, 1280, 800);
            Check(chat.gameObject.activeSelf, "viewer tray restore");
            ui.OpenCharaPanel();
            Check(root.Find("CharaPanel").GetComponentsInChildren<Button>().Length >= 145, "roster");
            var search = root.Find("CharaPanel/Search").GetComponent<InputField>();
            search.text = "1001";
            Check(root.Find("CharaPanel").GetComponentsInChildren<Button>().Length == 5, "search");
            search.text = "";
            var sample = new string('长', 160);
            var items = Enumerable.Range(0, 7).Select(i => new PerformanceItem
            {
                id = i.ToString(), name = "MouthKanasiAS · MouthKanasiAS", kind = "action",
                desc = "「phoneselfie」类动作 · 编号 phoneselfie03_01_01；仅正常体型", custom = true
            }).ToArray();
            Inject(ui, "_performanceView", new PerformanceView { items = items });
            Inject(ui, "_libraryView", new PerformanceLibraryView { items = items, pages = 444, total = 3103 });
            Inject(ui, "_perceptionView", new PerceptionView { blacklist = new[] { sample }, last_reason = sample });
            Inject(ui, "_personaView", new PersonaView { text = string.Concat(Enumerable.Repeat(sample, 8)) });
            Inject(ui, "_memoryView", new MemoryView
            {
                chara = c.CnName, count = 3, settings = new MemorySettings { enabled = true, warning = "测试提示" },
                items = Enumerable.Range(0, 3).Select(i => new MemoryItem
                { id = i.ToString(), text = sample, source = "manual", scope = c.CnName }).ToArray()
            });
            foreach (string key in new[] { "CharaPanel", "SettingsPanel", "LibraryPanel", "MemoryPanel" })
            {
                var panel = (RectTransform)root.Find(key);
                Call(ui, "SetViewerPanel", panel);
                Check(!chat.gameObject.activeSelf, "chat behind " + key);
                if (key == "SettingsPanel") Call(ui, "BuildSettingsContent");
                if (key == "LibraryPanel") Call(ui, "BuildLibraryRows");
                if (key == "MemoryPanel") Call(ui, "BuildMemoryRows");
                foreach (var (w,h) in screens)
                {
                    Resize(ui, root, w, h);
                    VerifyBounds(root, panel);
                    if (key == "MemoryPanel") VerifyMemory(ui, panel, sample);
                    if (key == "LibraryPanel")
                        foreach (Transform child in panel.Find("LibraryContent")) VerifyBounds((RectTransform)child.parent, child);
                    VerifyText(panel);
                }
            }
            ui.AppendMessage(false, "面板后到达的回复", "本轮 23");
            ui.CloseMemoryPanel();
            Check(chat.GetComponentsInChildren<Text>().Any(t => t.text == "面板后到达的回复"), "late reply");
            ui.SetMode(true);
            ui.SetOverlayRect(Rect.zero, true, 160, 200);
            Resize(ui, root, 160, 200);
            var toast = (System.Collections.IEnumerator)Call(ui, "ToastRoutine", "已从长期记忆中删除。当前聊天中的原话仍会保留。");
            toast.MoveNext();
            VerifyBounds(root, root.Find("Toast"));
            VerifyText(root.Find("Toast"));
            toast.MoveNext();
            ui.SetOverlayRect(new Rect(200, 24, 560, 200), true, 784, 248);
            Resize(ui, root, 784, 248);
            var bubble = root.Find("ProactiveBubble");
            bubble.gameObject.SetActive(true);
            var pages = (System.Collections.IEnumerator)Call(ui, "BubblePages", sample + sample, 4f);
            int visible = 0;
            while (pages.MoveNext())
            {
                VerifyBounds(root, bubble.Find("Tail"));
                VerifyText(bubble);
                visible += bubble.Find("Bg/Text").GetComponent<Text>().text.Length;
            }
            Check(visible == 320, "proactive pages");
            ui.OpenChat();
            Check(!bubble.gameObject.activeSelf, "bubble after opening chat");
            Debug.Log($"LAYOUT_PAGES screens={screens.Length} roster={catalog.Count} costumes={c.Costumes.Count}");
        }

        private static void VerifyChatTimes(RectTransform chat)
        {
            Canvas.ForceUpdateCanvases();
            var times = chat.GetComponentsInChildren<Text>().Where(t => t.name == "Tokens").ToArray();
            Check(times.Length >= 4, "missing chat times");
            foreach (var t in times)
            {
                Check(t.fontSize == 12 && t.text.Contains(":") &&
                    t.preferredWidth <= t.rectTransform.rect.width + 0.5f &&
                    t.preferredHeight <= t.rectTransform.rect.height + 0.5f, "chat time size " + t.text);
                VerifyBounds((RectTransform)t.transform.parent, t.transform);
            }
        }

        private static void VerifyMemory(PetUI ui, RectTransform panel, string sample)
        {
            var field = panel.GetComponentInChildren<PetScrollInputField>();
            Check(field != null && field.multiLine, "memory multiline");
            if (field == null) return;
            var scroll = field.GetComponentInParent<ScrollRect>();
            field.text = sample;
            Pump(ui);
            Check(field.textComponent.text == sample, "memory paste clipped");
            Check(panel.Find("Length").GetComponent<Text>().text == "160 / 160", "memory count");
            field.text = string.Join("\n", Enumerable.Repeat("测试多行输入", 12));
            Pump(ui);
            Check(field.textComponent.text == field.text, "memory multiline clipped");
            Check(scroll.verticalScrollbar.gameObject.activeSelf, "memory scrollbar");
            Check(scroll.verticalScrollbarVisibility == ScrollRect.ScrollbarVisibility.AutoHide, "scrollbar visibility");
            field.caretPosition = field.text.Length;
            var area = scroll.GetComponent<PetTextScrollArea>();
            Call(area, "RevealCaret", field.textComponent, field.text);
            Check(scroll.content.anchoredPosition.y > 1, "memory end caret");
            field.caretPosition = 0;
            Call(area, "RevealCaret", field.textComponent, field.text);
            Check(scroll.content.anchoredPosition.y < 5, "memory home caret");
            field.text = "多行\n测试";
            Pump(ui);
            Check(!scroll.verticalScrollbar.gameObject.activeSelf, "short input scrollbar");
            Check(panel.Find("Length").GetComponent<Text>().text == "5 / 160", "multiline count");
        }

        private static Vector2 ScreenPoint(Matrix4x4 projection, Rect window, Vector3 point)
        {
            Vector2 ndc = projection.MultiplyPoint(point);
            return window.center + Vector2.Scale(ndc, window.size) * 0.5f;
        }

        private static void VerifyEdges()
        {
            var cfg = new PetConfigData();
            Check(cfg.PetSize == new Vector2(160, 200) && cfg.PetSizeAt(80) == new Vector2(128, 160)
                  && cfg.PetSizeAt(120) == new Vector2(192, 240), "pet scale dimensions");
            cfg.PetScalePercent = 115;
            Check(JsonUtility.FromJson<PetConfigData>(JsonUtility.ToJson(cfg)).PetSize == new Vector2(184, 230),
                  "pet scale roundtrip");
            int cases = 0;
            var baseline = Matrix4x4.Perspective(30, 0.8f, 0.1f, 100);
            foreach (var area in new[] { new Rect(0, 60, 2560, 1540), new Rect(-1366, 40, 1366, 728),
                                         new Rect(52, 0, 972, 768), new Rect(0, -600, 800, 600) })
            foreach (var size in new[] { new Vector2(220, 384), new Vector2(620, 560), new Vector2(560, 150) })
            foreach (bool preferRight in new[] { false, true })
            foreach (float x in new[] { 0f, 0.5f, 1f })
            foreach (float y in new[] { 0f, 0.5f, 1f })
            {
                var pet = new Rect(area.x + Mathf.Round((area.width - 160) * x),
                    area.y + Mathf.Round((area.height - 200) * y), 160, 200);
                var layout = PetOverlayLayout.Calculate(pet, area, size, preferRight, 16, Vector2.one * 24,
                    size.x == 220 ? 220 : 240);
                var panel = layout.Panel;
                panel.position += layout.Window.position;
                Check(panel.xMin >= area.xMin && panel.xMax <= area.xMax &&
                      panel.yMin >= area.yMin && panel.yMax <= area.yMax, "panel outside work area");
                Check(!panel.Overlaps(pet), "panel overlaps pet");
                if (x != 0.5f) Check(layout.OnRight == (x == 0f), "wrong edge direction");
                else Check(layout.OnRight == preferRight || area.width % 2 != 0, "direction preference");
                var projection = PetOverlayLayout.Projection(30, 0.1f, 100, pet.height,
                    layout.PetCenter, layout.Window.size);
                foreach (var point in new[] { new Vector3(0, 0, -2), new Vector3(-0.2f, 0.4f, -2.3f),
                                               new Vector3(0.16f, -0.3f, -1.7f) })
                    Check(Vector2.Distance(ScreenPoint(baseline, pet, point),
                        ScreenPoint(projection, layout.Window, point)) < 0.01f, "pet screen position changed");
                ++cases;
            }
            Debug.Log("LAYOUT_EDGES cases=" + cases);
        }

        public static void Run()
        {
            Errors.Clear();
            VerifyEdges();
            var host = new GameObject("LayoutProbe");
            string path = Path.GetTempFileName();
            try
            {
                var ui = host.AddComponent<PetUI>();
                var cfg = new PetConfigData { AsrEndpoint = "http://127.0.0.1:8000/asr" };
                ui.Build(cfg, new PetChatHistory(path));
                PetExtensionProbe.Attach(ui, cfg);
                var canvas = host.GetComponentInChildren<Canvas>();
                var scaler = canvas.GetComponent<CanvasScaler>();
                var root = (RectTransform)canvas.transform;
                canvas.renderMode = RenderMode.WorldSpace;
                root.sizeDelta = new Vector2(1280, 800);
                ui.SetMode(false);
                ui.AppendMessage(true, "你好");
                ui.AppendMessage(false, "训练员！今天也一起加油吧～！", "本轮 971");
                ui.AppendMessage(true, "你的室友是谁");
                ui.AppendMessage(false, "啊，说到室友…是无声铃鹿！她总是一副安静的样子呢～\n不过训练员想见见她的话，我可以帮忙叫她哦！", "本轮 994");
                foreach (float scale in new[] { 1f, 2f, 1.35f, 0.96f, 2f, 1f })
                {
                    // 模拟从小窗口切回时，Canvas 比 CanvasScaler 的目标值慢一帧生效。
                    canvas.scaleFactor = scaler.dynamicPixelsPerUnit = 0.984375f;
                    scaler.scaleFactor = scale;
                    Call(ui, "LateUpdate");
                    canvas.scaleFactor = scaler.dynamicPixelsPerUnit = scale;
                    Call(ui, "LateUpdate");
                    Canvas.ForceUpdateCanvases();
                    var chat = root.Find("ChatPanel");
                    var labels = chat.GetComponentsInChildren<Text>().Where(t => t.transform.parent.name == "Bubble").ToArray();
                    Check(labels.Length == 4, "chat row count");
                    foreach (var t in labels)
                    {
                        var r = t.rectTransform.rect;
                        var gen = new TextGenerator();
                        gen.Populate(t.text, t.GetGenerationSettings(r.size));
                        Check(t.preferredHeight <= r.height + 0.5f,
                            $"scale={t.pixelsPerUnit} text={t.text} rect={r.size} required={t.preferredHeight} lastLine={t.text.Substring(gen.lines.Last().startCharIdx)}");
                    }
                }
                Check(!root.Find("ProactiveBubble").gameObject.activeSelf, "proactive bubble in viewer");
                VerifyPages(ui, root);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                File.Delete(path);
            }
            if (Errors.Count > 0) throw new InvalidOperationException($"LAYOUT_FAILED {Errors.Count}\n" +
                string.Join("\n", Errors.Distinct().Take(50)));
            Debug.Log("LAYOUT_PROBE_OK");
        }

        public static void RunRegression()
        {
            Run();
            PetHistoryProbe.Run();
            PetChatTimeProbe.Run();
            PetUiScrollProbe.Run();
        }
    }
}
#endif
