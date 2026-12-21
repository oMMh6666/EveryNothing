using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace EveryNothing
{
    /// <summary>“资源管理器追踪”用到的 Win32 声明与轻量辅助（不向任何目标进程注入代码）。</summary>
    internal static class W32
    {
        public const int GA_ROOT = 2;
        public const int GW_OWNER = 4;

        public const int WM_QUIT = 0x0012;
        public const int WM_RBUTTONDOWN = 0x0204;
        public const int WM_RBUTTONUP = 0x0205;
        public const int WM_RBUTTONDBLCLK = 0x0206;

        public const int HC_ACTION = 0;
        public const int WH_MOUSE_LL = 14;
        public const int EVENT_SYSTEM_FOREGROUND = 0x0003;
        public const int WINEVENT_OUTOFCONTEXT = 0x0000;

        public const uint INPUT_MOUSE = 0;
        public const uint INPUT_KEYBOARD = 1;
        public const uint KEYEVENTF_KEYUP = 0x0002;
        public const uint KEYEVENTF_UNICODE = 0x0004;
        public const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        public const uint MOUSEEVENTF_RIGHTUP = 0x0010;

        public const ushort VK_RETURN = 0x0D;
        public const ushort VK_CONTROL = 0x11;
        public const ushort VK_A = 0x41;
        public const ushort VK_L = 0x4C;

        public const int SW_RESTORE = 9;

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public UIntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public POINT pt;
            public uint lPrivate;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct INPUTUNION
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public INPUTUNION u;
        }

        public delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
        public delegate bool EnumChildProc(IntPtr hwnd, IntPtr lParam);
        public delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);
        public delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowText(IntPtr hwnd, StringBuilder sb, int max);

        [DllImport("user32.dll")]
        public static extern IntPtr GetAncestor(IntPtr hwnd, int flags);

        [DllImport("user32.dll")]
        public static extern IntPtr GetWindow(IntPtr hwnd, int cmd);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hwnd);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hwnd);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumChildWindows(IntPtr parent, EnumChildProc cb, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

        [DllImport("user32.dll")]
        public static extern IntPtr WindowFromPoint(POINT pt);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hwnd, int cmd);

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        public static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("dwmapi.dll")]
        public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT rect, int size);

        [DllImport("user32.dll")]
        public static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmod,
            WinEventDelegate proc, uint idProcess, uint idThread, uint flags);

        [DllImport("user32.dll")]
        public static extern bool UnhookWinEvent(IntPtr hook);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr hmod, uint threadId);

        [DllImport("user32.dll")]
        public static extern bool UnhookWindowsHookEx(IntPtr hook);

        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);

        [DllImport("user32.dll")]
        public static extern bool TranslateMessage(ref MSG msg);

        [DllImport("user32.dll")]
        public static extern IntPtr DispatchMessage(ref MSG msg);

        [DllImport("user32.dll")]
        public static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr GetModuleHandle(string name);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint count, INPUT[] inputs, int size);

        [DllImport("user32.dll")]
        public static extern uint MapVirtualKey(uint code, uint mapType);

        public static string ClassName(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return "";
                StringBuilder sb = new StringBuilder(256);
                int n = GetClassName(hwnd, sb, sb.Capacity);
                return n > 0 ? sb.ToString(0, n) : "";
            }
            catch { return ""; }
        }

        public static string Title(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return "";
                StringBuilder sb = new StringBuilder(512);
                int n = GetWindowText(hwnd, sb, sb.Capacity);
                return n > 0 ? sb.ToString(0, n) : "";
            }
            catch { return ""; }
        }

        public static IntPtr RootWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return IntPtr.Zero;
            try
            {
                IntPtr r = GetAncestor(hwnd, GA_ROOT);
                return r != IntPtr.Zero ? r : hwnd;
            }
            catch { return hwnd; }
        }

        public static IntPtr OwnerWindow(IntPtr hwnd)
        {
            try { return hwnd == IntPtr.Zero ? IntPtr.Zero : GetWindow(hwnd, GW_OWNER); }
            catch { return IntPtr.Zero; }
        }

        public static uint GetPid(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return 0;
            try { uint pid; GetWindowThreadProcessId(hwnd, out pid); return pid; }
            catch { return 0; }
        }

        public static RECT GetRect(IntPtr hwnd)
        {
            try
            {
                RECT r;
                if (hwnd != IntPtr.Zero && GetWindowRect(hwnd, out r)) return r;
            }
            catch { }
            return new RECT();
        }

        /// <summary>Z 序枚举所有顶层窗口（最靠前的在前）。</summary>
        public static List<IntPtr> TopLevelWindows()
        {
            List<IntPtr> list = new List<IntPtr>();
            try
            {
                EnumWindows((h, l) => { list.Add(h); return true; }, IntPtr.Zero);
            }
            catch { }
            return list;
        }

        public static HashSet<string> ChildClassNames(IntPtr root)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                EnumChildWindows(root, (h, l) =>
                {
                    string c = ClassName(h);
                    if (c.Length > 0) set.Add(c);
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return set;
        }

        public static List<IntPtr> ChildWindows(IntPtr root)
        {
            List<IntPtr> list = new List<IntPtr>();
            try { EnumChildWindows(root, (h, l) => { list.Add(h); return true; }, IntPtr.Zero); } catch { }
            return list;
        }

        public static bool EnsureForeground(IntPtr root, int timeoutMs)
        {
            try
            {
                if (root == IntPtr.Zero || !IsWindow(root)) return false;
                if (RootWindow(GetForegroundWindow()) == root) return true;
                if (IsIconic(root)) ShowWindow(root, SW_RESTORE);
                SetForegroundWindow(root);
                int deadline = Environment.TickCount + Math.Max(50, timeoutMs);
                while (unchecked(deadline - Environment.TickCount) > 0)
                {
                    if (RootWindow(GetForegroundWindow()) == root) return true;
                    System.Threading.Thread.Sleep(20);
                }
                return RootWindow(GetForegroundWindow()) == root;
            }
            catch { return false; }
        }

        public static W32.INPUT KeyInput(ushort vk, bool up)
        {
            W32.INPUT inp = new W32.INPUT();
            inp.type = W32.INPUT_KEYBOARD;
            inp.u.ki.wVk = vk;
            inp.u.ki.wScan = (ushort)(MapVirtualKey(vk, 0) & 0xFFFF);
            inp.u.ki.dwFlags = up ? W32.KEYEVENTF_KEYUP : 0;
            inp.u.ki.time = 0;
            inp.u.ki.dwExtraInfo = IntPtr.Zero;
            return inp;
        }

        public static W32.INPUT UnicodeInput(ushort unit, bool up)
        {
            W32.INPUT inp = new W32.INPUT();
            inp.type = W32.INPUT_KEYBOARD;
            inp.u.ki.wVk = 0;
            inp.u.ki.wScan = unit;
            inp.u.ki.dwFlags = W32.KEYEVENTF_UNICODE | (up ? W32.KEYEVENTF_KEYUP : 0);
            inp.u.ki.time = 0;
            inp.u.ki.dwExtraInfo = IntPtr.Zero;
            return inp;
        }

        public static W32.INPUT MouseInput(uint flags, UIntPtr extraInfo)
        {
            W32.INPUT inp = new W32.INPUT();
            inp.type = W32.INPUT_MOUSE;
            inp.u.mi.dx = 0;
            inp.u.mi.dy = 0;
            inp.u.mi.mouseData = 0;
            inp.u.mi.dwFlags = flags;
            inp.u.mi.time = 0;
            inp.u.mi.dwExtraInfo = unchecked((IntPtr)(long)extraInfo.ToUInt64());
            return inp;
        }

        public static bool SendInputs(W32.INPUT[] inputs)
        {
            if (inputs == null || inputs.Length == 0) return true;
            try
            {
                int size = Marshal.SizeOf(typeof(W32.INPUT));
                uint sent = SendInput((uint)inputs.Length, inputs, size);
                return sent == inputs.Length;
            }
            catch { return false; }
        }
    }
}