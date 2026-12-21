using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace EveryNothing
{
    internal sealed class NativeNavigationResult
    {
        public bool Ok;
        public bool FolderOk;
        public bool FileOk;
        public int Code;
        public int Extra;
        public string Detail;
    }

    /// <summary>
    /// 原生 Hook 桥（方案 B，参考 Listary Quick Switch）：
    ///   启动 Hooks 目录下的 EveryNothingHookHost32/64.exe，创建共享内存；
    ///   对标准文件对话框所在线程注入 EveryNothingHook32/64.dll，
    ///   注入后的 DLL 子类化对话框窗口，C# 通过注册消息通知其在目标进程内
    ///   用 IShellBrowser::BrowseObject 直接导航，无需操作地址栏。
    /// </summary>
    internal sealed class NativeHookBridge : IDisposable
    {
        private const string LogTag = "native";

        private const int OFF_READY32 = 0;
        private const int OFF_HOST32 = 4;
        private const int OFF_READY64 = 8;
        private const int OFF_HOST64 = 12;
        private const int OFF_TARGET = 16;
        private const int OFF_CMD = 20;
        private const int OFF_RESULT = 24;
        private const int OFF_DATALEN = 28;
        private const int OFF_EXTRA = 32;
        private const int OFF_DATA = 64;
        private const int SHARED_SIZE = 65536;
        private const int DATA_MAX = SHARED_SIZE - OFF_DATA;

        private const int HOST_CMD_HOOK_DIALOG = 10;
        private const int HOST_CMD_SHUTDOWN = 11;

        private const int CMD_NAVIGATE = 2;
        private const int CMD_SET_FILENAME = 3;

        private const uint FILE_MAP_ALL_ACCESS = 0xF001F;
        private const uint PAGE_READWRITE = 0x04;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const uint SMTO_BLOCK = 0x0001;
        private const uint SMTO_ABORTIFHUNG = 0x0002;

        private readonly object sync = new object();
        private IntPtr hMap = IntPtr.Zero;
        private IntPtr view = IntPtr.Zero;
        private string mapName;
        private uint hostMsg;
        private uint cmdMsg;
        private Process proc64;
        private Process proc32;
        private int hostHwnd64;
        private int hostHwnd32;
        private bool ready64;
        private bool ready32;
        private bool started;
        private bool disposed;
        private readonly HashSet<long> hookedDialogs = new HashSet<long>();

        public bool IsReady { get; private set; }
        public string InitDetail { get; private set; }

        public bool TryStart()
        {
            lock (sync)
            {
                if (started) return IsReady;
                started = true;
                try
                {
                    string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                    string hooksDir = Path.Combine(baseDir, "Hooks");
                    string exe64 = Path.Combine(hooksDir, "EveryNothingHookHost64.exe");
                    string exe32 = Path.Combine(hooksDir, "EveryNothingHookHost32.exe");
                    bool have64 = File.Exists(exe64);
                    bool have32 = File.Exists(exe32);
                    if (!have64 && !have32)
                    {
                        InitDetail = "Hooks 目录缺少 EveryNothingHookHost64/32.exe";
                        DebugDiag.Trace(LogTag, "init failed: " + InitDetail);
                        return false;
                    }

                    hostMsg = (uint)RegisterWindowMessageW("EveryNothingHookHostMessage_v1");
                    cmdMsg = (uint)RegisterWindowMessageW("EveryNothingHookCommand_v1");
                    if (hostMsg == 0 || cmdMsg == 0)
                    {
                        InitDetail = "RegisterWindowMessage 失败 err=" + Marshal.GetLastWin32Error();
                        DebugDiag.Trace(LogTag, "init failed: " + InitDetail);
                        return false;
                    }

                    mapName = "Local\\EveryNothingHookMem_" + Process.GetCurrentProcess().Id + "_"
                        + Guid.NewGuid().ToString("N").Substring(0, 8);
                    hMap = CreateFileMappingW(new IntPtr(-1), IntPtr.Zero, PAGE_READWRITE, 0, (uint)SHARED_SIZE, mapName);
                    if (hMap == IntPtr.Zero)
                    {
                        InitDetail = "CreateFileMapping 失败 err=" + Marshal.GetLastWin32Error();
                        DebugDiag.Trace(LogTag, "init failed: " + InitDetail);
                        return false;
                    }
                    view = MapViewOfFile(hMap, FILE_MAP_ALL_ACCESS, 0, 0, new UIntPtr((uint)SHARED_SIZE));
                    if (view == IntPtr.Zero)
                    {
                        InitDetail = "MapViewOfFile 失败 err=" + Marshal.GetLastWin32Error();
                        DebugDiag.Trace(LogTag, "init failed: " + InitDetail);
                        return false;
                    }
                    for (int i = 0; i < SHARED_SIZE; i += 4) Marshal.WriteInt32(view, i, 0);

                    int pid = Process.GetCurrentProcess().Id;
                    if (have64) proc64 = StartHost(exe64, pid);
                    if (have32) proc32 = StartHost(exe32, pid);

                    // 等待两个 HookHost 就绪
                    Stopwatch sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 1800)
                    {
                        if (have64 && Marshal.ReadInt32(view, OFF_READY64) != 0 && hostHwnd64 == 0)
                            hostHwnd64 = Marshal.ReadInt32(view, OFF_HOST64);
                        if (have32 && Marshal.ReadInt32(view, OFF_READY32) != 0 && hostHwnd32 == 0)
                            hostHwnd32 = Marshal.ReadInt32(view, OFF_HOST32);
                        ready64 = have64 && hostHwnd64 != 0;
                        ready32 = have32 && hostHwnd32 != 0;
                        if ((!have64 || ready64) && (!have32 || ready32)) break;
                        Thread.Sleep(50);
                    }
                    if (hostHwnd64 == 0 && have64) hostHwnd64 = Marshal.ReadInt32(view, OFF_HOST64);
                    if (hostHwnd32 == 0 && have32) hostHwnd32 = Marshal.ReadInt32(view, OFF_HOST32);
                    ready64 = have64 && hostHwnd64 != 0;
                    ready32 = have32 && hostHwnd32 != 0;
                    IsReady = ready64 || ready32;
                    InitDetail = "host64=" + (hostHwnd64 != 0 ? "0x" + hostHwnd64.ToString("X") : "none")
                        + " host32=" + (hostHwnd32 != 0 ? "0x" + hostHwnd32.ToString("X") : "none")
                        + " show64=" + ready64 + " show32=" + ready32;
                    DebugDiag.Trace(LogTag, "init " + (IsReady ? "ok" : "failed") + " " + InitDetail);
                    return IsReady;
                }
                catch (Exception ex)
                {
                    InitDetail = ex.GetType().Name + ": " + ex.Message;
                    DebugDiag.Trace(LogTag, "init exception: " + InitDetail);
                    return false;
                }
            }
        }

        private Process StartHost(string exePath, int parentPid)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exePath;
                psi.Arguments = "\"" + mapName + "\" " + parentPid.ToString();
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process p = Process.Start(psi);
                DebugDiag.Trace(LogTag, "host_started bit=" + (exePath.Contains("64") ? "64" : "32") + " pid=" + (p != null ? p.Id : 0));
                return p;
            }
            catch (Exception ex)
            {
                DebugDiag.Trace(LogTag, "host start failed " + exePath + ": " + ex.Message);
                return null;
            }
        }

        private bool IsTarget32(IntPtr hwnd)
        {
            try
            {
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0) return false;
                IntPtr hp = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (hp == IntPtr.Zero) return false;
                try
                {
                    bool wow;
                    if (IsWow64Process(hp, out wow)) return wow;
                }
                finally { CloseHandle(hp); }
            }
            catch { }
            return false;
        }

        public bool HookDialog(IntPtr dialogHwnd, out string detail)
        {
            lock (sync)
            {
                return HookDialogLocked(dialogHwnd, out detail);
            }
        }

        private bool HookDialogLocked(IntPtr dialogHwnd, out string detail)
        {
            detail = "";
            if (disposed) { detail = "bridge_disposed"; return false; }
            if (!IsReady || view == IntPtr.Zero) { detail = "bridge_not_ready " + InitDetail; return false; }
            long key = dialogHwnd.ToInt64();
            if (hookedDialogs.Contains(key))
            {
                detail = "already_hooked";
                return true;
            }
            bool want32 = IsTarget32(dialogHwnd);
            int host = want32 ? hostHwnd32 : hostHwnd64;
            if (host == 0)
            {
                detail = "host_missing bit=" + (want32 ? "32" : "64");
                return false;
            }
            WriteInt32(OFF_TARGET, unchecked((int)dialogHwnd.ToInt64()));
            WriteInt32(OFF_RESULT, 0);
            WriteInt32(OFF_EXTRA, 0);
            WriteInt32(OFF_CMD, HOST_CMD_HOOK_DIALOG);
            Thread.MemoryBarrier();
            IntPtr outv;
            IntPtr ok = SendMessageTimeoutW(new IntPtr(host), hostMsg, IntPtr.Zero, IntPtr.Zero,
                SMTO_ABORTIFHUNG | SMTO_BLOCK, 3500, out outv);
            int err = Marshal.GetLastWin32Error();
            int res = ReadInt32(OFF_RESULT);
            int extra = ReadInt32(OFF_EXTRA);
            if (ok == IntPtr.Zero)
            {
                detail = "host_timeout err=" + err + " res=" + res + " extra=" + extra;
                DebugDiag.Trace(LogTag, "hook fail hwnd=0x" + dialogHwnd.ToInt64().ToString("X") + " " + detail);
                return false;
            }
            if (res != 1)
            {
                detail = "host_res=" + res + " extra=" + extra + " bit=" + (want32 ? "32" : "64");
                DebugDiag.Trace(LogTag, "hook fail hwnd=0x" + dialogHwnd.ToInt64().ToString("X") + " " + detail);
                return false;
            }
            hookedDialogs.Add(key);
            detail = "hooked bit=" + (want32 ? "32" : "64");
            DebugDiag.Trace(LogTag, "hook ok hwnd=0x" + dialogHwnd.ToInt64().ToString("X") + " " + detail);
            return true;
        }

        public NativeNavigationResult Navigate(IntPtr dialogHwnd, string folder, string fileName)
        {
            lock (sync)
            {
                NativeNavigationResult r = new NativeNavigationResult();
                if (disposed || view == IntPtr.Zero)
                {
                    r.Detail = "bridge_disposed";
                    return r;
                }
                string hookDetail;
                if (!HookDialogLocked(dialogHwnd, out hookDetail))
                {
                    r.Detail = "hook:" + hookDetail;
                    return r;
                }

                // 1) 导航目录
                if (!WriteString(OFF_DATA, folder))
                {
                    r.Detail = "folder_too_long";
                    return r;
                }
                WriteInt32(OFF_RESULT, -9999);
                WriteInt32(OFF_EXTRA, 0);
                WriteInt32(OFF_CMD, CMD_NAVIGATE);
                Thread.MemoryBarrier();
                IntPtr outv;
                IntPtr ok = SendMessageTimeoutW(dialogHwnd, cmdMsg, IntPtr.Zero, IntPtr.Zero,
                    SMTO_ABORTIFHUNG | SMTO_BLOCK, 3500, out outv);
                int err = Marshal.GetLastWin32Error();
                r.Code = ReadInt32(OFF_RESULT);
                r.Extra = ReadInt32(OFF_EXTRA);
                if (ok == IntPtr.Zero)
                {
                    r.Detail = "nav_timeout err=" + err;
                    return r;
                }
                if (r.Code != 0)
                {
                    r.Detail = "nav_code=" + r.Code + " extra=" + r.Extra;
                    return r;
                }
                r.FolderOk = true;

                // 2) 文件名（若目标为文件）
                if (!string.IsNullOrEmpty(fileName))
                {
                    Thread.Sleep(70);
                    if (!WriteString(OFF_DATA, fileName))
                    {
                        r.Detail = "filename_too_long";
                        return r;
                    }
                    WriteInt32(OFF_RESULT, -9999);
                    WriteInt32(OFF_EXTRA, 0);
                    WriteInt32(OFF_CMD, CMD_SET_FILENAME);
                    Thread.MemoryBarrier();
                    ok = SendMessageTimeoutW(dialogHwnd, cmdMsg, IntPtr.Zero, IntPtr.Zero,
                        SMTO_ABORTIFHUNG | SMTO_BLOCK, 2500, out outv);
                    err = Marshal.GetLastWin32Error();
                    r.Code = ReadInt32(OFF_RESULT);
                    r.Extra = ReadInt32(OFF_EXTRA);
                    if (ok == IntPtr.Zero)
                    {
                        r.Detail = "filename_timeout err=" + err;
                        return r;
                    }
                    if (r.Code != 0)
                    {
                        r.Detail = "filename_code=" + r.Code + " extra=" + r.Extra;
                        return r;
                    }
                    r.FileOk = true;
                }
                else
                {
                    r.FileOk = true;
                }

                r.Ok = r.FolderOk && r.FileOk;
                r.Detail = "ok folder=" + folder + (string.IsNullOrEmpty(fileName) ? "" : " file=" + fileName);
                return r;
            }
        }

        public bool SetFileName(IntPtr dialogHwnd, string fileName, out string detail)
        {
            lock (sync)
            {
                detail = "";
                if (disposed || view == IntPtr.Zero) { detail = "bridge_disposed"; return false; }
                string hookDetail;
                if (!HookDialogLocked(dialogHwnd, out hookDetail)) { detail = hookDetail; return false; }
                if (!WriteString(OFF_DATA, fileName)) { detail = "filename_too_long"; return false; }
                WriteInt32(OFF_RESULT, -9999);
                WriteInt32(OFF_EXTRA, 0);
                WriteInt32(OFF_CMD, CMD_SET_FILENAME);
                Thread.MemoryBarrier();
                IntPtr outv;
                IntPtr ok = SendMessageTimeoutW(dialogHwnd, cmdMsg, IntPtr.Zero, IntPtr.Zero,
                    SMTO_ABORTIFHUNG | SMTO_BLOCK, 2500, out outv);
                int code = ReadInt32(OFF_RESULT);
                int extra = ReadInt32(OFF_EXTRA);
                if (ok == IntPtr.Zero) { detail = "timeout"; return false; }
                detail = "code=" + code + " extra=" + extra;
                return code == 0;
            }
        }

        private void WriteInt32(int offset, int value)
        {
            if (view != IntPtr.Zero) Marshal.WriteInt32(view, offset, value);
        }

        private int ReadInt32(int offset)
        {
            return view != IntPtr.Zero ? Marshal.ReadInt32(view, offset) : 0;
        }

        private bool WriteString(int offset, string s)
        {
            if (view == IntPtr.Zero) return false;
            if (s == null) s = "";
            byte[] bytes = Encoding.Unicode.GetBytes(s + "\0");
            if (bytes.Length > DATA_MAX) return false;
            Marshal.Copy(bytes, 0, new IntPtr(view.ToInt64() + offset), bytes.Length);
            return true;
        }

        public void Dispose()
        {
            lock (sync)
            {
                if (disposed) return;
                disposed = true;
                IsReady = false;
                try
                {
                    if (view != IntPtr.Zero && hostMsg != 0)
                    {
                        if (hostHwnd64 != 0)
                        {
                            WriteInt32(OFF_CMD, HOST_CMD_SHUTDOWN);
                            IntPtr outv;
                            SendMessageTimeoutW(new IntPtr(hostHwnd64), hostMsg, IntPtr.Zero, IntPtr.Zero,
                                SMTO_ABORTIFHUNG | SMTO_BLOCK, 300, out outv);
                        }
                        if (hostHwnd32 != 0)
                        {
                            WriteInt32(OFF_CMD, HOST_CMD_SHUTDOWN);
                            IntPtr outv;
                            SendMessageTimeoutW(new IntPtr(hostHwnd32), hostMsg, IntPtr.Zero, IntPtr.Zero,
                                SMTO_ABORTIFHUNG | SMTO_BLOCK, 300, out outv);
                        }
                    }
                }
                catch { }
                try { if (proc64 != null && !proc64.HasExited) proc64.WaitForExit(250); } catch { }
                try { if (proc32 != null && !proc32.HasExited) proc32.WaitForExit(250); } catch { }
                try { if (proc64 != null && !proc64.HasExited) proc64.Kill(); } catch { }
                try { if (proc32 != null && !proc32.HasExited) proc32.Kill(); } catch { }
                try { if (view != IntPtr.Zero) { UnmapViewOfFile(view); view = IntPtr.Zero; } } catch { }
                try { if (hMap != IntPtr.Zero) { CloseHandle(hMap); hMap = IntPtr.Zero; } } catch { }
                try { if (proc64 != null) proc64.Dispose(); } catch { }
                try { if (proc32 != null) proc32.Dispose(); } catch { }
            }
        }

        // ---- P/Invoke ----
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileMappingW(IntPtr hFile, IntPtr lpFileMappingAttributes, uint flProtect,
            uint dwMaximumSizeHigh, uint dwMaximumSizeLow, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr MapViewOfFile(IntPtr hFileMappingObject, uint dwDesiredAccess,
            uint dwFileOffsetHigh, uint dwFileOffsetLow, UIntPtr dwNumberOfBytesToMap);

        [DllImport("kernel32.dll")]
        private static extern bool UnmapViewOfFile(IntPtr lpBaseAddress);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool IsWow64Process(IntPtr hProcess, out bool wow64Process);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessageW(string lpString);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeoutW(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam,
            uint fuFlags, uint uTimeout, out IntPtr lpdwResult);
    }
}