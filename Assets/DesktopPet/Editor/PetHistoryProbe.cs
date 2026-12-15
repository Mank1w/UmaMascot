#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace DesktopPet.Editor
{
    public static class PetHistoryProbe
    {
        public static void Run()
        {
            string path = Path.GetTempFileName();
            try
            {
                var history = new PetChatHistory(path);
                for (int i = 0; i < 200; ++i)
                    Check(history.Append(i % 2 == 0, "消息" + i, i % 2 == 0 ? "" : "本轮 42"), "write");
                File.AppendAllText(path, "{\"text\":");
                const string last = "跨行\n引号\"和中文";
                Check(history.Append(true, last, ""), "append after torn line");
                for (int pass = 0; pass < 2; pass++)
                {
                    var host = new GameObject("HistoryProbe");
                    try
                    {
                        var ui = host.AddComponent<PetUI>();
                        ui.Build(new PetConfigData(), new PetChatHistory(path));
                        var canvas = host.GetComponentInChildren<Canvas>();
                        canvas.renderMode = RenderMode.WorldSpace;
                        canvas.GetComponent<RectTransform>().sizeDelta = new Vector2(1280, 800);
                        ui.SetMode(false);
                        Canvas.ForceUpdateCanvases();
                        var scroll = host.GetComponentInChildren<ScrollRect>();
                        Check(scroll.content.childCount < 50, "view pool");
                        string[] texts = scroll.content.GetComponentsInChildren<Text>().Select(t => t.text).ToArray();
                        Check(texts.Contains(last) && texts.Contains("本轮 42"), "last row and token");
                        scroll.content.anchoredPosition = Vector2.zero;
                        scroll.onValueChanged.Invoke(Vector2.up);
                        Check(scroll.content.GetComponentsInChildren<Text>().Any(t => t.text == "消息0"), "first row");
                        if (pass == 1)
                        {
                            ui.AppendMessage(false, "新回复", "本轮 50");
                            Check(scroll.content.anchoredPosition.y < 1f, "scroll anchor");
                        }
                    }
                    finally { UnityEngine.Object.DestroyImmediate(host); }
                }
                int count = 0;
                Check(!history.Load(item => ++count) && count == 202, "no replay writes");
                foreach (string field in new[] { "enabled", "auto_chat", "auto_screen" })
                    Check(PetSettingsService.MemoryToggleJson(field, false) == "{\"" + field + "\":false}", field);
                Debug.Log("HISTORY_PROBE_OK rows=" + count);
            }
            finally { File.Delete(path); }
        }

        private static void Check(bool ok, string step)
        {
            if (!ok) throw new InvalidOperationException("History probe failed: " + step);
        }
    }
}
#endif
