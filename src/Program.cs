using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace EveryNothing
{
    internal static class Program
    {
        private static Mutex singleInstance;

        [STAThread]
        private static int Main(string[] args)
        {
            bool console;
            string query = GetArg(args, "--query", out console);
            if (HasArg(args, "--synth"))
            {
                AttachParentConsole();
                int n;
                bool d2;
                string s = GetArg(args, "--synth", out d2);
                if (!int.TryParse(s, out n)) n = 6000000;
                return GenerateSynthetic(n);
            }
            if (HasArg(args, "--scan") || HasArg(args, "--typeseq") || query != null)
                return RunConsole(args, query);

            DebugDiag.Init();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => LogError(e.Exception, "Application.ThreadException");
            AppDomain.CurrentDomain.UnhandledException += (s, e) => LogError(e.ExceptionObject as Exception, "AppDomain.UnhandledException");
            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                try { DebugDiag.Report(e.Exception, "TaskScheduler.UnobservedTaskException"); } catch { }
                try { e.SetObserved(); } catch { }
            };
            
            // 单例按程序所在目录区分：不同目录（不同 config.json）的拷贝可各自独立运行，互不唤醒干扰
            string instanceKey = BuildInstanceKey(Config.AppDir);
            bool createdNew;
            singleInstance = CreateSingletonMutex(instanceKey, out createdNew);
            if (!createdNew)
            {
                // 同一目录已经有实例在运行：用事件叫醒它并立刻退出
                if (!SignalExisting(instanceKey)) ActivateExisting();
                return 0;
            }

            Application.AddMessageFilter(new InputGuard());

            Config cfg = Config.Load();
            SearchEngine.MaxThreads = cfg.SearchThreads;
            MainForm form = new MainForm(cfg);
            EventWaitHandle showEvent = CreateShowEvent(instanceKey);
            if (showEvent != null)
            {
                Thread waiter = new Thread(() =>
                {
                    try
                    {
                        while (true)
                        {
                            if (!showEvent.WaitOne()) continue;
                            // 等到主窗口句柄就绪再把“显示”投递到 UI 线程
                            for (int i = 0; i < 100 && !form.IsHandleCreated; i++) Thread.Sleep(30);
                            if (!form.IsHandleCreated) continue;
                            try { form.BeginInvoke(new Action(form.BeginInvokeShowFromTray)); } catch { }
                        }
                    }
                    catch { }
                });
                waiter.IsBackground = true;
                waiter.Start();
            }
            try
            {
                Application.Run(form);
            }
            catch (Exception ex)
            {
                LogError(ex, "Application.Run");
                return 1;
            }
            DebugDiag.Event("app", "正常退出");
            GC.KeepAlive(showEvent);
            GC.KeepAlive(singleInstance);
            return 0;
        }

        private const string ShowEventName = @"EveryNothing_ShowEvent_9C1F";

        /// <summary>用程序目录生成稳定的短哈希，让不同目录的拷贝拥有各自独立的单例/唤醒事件。</summary>
        private static string BuildInstanceKey(string dir)
        {
            string s = (dir ?? "").TrimEnd('\\', '/').ToLowerInvariant();
            ulong h = 14695981039346656037UL;
            foreach (char ch in s)
            {
                h ^= ch;
                h *= 1099511628211UL;
            }
            return h.ToString("X16");
        }

        private static EventWaitHandle CreateShowEvent(string key)
        {
            string name = ShowEventName + "_" + key;
            try { return new EventWaitHandle(false, EventResetMode.AutoReset, @"Global\" + name); }
            catch { }
            try { return new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + name); }
            catch { return null; }
        }

        /// <summary>第二实例：打开同目录的事件并 Set() 一下，已有实例的等待线程会立刻恢复主窗口。</summary>
        private static bool SignalExisting(string key)
        {
            string name = ShowEventName + "_" + key;
            string[] names = { @"Global\" + name, @"Local\" + name };
            foreach (string n in names)
            {
                try
                {
                    using (EventWaitHandle ev = EventWaitHandle.OpenExisting(n))
                    {
                        ev.Set();
                        return true;
                    }
                }
                catch { }
            }
            return false;
        }

        /// <summary>按程序目录命名的互斥体做单例：Global\ 前缀才能跨登录会话生效；普通用户无权限时退回 Local\。</summary>
        private static Mutex CreateSingletonMutex(string key, out bool createdNew)
        {
            string name = @"EveryNothing_SingleInstance_9C1F_" + key;
            try
            {
                return new Mutex(true, @"Global\" + name, out createdNew);
            }
            catch (UnauthorizedAccessException)
            {
                // Global\ 被占用但当前用户打开不了（别的会话已运行）→ 当作已有实例；否则退回 Local\
                bool globalExists = false;
                try { using (Mutex.OpenExisting(@"Global\" + name)) globalExists = true; } catch { }
                if (globalExists) { createdNew = false; return null; }
                try { return new Mutex(true, @"Local\" + name, out createdNew); }
                catch { createdNew = true; return null; }
            }
            catch
            {
                try { return new Mutex(true, @"Local\" + name, out createdNew); }
                catch { createdNew = true; return null; }
            }
        }

        private static void LogError(Exception ex, string source)
        {
            string id = DebugDiag.Report(ex, source ?? "unknown");
            try
            {
                string extra = id != null ? "\n\n调试信息已写入 debug\\debug.log（" + id + "）" : "";
                MessageBox.Show("程序出错：" + (ex == null ? "未知错误" : ex.Message) + extra, "EveryNothing");
            }
            catch { }
        }

        private static bool HasArg(string[] args, string name)
        {
            foreach (string a in args) if (string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string GetArg(string[] args, string name, out bool found)
        {
            found = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                    return i + 1 < args.Length ? args[i + 1] : "";
                }
            }
            return null;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
        private delegate bool EnumWindowsProc(IntPtr h, IntPtr l);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);

        /// <summary>已有实例时把它的主窗口叫出来（哪怕它藏在系统托盘里）。
        /// 只发消息，由已有实例自己延迟显示并套上防点击穿透保护，绝不在新进程里直接 ShowWindow
        /// （否则窗口会瞬间出现在鼠标下方，同一击的抬起落到菜单栏上，看起来就像“点了图标弹出菜单”）。</summary>
        private static void ActivateExisting()
        {
            try
            {
                int showMsg = Native.RegisterWindowMessage(MainForm.ShowWindowMessageName);
                int selfPid = Process.GetCurrentProcess().Id;
                string selfName = Process.GetCurrentProcess().ProcessName;
                IntPtr found = IntPtr.Zero;
                IntPtr fallback = IntPtr.Zero;
                EnumWindows((h, l) =>
                {
                    uint pid;
                    GetWindowThreadProcessId(h, out pid);
                    if ((int)pid == selfPid) return true;
                    try
                    {
                        Process p = Process.GetProcessById((int)pid);
                        if (!string.Equals(p.ProcessName, selfName, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                    catch { return true; }
                    StringBuilder title = new StringBuilder(256);
                    GetWindowText(h, title, 256);
                    // 只认主窗口（标题 = EveryNothing）；NotifyIcon 的隐藏助手窗口没有标题，不能碰
                    if (string.Equals(title.ToString(), "EveryNothing", StringComparison.Ordinal)) { found = h; return false; }
                    if (fallback == IntPtr.Zero && title.Length > 0)
                    {
                        StringBuilder sb = new StringBuilder(256);
                        GetClassName(h, sb, 256);
                        if (sb.ToString().StartsWith("WindowsForms10.Window", StringComparison.Ordinal)) fallback = h;
                    }
                    return true;
                }, IntPtr.Zero);
                IntPtr target = found != IntPtr.Zero ? found : fallback;
                if (target == IntPtr.Zero) target = FindWindow(null, "EveryNothing");
                if (target != IntPtr.Zero && showMsg != 0)
                {
                    // 已有实例可能在启动过程中还没进入消息循环，重试几次
                    for (int i = 0; i < 20; i++)
                    {
                        if (Native.PostMessage(target, showMsg, IntPtr.Zero, IntPtr.Zero)) break;
                        Thread.Sleep(100);
                    }
                }
            }
            catch { }
        }

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);
        [DllImport("kernel32.dll")]
        private static extern bool AllocConsole();

        private static void AttachParentConsole()
        {
            if (!AttachConsole(-1)) AllocConsole();
            try
            {
                System.IO.StreamWriter so = new System.IO.StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
                so.AutoFlush = true;
                Console.SetOut(so);
                System.IO.StreamWriter se = new System.IO.StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false));
                se.AutoFlush = true;
                Console.SetError(se);
            }
            catch { }
        }

        /// <summary>生成合成索引，用于百万级性能自测。</summary>
        private static int GenerateSynthetic(int n)
        {
            Console.WriteLine("生成合成索引 " + n.ToString("N0") + " 项…");
            Stopwatch sw = Stopwatch.StartNew();
            NodeStore store = new NodeStore(n + 1024);
            long nowFt = DateTime.Now.ToFileTime();
            int root = store.Add("S:\\", -1, true, 0, nowFt, nowFt, nowFt, 0x10);
            string[] exts = { "pdf", "docx", "xlsx", "jpg", "png", "txt", "dwg", "zip", "mp4", "cs" };
            string[] words = { "合同", "报表", "设计图", "会议纪要", "预算", "invoice", "report", "design", "照片", "备份" };
            Random rnd = new Random(12345);
            int perDir = 120;
            int dirIdx = -1, inDir = 0, dirCount = 0;
            for (int i = 0; i < n - 1; i++)
            {
                if (inDir == 0)
                {
                    dirCount++;
                    dirIdx = store.Add("部门" + (dirCount % 500) + "_" + (dirCount / 500), root, true, 0, nowFt, nowFt, nowFt, 0x10);
                    inDir = perDir;
                }
                inDir--;
                string ext = exts[rnd.Next(exts.Length)];
                string nm = words[rnd.Next(words.Length)] + "_" + i + "." + ext;
                long mt = nowFt - (long)rnd.Next(0, 200000) * 10000000L;
                store.Add(nm, dirIdx, false, rnd.Next(1024, 50 * 1024 * 1024), mt, mt - 10000000L * 100, mt, 0x20);
            }
            FileIndex idx = store.ToIndex();
            idx.Roots = new[] { "S:\\" };
            idx.ScannedAt = DateTime.Now.Ticks;
            sw.Stop();
            Console.WriteLine("内存构建完成 " + sw.Elapsed.TotalSeconds.ToString("0.0") + " 秒，写入磁盘…");
            sw.Restart();
            IndexIO.Save(Config.IndexPath, idx);
            sw.Stop();
            long size = 0;
            try { size = new System.IO.FileInfo(Config.IndexPath).Length; } catch { }
            Console.WriteLine("索引文件 " + (size / 1048576) + " MB，写盘 " + sw.Elapsed.TotalSeconds.ToString("0.0") + " 秒");
            return 0;
        }

        /// <summary>控制台模式：仅用于自检/压测，不显示界面。</summary>
        private static int RunConsole(string[] args, string query)
        {
            AttachParentConsole();
            Config cfg = Config.Load();
            SearchEngine.MaxThreads = cfg.SearchThreads;
            try { if (!Console.IsOutputRedirected) Console.OutputEncoding = Encoding.UTF8; } catch { }
            FileIndex idx = null;
            bool full = HasArg(args, "--full");
            if (!full) idx = IndexIO.Load(Config.IndexPath);

            if (HasArg(args, "--scan") || idx == null)
            {
                ScanProgress prog = new ScanProgress();
                Stopwatch sw = Stopwatch.StartNew();
                bool verbose = HasArg(args, "--verbose");
                if (verbose)
                {
                    Thread reporter = new Thread(() =>
                    {
                        while (!prog.Finished)
                        {
                            Thread.Sleep(2000);
                            if (prog.Finished) break;
                            Console.WriteLine("  节点 " + Interlocked.Read(ref prog.Nodes).ToString("N0")
                                + "  目录 " + Interlocked.Read(ref prog.Dirs).ToString("N0")
                                + "  复用 " + Interlocked.Read(ref prog.ReusedDirs).ToString("N0")
                                + "  " + (prog.CurrentDir ?? ""));
                        }
                    });
                    reporter.IsBackground = true;
                    reporter.Start();
                }
                int th = cfg.ScanThreads;
                bool dummy;
                string thArg = GetArg(args, "--threads", out dummy);
                if (thArg != null) { int tv; if (int.TryParse(thArg, out tv)) th = tv; }
                idx = Scanner.Build(cfg.Roots, idx, prog, CancellationToken.None, th);
                sw.Stop();
                Console.WriteLine("扫描完成: " + idx.Count.ToString("N0") + " 项, 目录 " + prog.Dirs.ToString("N0")
                    + ", 复用 " + prog.ReusedDirs.ToString("N0") + ", 耗时 " + sw.Elapsed.TotalSeconds.ToString("0.0") + " 秒");
                try { IndexIO.Save(Config.IndexPath, idx); Console.WriteLine("索引已保存"); }
                catch (Exception ex) { Console.WriteLine("保存失败: " + ex.Message); }
                if (query == null)
                {
                    long size = 0;
                    try { size = new System.IO.FileInfo(Config.IndexPath).Length; } catch { }
                    Console.WriteLine("索引文件: " + (size / 1024 / 1024) + " MB");
                    return 0;
                }
            }

            bool dummyLive;
            string liveArg = GetArg(args, "--live", out dummyLive);
            if (liveArg != null && idx != null)
            {
                bool nf;
                int ch = LivePatch.Apply(idx, liveArg.Split('|'), out nf);
                Console.WriteLine("live changed=" + ch + " needFull=" + nf + " count=" + idx.Count);
            }
            bool dummyCat;
            string catName = GetArg(args, "--category", out dummyCat);
            CompiledQuery.CategoryFilter catFilter = cfg.BuildCategoryFilter(catName);
            CompiledQuery q = CompiledQuery.Parse(query, cfg.MatchPath, cfg.Filter, catFilter);
            // 模拟逐字输入：每敲一个字符分别测“增量收窄（只筛上一轮结果）”和“从名称顺序全量重扫”
            bool dummyTs;
            string typeSeq = GetArg(args, "--typeseq", out dummyTs);
            if (typeSeq != null && idx != null)
            {
                int[] nameOrder = SearchEngine.Identity(idx.Count);
                SearchEngine.Sort(nameOrder, SearchEngine.MakeComparator(idx, 0, false));
                Stopwatch tmask = Stopwatch.StartNew();
                SearchEngine.EnsureFilterMask(idx, CompiledQuery.Parse("", cfg.MatchPath, cfg.Filter));
                Console.WriteLine("  (过滤掩码构建 " + tmask.ElapsedMilliseconds + " ms)");
                int[] prev = null;
                string prevText = null;
                for (int len = 1; len <= typeSeq.Length; len++)
                {
                    string prefix = typeSeq.Substring(0, len);
                    CompiledQuery pq = CompiledQuery.Parse(prefix, cfg.MatchPath, cfg.Filter, catFilter);
                    Stopwatch t2 = Stopwatch.StartNew();
                    int[] tres;
                    string mode;
                    if (prev != null && CompiledQuery.CanNarrow(CompiledQuery.Parse(prevText, cfg.MatchPath, cfg.Filter, catFilter), pq))
                    {
                        tres = SearchEngine.SearchOrdered(idx, pq, prev, CancellationToken.None);
                        mode = "增量";
                    }
                    else
                    {
                        tres = SearchEngine.SearchOrdered(idx, pq, nameOrder, CancellationToken.None);
                        mode = "全量";
                    }
                    t2.Stop();
                    Console.WriteLine("  \"" + prefix + "\": 命中 " + tres.Length.ToString("N0") + " 项, " + mode + " " + t2.ElapsedMilliseconds + " ms");
                    prev = tres;
                    prevText = prefix;
                }
                return 0;
            }
            Stopwatch t = Stopwatch.StartNew();
            int[] res;
            long searchMs, sortMs;
            if (cfg.SortColumn == 0 && !cfg.SortDesc)
            {
                // 与界面一致：预先按名称排好全量顺序，搜索时直接在有序序列上筛选，无需再排序
                int[] nameOrder = SearchEngine.Identity(idx.Count);
                SearchEngine.Sort(nameOrder, SearchEngine.MakeComparator(idx, 0, false));
                t.Restart();
                res = SearchEngine.SearchOrdered(idx, q, nameOrder, CancellationToken.None);
                t.Stop();
                searchMs = t.ElapsedMilliseconds;
                sortMs = 0;
            }
            else
            {
                res = SearchEngine.Search(idx, q, CancellationToken.None);
                t.Stop();
                searchMs = t.ElapsedMilliseconds;
                t.Restart();
                SearchEngine.Sort(res, SearchEngine.MakeComparator(idx, cfg.SortColumn, cfg.SortDesc));
                t.Stop();
                sortMs = t.ElapsedMilliseconds;
            }
            Console.WriteLine("查询 \"" + query + "\": 命中 " + res.Length.ToString("N0") + " 项, 搜索 "
                + searchMs + " ms, 排序 " + sortMs + " ms");
            int show = Math.Min(res.Length, 15);
            for (int i = 0; i < show; i++)
            {
                int n = res[i];
                Console.WriteLine("  " + idx.GetPath(n) + (idx.IsDir(n) ? "\\" : "   [" + FileIndex.FormatSize(idx.Size[n], false) + "]"));
            }
            return 0;
        }
    }
}


