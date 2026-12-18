using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace EveryNothing
{
    /// <summary>
    /// 轻量诊断记录：异常发生时把概要追加到 exe 旁边的 debug\debug.log，
    /// 同目录下再生成一份带编号的详细快照（异常堆栈、进程/系统信息、界面与搜索状态、最近事件轨迹）。
    /// 所有写入都吞掉自身异常，绝不影响主程序。
    /// </summary>
    internal static class DebugDiag
    {
        private const int MaxEvents = 300;
        private const long MaxLogBytes = 2 * 1024 * 1024;
        private const int MaxSnapshotFiles = 200;
        private const int RepeatSuppressMs = 10000;

        private static readonly object fileLock = new object();
        private static readonly object throttleLock = new object();
        private static readonly ConcurrentQueue<string> events = new ConcurrentQueue<string>();
        private static readonly Dictionary<string, int> lastSignatureTick = new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly string sessionId = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        private static Func<string> contextProvider;
        private static int reportSeq;
        private static bool initialized;
        private static DateTime startedAt = DateTime.Now;

        public static string DebugDir
        {
            get { return Path.Combine(Config.AppDir, "debug"); }
        }

        public static string LogPath
        {
            get { return Path.Combine(DebugDir, "debug.log"); }
        }

        public static void Init()
        {
            if (initialized) return;
            initialized = true;
            startedAt = DateTime.Now;
            Event("app", "启动会话 " + sessionId + "，exe=" + ExecutablePath() + "，参数=" + SafeCommandLine());
        }

        /// <summary>由主窗口提供状态快照函数；返回多行文本。</summary>
        public static void SetContextProvider(Func<string> provider)
        {
            contextProvider = provider;
        }

        /// <summary>打开/关闭运行追踪（ini 里 debug_trace=1）。打开后 Trace 会把关键动作落盘到 debug\debug.log。</summary>
        public static void EnableTrace(bool on)
        {
            traceEnabled = on;
        }

        private static bool traceEnabled;

        /// <summary>记录关键动作：始终进内存轨迹；开了追踪时同时追加到 debug\debug.log（自身异常全部吞掉）。</summary>
        public static void Trace(string category, string message)
        {
            Event(category, message);
            if (!traceEnabled) return;
            try
            {
                lock (fileLock)
                {
                    Directory.CreateDirectory(DebugDir);
                    string logPath = LogPath;
                    try
                    {
                        FileInfo fi = new FileInfo(logPath);
                        if (fi.Exists && fi.Length > MaxLogBytes)
                        {
                            string old = Path.Combine(DebugDir, "debug.old.log");
                            if (File.Exists(old)) File.Delete(old);
                            File.Move(logPath, old);
                        }
                    }
                    catch { }
                    File.AppendAllText(logPath,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + (category ?? "?") + "] " + (message ?? "") + Environment.NewLine,
                        new UTF8Encoding(false));
                }
            }
            catch { }
        }

        /// <summary>记录一条内存中的事件轨迹（异常快照里会带上最近的事件）。不写磁盘，开销极小。</summary>
        public static void Event(string category, string message)
        {
            try
            {
                string line = DateTime.Now.ToString("HH:mm:ss.fff") + " [" + (category ?? "?") + "] " + (message ?? "");
                events.Enqueue(line);
                string dummy;
                while (events.Count > MaxEvents && events.TryDequeue(out dummy)) { }
            }
            catch { }
        }

        /// <summary>记录异常并返回本次报告编号；相同异常短时间内重复出现会被合并，返回 null。</summary>
        public static string Report(Exception ex, string source)
        {
            if (ex == null) return null;
            try
            {
                string sig = BuildSignature(ex, source);
                int now = Environment.TickCount;
                lock (throttleLock)
                {
                    int last;
                    if (lastSignatureTick.TryGetValue(sig, out last) && unchecked(now - last) < RepeatSuppressMs)
                        return null;
                    if (lastSignatureTick.Count > 128) lastSignatureTick.Clear();
                    lastSignatureTick[sig] = now;
                }

                int seq = Interlocked.Increment(ref reportSeq);
                string id = "E-" + sessionId + "-" + seq.ToString("000");
                string fileName = id + ".txt";
                string detailPath = Path.Combine(DebugDir, fileName);

                string body = BuildDetailReport(id, ex, source);
                string logLine = BuildLogLine(id, ex, source, fileName);

                lock (fileLock)
                {
                    try
                    {
                        Directory.CreateDirectory(DebugDir);
                        File.WriteAllText(detailPath, body, new UTF8Encoding(false));
                    }
                    catch { }

                    try
                    {
                        string logPath = LogPath;
                        try
                        {
                            FileInfo fi = new FileInfo(logPath);
                            if (fi.Exists && fi.Length > MaxLogBytes)
                            {
                                string old = Path.Combine(DebugDir, "debug.old.log");
                                if (File.Exists(old)) File.Delete(old);
                                File.Move(logPath, old);
                            }
                        }
                        catch { }
                        File.AppendAllText(logPath, logLine + Environment.NewLine, new UTF8Encoding(false));
                    }
                    catch { }

                    try { PruneSnapshots(); } catch { }
                }
                return id;
            }
            catch
            {
                return null;
            }
        }

        private static string BuildSignature(Exception ex, string source)
        {
            string frame = "";
            try
            {
                string st = ex.StackTrace ?? "";
                int nl = st.IndexOf('\n');
                frame = (nl >= 0 ? st.Substring(0, nl) : st).Trim();
            }
            catch { }
            return (source ?? "") + "|" + ex.GetType().FullName + "|" + frame;
        }

        private static string BuildLogLine(string id, Exception ex, string source, string detailFile)
        {
            string msg = (ex.Message ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (msg.Length > 300) msg = msg.Substring(0, 300) + "…";
            string frame = "";
            try
            {
                string st = ex.StackTrace ?? "";
                string[] lines = st.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length > 0) frame = lines[0].Trim();
            }
            catch { }
            if (frame.Length > 260) frame = frame.Substring(0, 260) + "…";
            StringBuilder sb = new StringBuilder();
            sb.Append('[').Append(id).Append("] ");
            sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
            sb.Append("  [").Append(source ?? "unknown").Append("]  ");
            sb.Append(ex.GetType().FullName).Append(": ").Append(msg);
            if (frame.Length > 0) sb.Append("  @ ").Append(frame);
            sb.Append("  | 详情: debug\\").Append(detailFile);
            return sb.ToString();
        }

        private static string BuildDetailReport(string id, Exception ex, string source)
        {
            StringBuilder sb = new StringBuilder(8192);
            sb.AppendLine("================ EveryNothing Debug Report ================");
            sb.AppendLine("报告编号: " + id);
            sb.AppendLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  (UTC " + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff") + ")");
            sb.AppendLine("来源: " + (source ?? "unknown"));
            try { sb.AppendLine("线程: id=" + Thread.CurrentThread.ManagedThreadId + "，名称=" + (Thread.CurrentThread.Name ?? "") + "，IsThreadPool=" + Thread.CurrentThread.IsThreadPoolThread + "，Apartment=" + Thread.CurrentThread.GetApartmentState()); } catch { }
            sb.AppendLine();
            sb.AppendLine("---------------- 异常 ----------------");
            try { sb.AppendLine(ex.ToString()); } catch { sb.AppendLine(ex.GetType().FullName + ": " + ex.Message); }
            sb.AppendLine();
            sb.AppendLine("---------------- 进程与系统 ----------------");
            AppendProcessInfo(sb);
            sb.AppendLine();
            sb.AppendLine("---------------- 程序与界面状态 ----------------");
            try
            {
                Func<string> cp = contextProvider;
                string ctx = cp != null ? cp() : "(未注册状态提供者)";
                if (string.IsNullOrEmpty(ctx)) ctx = "(空)";
                sb.AppendLine(ctx);
            }
            catch (Exception ce)
            {
                sb.AppendLine("(读取界面状态失败: " + ce.GetType().Name + ": " + ce.Message + ")");
            }
            sb.AppendLine();
            sb.AppendLine("---------------- 最近事件轨迹（旧 → 新）----------------");
            try
            {
                string[] arr = events.ToArray();
                for (int i = 0; i < arr.Length; i++) sb.AppendLine(arr[i]);
            }
            catch { }
            sb.AppendLine();
            sb.AppendLine("================ End ================");
            return sb.ToString();
        }

        private static void AppendProcessInfo(StringBuilder sb)
        {
            try
            {
                Process p = Process.GetCurrentProcess();
                sb.AppendLine("PID: " + p.Id + "   进程名: " + p.ProcessName);
                sb.AppendLine("可执行文件: " + ExecutablePath());
                sb.AppendLine("命令行: " + SafeCommandLine());
                sb.AppendLine("程序版本: " + SafeVersion());
                sb.AppendLine("启动时间: " + startedAt.ToString("yyyy-MM-dd HH:mm:ss") + "   已运行: " + FormatSpan(DateTime.Now - startedAt));
                sb.AppendLine("工作目录: " + SafeCurrentDirectory());
                sb.AppendLine("操作系统: " + Environment.OSVersion.VersionString);
                sb.AppendLine("进程架构: " + (Environment.Is64BitProcess ? "x64" : "x86") + "   系统架构: " + (Environment.Is64BitOperatingSystem ? "x64" : "x86"));
                sb.AppendLine(".NET: " + Environment.Version);
                sb.AppendLine("CPU 逻辑核心: " + Environment.ProcessorCount + "   系统启动: " + SafeBootTime());
                sb.AppendLine("区域: " + Thread.CurrentThread.CurrentCulture.Name + " / UI " + Thread.CurrentThread.CurrentUICulture.Name);
                sb.AppendLine("用户: " + SafeUser() + "   管理员: " + IsAdmin());
                sb.AppendLine("会话/交互: Session=" + SafeSessionId() + "   交互桌面=" + Environment.UserInteractive + "   远程会话=" + SafeRemoteSession());
                try
                {
                    p.Refresh();
                    sb.AppendLine("内存: WorkingSet=" + FormatBytes(p.WorkingSet64) + "   Private=" + FormatBytes(p.PrivateMemorySize64)
                        + "   Paged=" + FormatBytes(p.PagedMemorySize64) + "   Virtual=" + FormatBytes(p.VirtualMemorySize64));
                    sb.AppendLine("GC: Heap=" + FormatBytes(GC.GetTotalMemory(false)) + "   Gen0/1/2=" + GC.CollectionCount(0) + "/" + GC.CollectionCount(1) + "/" + GC.CollectionCount(2));
                    sb.AppendLine("线程数: " + p.Threads.Count + "   句柄数: " + p.HandleCount);
                }
                catch { }
                sb.AppendLine("AppContext BaseDirectory: " + SafeBaseDir());
            }
            catch (Exception e)
            {
                sb.AppendLine("(读取进程信息失败: " + e.Message + ")");
            }
        }

        private static void PruneSnapshots()
        {
            try
            {
                string[] files = Directory.GetFiles(DebugDir, "E-*.txt");
                if (files.Length <= MaxSnapshotFiles) return;
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                int remove = files.Length - MaxSnapshotFiles;
                for (int i = 0; i < remove; i++)
                {
                    try { File.Delete(files[i]); } catch { }
                }
            }
            catch { }
        }

        private static string ExecutablePath()
        {
            try { return Assembly.GetExecutingAssembly().Location; } catch { }
            try { return Process.GetCurrentProcess().MainModule.FileName; } catch { return ""; }
        }

        private static string SafeVersion()
        {
            try { return Assembly.GetExecutingAssembly().GetName().Version.ToString(); } catch { return ""; }
        }

        private static string SafeCommandLine()
        {
            try { return Environment.CommandLine ?? ""; } catch { return ""; }
        }

        private static string SafeCurrentDirectory()
        {
            try { return Environment.CurrentDirectory ?? ""; } catch { return ""; }
        }

        private static string SafeBaseDir()
        {
            try { return AppDomain.CurrentDomain.BaseDirectory ?? ""; } catch { return ""; }
        }

        private static string SafeBootTime()
        {
            try { return DateTime.Now.Subtract(TimeSpan.FromMilliseconds(Environment.TickCount & int.MaxValue)).ToString("yyyy-MM-dd HH:mm:ss"); } catch { return ""; }
        }

        private static string SafeUser()
        {
            try { return Environment.UserDomainName + "\\" + Environment.UserName; } catch { return ""; }
        }

        private static bool IsAdmin()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal pr = new WindowsPrincipal(id);
                    return pr.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        private static string SafeSessionId()
        {
            try { return Process.GetCurrentProcess().SessionId.ToString(); } catch { return "?"; }
        }

        private static string SafeRemoteSession()
        {
            try { return GetSystemMetrics(0x1000) != 0 ? "是" : "否"; } catch { return "?"; }
        }

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        private static string FormatBytes(long n)
        {
            if (n >= 1024L * 1024 * 1024) return (n / 1024.0 / 1024.0 / 1024.0).ToString("0.00") + " GB";
            if (n >= 1024L * 1024) return (n / 1024.0 / 1024.0).ToString("0.0") + " MB";
            if (n >= 1024) return (n / 1024.0).ToString("0.0") + " KB";
            return n + " B";
        }

        private static string FormatSpan(TimeSpan t)
        {
            if (t.TotalHours >= 1) return ((int)t.TotalHours) + "h" + t.Minutes + "m" + t.Seconds + "s";
            if (t.TotalMinutes >= 1) return t.Minutes + "m" + t.Seconds + "s";
            return t.Seconds + "s";
        }
    }
}