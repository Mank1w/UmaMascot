using UnityEngine;

namespace DesktopPet
{
    /// <summary>窗口与面板均使用 UWC 左下原点。只有 Window 是屏幕坐标，其他值是窗口内坐标。</summary>
    public struct PetOverlayLayout
    {
        public Rect Window;
        public Rect Panel;
        public Vector2 PetCenter;
        public bool OnRight;

        public static PetOverlayLayout Calculate(Rect pet, Rect work, Vector2 desired, bool preferRight,
            float gap, Vector2 margin, float minWidth)
        {
            const float edge = 8f;
            // 选边只比较面板所需空间，角色背后的透明留白可缩减，不能用它否决可用的一侧。
            float left = pet.xMin - gap - work.xMin - edge;
            float right = work.xMax - edge - pet.xMax - gap;
            bool onRight = preferRight;
            if ((preferRight ? right : left) < desired.x)
                onRight = right == left ? preferRight : right > left;
            float width = Mathf.Min(desired.x, Mathf.Max(minWidth, onRight ? right : left));
            float height = Mathf.Min(Mathf.Max(desired.y, pet.height), work.height - 2f * edge);
            float x = onRight ? pet.xMax + gap : pet.xMin - gap - width;
            float y = Mathf.Round(pet.center.y - height * 0.5f);
            var panel = new Rect(
                Mathf.Clamp(x, work.xMin + edge, work.xMax - edge - width),
                Mathf.Clamp(y, work.yMin + edge, work.yMax - edge - height), width, height);

            // 保留角色原始位置，靠边时只裁掉透明留白。贴近上下边缘时单独移动面板。
            Vector2 low = Vector2.Min(pet.min, panel.min);
            Vector2 high = Vector2.Max(pet.max, panel.max);
            Vector2 origin = Vector2.Min(low, Vector2.Max(work.min, low - margin));
            Vector2 end = Vector2.Max(high, Vector2.Min(work.max, high + margin));
            panel.position -= origin;
            return new PetOverlayLayout
            {
                Window = new Rect(origin, end - origin), Panel = panel,
                PetCenter = pet.center - origin, OnRight = onRight
            };
        }

        /// <summary>把原 160×200 取景映射到扩展窗口内的角色区域，不改变镜头或模型位置。</summary>
        public static Matrix4x4 Projection(float fov, float near, float far, float petHeight,
            Vector2 center, Vector2 size)
        {
            var projection = Matrix4x4.Perspective(fov, size.x / size.y, near, far);
            projection.m00 *= petHeight / size.y;
            projection.m11 *= petHeight / size.y;
            projection.m02 = 1f - 2f * center.x / size.x;
            projection.m12 = 1f - 2f * center.y / size.y;
            return projection;
        }
    }
}
