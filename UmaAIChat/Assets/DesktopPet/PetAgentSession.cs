#if PET_DUAL_P0 || UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace DesktopPet
{
    // 一个对象只拥有一个档案。恢复时换实例，保留档案路径和聊天界面。
    internal sealed class PetAgentSession
    {
        [Serializable] internal class Identity { public string agent_id, instance_id; }
        [Serializable] private class Join : Identity { public int chara_id, owner_pid; public bool primary; }
        [Serializable] private class Chat : Identity { public string request_id, prompt; }
        [Serializable] private class Reply : ChatReply { public string agent_id, instance_id, request_id; }
        [Serializable] internal class Add : Identity { public string scope, text; }
        [Serializable] internal class Delete : Identity { public string scope, id; }
        [Serializable] internal class Persona : Identity { public string name, user_title, text; }
        [Serializable] internal class Item { public string id, text, scope, source; }
        [Serializable] internal class State
        {
            public bool ok, enabled, auto_chat;
            public int private_count, shared_count, limit;
            public string message, default_text;
            public Item[] items;
            public Persona persona;
        }

        private readonly MonoBehaviour _host;
        private readonly bool _primary;
        private readonly string _url;
        private readonly string _id;
        private string _instance;
        private bool _connecting;
        private int _leaving;
        public readonly PetDualActor Actor;
        public readonly PetUI UI;
        public readonly PetChatHistory History;
        public readonly string Name;
        public int Unread;
        public bool Ready { get; private set; }
        public string Status { get; private set; }
        public bool Active => _instance != null;

        public PetAgentSession(MonoBehaviour host, PetDualActor actor, int slot, string folder, string url)
        {
            _host = host;
            _url = url;
            Actor = actor;
            _primary = slot == 0;
            Name = (_primary ? "A  " : "B  ") + actor.Info.DisplayName;
            Directory.CreateDirectory(folder);
            string key = Path.Combine(folder, slot + "-" + actor.Info.Id + ".id");
            if (!File.Exists(key)) File.WriteAllText(key, NewId());
            _id = Guid.ParseExact(File.ReadAllText(key).Trim(), "N").ToString("N");
            History = new PetChatHistory(Path.Combine(folder, _id + ".jsonl"));
            var owner = new GameObject("Profile " + slot);
            owner.transform.SetParent(host.transform, false);
            UI = owner.AddComponent<PetUI>();
            UI.Build(new PetConfigData { CharaId = actor.Info.Id, CharacterName = Name }, History);
            UI.SetMode(true);
            UI.HideChatClose();  // P1 由共用的档案栏提供关闭按钮。
            UI.CanSubmit = () => Ready;
            UI.OnSubmit += Send;
            Activate();
        }

        private static string NewId() => Guid.NewGuid().ToString("N");

        private void Notice(string text)
        {
            Status = text;
            UI.SetCurrentChara(Actor.Info.Id, string.IsNullOrEmpty(text) ? Name : Name + "   ·   " + text);
        }

        private void Activate()
        {
            _instance = NewId();
            Notice("正在连接…");
        }

        private T Bind<T>(T message) where T : Identity
        {
            message.agent_id = _id;
            message.instance_id = _instance;
            return message;
        }

        private static T Parse<T>(string text) where T : class
        {
            if (string.IsNullOrEmpty(text)) return null;
            try { return JsonUtility.FromJson<T>(text); }
            catch (ArgumentException) { return null; }
        }

        public IEnumerator Connect()
        {
            if (_connecting || Ready || !Active) yield break;
            _connecting = true;
            var req = Bind(new Join
            {
                chara_id = Actor.Info.Id, primary = _primary,
                owner_pid = System.Diagnostics.Process.GetCurrentProcess().Id
            });
            while (_leaving > 0) yield return null;
            for (int attempt = 0; attempt < 12 && req.instance_id == _instance; attempt++)
            {
                Identity result = null;
                yield return PetLocalHttp.PostJson(_url + "open", JsonUtility.ToJson(req), 5,
                    body => result = Parse<Identity>(body), null);
                if (req.instance_id != _instance) break;
                if (result != null && result.agent_id == _id && result.instance_id == _instance)
                {
                    Ready = true;
                    Notice("");
                    break;
                }
                yield return new WaitForSecondsRealtime(0.6f);
            }
            if (!Ready && req.instance_id == _instance) Notice("连接失败，点档案重试");
            _connecting = false;
        }

        public void Remove()
        {
            var old = Bind(new Identity());
            UI.CancelPending();
            UI.CloseChat();
            Ready = false;
            Unread = 0;
            _instance = null;
            _host.StartCoroutine(Leave(old));
        }

        private IEnumerator Leave(Identity old)
        {
            _leaving++;
            for (int i = 0; i < 3; i++)
            {
                bool left = false;
                yield return PetLocalHttp.PostJson(_url + "leave", JsonUtility.ToJson(old), 3,
                    _ => left = true, null);
                if (left) break;
            }
            _leaving--;
        }

        public void Restore()
        {
            Activate();
            _host.StartCoroutine(Reconnect());
        }

        private IEnumerator Reconnect()
        {
            while (_connecting) yield return null;
            yield return Connect();
        }

        private void Send(string prompt)
        {
            var req = Bind(new Chat { prompt = prompt, request_id = NewId() });
            int serial = UI.CurrentRequestSerial;
            Notice("");
            UI.AppendMessage(true, prompt);
            UI.SetThinking(true);
            _host.StartCoroutine(PetLocalHttp.PostJson(_url + "chat", JsonUtility.ToJson(req), 100,
                json => Finish(req, serial, Parse<Reply>(json)), _ => Finish(req, serial, null)));
        }

        private void Finish(Chat req, int serial, Reply reply)
        {
            if (req.instance_id != _instance || serial != UI.CurrentRequestSerial) return;
            UI.EndWait(serial);
            UI.SetThinking(false);
            if (reply == null || reply.agent_id != _id || reply.instance_id != _instance ||
                reply.request_id != req.request_id)
            {
                Ready = false;
                Notice("连接中断，点档案重试");
                _host.StartCoroutine(Connect());
                return;
            }
            if (!string.IsNullOrEmpty(reply.Error) || string.IsNullOrEmpty(reply.Message))
            {
                Notice("回复失败，请检查服务配置");
                return;
            }
            UI.AppendMessage(false, reply.Message, reply.Tokens > 0 ? PetUI.FormatTokens(reply.Tokens) : "");
            if (!UI.IsChatOpen) Unread++;
            Actor.React(reply);
        }

        public IEnumerator Change(string path, Identity data, Action<State> done)
        {
            var request = Bind(data);
            State result = null;
            yield return PetLocalHttp.PostJson(_url + path, JsonUtility.ToJson(request), 8,
                body => result = Parse<State>(body), null);
            if (request.instance_id != _instance) yield break;
            if (result != null && result.ok && (path == "clear" || path == "persona"))
            {
                UI.CancelPending();
                Notice("短期上下文已清空");
            }
            done(result);
        }

        // 外部启动的服务不会随桌宠退出，退出时释放名额。
        public void Disconnect()
        {
            if (Active) PetLocalHttp.PostOnExit(_url + "leave", JsonUtility.ToJson(Bind(new Identity())));
        }
    }
}
#endif
