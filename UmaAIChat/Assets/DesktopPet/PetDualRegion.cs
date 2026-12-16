#if PET_DUAL_P0 || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace DesktopPet
{
    // 固定大小的宿主只保留几个矩形。区域在角色移动时更新，空隙始终交回桌面。
    internal sealed class PetDualRegion
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Bounds { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Point { public int x, y; }

        [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action, uint param, out Bounds bounds, uint flags);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hwnd, ref Point point);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int x1, int y1, int x2, int y2);
        [DllImport("gdi32.dll")] private static extern int CombineRgn(IntPtr dest, IntPtr a, IntPtr b, int mode);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);

        public static Rect WorkArea()
        {
            Bounds b;
            if (!SystemParametersInfoW(0x0030, 0, out b, 0))
                throw new InvalidOperationException("SPI_GETWORKAREA");
            return new Rect(b.left, GetSystemMetrics(1) - b.bottom, b.right - b.left, b.bottom - b.top);
        }

        public static bool Hits(Vector2 position)
        {
            var hwnd = PetWindowStyle.MainWindow;
            var pt = new Point { x = (int)position.x, y = Screen.height - 1 - (int)position.y };
            return hwnd != IntPtr.Zero && ClientToScreen(hwnd, ref pt) && WindowFromPoint(pt) == hwnd;
        }

        private readonly List<RectInt> _last = new List<RectInt>();
        private readonly List<RectInt> _next = new List<RectInt>();
        private IntPtr _window;

        public void Add(Rect rect, int height)
        {
            _next.Add(new RectInt(Mathf.RoundToInt(rect.x), height - Mathf.RoundToInt(rect.yMax),
                Mathf.RoundToInt(rect.width), Mathf.RoundToInt(rect.height)));
        }

        public bool Apply()
        {
            var hwnd = PetWindowStyle.MainWindow;
            if (hwnd == IntPtr.Zero || _next.Count == 0) return false;
            bool same = hwnd == _window && _last.Count == _next.Count;
            for (int i = 0; same && i < _next.Count; i++) same = _last[i].Equals(_next[i]);
            if (same) { _next.Clear(); return true; }

            var combined = CreateRectRgn(0, 0, 0, 0);
            if (combined == IntPtr.Zero) return false;
            try
            {
                foreach (var r in _next)
                {
                    var part = CreateRectRgn(r.xMin, r.yMin, r.xMax, r.yMax);
                    if (part == IntPtr.Zero) return false;
                    try { if (CombineRgn(combined, combined, part, 2) == 0) return false; } // RGN_OR
                    finally { DeleteObject(part); }
                }
                if (SetWindowRgn(hwnd, combined, true) == 0) return false;
                combined = IntPtr.Zero; // 成功后句柄归 Windows
                _window = hwnd;
                _last.Clear();
                _last.AddRange(_next);
                return true;
            }
            finally
            {
                _next.Clear();
                if (combined != IntPtr.Zero) DeleteObject(combined);
            }
        }
    }
}
#endif
