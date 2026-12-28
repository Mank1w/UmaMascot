using System;
using System.Collections;
using UnityEngine;

namespace DesktopPet
{
    [Serializable]
    public class ChatReply
    {
        public string Message;
        public string Emotion;
        public string Translate;
        public string Action;
        public string Face;
        public string ActionAsset;
        public string ActionMiniAsset;
        public string FaceAsset;
        public string FaceMiniAsset;

        /// <summary>本轮消耗 token（主对话 + 情绪回退 + 翻译），由服务端 usage 汇总。</summary>
        public int Tokens;
        public int PromptTokens;
        public int CompletionTokens;
        /// <summary>服务端进程启动以来累计消耗 token，用于「累计 443K / 1.3M」这类展示。</summary>
        public int SessionTokens;

        /// <summary>结构化错误码：PERSONA_TOO_LONG / INPUT_TOO_LONG / CONTEXT_LIMIT /
        /// UPSTREAM_FAILED / EMPTY_REPLY / CANCELLED。非空表示该轮没有有效回复。</summary>
        public string Code;
        public string Error;

        public string DisplayText
        {
            get { return string.IsNullOrEmpty(Translate) ? (Message ?? string.Empty) : Translate; }
        }
    }

    /// <summary>
    /// 对话服务接口。界面只依赖此接口，后续替换为真实 HTTP 实现时无需改动任何 UI 代码。
    /// </summary>
    public interface IChatService
    {
        void Send(MonoBehaviour host, string message, Action<ChatReply> onReply);
    }

    /// <summary>
    /// 当前注册的本地桩：延迟一小段时间后返回一条界面演示文案，不发起任何网络请求。
    /// </summary>
    public class StubChatService : IChatService
    {
        private readonly string[] _replies;

        public StubChatService(string[] replies)
        {
            _replies = replies != null && replies.Length > 0
                ? replies
                : new[] { "（界面演示）收到啦。" };
        }

        public void Send(MonoBehaviour host, string message, Action<ChatReply> onReply)
        {
            if (host == null) return;
            host.StartCoroutine(Routine(onReply));
        }

        private IEnumerator Routine(Action<ChatReply> onReply)
        {
            yield return new WaitForSeconds(0.6f + UnityEngine.Random.value * 0.5f);
            var text = _replies[UnityEngine.Random.Range(0, _replies.Length)];
            if (onReply != null)
            {
                onReply(new ChatReply
                {
                    Message = text,
                    Emotion = "一般对话",
                    Translate = string.Empty
                });
            }
        }
    }

    /// <summary>
    /// 远程对话实现。契约：POST {Endpoint}（application/x-www-form-urlencoded）
    ///   prompt / emotion(动作名 CSV，仅情绪回退时使用) / language(0 不翻译、1 中文、2 英文)
    ///   / chara(当前素材包角色名，用于自定义设定留空时取名)
    /// 响应 JSON：{"Message":"...","Emotion":"...","Translate":"...","Action":"...","Face":"...",
    ///            "ActionAsset":"...","ActionMiniAsset":"...","FaceAsset":"...","FaceMiniAsset":"...",
    ///            "Tokens":123,"PromptTokens":100,"CompletionTokens":23,"SessionTokens":4567,
    ///            "Code":"","Error":""}
    /// 展示取 Translate 非空优先，否则取 Message。Code 非空为结构化错误（不播放动作、无 token 标签）。
    /// </summary>
    public class RemoteChatService : IChatService
    {
        public readonly string Endpoint;
        private readonly float _timeout;
        private readonly string _emotionCsv;
        private readonly Func<string> _charaName;

        public RemoteChatService(string endpoint, float timeout, string emotionCsv, Func<string> charaName)
        {
            Endpoint = endpoint;
            _timeout = Mathf.Max(5f, timeout);
            _emotionCsv = string.IsNullOrEmpty(emotionCsv) ? "思考,打招呼,一般对话,鼓励" : emotionCsv;
            _charaName = charaName;
        }

        public void Send(MonoBehaviour host, string message, Action<ChatReply> onReply)
        {
            if (host == null) return;
            host.StartCoroutine(Routine(message, onReply));
        }

        private IEnumerator Routine(string message, Action<ChatReply> onReply)
        {
            // 走 PetLocalHttp（HttpWebRequest + Proxy=null）：系统代理开启时
            // UnityWebRequest 到本地服务端的请求会被代理转发成 502，对话直接失效。
            string form = PetLocalHttp.EncodeForm(
                "prompt", message,
                "emotion", _emotionCsv,
                "language", "0",
                "chara", _charaName != null ? (_charaName() ?? string.Empty) : string.Empty);
            string body = null;
            string error = null;
            yield return PetLocalHttp.PostForm(Endpoint, form, Mathf.CeilToInt(_timeout),
                b => body = b, e => error = e);
            if (body != null)
            {
                var reply = JsonUtility.FromJson<ChatReply>(body);
                if (reply == null) reply = new ChatReply();
                // 结构化错误：用服务端给出的安全中文提示作为唯一一条消息，
                // 不播放动作 / 无 token 标签（由 PetRuntime 依据 Code 判断）。
                if (!string.IsNullOrEmpty(reply.Code))
                {
                    reply.Message = string.IsNullOrEmpty(reply.Error)
                        ? "（本轮回复失败）" : reply.Error;
                    reply.Translate = string.Empty;
                    reply.Tokens = 0;
                }
                else if (string.IsNullOrEmpty(reply.DisplayText))
                {
                    reply.Code = "EMPTY_REPLY";
                    reply.Message = "（服务端返回空回复）";
                }
                if (onReply != null) onReply(reply);
                yield break;
            }
            PetLog.Write("Chat failed: " + (error ?? "empty response"));
            var text = "（无法连接服务端：" + Endpoint + "）请检查服务端是否已启动。";
            if (onReply != null) onReply(new ChatReply { Code = "TRANSPORT_ERROR", Message = text, Emotion = "默认", Translate = "" });
        }
    }
}
