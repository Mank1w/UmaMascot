using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace DesktopPet
{
    // 启动修复和查看器设置共用同一表单。独立于服务端和设置页的异步重绘。
    internal static class PetGamePathPanel
    {
        public static void ShowStartup(Transform host, UmaViewerMain main, Action<string> ready)
        {
            PetRuntime.HideLegacyUI();
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            var canvas = new GameObject("GamePathSetup", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas.transform.SetParent(host, false);
            var view = canvas.GetComponent<Canvas>();
            view.renderMode = RenderMode.ScreenSpaceOverlay;
            view.sortingOrder = 200;
            var scaler = canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(720, 440);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
#if !UNITY_EDITOR
            Screen.SetResolution(720, 440, FullScreenMode.Windowed);
#endif
            Show(canvas.transform, main, path =>
            {
                UnityEngine.Object.Destroy(canvas);
                ready(path);
            });
        }

        public static void Show(Transform parent, UmaViewerMain main = null, Action<string> ready = null)
        {
            bool startup = main != null;
            var config = Config.Instance;
            var bg = PetTheme.Panel(parent, "GamePathOverlay", PetTheme.ViewerBackdrop, true);
            bg.sprite = null;
            var card = PetTheme.Panel(bg.transform, "GamePath", PetTheme.PanelBg, true).rectTransform;
            PetTheme.Place(card, Vector2.one * 0.5f, Vector2.one * 0.5f, new Vector2(500, 324), Vector2.zero);

            void Place(RectTransform rt, int x, int y, int w, int h)
            {
                PetTheme.Place(rt, Vector2.up, Vector2.up, new Vector2(w, h), new Vector2(x, -y));
            }
            Text Label(string name, string text, int size, Color color, int y, int h)
            {
                var label = PetTheme.Label(card, name, text, size, color);
                Place(label.rectTransform, 24, y, 452, h);
                PetTheme.FitLabel(label);
                return label;
            }
            void Button(string name, string text, int x, int y, int w, Color color, Action click)
            {
                var button = PetTheme.Button(card, name, text, color, PetTheme.TextMain, 16, click);
                Place(button.GetComponent<RectTransform>(), x, y, w, 38);
            }

            const string unreadable = "资源索引加载失败。请检查资源是否完整、游戏区服是否匹配。";
            Label("Title", "游戏资源路径", 23, PetTheme.TextMain, 18, 34);
            Label("Help", "选择游戏安装目录，或包含以下内容的数据目录\nmeta、master\\master.mdb 和 dat 文件夹", 15, PetTheme.TextHint, 56, 48);
            var input = PetTheme.Input(card, "MainPath", "粘贴游戏资源目录的完整路径", 15);
            Place(input.GetComponent<RectTransform>(), 24, 116, 452, 42);
            input.text = config.SavedMainPath ?? "";
            var status = Label("Status", startup
                    ? (main.GameDatabaseFailed ? unreadable : "未找到完整的游戏资源，请选择文件夹或输入路径。")
                    : "更改路径后，重启桌宠生效。",
                15, PetTheme.TextMain, 212, 44);
            void Notify(string message, bool success = false)
            {
                status.text = message;
                status.color = success ? PetTheme.Accent : new Color(1f, 0.74f, 0.56f);
            }
            input.onValueChanged.AddListener(_ => status.text = "");
            Button("Browse", "选择文件夹", 24, 168, 138, PetTheme.PanelHeader, () =>
            {
                try
                {
                    string start = Directory.Exists(input.text) ? input.text : "";
                    var picked = SFB.StandaloneFileBrowser.OpenFolderPanel("选择游戏资源目录", start, false);
                    if (picked == null || picked.Length == 0 || string.IsNullOrEmpty(picked[0])) return;
                    string root = GameResourcePath.Resolve(picked[0]);
                    input.text = root ?? picked[0];
                    if (root == null) Notify("该文件夹缺少游戏资源，请确认已在游戏内下载数据。");
                }
                catch (Exception) { Notify("无法打开文件夹选择器，请直接粘贴路径。"); }
            });
            Button("Detect", "自动查找", 174, 168, 122, PetTheme.PanelHeader, () =>
            {
                string found = GameResourcePath.Candidates(null, config.Region).FirstOrDefault();
                if (found == null) { Notify("未找到完整的游戏资源，请手动选择文件夹。"); return; }
                input.text = found;
                Notify("已找到候选目录，确认路径后请保存。", true);
            });
            Button("Back", startup ? "退出" : "返回设置", 194, 264, 116, PetTheme.InputBg, () =>
            {
                if (startup) Application.Quit();
                else UnityEngine.Object.Destroy(bg.gameObject);
            });
#if !PET_DUAL_P0
            if (startup) Button("CustomModel", "自定义 3D 模型", 24, 264, 158, PetTheme.PanelHeader, () =>
            {
                try
                {
                    string path = PetCustomModel.ChooseFile();
                    if (string.IsNullOrEmpty(path)) return;
                    ready(path);
                }
                catch (Exception) { Notify("无法选择自定义模型"); }
            });
#endif
            Button("Save", startup ? "保存并继续" : "保存路径", 322, 264, 154, PetTheme.UserBubble, () =>
            {
                string root = GameResourcePath.Resolve(input.text);
                if (root == null) { Notify("路径无效或资源不完整，请检查目录后重试。"); return; }
                input.text = root;
                if (startup)
                {
                    if (!main.TryStartWithGamePath(root)) { Notify(unreadable); return; }
                    ready(null);
                    return;
                }
                try
                {
                    config.SaveMainPath(root);
                    Notify("路径已保存，重启桌宠后生效。", true);
                }
                catch (Exception) { Notify("无法保存 Config.json，请检查文件内容和写入权限。"); }
            });
        }
    }
}
