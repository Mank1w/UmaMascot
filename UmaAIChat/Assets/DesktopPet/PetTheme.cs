using System;
using UnityEngine;
using UnityEngine.UI;

namespace DesktopPet
{
    /// <summary>
    /// 桌宠 UI 的配色、字体与控件工厂。圆角底板由程序化 9-slice Sprite 生成，
    /// 不依赖场景预制体；中文字体优先取随包的 NotoSansCJKsc-Bold。
    /// </summary>
    public static class PetTheme
    {
        public static readonly Color BubbleBg = new Color(0.15f, 0.17f, 0.22f, 0.95f);
        public static readonly Color PanelBg = new Color(0.12f, 0.13f, 0.18f, 0.97f);
        public static readonly Color PanelHeader = new Color(0.17f, 0.19f, 0.25f, 1f);
        public static readonly Color InputBg = new Color(0.16f, 0.18f, 0.23f, 1f);
        public static readonly Color UserBubble = new Color(0.23f, 0.35f, 0.66f, 1f);
        public static readonly Color CharaBubble = new Color(0.20f, 0.22f, 0.28f, 1f);
        public static readonly Color TextMain = new Color(0.95f, 0.96f, 0.98f, 1f);
        public static readonly Color TextHint = new Color(0.60f, 0.63f, 0.70f, 1f);
        public static readonly Color MenuBg = new Color(1f, 1f, 1f, 1f);
        public static readonly Color MenuBorder = new Color(0.25f, 0.78f, 0.70f, 1f);
        public static readonly Color MenuText = new Color(0.16f, 0.18f, 0.22f, 1f);
        public static readonly Color MenuSeparator = new Color(0.86f, 0.89f, 0.91f, 1f);
        public static readonly Color Accent = new Color(0.24f, 0.76f, 0.67f, 1f);
        public static readonly Color ViewerBackdrop = new Color(0.10f, 0.11f, 0.16f, 1f);

        private static Font _font;
        private static Sprite _rounded;
        private static Sprite _roundedSmall;
        private static Sprite _toggleIcon;

