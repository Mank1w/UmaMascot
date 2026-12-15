using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace DesktopPet
{
    /// <summary>
    /// 开机自启动：HKCU\Software\Microsoft\Windows\CurrentVersion\Run 下的
    /// "UmaDesktopPet" 字符串项，值为当前 exe 的绝对路径（带引号）。
    /// 不写 HKLM、不需要管理员权限；注册表是状态权威，pet_config.json 只存镜像。
    /// 用 advapi32 P/Invoke 而不是 Microsoft.Win32.Registry，避免依赖脚本运行时的
    /// API 兼容级别；编辑器内一律只读返回 false。
    /// </summary>
    internal static class PetAutoStart
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "UmaDesktopPet";
        private static readonly UIntPtr HkeyCurrentUser = new UIntPtr(0x80000001u);
        private const int KeyRead = 0x20019;   // KEY_QUERY_VALUE | KEY_ENUMERATE_SUB_KEYS | KEY_NOTIFY | READ_CONTROL
        private const int KeyWrite = 0x20006;  // KEY_SET_VALUE | KEY_CREATE_SUB_KEY | READ_CONTROL
        private const int RegSz = 1;
        private const int ErrorSuccess = 0;
        private const int ErrorFileNotFound = 2;

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int RegOpenKeyEx(UIntPtr hKey, string subKey, int options,
            int samDesired, out UIntPtr result);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int RegQueryValueEx(UIntPtr hKey, string valueName, int reserved,
            out int type, byte[] data, ref int dataSize);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int RegSetValueEx(UIntPtr hKey, string valueName, int reserved,
            int type, byte[] data, int dataSize);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int RegDeleteValue(UIntPtr hKey, string valueName);

        [DllImport("advapi32.dll")]
        private static extern int RegCloseKey(UIntPtr hKey);

        /// <summary>注册表中写入的启动命令，形如 "D:\...\UmaDesktopPet.exe"。</summary>
        public static string Command()
        {
            string exe = "";
            try { exe = Process.GetCurrentProcess().MainModule.FileName; }
            catch (Exception) { }
            if (string.IsNullOrEmpty(exe))
            {
                exe = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "UmaDesktopPet.exe"));
            }
            return "\"" + exe + "\"";
        }

        /// <summary>回读注册表：本项存在且非空即视为已开启（允许 exe 被搬到别的路径）。</summary>
        public static bool IsEnabled()
        {
#if !UNITY_EDITOR
            UIntPtr key;
            if (RegOpenKeyEx(HkeyCurrentUser, RunKey, 0, KeyRead, out key) != ErrorSuccess) return false;
            try
            {
                int size = 0;
                int type = 0;
                if (RegQueryValueEx(key, ValueName, 0, out type, null, ref size) != ErrorSuccess || size <= 2)
                    return false;
                var buffer = new byte[size];
                if (RegQueryValueEx(key, ValueName, 0, out type, buffer, ref size) != ErrorSuccess)
                    return false;
                if (type != RegSz) return false;
                string value = Encoding.Unicode.GetString(buffer, 0, size).TrimEnd('\0').Trim();
                return value.Length > 0;
            }
            catch (Exception) { return false; }
            finally { RegCloseKey(key); }
#else
            return false;
#endif
        }

        /// <summary>开启＝写入当前 exe 路径；关闭＝删除该值。返回是否操作成功。</summary>
        public static bool SetEnabled(bool enabled)
        {
#if !UNITY_EDITOR
            UIntPtr key;
            if (RegOpenKeyEx(HkeyCurrentUser, RunKey, 0, KeyWrite, out key) != ErrorSuccess)
            {
                PetLog.Write("AutoStart: Run key open failed");
                return false;
            }
            try
            {
                if (enabled)
                {
                    var data = Encoding.Unicode.GetBytes(Command() + "\0");
                    int rc = RegSetValueEx(key, ValueName, 0, RegSz, data, data.Length);
                    if (rc != ErrorSuccess)
                    {
                        PetLog.Write("AutoStart: RegSetValueEx rc=" + rc);
                        return false;
                    }
                }
                else
                {
                    int rc = RegDeleteValue(key, ValueName);
                    if (rc != ErrorSuccess && rc != ErrorFileNotFound)
                    {
                        PetLog.Write("AutoStart: RegDeleteValue rc=" + rc);
                        return false;
                    }
                }
                PetLog.Write("AutoStart: " + (enabled ? "enabled" : "disabled") + " -> " + Command());
                return true;
            }
            catch (Exception e)
            {
                PetLog.Write("AutoStart: " + e.Message);
                return false;
            }
            finally { RegCloseKey(key); }
#else
            return false;
#endif
        }
    }
}
