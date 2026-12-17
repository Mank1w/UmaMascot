using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using UnityEngine;

namespace DesktopPet
{
    /// <summary>
    /// 桌宠（UWC 无边框透明窗口）与查看器固定窗口下移除 WS_THICKFRAME 与 WS_MAXIMIZEBOX：
    /// 前者是透明窗口的前提，一旦被加回，Windows 会重新绘制白色圆角底与阴影；
    /// 后者用于禁止拖边/双击标题栏改变尺寸，仍保留标题栏与拖动窗口的能力。
    /// 全屏模式由 Unity 自行管理样式，不做干预。
    /// UWC 的 EnableTransparent 与 Screen.SetResolution 都会重设窗口样式，因此每帧检查
    /// 一次、仅在需要时写回；从查看器切回桌宠时不再把缩放边框"恢复"回来。
    /// 另外缓存主窗口句柄并提供 ShowWindow 隐藏/显示：窗口隐藏后
    /// Process.MainWindowHandle 会变成 Zero，必须事先缓存才能从托盘恢复。
    /// </summary>
    internal static class PetWindowStyle
    {
        private const int GWL_STYLE = -16;
        private const int GWL_EXSTYLE = -20;
        private const int WS_MAXIMIZEBOX = 0x00010000;
        private const int WS_THICKFRAME = 0x00040000;
        private const int WS_EX_TOOLWINDOW = 0x00000080;   // 工具窗口：不进任务栏 / Alt+Tab
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_FRAMECHANGED = 0x0020;
        private const int SW_HIDE = 0;
        private const int SW_SHOW = 5;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int x, int y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [StructLayout(LayoutKind.Sequential)]
        private struct Point { public int x, y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Bounds { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int size;
            public Bounds monitor, work;
            public uint flags;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(Point point, uint flags);
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        /// <summary>按角色中心找最近显示器，排除任务栏。UWC 原点在主屏左下，Win32 在左上。</summary>
        public static Rect WorkArea(Vector2 center)
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            int height = GetSystemMetrics(1); // SM_CYSCREEN
            var point = new Point { x = Mathf.RoundToInt(center.x), y = height - Mathf.RoundToInt(center.y) };
            var info = new MonitorInfo { size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (GetMonitorInfoW(MonitorFromPoint(point, 2), ref info)) // MONITOR_DEFAULTTONEAREST
                return Rect.MinMaxRect(info.work.left, height - info.work.bottom,
                    info.work.right, height - info.work.top);
#endif
            return new Rect(0, 0, Screen.currentResolution.width, Screen.currentResolution.height);
        }

        private static IntPtr _mainWindow = IntPtr.Zero;

        /// <summary>缓存过的 Unity 主窗口句柄；隐藏期间依然有效。</summary>
        public static IntPtr MainWindow
        {
            get
            {
#if !UNITY_EDITOR
                if (_mainWindow != IntPtr.Zero && IsWindow(_mainWindow)) return _mainWindow;
                try
                {
                    var h = Process.GetCurrentProcess().MainWindowHandle;
                    if (h != IntPtr.Zero) _mainWindow = h;
                }
                catch (Exception) { return IntPtr.Zero; }
                return _mainWindow;
#else
                return IntPtr.Zero;
#endif
            }
        }

        public static void CacheMainWindow()
        {
            var h = MainWindow;
            if (h != IntPtr.Zero) PetLog.Write("Tray: main window cached=" + h);
        }

        public static bool IsMainWindowVisible()
        {
#if !UNITY_EDITOR
            var h = MainWindow;
            return h != IntPtr.Zero && IsWindowVisible(h);
#else
            return true;
#endif
        }

        /// <summary>显示=ShowWindow(SW_SHOW)+置前；隐藏=ShowWindow(SW_HIDE)。幂等。</summary>
        public static void SetMainWindowVisible(bool visible)
        {
#if !UNITY_EDITOR
            var h = MainWindow;
            if (h == IntPtr.Zero) return;
            if (IsWindowVisible(h) != visible) ShowWindow(h, visible ? SW_SHOW : SW_HIDE);
            if (visible) SetForegroundWindow(h);
#endif
        }

        /// <summary>
        /// 桌宠模式隐藏任务栏图标（只留系统托盘），查看器模式恢复。
        /// 实现：加/清 WS_EX_TOOLWINDOW。注意 Tool 窗口不算 Process.MainWindowHandle，
        /// 因此必须先 CacheMainWindow 再隐藏（InitTrayIcon 在 ApplyWindowForMode 之前执行）。
        /// 幂等；每次写入后用 SWP_FRAMECHANGED 通知系统样式已变。
        /// </summary>
        public static void SetShowInTaskbar(bool show)
        {
#if !UNITY_EDITOR
            IntPtr h = MainWindow;
            if (h == IntPtr.Zero) return;
            int ex = GetWindowLong(h, GWL_EXSTYLE);
            int target = show ? (ex & ~WS_EX_TOOLWINDOW) : (ex | WS_EX_TOOLWINDOW);
            if (target == ex) return;
            SetWindowLong(h, GWL_EXSTYLE, target);
            SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0,
                SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER | SWP_FRAMECHANGED);
#endif
        }

        public static bool IsShowInTaskbar()
        {
#if !UNITY_EDITOR
            IntPtr h = MainWindow;
            return h == IntPtr.Zero ||
                   (GetWindowLong(h, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) == 0;
#else
            return true;
#endif
        }

        public static void SetResizable(bool resizable)
        {
#if !UNITY_EDITOR
            IntPtr h = MainWindow;
            if (h == IntPtr.Zero) return;
            int style = GetWindowLong(h, GWL_STYLE);
            int target = resizable
                ? (style | WS_THICKFRAME | WS_MAXIMIZEBOX)
                : (style & ~(WS_THICKFRAME | WS_MAXIMIZEBOX));
            if (target == style) return;
            SetWindowLong(h, GWL_STYLE, target);
            SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0,
                SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER | SWP_FRAMECHANGED);
#endif
        }
    }
}
