using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DesktopPet
{
    /// <summary>
    /// 多行输入框的内部滚动配套逻辑。
    /// InputField 实现 IPointerEnterHandler 与 IDragHandler 却不实现 IScrollHandler，
    /// 滚轮与拖拽事件分别沿祖先查找处理器，因此 ScrollRect 必须挂在输入框的祖先上。
    ///
    /// 关键约束：InputField.UpdateLabel 只把「当前标签矩形放得下的切片」写进 textComponent，
    /// 不能用 textComponent.preferredHeight 推内容高度——它会被卡在初始视口高度上
    /// （标签只剩切片 → 测量变矮 → 内容不变 → 切片不变，死循环）。
    /// 本组件改用独立 TextGenerator 按【全文 + 当前可用宽度】测量真实高度，维护内容尺寸
    /// 与滚动条显隐，并在尺寸变化后调用 PetScrollInputField.RefreshLabel() 让标签重切为全文。
    /// 滚轮先由同节点 ScrollRect 处理；内层不溢出或到达边界时转发给外层设置页 ScrollRect。
    /// </summary>
    public class PetTextScrollArea : MonoBehaviour, IScrollHandler
    {
        private const float TextPadX = 14f;
        private const float TextPadY = 6f;

        private RectTransform _content;
        private PetScrollInputField _field;
        private ScrollRect _scroll;
        private Scrollbar _bar;
        private ScrollRect _parent;
        private RectTransform _viewRect;
        private float _viewport;
        private const float BarWidth = 14f;

        private TextGenerator _gen;
        private string _measuredText;
        private float _measuredWidth;
        private float _measuredPpu;
        private bool _revealCaret;
        private int _lastCaret;

        public void Init(RectTransform content, PetScrollInputField field, ScrollRect scroll, Scrollbar bar,
            float viewportHeight, ScrollRect parent)
        {
            _content = content;
            _field = field;
            _scroll = scroll;
            _bar = bar;
            _parent = parent;
            _viewRect = content != null ? content.parent as RectTransform : null;
            _viewport = Mathf.Max(40f, viewportHeight);
            if (_field != null)
                _field.onValueChanged.AddListener(OnFieldTextChanged);
            Refresh();
        }

        /// <summary>聚焦编辑时内容变化，滚动到光标所在行，避免在上方阅读时输入落到视口外。</summary>
        private void OnFieldTextChanged(string text)
        {
            if (_field != null && _field.isFocused) _revealCaret = true;
        }

        private void LateUpdate()
        {
            Refresh();
        }

        private void Refresh()
        {
            if (_content == null || _field == null || _viewRect == null) return;
            var label = _field.textComponent;
            if (label == null) return;

            float boxWidth = _viewRect.rect.width;
            string text = _field.text;
            float ppu = label.pixelsPerUnit;
            if (boxWidth <= TextPadX * 2f + BarWidth || ppu <= 0f) return;
            if (_field.isFocused && _lastCaret != _field.selectionFocusPosition) _revealCaret = true;
            _lastCaret = _field.selectionFocusPosition;
            // 缓存全部测量的输入条件。滚动条显现时有两种测量宽度，不能让它们每帧互相淘汰。
            bool reflow = text != _measuredText || boxWidth != _measuredWidth || ppu != _measuredPpu;
            if (reflow)
            {
                _measuredText = text;
                _measuredWidth = boxWidth;
                _measuredPpu = ppu;
                Resize(label, text, boxWidth);
            }
            if (_revealCaret)
            {
                _revealCaret = false;
                RevealCaret(label, text);
            }
        }

        private void Resize(Text label, string text, float boxWidth)
        {
            // 先按无滚动条的宽度测全文；溢出才显示滚动条，出现后文本变窄、行数只增不减，
            // 溢出状态不会因此翻转，无需迭代。
            float fullNoBar = Measure(label, text, boxWidth - TextPadX * 2f);
            bool showBar = fullNoBar + TextPadY * 2f > _viewport + 0.5f;
            float full = showBar ? Measure(label, text, boxWidth - BarWidth - TextPadX * 2f) : fullNoBar;
            float height = Mathf.Max(_viewport, full + TextPadY * 2f);
            float width = showBar ? -BarWidth : 0f;

            var size = new Vector2(width, height);
            if (_content.sizeDelta != size)
            {
                _content.sizeDelta = size;
                // 高度收缩时把越界的滚动位置收回可视范围。
                float overflow = height - _viewport;
                if (_content.anchoredPosition.y > overflow)
                    _content.anchoredPosition = new Vector2(_content.anchoredPosition.x,
                        Mathf.Max(0f, overflow));
            }

            if (_bar != null && _bar.gameObject.activeSelf != showBar)
                _bar.gameObject.SetActive(showBar);
            // 切换缩放时即使逻辑高度不变，InputField 也可能仍持有上一帧的切片。
            _field.RefreshLabel();
        }

        /// <summary>
        /// TextGenerator 输出处于「缩放后」的生成器空间（与 Text.OnPopulateMesh 的顶点一致），
        /// 官方 Text.preferredHeight 的实现即 GetPreferredHeight(...) / pixelsPerUnit。
        /// 动态字体下 Text.pixelsPerUnit == canvas.scaleFactor：窗口模式(=1)不除也恰好正确，
        /// 全屏等比缩放(=2)时若不除会测出两倍高度，表现为输入框下方大量空白。故统一除回本地单位。
        /// </summary>
        private float Measure(Text label, string text, float width)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            if (_gen == null) _gen = new TextGenerator();
            float ppu = Mathf.Max(0.0001f, label.pixelsPerUnit);
            var settings = label.GetGenerationSettings(new Vector2(Mathf.Max(10f, width), 10000f));
            return Mathf.Ceil(_gen.GetPreferredHeight(text, settings) / ppu) + 1f;
        }

        /// <summary>把光标所在行滚进可视窗口；仅在聚焦编辑、内容溢出时有意义。</summary>
        private void RevealCaret(Text label, string text)
        {
            float overflow = _content.sizeDelta.y - _viewport;
            if (overflow <= 0.5f || string.IsNullOrEmpty(text)) return;
            int caret = Mathf.Clamp(_field.selectionFocusPosition, 0, text.Length);
            float width = label.rectTransform.rect.width;
            var settings = label.GetGenerationSettings(new Vector2(Mathf.Max(10f, width), 10000f));
            var gen = _gen ?? (_gen = new TextGenerator());
            if (!gen.Populate(text, settings) || gen.lineCount == 0) return;
            // lines[].topY / height 同为生成器空间值，除回本地单位（见 Measure 注释）。
            float ppu = Mathf.Max(0.0001f, label.pixelsPerUnit);

            int line = 0;
            for (int i = 0; i < gen.lineCount; i++)
            {
                line = i;
                if (i + 1 >= gen.lineCount) break;
                if (caret < gen.lines[i + 1].startCharIdx) break;
            }
            // topY 是相对 pivot、向上为正的坐标。使用与首行的差值，不受测量矩形高度影响。
            float caretY = TextPadY + (gen.lines[0].topY - gen.lines[line].topY) / ppu;
            float lineH = Mathf.Max(12f, gen.lines[line].height / ppu);

            float s = _content.anchoredPosition.y;
            if (caretY < s + 4f)
                s = caretY - 4f;
            else if (caretY + lineH > s + _viewport - 4f)
                s = caretY + lineH + 4f - _viewport;
            _content.anchoredPosition = new Vector2(_content.anchoredPosition.x,
                Mathf.Clamp(s, 0f, overflow));
        }

        /// <summary>与 ScrollRect 同节点，滚轮先由 ScrollRect 处理；不溢出或到边界才转交外层。</summary>
        public void OnScroll(PointerEventData eventData)
        {
            if (_scroll == null || !_scroll.vertical) return;
            bool overflow = _content != null && _content.sizeDelta.y > _viewport + 0.5f;
            if (overflow)
            {
                float n = _scroll.verticalNormalizedPosition;
                bool canScroll = eventData.scrollDelta.y < 0f ? n > 0.001f : n < 0.999f;
                if (canScroll) return;
            }
            if (_parent != null)
                ExecuteEvents.Execute<IScrollHandler>(_parent.gameObject, eventData,
                    ExecuteEvents.scrollHandler);
        }
    }
}
