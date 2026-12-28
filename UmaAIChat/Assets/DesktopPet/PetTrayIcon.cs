using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace DesktopPet
{
    /// <summary>托盘图标收到的动作，由主线程的 PetRuntime.Update 消费。</summary>
    public enum PetTrayAction
    {
        ShowPet,   // 左键：直接呼出桌宠
        Hide, Quit,
        Menu       // 右键：呼出菜单栏
    }

    /// <summary>
    /// Windows 系统托盘图标。独立后台线程创建一个不显示的顶层窗口并跑消息循环，
    /// 通过 Shell_NotifyIconW 挂托盘图标；不修改 Unity 主窗口过程、不依赖 UWP API。
    /// 与任务栏共用当前 exe 的应用图标，由 Windows 按系统小图标尺寸提取。
    /// 托盘事件只写入加锁队列，Unity API 全部留在主线程执行。
    /// </summary>
    internal static class PetTrayIcon
    {
        private const string ClassName = "UmaDesktopPetTrayWindowClass";
        private const int WmClose = 0x0010;
        private const int WmDestroy = 0x0002;
        private const int WmContextMenu = 0x007B;
        private const int WmLButtonUp = 0x0202;
        private const int WmLButtonDblClk = 0x0203;
        private const int WmRButtonUp = 0x0205;
        private const uint WmAppTray = 0x8000 + 1;
        private const uint WmAppShutdown = 0x8000 + 2;
        private const int NimAdd = 0;
        private const int NimDelete = 2;
        private const int NifMessage = 0x0001;
        private const int NifIcon = 0x0002;
        private const int NifTip = 0x0004;
        private const int IconId = 1;

        private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASSEX
        {
            public int cbSize;
            public int style;
            public IntPtr lpfnWndProc;
            public int cbClsExtra;
            public int cbWndExtra;
            public IntPtr hInstance;
            public IntPtr hIcon;
            public IntPtr hCursor;
            public IntPtr hbrBackground;
            public string lpszMenuName;
            public string lpszClassName;
            public IntPtr hIconSm;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NOTIFYICONDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public int uID;
            public int uFlags;
            public int uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public int dwState;
            public int dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public int uVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public int dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public int time;
            public int pt_x;
            public int pt_y;
            public int lPrivate;   // MSG 末尾的 DWORD，缺了会让 GetMessage 写越界
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName,
            int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu,
            IntPtr instance, IntPtr param);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool DestroyWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern int GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG msg);

        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessage(ref MSG msg);

        [DllImport("user32.dll")]
        private static extern void PostQuitMessage(int exitCode);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessage(string name);

        // GetModuleHandle 属 kernel32 导出；曾误声明在 user32 导致 P/Invoke 解析失败、
        // 托盘线程启动即抛异常（图标从未挂上，最小化后应用无处唤回）。
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string name);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern bool Shell_NotifyIcon(int message, ref NOTIFYICONDATA data);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern uint ExtractIconEx(string exeFile, int iconIndex,
            IntPtr largeIcons, out IntPtr smallIcon, uint count);

        [DllImport("user32.dll")]
        private static extern IntPtr LoadIcon(IntPtr instance, IntPtr iconName);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT pt);

        private struct TrayEvent
        {
            public PetTrayAction Action;
            public int MenuX;   // 触发右键时的鼠标屏幕坐标（左上原点，物理像素）
            public int MenuY;
        }

        private static readonly Queue<TrayEvent> Actions = new Queue<TrayEvent>();
        private static WndProcDelegate _wndProc;   // 必须保活，防止委托被 GC 后回调失效
        private static Thread _thread;
        private static IntPtr _hWnd;
        private static IntPtr _hIcon;
        private static IntPtr _ownerWnd;            // Unity 主窗口；托盘窗口挂为它的 owned 窗口
        private static bool _iconAdded;
        private static uint _taskbarCreated;
        private static string _tooltip = "赛马娘桌宠";
        private static volatile bool _shuttingDown;

        /// <summary>主线程调用，先取得 Unity 主窗口作为托盘窗口的 owner。</summary>
        public static bool Init(string tooltip, bool nativeMenu = false)
        {
#if !UNITY_EDITOR
            if (_thread != null && _thread.IsAlive) return true;
            if (!string.IsNullOrEmpty(tooltip)) _tooltip = tooltip;
            _nativeMenu = nativeMenu;
            _shuttingDown = false;
            _ownerWnd = PetWindowStyle.MainWindow;
            if (_ownerWnd == IntPtr.Zero)
                PetLog.Write("Tray: owner window not resolved yet");
            _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
            try
            {
                _thread = new Thread(ThreadMain);
                _thread.IsBackground = true;
                _thread.Name = "DesktopPetTray";
                _thread.Start();
                PetLog.Write("Tray: thread started");
                return true;
            }
            catch (Exception e)
            {
                PetLog.Write("Tray: init failed " + e.Message);
                return false;
            }
#else
            return false;
#endif
        }

        public static bool IsRunning { get { return _thread != null && _thread.IsAlive; } }

        /// <summary>主线程消费托盘事件；不涉及任何 Win32 调用。</summary>
        public static bool TryDequeue(out PetTrayAction action, out int menuX, out int menuY)
        {
            lock (Actions)
            {
                if (Actions.Count > 0)
                {
                    var e = Actions.Dequeue();
                    action = e.Action;
                    menuX = e.MenuX;
                    menuY = e.MenuY;
                    return true;
                }
            }
            action = PetTrayAction.ShowPet;
            menuX = 0;
            menuY = 0;
            return false;
        }

        /// <summary>退出时移除托盘图标并结束消息线程；幂等。</summary>
        public static void Shutdown()
        {
#if !UNITY_EDITOR
            _shuttingDown = true;
            IntPtr h = _hWnd;
            if (h != IntPtr.Zero) PostMessage(h, WmAppShutdown, IntPtr.Zero, IntPtr.Zero);
            lock (Actions) { Actions.Clear(); }
#endif
        }

        private static void Enqueue(PetTrayAction action, int menuX = 0, int menuY = 0)
        {
            if (_shuttingDown) return;
            lock (Actions)
            {
                if (Actions.Count < 8)
                    Actions.Enqueue(new TrayEvent { Action = action, MenuX = menuX, MenuY = menuY });
            }
        }

        private static void ThreadMain()
        {
            try
            {
                _wndProc = WndProc;
                var wc = new WNDCLASSEX
                {
                    cbSize = Marshal.SizeOf(typeof(WNDCLASSEX)),
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                    hInstance = GetModuleHandle(null),
                    lpszClassName = ClassName
                };
                ushort atom = RegisterClassEx(ref wc);
                if (atom == 0)
                    PetLog.Write("Tray: RegisterClassEx rc=" + Marshal.GetLastWin32Error());

                // 不带 WS_VISIBLE 的顶层窗口：不可见、不进任务栏，但能收广播消息（任务栏重启）。
                // 必须挂 owner=Unity 主窗口：LibUniWinC 靠 EnumWindows 取本进程 Z 序第一个窗口来定位
                // Unity 窗口；无 owner 的新建窗口会进 Z 序顶端、被它误认成操作目标，导致主窗口的
                // 透明 / 尺寸设置全部落到托盘窗口上（透明底丢失）。设 owner 后其枚举回调会转而
                // attach owner，任何时序下都落回主窗口。
                _hWnd = CreateWindowEx(0, ClassName, "UmaDesktopPetTray", 0,
                    0, 0, 0, 0, _ownerWnd, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
                if (_hWnd == IntPtr.Zero)
                {
                    PetLog.Write("Tray: CreateWindowEx rc=" + Marshal.GetLastWin32Error());
                    return;
                }
                _hIcon = ExtractAppIcon();
                AddIcon();
                PetLog.Write("Tray: window created, owner=" + _ownerWnd);

                MSG msg;
                while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref msg);
                    DispatchMessage(ref msg);
                }
            }
            catch (Exception e)
            {
                PetLog.Write("Tray: thread " + e.Message);
            }
            finally
            {
                RemoveIcon();
                if (_hIcon != IntPtr.Zero) { DestroyIcon(_hIcon); _hIcon = IntPtr.Zero; }
                if (_hWnd != IntPtr.Zero) { DestroyWindow(_hWnd); _hWnd = IntPtr.Zero; }
                PetLog.Write("Tray: thread stopped");
            }
        }

        private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (msg == TestMenu && _nativeMenu)
                {
                    _testingMenu = true;
                    try { Popup(new POINT { x = wParam.ToInt32(), y = lParam.ToInt32() }); }
                    finally { _testingMenu = false; }
                    return IntPtr.Zero;
                }
                if (msg == 0x121 && _testingMenu && _activeMenu != IntPtr.Zero) // WM_ENTERIDLE
                {
                    CheckPopup();
                    return IntPtr.Zero;
                }
                if (msg == WmAppShutdown)
                {
                    RemoveIcon();
                    PostQuitMessage(0);
                    return IntPtr.Zero;
                }
                if (_taskbarCreated != 0 && msg == _taskbarCreated)
                {
                    AddIcon();   // 资源管理器重启后重新挂图标
                    return IntPtr.Zero;
                }
                if (msg == WmAppTray)
                {
                    int cmd = (int)((long)lParam & 0xFFFF);
                    if (cmd == WmLButtonUp || cmd == WmLButtonDblClk) Enqueue(PetTrayAction.ShowPet);
                    else if (cmd == WmRButtonUp) EnqueueMenuAtCursor();
                    return IntPtr.Zero;
                }
                if (msg == WmContextMenu)
                {
                    EnqueueMenuAtCursor();
                    return IntPtr.Zero;
                }
                if (msg == WmClose || msg == WmDestroy)
                {
                    RemoveIcon();
                    PostQuitMessage(0);
                    return IntPtr.Zero;
                }
            }
            catch (Exception e) { PetLog.Write("Tray: wndproc " + e.Message); }
            return DefWindowProc(hWnd, msg, wParam, lParam);
        }

        /// <summary>右键菜单事件：当场抓取鼠标屏幕坐标（此时鼠标正压在托盘图标上），
        /// 随事件入队，主线程据此把菜单弹到托盘图标旁而不是角色旁。</summary>
        private static void EnqueueMenuAtCursor()
        {
            POINT pt;
            if (GetCursorPos(out pt))
            {
                if (_nativeMenu) Popup(pt);
                else Enqueue(PetTrayAction.Menu, pt.x, pt.y);
            }
            else Enqueue(PetTrayAction.Menu);
        }

        // Use the shell's menu sizing, edge handling and dismissal even while Unity is hidden.
        [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string label);
        [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr owner, IntPtr parameters);
        [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern bool GetMenuItemRect(IntPtr window, IntPtr menu, uint item, out MenuBounds rect);
        [DllImport("user32.dll")] private static extern bool EndMenu();
        [StructLayout(LayoutKind.Sequential)] private struct MenuBounds { public int left, top, right, bottom; }
        private static bool _nativeMenu;
        private static IntPtr _activeMenu;
        private static volatile bool _testingMenu;
        internal static volatile bool MenuVerified;
        private static POINT _anchor;
        private const uint TestMenu = 0x8003;

        internal static void TestPopup(int x, int y)
        {
            MenuVerified = false;
            PostMessage(_hWnd, TestMenu, (IntPtr)x, (IntPtr)y);
        }

        private static void Popup(POINT point)
        {
            if (_activeMenu != IntPtr.Zero) return;
            var menu = CreatePopupMenu();
            if (menu == IntPtr.Zero) { Enqueue(PetTrayAction.Menu, point.x, point.y); return; }
            _activeMenu = menu;
            _anchor = point;
            try
            {
                AppendMenu(menu, 0, (UIntPtr)1, "桌面成员");
                AppendMenu(menu, 0, (UIntPtr)2, "显示桌宠");
                AppendMenu(menu, 0, (UIntPtr)3, "最小化到托盘");
                AppendMenu(menu, 0x800, UIntPtr.Zero, null);
                AppendMenu(menu, 0, (UIntPtr)4, "退出");
                SetForegroundWindow(_hWnd);
                // TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_RIGHTALIGN | TPM_BOTTOMALIGN
                int choice = TrackPopupMenuEx(menu, 0x12A, point.x, point.y, _hWnd, IntPtr.Zero);
                PostMessage(_hWnd, 0, IntPtr.Zero, IntPtr.Zero);
                if (!_testingMenu && choice >= 1 && choice <= 4)
                    Enqueue(choice == 1 ? PetTrayAction.Menu : choice == 2 ? PetTrayAction.ShowPet :
                        choice == 3 ? PetTrayAction.Hide : PetTrayAction.Quit, point.x, point.y);
            }
            finally
            {
                DestroyMenu(menu);
                _activeMenu = IntPtr.Zero;
            }
        }

        private static void CheckPopup()
        {
            if (GetMenuItemRect(IntPtr.Zero, _activeMenu, 0, out var first) &&
                GetMenuItemRect(IntPtr.Zero, _activeMenu, 4, out var last))
            {
                var dx = Math.Max(first.left - _anchor.x, _anchor.x - last.right);
                var dy = Math.Max(first.top - _anchor.y, _anchor.y - last.bottom);
                MenuVerified = dx < 40 && dy < 120 && first.top < last.bottom;
                PetLog.Write($"Tray popup: cursor={_anchor.x},{_anchor.y} items={first.left},{first.top}..{last.right},{last.bottom} adjacent={MenuVerified}");
            }
            EndMenu();
        }

        private static void AddIcon()
        {
            if (_hWnd == IntPtr.Zero) return;
            var data = new NOTIFYICONDATA
            {
                cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATA)),
                hWnd = _hWnd,
                uID = IconId,
                uFlags = NifMessage | NifIcon | NifTip,
                uCallbackMessage = (int)WmAppTray,
                // LoadIcon 返回系统共享句柄，不能交给 DestroyIcon。
                hIcon = _hIcon != IntPtr.Zero ? _hIcon : LoadIcon(IntPtr.Zero, new IntPtr(32512)),
                szTip = _tooltip
            };
            if (!Shell_NotifyIcon(NimAdd, ref data))
            {
                PetLog.Write("Tray: NIM_ADD failed, size=" + data.cbSize);
                _iconAdded = false;
                return;
            }
            _iconAdded = true;
            PetLog.Write("Tray: icon added, hicon=" + _hIcon);
        }

        private static void RemoveIcon()
        {
            if (!_iconAdded || _hWnd == IntPtr.Zero) return;
            var data = new NOTIFYICONDATA
            {
                cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATA)),
                hWnd = _hWnd,
                uID = IconId
            };
            Shell_NotifyIcon(NimDelete, ref data);
            _iconAdded = false;
        }

        private static IntPtr ExtractAppIcon()
        {
            try
            {
                using (var process = Process.GetCurrentProcess())
                {
                    if (ExtractIconEx(process.MainModule.FileName, 0, IntPtr.Zero, out var icon, 1) == 1
                        && icon != IntPtr.Zero)
                        return icon;
                }
            }
            catch (Exception e) { PetLog.Write("Tray: extract exe icon failed " + e.Message); }
            PetLog.Write("Tray: using system fallback icon");
            return IntPtr.Zero;
        }
    }
}
