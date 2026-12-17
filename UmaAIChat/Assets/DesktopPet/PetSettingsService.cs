using System;
using System.Collections;
using UnityEngine;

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

    /// <summary>GET /v1/config/llm/models：当前端点 + Key 支持的 OpenAI 兼容模型。</summary>
    [Serializable]
    public class LlmModelsView
    {
        public bool ok;
        public string reason;
        public string[] models;
        public int count;
    }

    [Serializable]
    public class PersonaView
    {
        public string name;
        public string user_title;
        public string text;
        public string default_text;
        public string resolved_name;
    }

    // ---------------------------------------------------------------- 记忆系统（§7.2）
    [Serializable]
    public class MemoryItem
    {
        public string id;
        public string scope;
        public string source;
        public string text;
        public long created_at;
        public long updated_at;
        public long expires_at;
    }

    [Serializable]
    public class MemorySettings
    {
        public bool enabled;
        public bool auto_chat;
        public bool auto_screen;
        public string warning;
    }

    /// <summary>GET /v1/memory 完整响应；业务错误（ok=false）时 code/message 有值。</summary>
    [Serializable]
    public class MemoryView
    {
        public bool ok;
        public string code;
        public string message;
        public string chara;
        public MemorySettings settings;
        public bool perception_enabled;
        public int count;
        public int limit;
        public MemoryItem[] items;
    }

    [Serializable]
    public class MemoryAddPayload
    {
        public string scope;
        public string text;
        public int ttl_days;
    }

    [Serializable]
    public class MemoryDeletePayload { public string id; }

    [Serializable]
    public class ChatExtractionPayload { public bool auto_chat; }
    [Serializable]
    public class ScreenExtractionPayload { public bool auto_screen; }

    [Serializable]
    public class MemoryAck
    {
        public bool ok;
        public string result;
        public string code;
        public string message;
        public MemoryItem item;
        public bool deleted;
        public MemorySettings settings;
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

    /// <summary>设置子页面与右键菜单共用的 HTTP 封装；全部为协程，不阻塞主线程。
    /// 内部统一走 PetLocalHttp（HttpWebRequest + Proxy=null），不受系统代理影响。</summary>
    public static class PetSettingsService
    {
        // JsonUtility 会把 DTO 中未赋值的 bool 也写为 false，必须只声明当前字段。
        public static string MemoryToggleJson(string field, bool value)
        {
            switch (field)
            {
                case "enabled": return JsonUtility.ToJson(new TogglePayload { enabled = value });
                case "auto_chat": return JsonUtility.ToJson(new ChatExtractionPayload { auto_chat = value });
                case "auto_screen": return JsonUtility.ToJson(new ScreenExtractionPayload { auto_screen = value });
                default: throw new ArgumentOutOfRangeException(nameof(field));
            }
        }

        public static string ServiceBase(string chatEndpoint)
        {
            if (string.IsNullOrEmpty(chatEndpoint)) return "http://127.0.0.1:32679";
            int i = chatEndpoint.IndexOf("/v1/", StringComparison.Ordinal);
            return i >= 0 ? chatEndpoint.Substring(0, i) : chatEndpoint.TrimEnd('/');
        }

        public static IEnumerator Get(string url, Action<string> ok, Action<string> fail)
        {
            yield return PetLocalHttp.Get(url, 8, ok, error =>
            {
                PetLog.Write("Settings GET failed: " + url + " " + error);
                if (fail != null) fail(error);
            });
        }

        public static IEnumerator PostJson(string url, string body, Action<string> ok, Action<string> fail)
        {
            yield return PetLocalHttp.PostJson(url, body, 12, ok, error =>
            {
                PetLog.Write("Settings POST failed: " + url + " " + error);
                if (fail != null) fail(error);
            });
        }
    }
}