        public static Font Font
        {
            get
            {
                if (_font == null)
                {
                    _font = Resources.Load<Font>("Fonts/NotoSansCJKsc-Bold");
                    if (_font == null)
                    {
                        try { _font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "SimHei", "Arial" }, 24); }
                        catch (Exception e) { Debug.LogWarning("[DesktopPet] 系统字体创建失败: " + e.Message); }
                    }
                    if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                }
                return _font;
            }
        }

        public static Sprite Rounded
        {
            get { return _rounded != null ? _rounded : (_rounded = BuildRoundedSprite(16f)); }
        }

        /// <summary>右键菜单专用的小圆角底板：边框更细、转角更接近直角。</summary>
        public static Sprite RoundedSmall
        {
            get { return _roundedSmall != null ? _roundedSmall : (_roundedSmall = BuildRoundedSprite(6f)); }
        }

        /// <summary>
        /// 菜单开关状态图标（虹之蹄铁）。资源按 Sprite 导入；若导入设置丢失，
        /// 依次回退到运行时创建 Sprite、圆点占位，保证开关状态始终可见。
        /// </summary>
        public static Sprite MenuToggleIcon
        {
            get
            {
                if (_toggleIcon != null) return _toggleIcon;
                const string path = "horseshoe_rainbow";
                try
                {
                    _toggleIcon = Resources.Load<Sprite>(path);
                    if (_toggleIcon == null)
                    {
                        var tex = Resources.Load<Texture2D>(path);
                        if (tex != null)
                            _toggleIcon = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height),
                                new Vector2(0.5f, 0.5f), 100f);
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[DesktopPet] 菜单开关图标加载失败: " + e.Message);
                }
                if (_toggleIcon == null)
                {
                    _toggleIcon = Rounded;
                    MenuToggleIconIsFallback = true;
                }
                return _toggleIcon;
            }
        }

        /// <summary>占位图标为白色圆点，UI 需染成主题色才能在白底菜单上可见。</summary>
        public static bool MenuToggleIconIsFallback { get; private set; }

        private static Sprite BuildRoundedSprite(float radius)
        {
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.name = "DesktopPetRounded";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            var px = new Color32[size * size];
            float half = size * 0.5f;
            float inner = half - radius;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float qx = Mathf.Abs(x + 0.5f - half) - inner;
                    float qy = Mathf.Abs(y + 0.5f - half) - inner;
                    float mx = Mathf.Max(qx, 0f);
                    float my = Mathf.Max(qy, 0f);
                    float dist = Mathf.Sqrt(mx * mx + my * my) + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
                    float a = Mathf.Clamp01(0.5f - dist);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);

            var sprite = Sprite.Create(
                tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f),
                100f, 0, SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
            sprite.name = "DesktopPetRounded";
            return sprite;
        }

        public static RectTransform Node(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            if (parent != null) rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return rt;
        }

        public static void Stretch(RectTransform rt, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.offsetMin = oMin;
            rt.offsetMax = oMax;
        }

        /// <summary>以固定锚点 + 尺寸 + 偏移定位。</summary>
        public static void Place(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 size, Vector2 position)
        {
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.sizeDelta = size;
            rt.anchoredPosition = position;
        }

        /// <summary>
        /// 给 ScrollRect 所在容器加一层全透明、可射线的接收面。
        /// 只用 RectTransform 时空白区域不会命中射线，滚轮与拖拽事件会被下层背景吃掉。
        /// </summary>
        public static Image ScrollHitArea(RectTransform scrollRoot)
        {
            var img = scrollRoot.gameObject.AddComponent<Image>();
            img.color = new Color(0f, 0f, 0f, 0f);
            img.raycastTarget = true;
            return img;
        }

        public static Image Panel(Transform parent, string name, Color color, bool raycast = false)
        {
            var rt = Node(parent, name);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = Rounded;
            img.type = Image.Type.Sliced;
            img.color = color;
            img.raycastTarget = raycast;
            return img;
        }

        public static Text Label(Transform parent, string name, string content, int fontSize, Color color,
            TextAnchor align = TextAnchor.MiddleLeft)
        {
            var rt = Node(parent, name);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = Font;
            t.fontSize = fontSize;
            t.color = color;
            t.alignment = align;
            t.text = content ?? string.Empty;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.supportRichText = false;
            t.raycastTarget = false;
            return t;
        }

        /// <summary>仅限尺寸固定的标题、按钮和提示。正文按实际字高排版，输入框由 InputField 管理。</summary>
        public static void FitLabel(Text label, int minimum = 12)
        {
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.resizeTextMinSize = Mathf.Min(minimum, label.fontSize);
            label.resizeTextMaxSize = label.fontSize;
            label.resizeTextForBestFit = true;
        }

        public static Button Button(Transform parent, string name, string text, Color bg, Color fg,
            int fontSize, Action onClick)
        {
            var img = Panel(parent, name, bg, true);
            var btn = img.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            var cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(0.90f, 0.93f, 0.93f, 1f);
            cb.pressedColor = new Color(0.78f, 0.82f, 0.82f, 1f);
            cb.selectedColor = Color.white;
            cb.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.5f);
            cb.colorMultiplier = 1f;
            cb.fadeDuration = 0.08f;
            btn.colors = cb;

            var label = Label(img.transform, "Label", text, fontSize, fg, TextAnchor.MiddleCenter);
            Stretch(label.rectTransform, Vector2.zero, Vector2.one, new Vector2(8, 3), new Vector2(-8, -3));
            FitLabel(label);
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            return btn;
        }

        public static InputField Input(Transform parent, string name, string placeholder, int fontSize)
        {
            var img = Panel(parent, name, InputBg, true);
            var field = img.gameObject.AddComponent<InputField>();
            field.targetGraphic = img;

            var text = Label(img.transform, "Text", string.Empty, fontSize, TextMain);
            Stretch(text.rectTransform, Vector2.zero, Vector2.one, new Vector2(14, 6), new Vector2(-14, -6));
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            img.gameObject.AddComponent<RectMask2D>();

            var hint = Label(img.transform, "Placeholder", placeholder, fontSize, TextHint);
            Stretch(hint.rectTransform, Vector2.zero, Vector2.one, new Vector2(14, 6), new Vector2(-14, -6));
            FitLabel(hint);

            field.textComponent = text;
            field.placeholder = hint;
            field.lineType = InputField.LineType.SingleLine;
            return field;
        }

        /// <summary>
        /// 多行滚动输入框（人设正文等）：PetScrollInputField + 可裁剪射线底图。
        /// 其余外观与 Input 一致；clipRect 由调用方（TextAreaRow）在布局完成后指定为内层视口。
        /// </summary>
        public static PetScrollInputField ScrollInput(Transform parent, string name, string placeholder,
            int fontSize, out PetScrollInputHit hit)
        {
            var rt = Node(parent, name);
            var img = rt.gameObject.AddComponent<PetScrollInputHit>();
            img.sprite = Rounded;
            img.type = Image.Type.Sliced;
            img.color = InputBg;
            img.raycastTarget = true;
            hit = img;
            var field = rt.gameObject.AddComponent<PetScrollInputField>();
            field.targetGraphic = img;

            var text = Label(rt, "Text", string.Empty, fontSize, TextMain);
            Stretch(text.rectTransform, Vector2.zero, Vector2.one, new Vector2(14, 6), new Vector2(-14, -6));
            text.supportRichText = false;

            var hint = Label(rt, "Placeholder", placeholder, fontSize, TextHint);
            Stretch(hint.rectTransform, Vector2.zero, Vector2.one, new Vector2(14, 6), new Vector2(-14, -6));

            field.textComponent = text;
            field.placeholder = hint;
            field.lineType = InputField.LineType.MultiLineNewline;
            return field;
        }
    }
}
