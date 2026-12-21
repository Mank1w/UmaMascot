#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace DesktopPet.Editor
{
    // 测试配置、启动器和目录结构均在临时目录。RunLocal 另用本机已安装的资源验证索引加载。
    public static class PetGamePathProbe
    {
        private static void Check(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException("GAME_PATH_FAILED " + detail);
        }

        public static void Run()
        {
            string temp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "UmaPath-" + Guid.NewGuid())).FullName;
            try
            {
                string install = Path.Combine(temp, "游戏 Umamusume");
                string root = Path.Combine(install, "Umamusume_Data", "Persistent");
                Directory.CreateDirectory(Path.Combine(root, "master"));
                File.WriteAllText(Path.Combine(root, "meta"), "fixture");
                Check(GameResourcePath.Resolve(install) == null, "incomplete install");
                string master = Path.Combine(root, "master", "master.mdb");
                File.WriteAllText(master, "fixture");
                string dat = Directory.CreateDirectory(Path.Combine(root, "dat", "A2")).FullName;
                Check(GameResourcePath.Resolve(root) == null, "empty dat");
                File.WriteAllText(Path.Combine(dat, "A2asset"), "fixture");
                foreach (string dir in new[] { root, install, Path.GetDirectoryName(root), Path.GetDirectoryName(dat),
                                               Path.GetDirectoryName(master), "\"" + root + "\\\"" })
                    Check(GameResourcePath.Resolve(dir) == root, "normalize " + dir);
                Check(GameResourcePath.Candidates(install, Region.Jp).First() == root, "configured first");
                Check(GameResourcePath.Resolve("  ") == null && GameResourcePath.Resolve("\0") == null, "bad input");
                string dmm = Path.Combine(temp, "dmmgame.cnf");
                File.WriteAllText(dmm, new JObject { ["contents"] = new JArray(
                    new JObject { ["productId"] = "other" },
                    new JObject { ["productId"] = "umamusume", ["detail"] = new JObject { ["path"] = install } }) }.ToString());
                Check(GameResourcePath.DmmInstalls(dmm).Single() == install, "DMM");
                File.WriteAllText(dmm, "{");
                Check(!GameResourcePath.DmmInstalls(dmm).Any(), "bad launcher file");
                Directory.CreateDirectory(Path.Combine(temp, "steamapps"));
                File.WriteAllText(Path.Combine(temp, "steamapps", "libraryfolders.vdf"),
                    "// library\n  \"path\"  \"D:\\\\Steam Library\"\n\"2\" \"E:\\\\OldLibrary\"\n");
                Check(GameResourcePath.SteamLibraries(temp).SequenceEqual(
                    new[] { temp, @"D:\Steam Library", @"E:\OldLibrary" }), "Steam libraries");

                string file = Path.Combine(temp, "Config.json");
                var json = new JObject { ["MainPath"] = "missing", ["Region"] = 1, ["WorkMode"] = 0,
                    ["RegionDetectionPassed"] = true, ["DownloadMissingResources"] = false, ["Extra"] = "keep" };
                File.WriteAllText(file, json.ToString());
                Config.WriteMainPath(file, root);
                json["MainPath"] = root;
                Check(JToken.DeepEquals(json, JObject.Parse(File.ReadAllText(file))), "preserve config");
                File.WriteAllText(file, "{");
                bool refused = false;
                try { Config.WriteMainPath(file, root); }
                catch (Newtonsoft.Json.JsonException) { refused = true; }
                Check(refused && File.ReadAllText(file) == "{", "preserve malformed JSON");
                Debug.Log("GAME_PATH_FIXTURES_OK");
            }
            finally { Directory.Delete(temp, true); }
            PetUiLayoutProbe.Run();
        }

        public static void RunLocal()
        {
            Run();
            var cfg = Config.Instance;
            string original = Config.configPath;
            string saved = cfg.MainPath;
            string file = Path.GetTempFileName();
            var host = new GameObject("PathProbe");
            try
            {
                File.Copy(original, file, true);
                Config.configPath = file;
                cfg.MainPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
                Config.WriteMainPath(file, cfg.MainPath);
                var candidates = GameResourcePath.Candidates(cfg.MainPath, cfg.Region).ToArray();
                string root = candidates.First();
                Check(candidates.Distinct(StringComparer.OrdinalIgnoreCase).Count() == candidates.Length, "duplicates");
                string local = GameResourcePath.Resolve(@"%LOCALAPPDATA%Low\Cygames\umamusume");
                if (cfg.Region == Region.Jp && local != null) Check(root == local, "local priority");
                var main = host.AddComponent<UmaViewerMain>();
                typeof(UmaViewerMain).GetProperty("WaitingForGamePath").SetValue(main, true);
                bool continued = false;
                var panel = typeof(PetUI).Assembly.GetType("DesktopPet.PetGamePathPanel");
                panel.GetMethod("Show").Invoke(null, new object[] { host.transform, main, (Action)(() => continued = true) });
                var overlay = host.transform.Find("GamePathOverlay/GamePath");
                var field = overlay.Find("MainPath").GetComponent<InputField>();
                var save = overlay.Find("Save").GetComponent<Button>();
                save.onClick.Invoke();
                Check(!continued && (string)JObject.Parse(File.ReadAllText(file))["MainPath"] == cfg.MainPath, "reject invalid");
                overlay.Find("Detect").GetComponent<Button>().onClick.Invoke();
                Check(field.text == root, "redetect");
                save.onClick.Invoke();
                Check(continued && !main.WaitingForGamePath && main.AbList.ContainsKey("shader"), "resume loading");
                Check((string)JObject.Parse(File.ReadAllText(file))["MainPath"] == root, "persist recovered path");
                // 在主设置页打开路径对话框，验证写入失败仍能重试，且保存不切换当前数据库。
                var ui = host.AddComponent<PetUI>();
                ui.Build(new PetConfigData(), new PetChatHistory(Path.Combine(Path.GetDirectoryName(file), Guid.NewGuid().ToString())));
                ui.SetMode(false);
                var settings = host.transform.Find("[DesktopPet]Canvas/SettingsPanel");
                settings.gameObject.SetActive(true);
                settings.Find("GamePath").GetComponent<Button>().onClick.Invoke();
                var dialog = settings.Find("GamePathOverlay/GamePath");
                var path = dialog.Find("MainPath").GetComponent<InputField>();
                var submit = dialog.Find("Save").GetComponent<Button>();
                Check(path.text == root, "settings path");
                string other = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "UmaSettings-" + Guid.NewGuid())).FullName;
                try
                {
                    Directory.CreateDirectory(Path.Combine(other, "master"));
                    Directory.CreateDirectory(Path.Combine(other, "dat", "A2"));
                    File.WriteAllText(Path.Combine(other, "master", "master.mdb"), "fixture");
                    File.WriteAllText(Path.Combine(other, "meta"), "fixture");
                    File.WriteAllText(Path.Combine(other, "dat", "A2", "A2asset"), "fixture");
                    path.text = other;
                    Config.configPath = Path.Combine(other, "missing", "Config.json");
                    submit.onClick.Invoke();
                    Check(cfg.SavedMainPath == root && dialog.Find("Status").GetComponent<Text>().text.Contains("无法保存"), "failed save");
                    Config.configPath = file;
                    submit.onClick.Invoke();
                    Check(cfg.SavedMainPath == other && cfg.MainPath == root, "running index changed");
                    cfg.UpdateConfig(false);
                    Check((string)JObject.Parse(File.ReadAllText(file))["MainPath"] == other, "pending path lost");
                    cfg.SaveMainPath(root);
                }
                finally { Directory.Delete(other, true); }
                Debug.Log("GAME_PATH_SETTINGS_OK");
                Debug.Log("GAME_PATH_LOCAL_OK entries=" + main.AbList.Count + " characters=" + UmaDatabaseController.Instance.CharaData.Count);
            }
            finally
            {
                Config.configPath = original;
                cfg.MainPath = saved;
                UnityEngine.Object.DestroyImmediate(host);
                File.Delete(file);
            }
        }
    }
}
#endif
