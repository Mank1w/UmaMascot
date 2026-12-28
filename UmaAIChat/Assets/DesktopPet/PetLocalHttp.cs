using System;
using System.Collections;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace DesktopPet
{
    /// <summary>
    /// 到本地服务端（127.0.0.1:32679）的统一 HTTP 通道。
    ///
    /// 为什么不用 UnityWebRequest：开启 Windows 系统代理后，UnityWebRequest 会遵守
    /// WinINET 代理设置却不遵守 ProxyOverride 里的 localhost / 127.* 绕过项，
    /// 到本地服务端的请求被代理节点转发成 502 Bad Gateway，导致健康检查超时、
    /// 对话/设置/主动发言全部失败（一键启动「失效」）。.NET HttpWebRequest 则可以
    /// 显式 Proxy = null 强制直连。
    ///
    /// 线程模型：阻塞请求放线程池，协程每帧轮询 Task 完成状态，完成后的回调
    /// 仍在 Unity 主线程执行，调用方无需考虑线程安全。
    /// 所有到本地服务端的请求一律走本类，禁止再引入 UnityWebRequest。
    /// </summary>
    public static class PetLocalHttp
    {
        /// <summary>GET。ok 携带响应正文；任何失败走 fail(errMessage)。</summary>
        public static IEnumerator Get(string url, int timeoutSec, Action<string> ok, Action<string> fail)
        {
            return Run("GET", url, null, null, timeoutSec, ok, fail);
        }

        /// <summary>POST，body 为 application/x-www-form-urlencoded 编码后的字符串。</summary>
        public static IEnumerator PostForm(string url, string body, int timeoutSec, Action<string> ok, Action<string> fail)
        {
            return Run("POST", url, body, "application/x-www-form-urlencoded", timeoutSec, ok, fail);
        }

        /// <summary>POST，body 为 JSON 字符串。</summary>
        public static IEnumerator PostJson(string url, string body, int timeoutSec, Action<string> ok, Action<string> fail)
        {
            return Run("POST", url, body, "application/json", timeoutSec, ok, fail);
        }

        /// <summary>把字段字典编码为 form body（UTF-8 percent-encoding，与 WWWForm 等价）。</summary>
        public static string EncodeForm(params string[] pairs)
        {
            var sb = new StringBuilder();
            for (int i = 0; i + 1 < pairs.Length; i += 2)
            {
                if (sb.Length > 0) sb.Append('&');
                sb.Append(Uri.EscapeDataString(pairs[i] ?? string.Empty));
                sb.Append('=');
                sb.Append(Uri.EscapeDataString(pairs[i + 1] ?? string.Empty));
            }
            return sb.ToString();
        }

        private static IEnumerator Run(string method, string url, string body, string contentType,
            int timeoutSec, Action<string> ok, Action<string> fail)
        {
            return Send(() => Request(method, url, body, contentType, timeoutSec), ok, fail);
        }

        internal static IEnumerator PostBytes(string url, byte[] body, string contentType, int maxBytes,
            CancellationToken cancel, Action<byte[]> ok, Action<string> fail)
        {
            return Send(() =>
            {
                var req = Create("POST", url, 60);
                req.ReadWriteTimeout = req.Timeout;
                using (cancel.Register(req.Abort))
                {
                    cancel.ThrowIfCancellationRequested();
                    Write(req, contentType, body);
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var stream = resp.GetResponseStream() ?? Stream.Null)
                    using (var data = new MemoryStream())
                    {
                        if (resp.ContentLength > maxBytes) throw new InvalidDataException();
                        byte[] buffer = new byte[16384];
                        int count;
                        while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            if (data.Length + count > maxBytes) throw new InvalidDataException();
                            data.Write(buffer, 0, count);
                        }
                        return data.ToArray();
                    }
                }
            }, ok, fail);
        }

        private static IEnumerator Send<T>(Func<T> request, Action<T> ok, Action<string> fail) where T : class
        {
            Task<T> task;
            try
            {
                task = Task.Run(request);
            }
            catch (Exception e)
            {
                if (fail != null) fail(e.Message);
                yield break;
            }
            // 每帧轮询，不阻塞主线程；完成当帧回调（仍在主线程）。
            while (!task.IsCompleted) yield return null;
            if (task.Status == TaskStatus.RanToCompletion && task.Result != null)
            {
                if (ok != null) ok(task.Result);
            }
            else
            {
                string err = task.Exception != null
                    ? task.Exception.GetBaseException().Message
                    : "request did not complete";
                if (fail != null) fail(err);
            }
        }

        internal static void PostOnExit(string url, string json)
        {
            try { Request("POST", url, json, "application/json", 1); }
            catch (Exception) { /* 退出时服务可能已关闭。 */ }
        }

        private static HttpWebRequest Create(string method, string url, int timeoutSec)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            // 六位成员等待回复时，仍须允许中止相遇和管理档案。
            if (req.RequestUri.AbsolutePath.StartsWith("/v1/agents/", StringComparison.Ordinal))
                req.ServicePoint.ConnectionLimit = 12;
            req.Method = method;
            req.Timeout = Math.Max(1, timeoutSec) * 1000;
            req.ReadWriteTimeout = 5000;
            req.Proxy = null;            // 核心：强制直连，绕开系统代理
            req.KeepAlive = false;
            req.AllowAutoRedirect = false;
            return req;
        }

        private static void Write(HttpWebRequest req, string contentType, byte[] bytes)
        {
            req.ContentType = contentType;
            req.ContentLength = bytes.Length;
            using (Stream stream = req.GetRequestStream())
            {
                stream.Write(bytes, 0, bytes.Length);
            }
        }

        private static string Request(string method, string url, string body, string contentType, int timeoutSec)
        {
            var req = Create(method, url, timeoutSec);
            if (contentType != null) Write(req, contentType, Encoding.UTF8.GetBytes(body ?? string.Empty));
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var reader = new StreamReader(resp.GetResponseStream() ?? Stream.Null, Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }
    }
}
