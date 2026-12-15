using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace DesktopPet
{
    /// <summary>仅供聊天框展示。逐条追加并关闭文件，恢复时不经过发送和模型回调。</summary>
    public sealed class PetChatHistory
    {
        [Serializable]
        public sealed class Entry
        {
            public bool fromUser;
            public string text;
            public string tokenLabel;
            public int version;
        }

        private readonly string _path;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public PetChatHistory(string path = null)
        {
            _path = path ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "UmaAIChat", Application.isEditor ? "chat-history-dev.jsonl" : "chat-history.jsonl");
        }

        public bool Load(Action<Entry> receive)
        {
            bool intact = true;
            try
            {
                if (!File.Exists(_path)) return true;
                foreach (var line in File.ReadLines(_path, Utf8))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    Entry item;
                    try { item = JsonUtility.FromJson<Entry>(line); }
                    catch (ArgumentException) { intact = false; continue; }
                    if (item == null || item.version != 1 || string.IsNullOrEmpty(item.text))
                    {
                        intact = false;
                        continue;
                    }
                    receive(item);
                }
                return intact;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        public bool Append(bool fromUser, string text, string tokenLabel)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                string json = JsonUtility.ToJson(new Entry
                {
                    version = 1, fromUser = fromUser, text = text, tokenLabel = tokenLabel ?? ""
                });
                using (var file = new FileStream(_path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read))
                {
                    // 异常退出可能留下半条记录，先隔开它，保证下一条仍能独立读取。
                    if (file.Length > 0)
                    {
                        file.Seek(-1, SeekOrigin.End);
                        if (file.ReadByte() != '\n') file.WriteByte((byte)'\n');
                    }
                    byte[] data = Utf8.GetBytes(json + "\n");
                    file.Write(data, 0, data.Length);
                }
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
