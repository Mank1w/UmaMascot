using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace DesktopPet
{
    [Serializable]
    public class LlmClientConfig
    {
        public string api_url;
        public string api_key;
        public string model;
        public string proxy;
    }

    /// <summary>同时兼容 /v1/config 的 perception 段与 /v1/perception/status 的附加字段。</summary>
    [Serializable]
    public class PerceptionView
    {
        public bool enabled;
        public bool use_uia;
        public bool use_ocr;
        public int sample_interval;
        public int cooldown_seconds;
        public int daily_limit;
        public int stable_count;
        public int proactive_ttl;
        public string[] blacklist;
        public string last_reason;
        public string last_process;
        public int daily_count;
        public bool pending;
    }

    [Serializable]
    public class ServerConfigData
    {
        public int port;
        public LlmClientConfig chat;
        public LlmClientConfig emotion;
        public LlmClientConfig translate;
        public PerceptionView perception;
    }

    [Serializable]
    public class LlmPayload
    {
        public LlmClientConfig shared;
        public LlmClientConfig chat;
        public LlmClientConfig emotion;
        public LlmClientConfig translate;
    }

    [Serializable]
    public class PersonaView
    {
        public string name;
        public string user_title;
        public string text;
        public string memory;
        public string default_text;
        public string resolved_name;
    }

    [Serializable]
    public class PerformanceItem
    {
        public string id;
        public string name;
        public string kind;
        public string desc;
        public string asset;
        public string mini_asset;
        public bool enabled;
        public bool custom;
        public bool in_settings;
    }

    [Serializable]
    public class PerformanceCounts { public int action; public int face; }

    [Serializable]
    public class PerformanceView
    {
        public PerformanceItem[] items;
        public string[] selected;
        public string[] disabled;
        public PerformanceCounts enabled_count;
        public int limit;
        public bool emotion_fallback;
    }

    [Serializable]
    public class PerformanceLibraryView
    {
        public PerformanceItem[] items;
        public int total;
        public int page;
        public int pages;
        public int size;
        public string kind;
        public string q;
    }

    [Serializable]
    public class PerformanceAddPayload { public string add; }
    [Serializable]
    public class PerformanceRemovePayload { public string remove; }

    [Serializable]
    public class PersonaPayload
    {
        public string name;
        public string user_title;
        public string text;
        public string memory;
    }

    [Serializable]
    public class PersonaResetPayload { public bool reset = true; }
    [Serializable]
    public class CharaPayload { public string chara; }
    [Serializable]
    public class PerformanceTogglePayload { public string id; public bool enabled; }

    [Serializable]
    public class BlacklistPayload { public string[] blacklist; }
    [Serializable]
    public class TogglePayload { public bool enabled; }
    [Serializable]
    public class IntervalPayload { public int sample_interval; }

    /// <summary>设置子页面与右键菜单共用的 HTTP 封装；全部为协程，不阻塞主线程。</summary>
    public static class PetSettingsService
    {
        public static string ServiceBase(string chatEndpoint)
        {
            if (string.IsNullOrEmpty(chatEndpoint)) return "http://127.0.0.1:32679";
            int i = chatEndpoint.IndexOf("/v1/", StringComparison.Ordinal);
            return i >= 0 ? chatEndpoint.Substring(0, i) : chatEndpoint.TrimEnd('/');
        }

        public static IEnumerator Get(string url, Action<string> ok, Action<string> fail)
        {
            using (var req = UnityWebRequest.Get(url))
            {
                req.timeout = 8;
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    if (ok != null) ok(req.downloadHandler.text);
                }
                else
                {
                    PetLog.Write("Settings GET failed: " + url + " " + req.error);
                    if (fail != null) fail(req.error);
                }
            }
        }

        public static IEnumerator PostJson(string url, string body, Action<string> ok, Action<string> fail)
        {
            using (var req = new UnityWebRequest(url, "POST"))
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body ?? "{}"));
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                req.timeout = 12;
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    if (ok != null) ok(req.downloadHandler.text);
                }
                else
                {
                    PetLog.Write("Settings POST failed: " + url + " " + req.error);
                    if (fail != null) fail(req.error);
                }
            }
        }
    }
}
