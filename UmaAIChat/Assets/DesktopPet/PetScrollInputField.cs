using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DesktopPet
{
    /// <summary>
    /// 带内部滚动的多行输入框（人设正文）。uGUI 的 InputField 自身实现 IDragHandler
    /// （拖拽即鼠标拖选文本），事件路由会在输入框层截断，祖先 ScrollRect 收不到拖拽；
    /// 本子类把拖拽转发给内层 ScrollRect（内容溢出时拖动滚动，即「抓住正文拖」），
    /// 不溢出时转发外层设置页 ScrollRect，点击聚焦 / 光标定位保持原生。
    /// 另外按内层可视窗口裁剪自身射线命中，避免内容高出视口后抢占下方控件的滚轮与点击。
    /// </summary>
    public class PetScrollInputField : InputField
    {
        private ScrollRect _inner;
        private ScrollRect _outer;
        private ScrollRect _dragTarget;

        public void Init(ScrollRect inner, ScrollRect outer)
        {
            _inner = inner;
            _outer = outer;
        }

        /// <summary>
        /// 内容高度变化后由 PetTextScrollArea 调用：UpdateLabel 按标签矩形重新计算
        /// 可见切片，否则标签停留在旧切片（InputField 不会在矩形变化时自动重切）。
        /// </summary>
        public void RefreshLabel()
        {
            // 粘贴时原视口可能只显示末尾几行。全文测高后还原起点，滚动由外部视口负责。
            m_DrawStart = 0;
            m_DrawEnd = text.Length;
            UpdateLabel();
        }

        private bool HasOverflow()
        {
            return _inner != null && _inner.vertical && _inner.content != null
                && _inner.content.rect.height > _inner.viewport.rect.height + 0.5f;
        }

        public override void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
            {
                _dragTarget = HasOverflow() ? _inner : _outer;
                if (_dragTarget != null)
                {
                    ExecuteEvents.Execute(_dragTarget.gameObject, eventData, ExecuteEvents.beginDragHandler);
                    eventData.Use();
                    return;
                }
            }
            base.OnBeginDrag(eventData);
        }

        public override void OnDrag(PointerEventData eventData)
        {
            if (_dragTarget != null)
            {
                ExecuteEvents.Execute(_dragTarget.gameObject, eventData, ExecuteEvents.dragHandler);
                eventData.Use();
                return;
            }
            base.OnDrag(eventData);
        }

        public override void OnEndDrag(PointerEventData eventData)
        {
            if (_dragTarget != null)
            {
                ExecuteEvents.Execute(_dragTarget.gameObject, eventData, ExecuteEvents.endDragHandler);
                _dragTarget = null;
                eventData.Use();
                return;
            }
            base.OnEndDrag(eventData);
        }
    }

    /// <summary>
    /// 滚动输入框的底图：内容高出视口后，输入框底图的可射线范围若不裁剪，
    /// 会延伸到设置页下方各行，抢占它们的滚轮与点击；这里把命中范围限制在内层可视窗口内。
    /// </summary>
    public class PetScrollInputHit : Image
    {
        /// <summary>内层滚动可视窗口；null 表示不裁剪。</summary>
        public RectTransform clipRect;

        public override bool Raycast(Vector2 sp, Camera eventCamera)
        {
            if (clipRect != null
                && !RectTransformUtility.RectangleContainsScreenPoint(clipRect, sp, eventCamera))
                return false;
            return base.Raycast(sp, eventCamera);
        }
    }
}
