using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Net;
using UnityEngine;

namespace DesktopPet
{
    /// <summary>
    /// 服务端进程托管：启动时探测端口与拉起，退出时优雅收尾。
    /// 编辑器内跳过；开发期与发布期的可执行路径全部来自 pet_config.json，不硬编码环境路径。
    /// </summary>
    public static class PetServerProcess
    {
        private static Process _process;
        private static string _base = "";

        public static void Ensure(MonoBehaviour host, PetConfigData cfg, bool agents = false)
        {
            if (Application.isEditor || host == null || cfg == null) return;
            _base = PetSettingsService.ServiceBase(cfg.ChatEndpoint);
            host.StartCoroutine(EnsureRoutine(cfg, agents));
        }

        private static IEnumerator EnsureRoutine(PetConfigData cfg, bool agents)
        {
            bool healthy = false;
            yield return Health(h => healthy = h);
            if (healthy)
            {
                PetLog.Write("Server: reuse existing instance at " + _base);
                yield break;
            }
            if (!Launch(cfg, agents)) yield break;
            for (int i = 0; i < 30; i++)
            {
                yield return new WaitForSeconds(0.35f);
                yield return Health(h => healthy = h);
                if (healthy)
                {
                    PetLog.Write("Server: ready after " + (i + 1) + " polls");
                    yield break;
                }
            }
            PetLog.Write("Server: health check timed out at " + _base);
        }

        private static IEnumerator Health(Action<bool> done)
        {
            // 走 PetLocalHttp（Proxy=null 直连）：系统代理开启时 UnityWebRequest 会被
            // 代理转发成 502，导致这里误判「服务端未就绪」并轮询超时。
            string body = null;
            yield return PetLocalHttp.Get(_base + "/v1/health", 2, b => body = b, null);
            bool ok = body != null && body.Contains("UmaAIChatServerPy");
            if (done != null) done(ok);
        }

        private static bool Launch(PetConfigData cfg, bool agents)
        {
            try
            {
                string exeDir = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                // 发布期形态优先：exe 同目录存在 server\server.exe 时忽略开发期配置。
                string packaged = Path.Combine(exeDir, "server", "server.exe");
                string exe;
                string args;
                string workDir;
                if (File.Exists(packaged))
                {
                    exe = packaged;
                    args = "--config server.toml";
                    workDir = Path.GetDirectoryName(packaged);
                }
                else
                {
                    exe = cfg.ServerExecutable;
                    args = cfg.ServerArgs ?? string.Empty;
                    if (string.IsNullOrEmpty(exe))
                    {
                        PetLog.Write("Server: no server executable configured");
                        return false;
                    }
                    if (!Path.IsPathRooted(exe)) exe = Path.Combine(exeDir, exe);
                    workDir = string.IsNullOrEmpty(cfg.ServerWorkDir)
                        ? Path.GetDirectoryName(exe) : cfg.ServerWorkDir;
                    if (!Path.IsPathRooted(workDir)) workDir = Path.Combine(exeDir, workDir);
                }
                if (!File.Exists(exe))
                {
                    PetLog.Write("Server: executable not found: " + exe);
                    return false;
                }
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = agents ? args + " --agents --port 32680" : args,
                    WorkingDirectory = workDir,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                if (!cfg.PerceptionEnabled) psi.EnvironmentVariables["UMA_PET_DISABLE_PERCEPTION"] = "1";
                _process = Process.Start(psi);
                PetLog.Write("Server: launched " + exe + " " + args);
                return true;
            }
            catch (Exception e)
            {
                PetLog.Write("Server: launch failed " + e.Message);
                return false;
            }
        }

        public static void Shutdown()
        {
            if (Application.isEditor || _process == null) return;
            try
            {
                if (_process.HasExited) return;
                var req = (HttpWebRequest)WebRequest.Create(_base + "/v1/shutdown");
                req.Method = "POST";
                req.Timeout = 1500;
                req.ContentLength = 0;
                req.Proxy = null; // 直连本地服务端，不依赖系统代理绕过列表
                using (var resp = (HttpWebResponse)req.GetResponse()) { }
            }
            catch (Exception e)
            {
                PetLog.Write("Server: shutdown request failed " + e.Message);
            }
            try
            {
                if (!_process.HasExited)
                {
                    if (!_process.WaitForExit(3000)) _process.Kill();
                }
                PetLog.Write("Server: stopped");
            }
            catch (Exception e)
            {
                PetLog.Write("Server: stop failed " + e.Message);
            }
            _process = null;
        }
    }
}
