/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SiaDeskServer;

/// Слежение за мышью: видно, какую кнопку человек нажал и когда.
/// Нужно, чтобы отличить «открыл меню правой кнопкой» от «нажал Вставить левой»:
/// Проводник просит данные буфера и в том, и в другом случае.
internal static class MouseWatch
{
    private const int WH_MOUSE_LL = 14;

    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_MBUTTONUP = 0x0208;

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookExW(int idHook, HookProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetModuleHandleW(string? name);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hwnd, System.Text.StringBuilder name, int size);

    private static string ClassOf(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return "";

        var builder = new System.Text.StringBuilder(256);
        GetClassNameW(hwnd, builder, builder.Capacity);
        return builder.ToString();
    }

    private static HookProc? _hook;     // держим ссылку, иначе сборщик мусора уберёт делегат
    private static IntPtr _handle = IntPtr.Zero;

    /// Когда последний раз нажимали левую кнопку (мс от старта системы).
    public static long LastLeftClick { get; private set; }

    /// Когда последний раз нажимали правую кнопку.
    public static long LastRightClick { get; private set; }

    public static int LeftClicks { get; private set; }
    public static int RightClicks { get; private set; }

    /// Вешать хук нужно в том же потоке, где крутится цикл сообщений.
    public static void Start()
    {
        if (_handle != IntPtr.Zero) return;

        try
        {
            _hook = Hook;
            _handle = SetWindowsHookExW(WH_MOUSE_LL, _hook, GetModuleHandleW(null), 0);

            if (_handle == IntPtr.Zero)
                Program.Log("мышь: хук не установлен, код " + Marshal.GetLastWin32Error());
            else
                Program.Log("мышь: слежение включено");
        }
        catch (Exception ex)
        {
            Program.Log("мышь: " + ex.Message);
        }
    }

    public static void Stop()
    {
        if (_handle == IntPtr.Zero) return;

        try { UnhookWindowsHookEx(_handle); } catch { }
        _handle = IntPtr.Zero;
    }

    private static IntPtr Hook(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            try
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                var now = Environment.TickCount64;
                var where = " (" + info.pt.X + "," + info.pt.Y + ")";

                switch ((int)wParam)
                {
                    case WM_LBUTTONDOWN:
                        LastLeftClick = now;
                        LeftClicks++;
                        Program.Log("мышь: ЛЕВАЯ кнопка нажата" + where);
                        break;

                    case WM_LBUTTONUP:
                        Program.Log("мышь: ЛЕВАЯ кнопка отпущена" + where);
                        break;

                    case WM_RBUTTONDOWN:
                        LastRightClick = now;
                        RightClicks++;
                        Program.Log("мышь: ПРАВАЯ кнопка нажата" + where);

                        // Передачу больше не запускаем правым кликом: данные просим
                        // в момент вставки, когда известна папка-получатель.
                        break;

                    case WM_RBUTTONUP:
                        Program.Log("мышь: ПРАВАЯ кнопка отпущена" + where);
                        break;

                    case WM_MBUTTONDOWN:
                        Program.Log("мышь: средняя кнопка нажата" + where);
                        break;

                    case WM_MBUTTONUP:
                        Program.Log("мышь: средняя кнопка отпущена" + where);
                        break;
                }
            }
            catch { }
        }

        return CallNextHookEx(_handle, code, wParam, lParam);
    }
}
