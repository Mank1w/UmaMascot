#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace DesktopPet.Editor
{
    /// <summary>
    /// 消息时间小字的格式回归：-executeMethod DesktopPet.Editor.PetChatTimeProbe.Run。
    /// 今天 / 昨天 / 前天 / 今年 / 往年 / 旧记录各测一次，不依赖联网或游戏资源。
    /// </summary>
    public static class PetChatTimeProbe
    {
        [MenuItem("DesktopPet/Verify Chat Time Format")]
        public static void Run()
        {
            DateTime today = DateTime.Now.Date;
            Check(PetUI.FormatChatTime(Seconds(today.AddHours(12).AddMinutes(34))) == "12:34", "today");
            Check(PetUI.FormatChatTime(Seconds(today.AddDays(-1).AddHours(9).AddMinutes(5))) == "昨天 09:05", "yesterday");
            Check(PetUI.FormatChatTime(Seconds(today.AddDays(-2).AddHours(20).AddMinutes(0))) == "前天 20:00", "day before yesterday");
            DateTime withinYear = new DateTime(today.Year, 1, 5, 12, 34, 0);
            if (withinYear < today.AddDays(-2))
                Check(PetUI.FormatChatTime(Seconds(withinYear)) == "01-05 12:34", "this year");
            DateTime lastYear = new DateTime(today.Year - 1, 6, 15, 8, 0, 0);
            Check(PetUI.FormatChatTime(Seconds(lastYear)) == (today.Year - 1) + "-06-15 08:00", "last year");
            Check(PetUI.FormatChatTime(0).Length == 0, "legacy record");
            Debug.Log("CHAT_TIME_PROBE_OK");
        }

        private static long Seconds(DateTime local)
        {
            return new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Local)).ToUnixTimeSeconds();
        }

        private static void Check(bool ok, string step)
        {
            if (!ok) throw new InvalidOperationException("Chat time probe failed: " + step);
        }
    }
}
#endif
