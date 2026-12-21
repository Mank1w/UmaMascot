using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

/// <summary>仅探测已知客户端目录。启动时惰性枚举，现有 MainPath 可用时不访问启动器或其他盘。</summary>
public static class GameResourcePath
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    public static IEnumerable<string> Candidates(string configured, Region region)
    {
        var seen = new HashSet<string>(Paths);
        string current = Resolve(configured);
        if (current != null && seen.Add(current)) yield return current;

        foreach (var dir in Locations(region))
        {
            if (!IsLocal(dir)) continue;
            string root = Resolve(dir);
            if (root != null && seen.Add(root)) yield return root;
        }
    }

    // 手选数据目录、安装目录、_Data 或 dat/master 均可，不能静默改选别处的游戏。
    public static string Resolve(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        try
        {
            string path = Environment.ExpandEnvironmentVariables(input.Trim().Trim('"'));
            if (!Path.IsPathRooted(path)) return null;
            var dir = new DirectoryInfo(path);
            if (!dir.Exists) return null;
            string root = dir.FullName;
            if (root.Length > Path.GetPathRoot(root).Length)
                root = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (HasResources(root)) return root;
            if (Paths.Equals(dir.Name, "dat") || Paths.Equals(dir.Name, "master"))
                return HasResources(dir.Parent?.FullName) ? dir.Parent.FullName : null;

            string persistent = Path.Combine(root, "Persistent");
            if (HasResources(persistent)) return persistent;
            foreach (string data in Subdirs(root, "umamusume*_Data"))
            {
                persistent = Path.Combine(data, "Persistent");
                if (HasResources(persistent)) return persistent;
            }
        }
        catch (Exception) { } // 非法路径、无权限或已卸载的盘符
        return null;
    }

    private static bool HasResources(string root)
    {
        if (string.IsNullOrEmpty(root)) return false;
        try
        {
            if (!Nonempty(Path.Combine(root, "meta")) ||
                !Nonempty(Path.Combine(root, "master", "master.mdb"))) return false;
            // 空的 dat 和仅有分桶的半安装目录不能加载模型。找到第一个资源即停。
            var dat = Path.Combine(root, "dat");
            return Directory.Exists(dat) && Directory.EnumerateDirectories(dat, "??")
                .Any(bucket => Directory.EnumerateFiles(bucket).Any(Nonempty));
        }
        catch (Exception) { return false; }
    }

    private static bool Nonempty(string file)
    {
        var info = new FileInfo(file);
        return info.Exists && info.Length > 0;
    }

    private static IEnumerable<string> Locations(Region region)
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var lowRoots = new[] { local + "Low", Path.Combine(profile, "AppData", "LocalLow") };
        foreach (string low in lowRoots.Distinct(Paths))
        {
            string cygames = Path.Combine(low, "Cygames");
            string jp = Path.Combine(cygames, "umamusume");
            if (region == Region.Jp) yield return jp;
            yield return Path.Combine(cygames, "umamusume_en");
            yield return Path.Combine(cygames, "UmamusumePrettyDerby");
            if (region != Region.Jp) yield return jp;
            foreach (string dir in Subdirs(cygames, "umamusume*")) yield return dir;
            foreach (string publisher in new[] { "Kakao Games", "KakaoGames" })
                foreach (string dir in Subdirs(Path.Combine(low, publisher), "umamusume*")) yield return dir;
        }

        foreach (string dir in Subdirs(profile, "umamusume*")) yield return dir;
        foreach (string player in Subdirs(roaming, "dmmgameplayer*"))
            foreach (string install in DmmInstalls(Path.Combine(player, "dmmgame.cnf")))
                yield return install;

        var steamRoots = new[] { SteamPath(), Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam") };
        foreach (string steam in steamRoots.Where(IsLocal).Distinct(Paths))
        {
            foreach (string library in SteamLibraries(steam))
                foreach (string dir in SteamInstalls(library)) yield return dir;
        }

        // 仅看固定盘根目录和常用安装位置的直接子目录，不做整盘递归。
        foreach (string drive in FixedDrives())
        {
            foreach (string relative in new[] { "", "Games", "DMMGAMES", "Cygames", "Software", "Program Files", "Program Files (x86)" })
                foreach (string dir in Subdirs(Path.Combine(drive, relative), "umamusume*"))
                    yield return dir;
            foreach (string name in new[] { "SteamLibrary", "Steam" })
                foreach (string dir in SteamInstalls(Path.Combine(drive, name))) yield return dir;
        }
    }

    private static bool IsLocal(string path)
    {
        return !string.IsNullOrEmpty(path) && path.Length > 2 && path.IndexOfAny(Path.GetInvalidPathChars()) < 0 &&
               char.IsLetter(path[0]) &&
               path[1] == ':' && (path[2] == '\\' || path[2] == '/');
    }

    private static string[] FixedDrives()
    {
        try
        {
            return DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
                .Select(d => d.Name).ToArray();
        }
        catch (Exception) { return Array.Empty<string>(); }
    }

    private static string[] Subdirs(string root, string mask)
    {
        try
        {
            if (Directory.Exists(root)) return Directory.GetDirectories(root, mask).OrderBy(p => p, Paths).ToArray();
        }
        catch (Exception) { }
        return Array.Empty<string>();
    }

    private static string LauncherText(string file)
    {
        try
        {
            var info = new FileInfo(file);
            if (info.Exists && info.Length < 4 * 1024 * 1024) return File.ReadAllText(file);
        }
        catch (Exception) { }
        return "";
    }

    public static string[] DmmInstalls(string file)
    {
        try
        {
            var games = JObject.Parse(LauncherText(file))["contents"] as JArray;
            if (games != null)
                return games.OfType<JObject>().Where(g => Paths.Equals((string)g["productId"], "umamusume"))
                    .Select(g => (string)g["detail"]?["path"]).Where(IsLocal).ToArray();
        }
        catch (Exception) { }
        return Array.Empty<string>();
    }

    private static IEnumerable<string> SteamInstalls(string library)
    {
        return Subdirs(Path.Combine(library, "steamapps", "common"), "umamusume*");
    }

    public static IEnumerable<string> SteamLibraries(string steam)
    {
        yield return steam;
        string vdf = LauncherText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"));
        // 仅取路径字段，兼容旧版以数字为键的库列表。
        foreach (Match m in Regex.Matches(vdf, @"(?im)^\s*""(?:path|\d+)""\s+""([^""\r\n]+)"""))
        {
            string dir = m.Groups[1].Value.Replace(@"\\", @"\");
            if (IsLocal(dir)) yield return dir;
        }
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegGetValue(UIntPtr key, string subKey, string name, uint flags,
        IntPtr type, StringBuilder data, ref uint bytes);
#endif

    private static string SteamPath()
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        try
        {
            var path = new StringBuilder(1024);
            uint bytes = (uint)path.Capacity * 2;
            if (RegGetValue(new UIntPtr(0x80000001u), @"Software\Valve\Steam", "SteamPath",
                2, IntPtr.Zero, path, ref bytes) == 0) return path.ToString();
        }
        catch (Exception) { }
#endif
        return null;
    }
}
