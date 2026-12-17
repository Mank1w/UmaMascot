#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DesktopPet.Editor
{
    /// <summary>
    /// 只读诊断：在编辑器内重建设置页并灌入长人设文本，
    /// 按 StandaloneInputModule 的真实派发路径模拟滚轮 / 拖拽事件，
    /// 验证人设输入框内部滚动是否生效（内容高度、标签完整性、内外层滚动隔离与转发）。
    /// 运行：菜单 DesktopPet/Probe Persona Scroll，或
    /// Unity.exe -batchmode -quit -projectPath ... -executeMethod DesktopPet.Editor.PetUiScrollProbe.Run
    /// </summary>
    public static class PetUiScrollProbe
    {
        private static readonly StringBuilder Log = new StringBuilder();
        private static readonly List<string> Failures = new List<string>();
        private static float _longHeight;

        [MenuItem("DesktopPet/Probe Persona Scroll")]
        public static void Run()
        {
            try
            {
                RunInternal();
            }
            catch (Exception e)
            {
                Say("EXCEPTION: " + e);
                Fail("异常：" + e.Message);
            }
            finally
            {
                WriteLog();
            }
        }

        // ---------------------------------------------------------------- 搭建

        private static void RunInternal()
        {
            foreach (var es in UnityEngine.Object.FindObjectsByType<EventSystem>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                UnityEngine.Object.DestroyImmediate(es.gameObject);

            var esGo = new GameObject("ProbeEventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            var host = new GameObject("ProbeHost");
            try
            {
                var ui = host.AddComponent<PetUI>();
                ui.Build(new PetConfigData());
                ForceWorldSpaceCanvas(ui);

                var flags = BindingFlags.NonPublic | BindingFlags.Instance;
                var t = typeof(PetUI);
                t.GetField("_personaView", flags).SetValue(ui, new PersonaView
                {
                    name = "测试娘",
                    user_title = "训练员",
                    text = LongText(),
                    default_text = LongText()
                });
                t.GetMethod("BuildSettingsContent", flags).Invoke(ui, null);
                var panel = (RectTransform)t.GetField("_settingsPanel", flags).GetValue(ui);
                panel.gameObject.SetActive(true);

                Pump();
                VerifyLongText(ui, panel);

                // 换成短文本，验证不溢出时滚轮整体转发外层
                var input = FindInput(panel);
                input.text = "短文本";
                Pump();
                VerifyShortText(ui, panel, input);

                // 模拟全屏（scaleFactor=2）：验证测高不受画布缩放影响（窗口 1280 宽=1，全屏 2560 宽=2）
                VerifyFullscreenScale(ui, panel, input);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(esGo);
            }
        }

        /// <summary>
        /// 批处理模式下 Screen 尺寸不可靠，把 PetUI 的画布切到世界空间并固定 1280×800、
        /// scale=1：此时 GraphicRaycaster 的 null 相机路径满足「世界坐标 == 屏幕坐标」，
        /// 与 ScreenSpaceOverlay 的事件派发语义一致。
        /// </summary>
        private static void ForceWorldSpaceCanvas(PetUI ui)
        {
            var canvas = ui.GetComponentInChildren<Canvas>(true);
            canvas.renderMode = RenderMode.WorldSpace;
            var rt = canvas.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(1280f, 800f);
            rt.position = new Vector3(640f, 400f, 0f);
            rt.localScale = Vector3.one;
            var scaler = canvas.GetComponent<CanvasScaler>();
            if (scaler != null) scaler.scaleFactor = 1f;
        }

        /// <summary>模拟若干帧：强制画布刷新 + 手动驱动 PetTextScrollArea.LateUpdate。</summary>
        private static void Pump()
        {
            for (int i = 0; i < 3; i++)
            {
                Canvas.ForceUpdateCanvases();
                var late = typeof(PetTextScrollArea).GetMethod("LateUpdate",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                foreach (var area in UnityEngine.Object.FindObjectsByType<PetTextScrollArea>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    late.Invoke(area, null);
                Canvas.ForceUpdateCanvases();
            }
        }

        private static string LongText()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < 40; i++)
                sb.Append("第").Append(i + 1).Append("行：这是一段用来测试人设输入框内部滚动的较长文本，覆盖换行与多屏内容；\n");
            return sb.ToString();
        }

        // ---------------------------------------------------------------- 长文本场景

        private static void VerifyLongText(PetUI ui, RectTransform panel)
        {
            var input = FindInput(panel);
            var label = input.textComponent;
            var inner = input.GetComponentInParent<ScrollRect>(true);
            var content = inner != null ? inner.content : null;
            var outer = GetField<ScrollRect>(ui, "_settingsScroll");
            var track = inner != null ? inner.transform.Find("Scrollbar") : null;

            Say("== 长文本 ==");
            Say("InputField 类型: " + input.GetType().Name);
            Say("输入框全文长度: " + input.text.Length);
            Say("标签显示长度: " + (label != null ? label.text.Length : -1));
            Say("标签 preferredHeight: " + (label != null ? label.preferredHeight : -1f));
            if (content != null)
                Say("内层 content 高度: " + content.sizeDelta.y + "（viewport 300）");
            if (track != null)
                Say("滚动条轨道激活: " + track.gameObject.activeSelf);

            if (content == null || outer == null || label == null || inner == null)
            {
                Fail("结构缺失，无法继续验证");
                return;
            }

            Check(content.sizeDelta.y > 300f * 2f, "内容高度应随长文本增长（>600），实际 " + content.sizeDelta.y);
            _longHeight = content.sizeDelta.y;
            Check(label.text.Length == input.text.Length,
                "标签应包含全文（" + input.text.Length + "），实际 " + label.text.Length);
            Check(track.gameObject.activeSelf, "内容溢出时滚动条应显示");

            Vector2 hitPoint;
            GameObject hit;
            if (!PointOver(input.GetComponent<RectTransform>(), out hitPoint, out hit))
            {
                Fail("无法在输入框上取到有效射线点");
                return;
            }
            Say("射线命中: " + hit.name + "，点: " + hitPoint);

            // 1) 滚轮向下：内层应滚动，外层不动
            float innerBefore = content.anchoredPosition.y;
            float outerBefore = outer.content.anchoredPosition.y;
            Wheel(hit, hitPoint, new Vector2(0f, -3f));
            float innerDelta = content.anchoredPosition.y - innerBefore;
            float outerDelta = outer.content.anchoredPosition.y - outerBefore;
            Say("滚轮向下3格: 内层位移 " + innerDelta + "，外层位移 " + outerDelta);
            Check(Mathf.Abs(innerDelta) > 100f, "滚轮应驱动内层滚动（>100），实际 " + innerDelta);
            Check(Mathf.Abs(outerDelta) < 0.5f, "内层可滚时外层不应滚动，实际 " + outerDelta);

            // 2) 滚到到底部后再向下：外层应接管
            content.anchoredPosition = new Vector2(content.anchoredPosition.x,
                Mathf.Max(0f, content.sizeDelta.y - 300f));
            Canvas.ForceUpdateCanvases();
            outerBefore = outer.content.anchoredPosition.y;
            float innerBottom = content.anchoredPosition.y;
            Wheel(hit, hitPoint, new Vector2(0f, -3f));
            outerDelta = outer.content.anchoredPosition.y - outerBefore;
            innerDelta = content.anchoredPosition.y - innerBottom;
            Say("底部再向下滚: 内层位移 " + innerDelta + "，外层位移 " + outerDelta);
            Check(Mathf.Abs(outerDelta) > 10f, "内层到底后滚轮应转发外层，实际 " + outerDelta);

            // 3) 底部向上滚：内层应回升
            innerBottom = content.anchoredPosition.y;
            Wheel(hit, hitPoint, new Vector2(0f, 3f));
            innerDelta = content.anchoredPosition.y - innerBottom;
            Say("底部向上滚3格: 内层位移 " + innerDelta);
            Check(innerDelta < -100f, "向上滚应使内层回升（<-100），实际 " + innerDelta);

            // 4) 拖拽：按事件系统真实路由执行 begin/drag/end
            var dragGo = ExecuteEvents.GetEventHandler<IDragHandler>(hit);
            Say("拖拽路由目标: " + (dragGo != null ? FullPath(dragGo.transform) : "null"));
            float dragBefore = content.anchoredPosition.y;
            Drag(dragGo, hitPoint, new Vector2(0f, -80f));
            float dragDelta = content.anchoredPosition.y - dragBefore;
            Say("向下拖动80px: 内层位移 " + dragDelta);
            Check(Mathf.Abs(dragDelta) > 40f, "拖拽文本区应能滚动内层（|位移|>40），实际 " + dragDelta);
        }

        // ---------------------------------------------------------------- 短文本场景

        private static void VerifyShortText(PetUI ui, RectTransform panel, InputField input)
        {
            var inner = input.GetComponentInParent<ScrollRect>(true);
            var content = inner != null ? inner.content : null;
            var outer = GetField<ScrollRect>(ui, "_settingsScroll");
            var track = inner != null ? inner.transform.Find("Scrollbar") : null;

            Say("== 短文本 ==");
            if (content != null) Say("内层 content 高度: " + content.sizeDelta.y + "（viewport 300）");
            if (track != null) Say("滚动条轨道激活: " + track.gameObject.activeSelf);
            if (content != null)
                Check(Mathf.Abs(content.sizeDelta.y - 300f) < 1f,
                    "短文本时内容高度应保持 300，实际 " + content.sizeDelta.y);
            if (track != null)
                Check(!track.gameObject.activeSelf, "短文本时滚动条应隐藏");

            Vector2 hitPoint;
            GameObject hit;
            if (!PointOver(input.GetComponent<RectTransform>(), out hitPoint, out hit) || inner == null || outer == null)
            {
                Fail("短文本场景结构缺失");
                return;
            }

            float innerBefore = content.anchoredPosition.y;
            float outerBefore = outer.content.anchoredPosition.y;
            Wheel(hit, hitPoint, new Vector2(0f, -3f));
            Say("短文本滚轮向下3格: 内层位移 " + (content.anchoredPosition.y - innerBefore)
                + "，外层位移 " + (outer.content.anchoredPosition.y - outerBefore));
            Check(Mathf.Abs(content.anchoredPosition.y - innerBefore) < 0.5f, "短文本时内层不应滚动");
            Check(outer.content.anchoredPosition.y - outerBefore > 10f, "短文本时滚轮应转发外层");
        }

        // ---------------------------------------------------------------- 全屏缩放场景

        /// <summary>
        /// 模拟全屏：真实应用为 ScreenSpaceOverlay + ConstantPixelSize，ApplyScale 令
        /// scaleFactor = 屏宽/1280（本机全屏 2560 → 2）。动态字体下 Text.pixelsPerUnit
        /// == canvas.scaleFactor，TextGenerator 输出处于缩放后空间——若测高不除以
        /// pixelsPerUnit，全屏下内容高度会翻倍（输入框下方大量空白）。
        /// </summary>
        private static void VerifyFullscreenScale(PetUI ui, RectTransform panel, InputField input)
        {
            input.text = LongText();
            var canvas = input.GetComponentInParent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.scaleFactor = 2f;
            var scaler = canvas.GetComponent<CanvasScaler>();
            if (scaler != null) scaler.scaleFactor = 2f;

            Say("== 全屏缩放（scaleFactor=2）==");
            Pump();

            var label = input.textComponent;
            var inner = input.GetComponentInParent<ScrollRect>(true);
            var content = inner != null ? inner.content : null;
            var track = inner != null ? inner.transform.Find("Scrollbar") : null;

            Say("canvas.scaleFactor: " + canvas.scaleFactor);
            Say("label.pixelsPerUnit: " + (label != null ? label.pixelsPerUnit : -1f));
            if (content != null)
                Say("内层 content 高度: " + content.sizeDelta.y + "（缩放前 " + _longHeight + "）");

            float ppu = label != null ? label.pixelsPerUnit : 0f;
            if (Mathf.Abs(ppu - 2f) > 0.05f)
            {
                Fail("全屏模拟未生效：pixelsPerUnit 应为 2，实际 " + ppu);
                return;
            }

            // 对照：不除 ppu 的旧算法在全屏下会得到约 2 倍高度（空白来源）
            float width = content != null ? ((RectTransform)content.parent).rect.width : 480f;
            var legacyGen = new TextGenerator();
            var settings = label.GetGenerationSettings(new Vector2(Mathf.Max(10f, width - 14f - 28f), 10000f));
            float legacy = legacyGen.GetPreferredHeight(input.text, settings);
            Say("旧算法（不除 ppu）测高: " + legacy + "，应为真实高度的约 2 倍");

            if (content != null)
            {
                float tol = Mathf.Max(3f, _longHeight * 0.03f);
                Check(Mathf.Abs(content.sizeDelta.y - _longHeight) <= tol,
                    "全屏下内容高度应与窗口模式一致（±" + tol.ToString("F1") + "），实际 "
                    + content.sizeDelta.y + " vs " + _longHeight);
            }
            if (track != null)
                Check(track.gameObject.activeSelf, "全屏下内容溢出时滚动条应显示");
            if (label != null)
                Check(label.text.Length == input.text.Length,
                    "全屏下标签应包含全文（" + input.text.Length + "），实际 "
                    + (label != null ? label.text.Length : -1));
        }

        // ---------------------------------------------------------------- 事件模拟（与 StandaloneInputModule 同路）

        private static void Wheel(GameObject raycastHit, Vector2 screenPoint, Vector2 scrollDelta)
        {
            var canvas = raycastHit.GetComponentInParent<Canvas>();
            var raycaster = canvas.GetComponent<GraphicRaycaster>();
            var es = UnityEngine.Object.FindFirstObjectByType<EventSystem>();
            var ped = new PointerEventData(es)
            {
                position = screenPoint,
                scrollDelta = scrollDelta
            };
            var results = new List<RaycastResult>();
            try { raycaster.Raycast(ped, results); } catch (Exception) { }
            // StandaloneInputModule.ProcessMouseScrollWheelEvent 的真实路径：
            // GetEventHandler<IScrollHandler> 自命中对象向上找，再 ExecuteHierarchy。
            // 批处理下射线不可用时以调用方传入的命中对象（输入框底图）为准。
            var hitGo = results.Count > 0 ? results[0].gameObject : raycastHit;
            ped.pointerCurrentRaycast = new RaycastResult { gameObject = hitGo };
            var scrollHandler = ExecuteEvents.GetEventHandler<IScrollHandler>(hitGo);
            ExecuteEvents.ExecuteHierarchy(scrollHandler, ped, ExecuteEvents.scrollHandler);
        }

        private static void Drag(GameObject dragGo, Vector2 pressPoint, Vector2 delta)
        {
            var es = UnityEngine.Object.FindFirstObjectByType<EventSystem>();
            var ped = new PointerEventData(es)
            {
                position = pressPoint,
                pressPosition = pressPoint,
                button = PointerEventData.InputButton.Left,
                pointerId = -1
            };
            ped.pointerCurrentRaycast = new RaycastResult { gameObject = dragGo };
            ExecuteEvents.Execute(dragGo, ped, ExecuteEvents.beginDragHandler);
            ped.position = pressPoint + delta;
            ExecuteEvents.Execute(dragGo, ped, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(dragGo, ped, ExecuteEvents.endDragHandler);
        }

        /// <summary>
        /// 取输入框中心的射线命中点（世界空间画布下世界坐标 == 屏幕坐标）。
        /// 批处理模式无渲染帧、GraphicRegistry 可能未注册，射线拿不到结果时
        /// 退化为「合成命中」：输入框区域内最顶层可射线对象就是输入框自身底图。
        /// </summary>
        private static bool PointOver(RectTransform target, out Vector2 point, out GameObject hit)
        {
            var corners = new Vector3[4];
            target.GetWorldCorners(corners);
            point = (Vector2)(corners[0] + corners[2]) * 0.5f;
            var canvas = target.GetComponentInParent<Canvas>();
            var raycaster = canvas.GetComponent<GraphicRaycaster>();
            var es = UnityEngine.Object.FindFirstObjectByType<EventSystem>();
            var ped = new PointerEventData(es) { position = point };
            var results = new List<RaycastResult>();
            try { raycaster.Raycast(ped, results); } catch (Exception e) { Say("[diag] Raycast 异常: " + e.Message); }
            if (results.Count > 0)
            {
                Say("[diag] Screen=" + Screen.width + "x" + Screen.height + " 射线命中 " + results.Count + " 个，顶层: "
                    + results[0].gameObject.name);
                hit = results[0].gameObject;
            }
            else
            {
                Say("[diag] Screen=" + Screen.width + "x" + Screen.height + " 射线无结果，退化合成命中: " + target.name);
                hit = target.gameObject;
            }
            return true;
        }

        // ---------------------------------------------------------------- 工具

        private static InputField FindInput(RectTransform panel)
        {
            return panel.GetComponentsInChildren<InputField>(true).First(f => f.name == "p_text");
        }

        private static T GetField<T>(PetUI ui, string name)
        {
            var f = typeof(PetUI).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
            return f != null ? (T)f.GetValue(ui) : default(T);
        }

        private static string FullPath(Transform t)
        {
            var sb = new StringBuilder(t.name);
            while (t.parent != null) { t = t.parent; sb.Insert(0, t.name + "/"); }
            return sb.ToString();
        }

        private static void Check(bool ok, string what)
        {
            Say((ok ? "  [OK] " : "  [NG] ") + what);
            if (!ok) Failures.Add(what);
        }

        private static void Fail(string reason)
        {
            Failures.Add(reason);
            Say("  [NG] " + reason);
        }

        private static void Say(string msg)
        {
            Log.AppendLine(msg);
            Debug.Log("[ScrollProbe] " + msg);
        }

        private static void WriteLog()
        {
            Say("");
            Say(Failures.Count == 0 ? "RESULT: PASS" : "RESULT: FAIL (" + Failures.Count + " 项未通过)");
            var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..",
                "UmaViewer_docs", "verification", "persona_scroll_check.log"));
            try
            {
                System.IO.File.WriteAllText(path, Log.ToString(), new UTF8Encoding(false));
                Debug.Log("[ScrollProbe] 日志已写入 " + path);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ScrollProbe] 日志写入失败: " + e.Message);
            }
        }
    }
}
#endif
