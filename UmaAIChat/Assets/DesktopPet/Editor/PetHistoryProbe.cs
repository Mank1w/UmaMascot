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
                // 前四种各取一种日期关系；期望文字独立于 PetUI.FormatChatTime 手写。
                var today = DateTime.Now.Date;
                for (int i = 0; i < 200; ++i)
                    Check(history.Append(i % 2 == 0, "消息" + i, i % 2 == 0 ? "" : "本轮 42", Time(i, today)), "write");
                // 旧版本写下的记录没有 time 字段，界面不显示时间。
                File.AppendAllText(path, "{\"fromUser\":true,\"text\":\"旧记录\",\"tokenLabel\":\"\",\"version\":1}\n");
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
                        Check(texts.Contains(last) && texts.Contains(Meta(199, today)), "last row and token with time");
                        Check(!texts.Contains("本轮 42"), "token no longer shown without time");
                        // 旧记录（无 time）没有小字行；它位于列表末尾附近，底部可见。
                        var legacy = scroll.content.Cast<Transform>()
                            .First(t => t.name == "Row" && t.Find("Bubble/Text").GetComponent<Text>().text == "旧记录");
                        Check(!legacy.Find("Tokens").gameObject.activeSelf, "legacy row hides time");
                        // 每条可见消息的小字行：用户句只有时间，回复句为「时间 · 本轮 token」。
                        foreach (Transform row in scroll.content.Cast<Transform>().Where(t => t.name == "Row"))
                        {
                            string label = row.Find("Bubble/Text").GetComponent<Text>().text;
                            var meta = row.Find("Tokens").GetComponent<Text>();
                            int index;
                            if (label == last || !label.StartsWith("消息") ||
                                !int.TryParse(label.Substring(2), out index)) continue;
                            string want = Meta(index, today);
                            Check(meta.gameObject.activeSelf && meta.text == want,
                                $"meta '{label}' got '{meta.text}' want '{want}'");
                        }
                        scroll.content.anchoredPosition = Vector2.zero;
                        scroll.onValueChanged.Invoke(Vector2.up);
                        Check(scroll.content.GetComponentsInChildren<Text>().Any(t => t.text == "消息0"), "first row");
                        // 列表顶部的消息带时间小字。
                        Check(scroll.content.GetComponentsInChildren<Text>().Any(t => t.text == Meta(0, today)), "first row meta time");
                        if (pass == 1)
                        {
                            ui.AppendMessage(false, "新回复", "本轮 50");
                            Check(scroll.content.anchoredPosition.y < 1f, "scroll anchor");
                        }
                    }
                    finally { UnityEngine.Object.DestroyImmediate(host); }
                }
                int count = 0;
                Check(!history.Load(item => ++count) && count == 203, "no replay writes");
                foreach (string field in new[] { "enabled", "auto_chat", "auto_screen" })
                    Check(PetSettingsService.MemoryToggleJson(field, false) == "{\"" + field + "\":false}", field);
                Debug.Log("HISTORY_PROBE_OK rows=" + count);
            }
            finally { File.Delete(path); }
        }

        private static long Time(int i, DateTime today)
        {
            DateTime t = i % 5 == 0 ? today.AddHours(12.5)
                : i % 5 == 1 ? today.AddDays(-1).AddHours(9.5)
                : i % 5 == 2 ? today.AddDays(-2).AddHours(20)
                : i % 5 == 3 ? new DateTime(today.Year, 1, 5, 12, 34, 0)
                : new DateTime(today.Year - 1, 6, 15, 8, 0, 0);
            return new DateTimeOffset(DateTime.SpecifyKind(t, DateTimeKind.Local)).ToUnixTimeSeconds();
        }

        private static string Meta(int i, DateTime today)
        {
            DateTime t = i % 5 == 0 ? today.AddHours(12.5)
                : i % 5 == 1 ? today.AddDays(-1).AddHours(9.5)
                : i % 5 == 2 ? today.AddDays(-2).AddHours(20)
                : i % 5 == 3 ? new DateTime(today.Year, 1, 5, 12, 34, 0)
                : new DateTime(today.Year - 1, 6, 15, 8, 0, 0);
            string hm = t.ToString("HH:mm");
            string date = i % 5 == 0 ? "" : i % 5 == 1 ? "昨天 " : i % 5 == 2 ? "前天 "
                : i % 5 == 3 ? t.ToString("MM-dd") + " " : t.ToString("yyyy-MM-dd") + " ";
            return date + hm + (i % 2 == 1 ? " · 本轮 42" : "");
        }

        private static void Check(bool ok, string step)
        {
            if (!ok) throw new InvalidOperationException("History probe failed: " + step);
        }
    }
}
#endif
