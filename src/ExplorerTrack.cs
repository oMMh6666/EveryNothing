using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace EveryNothing
{
    /// <summary>当前在 EveryNothing 结果列表中聚焦（选中）的目录/文件。</summary>
    internal sealed class FocusedSelection
    {
        public string Path;
        public bool IsDir;
    }

    /// <summary>
    /// 资源管理器追踪服务（仅在“工具 → 资源管理器追踪”勾选时运行）：
    ///   1. 跟踪最后可用的资源管理器定位目录（ShellWindows COM，参考 HookSystemDialog 原型；窗口关闭后保留最后路径）；
    ///   2. 前台标准文件对话框打开时：若此前的前台窗口是本 APP 且列表聚焦了目录/文件 → 用该目录（文件则父目录+文件名），
    ///      否则回退到最后可用的资源管理器目录；
    ///   3. 在对话框空白处右键时可手动执行定位（原生 Hook 直接导航，失败回退旧 UIA 方式并填文件名）。
    /// 全部为本进程内 WinEventHook / 低级鼠标钩子 / 原生注入 / UIA，不向目标进程注入业务逻辑代码。
    /// </summary>
    internal sealed class ExplorerTrackService : IDisposable
    {
        private const string LogTag = "extrack";

        private enum WorkKind { Foreground, RightClick }

        private struct WorkItem
        {
            public WorkKind Kind;
            public IntPtr Hwnd;
            public int X;
            public int Y;
        }

        private sealed class DialogSnapshot
        {
            public bool OwnItem;
            public bool OwnApp;
            public string Path;
            public bool IsDir;
            public DateTime OpenedUtc;
        }

        private sealed class Decision
        {
            public string Source;
            public string Folder;
            public string FileName;
            public string Raw;
        }

        private readonly IntPtr mainHwnd;
        private readonly Func<FocusedSelection> selectionProvider;
        private readonly uint ownPid = (uint)Process.GetCurrentProcess().Id;
        private volatile bool disposed;

        // ---- 钩子线程 ----
        private Thread hookThread;
        private readonly ManualResetEventSlim hookReady = new ManualResetEventSlim(false);
        private uint hookThreadId;
        private IntPtr fgHook = IntPtr.Zero;
        private IntPtr mouseHook = IntPtr.Zero;
        private W32.WinEventDelegate fgProc;
        private W32.HookProc mouseProc;
        private IntPtr swallowUpFg = IntPtr.Zero;
        private volatile bool hookInstallOk;

        // ---- 工作线程（前台事件 / 右键 / 按钮 / UIA / 注入）----
        private readonly BlockingCollection<WorkItem> queue = new BlockingCollection<WorkItem>();
        private Thread workerThread;
        private IntPtr lastNonDialogRoot;
        private readonly Dictionary<IntPtr, DialogSnapshot> snapshots = new Dictionary<IntPtr, DialogSnapshot>();

        // ---- 轮询线程（STA，ShellWindows COM）----
        private readonly AutoResetEvent pollerRefresh = new AutoResetEvent(false);
        private readonly ManualResetEventSlim stopEvent = new ManualResetEventSlim(false);
        private Thread pollerThread;
        private readonly object explorerLock = new object();
        private string explorerPath;
        private IntPtr explorerHwnd;
        private int explorerMiss;
        private string explorerSource;
        private DateTime explorerUpdated = DateTime.MinValue;
        private dynamic shellApp;

        // ---- 原生 Hook（方案 B）----
        private NativeHookBridge nativeHook;
        private readonly Dictionary<IntPtr, string> lastAutoTargets = new Dictionary<IntPtr, string>();

        public ExplorerTrackService(IntPtr mainHwnd, Func<FocusedSelection> selectionProvider)
        {
            this.mainHwnd = mainHwnd;
            this.selectionProvider = selectionProvider;
        }

        public string CurrentExplorerPath()
        {
            lock (explorerLock) return explorerPath;
        }

        public void Start()
        {
            try
            {
                nativeHook = new NativeHookBridge();
                if (!nativeHook.TryStart())
                {
                    DebugDiag.Trace(LogTag, "native hook unavailable: " + nativeHook.InitDetail);
                }
            }
            catch (Exception ex)
            {
                DebugDiag.Trace(LogTag, "native hook create failed: " + ex.Message);
                nativeHook = null;
            }

            workerThread = new Thread(WorkerThreadMain);
            workerThread.IsBackground = true;
            workerThread.Name = "EveryNothing-ExplorerTrack-Worker";
            workerThread.SetApartmentState(ApartmentState.STA);
            workerThread.Start();

            pollerThread = new Thread(PollerThreadMain);
            pollerThread.IsBackground = true;
            pollerThread.Name = "EveryNothing-ExplorerTrack-Poller";
            pollerThread.SetApartmentState(ApartmentState.STA);
            pollerThread.Start();

            fgProc = OnWinEvent;
            mouseProc = OnMouseHook;
            hookThread = new Thread(HookThreadMain);
            hookThread.IsBackground = true;
            hookThread.Name = "EveryNothing-ExplorerTrack-Hook";
            hookThread.SetApartmentState(ApartmentState.MTA);
            hookThread.Start();
            hookReady.Wait(3000);
            DebugDiag.Trace(LogTag, "started hookOk=" + hookInstallOk + " hookThreadId=" + hookThreadId);
        }

        private void Enqueue(WorkItem item)
        {
            try
            {
                if (disposed) return;
                queue.Add(item);
            }
            catch { }
        }

        // ================================================================ 钩子线程

        private void HookThreadMain()
        {
            try
            {
                hookThreadId = W32.GetCurrentThreadId();
                fgHook = W32.SetWinEventHook((uint)W32.EVENT_SYSTEM_FOREGROUND, (uint)W32.EVENT_SYSTEM_FOREGROUND,
                    IntPtr.Zero, fgProc, 0, 0, (uint)W32.WINEVENT_OUTOFCONTEXT);
                mouseHook = W32.SetWindowsHookEx(W32.WH_MOUSE_LL, mouseProc, W32.GetModuleHandle(null), 0);
                hookInstallOk = fgHook != IntPtr.Zero && mouseHook != IntPtr.Zero;
                hookReady.Set();
                W32.MSG msg;
                while (W32.GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
                {
                    W32.TranslateMessage(ref msg);
                    W32.DispatchMessage(ref msg);
                }
            }
            catch (Exception ex)
            {
                try { DebugDiag.Trace(LogTag, "hook thread error: " + ex.Message); } catch { }
            }
            finally
            {
                try { if (mouseHook != IntPtr.Zero) { W32.UnhookWindowsHookEx(mouseHook); mouseHook = IntPtr.Zero; } } catch { }
                try { if (fgHook != IntPtr.Zero) { W32.UnhookWinEvent(fgHook); fgHook = IntPtr.Zero; } } catch { }
                try { hookReady.Set(); } catch { }
            }
        }

        private void OnWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            try
            {
                if (eventType != W32.EVENT_SYSTEM_FOREGROUND || hwnd == IntPtr.Zero) return;
                Enqueue(new WorkItem { Kind = WorkKind.Foreground, Hwnd = hwnd });
            }
            catch { }
        }

        private IntPtr OnMouseHook(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode < 0) return W32.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
                int msg = unchecked((int)(long)wParam);
                W32.MSLLHOOKSTRUCT info = (W32.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(W32.MSLLHOOKSTRUCT));
                if (info.dwExtraInfo == DialogNavigator.ReplayMagic)
                {
                    if (msg == W32.WM_RBUTTONDOWN || msg == W32.WM_RBUTTONDBLCLK) swallowUpFg = IntPtr.Zero;
                    return W32.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
                }
                if (msg == W32.WM_RBUTTONDOWN || msg == W32.WM_RBUTTONDBLCLK)
                {
                    swallowUpFg = IntPtr.Zero;
                    IntPtr fg = W32.GetForegroundWindow();
                    if (fg == IntPtr.Zero || !W32.IsWindowVisible(fg)) return W32.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
                    if (!string.Equals(W32.ClassName(fg), "#32770", StringComparison.Ordinal))
                        return W32.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
                    IntPtr hit = W32.WindowFromPoint(info.pt);
                    if (hit == IntPtr.Zero || W32.RootWindow(hit) != fg)
                        return W32.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
                    if (DialogDetector.Inspect(fg) == null)
                        return W32.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
                    // 标准文件对话框内的右键：先吞掉（避免弹出菜单），由工作线程判断是否空白区；不是空白区则补发右键
                    swallowUpFg = fg;
                    Enqueue(new WorkItem { Kind = WorkKind.RightClick, X = info.pt.X, Y = info.pt.Y });
                    return new IntPtr(1);
                }
                if (msg == W32.WM_RBUTTONUP && swallowUpFg != IntPtr.Zero)
                {
                    IntPtr expect = swallowUpFg;
                    swallowUpFg = IntPtr.Zero;
                    IntPtr fg = W32.GetForegroundWindow();
                    if (fg == expect) return new IntPtr(1);
                }
            }
            catch { }
            return W32.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        // ================================================================ 工作线程

        private void WorkerThreadMain()
        {
            try
            {
                IntPtr fg = W32.RootWindow(W32.GetForegroundWindow());
                if (fg != IntPtr.Zero && DialogDetector.Inspect(fg) == null) lastNonDialogRoot = fg;
            }
            catch { }
            try
            {
                foreach (WorkItem item in queue.GetConsumingEnumerable())
                {
                    try
                    {
                        if (item.Kind == WorkKind.Foreground) ProcessForeground(item.Hwnd);
                        else if (item.Kind == WorkKind.RightClick) ProcessRightClick(item.X, item.Y);
                    }
                    catch (Exception ex)
                    {
                        try { DebugDiag.Trace(LogTag, "worker " + item.Kind + " error: " + ex.GetType().Name + ": " + ex.Message); } catch { }
                    }
                }
            }
            catch { }
        }

        private void PruneSnapshots()
        {
            if (snapshots.Count == 0) return;
            List<IntPtr> dead = null;
            DateTime now = DateTime.UtcNow;
            foreach (KeyValuePair<IntPtr, DialogSnapshot> kv in snapshots)
            {
                bool old = (now - kv.Value.OpenedUtc).TotalHours > 2;
                if (old || !W32.IsWindow(kv.Key) || !W32.IsWindowVisible(kv.Key))
                {
                    if (dead == null) dead = new List<IntPtr>();
                    dead.Add(kv.Key);
                }
            }
            if (dead != null)
            {
                for (int i = 0; i < dead.Count; i++)
                {
                    snapshots.Remove(dead[i]);
                    lastAutoTargets.Remove(dead[i]);
                }
            }
        }

        private void TryAutoLocate(IntPtr root, Decision d)
        {
            if (d == null || string.IsNullOrEmpty(d.Folder)) return;
            string sig = d.Source + "|" + d.Folder + "|" + (d.FileName ?? "");
            string prev;
            if (lastAutoTargets.TryGetValue(root, out prev) && string.Equals(prev, sig, StringComparison.Ordinal))
                return;
            lastAutoTargets[root] = sig;
            DebugDiag.Trace(LogTag, "auto_focus hwnd=0x" + root.ToInt64().ToString("X") + " sig=" + sig);
            ExecuteJump(root, "auto_focus", "sig=" + sig);
        }

        private void ProcessForeground(IntPtr hwnd)
        {
            IntPtr root = W32.RootWindow(hwnd);
            if (root == IntPtr.Zero || !W32.IsWindow(root)) return;
            PruneSnapshots();

            DialogInfo info = DialogDetector.Inspect(root);
            if (info == null && W32.ClassName(root) == "#32770")
            {
                // 对话框刚被激活时子控件可能还没建好（DUIViewWndClassName 等稍后才出现），短暂重试
                for (int i = 0; i < 12; i++)
                {
                    Thread.Sleep(45);
                    if (!W32.IsWindow(root)) break;
                    if (W32.RootWindow(W32.GetForegroundWindow()) != root) break;
                    info = DialogDetector.Inspect(root);
                    if (info != null) break;
                }
            }
            if (info != null)
            {
                DialogSnapshot snap;
                if (!snapshots.TryGetValue(root, out snap))
                {
                    snap = new DialogSnapshot();
                    snap.OpenedUtc = DateTime.UtcNow;
                    // 判定规则：只看 EveryNothing 主窗口当前是否有窗体（未收进系统托盘）。
                    // 有窗体 → 用 EveryNothing 结果列表聚焦/选中的目录或文件；收进托盘（主窗口隐藏）→ 回退到最后可用的资源管理器目录。
                    bool dialogOwnProcess = W32.GetPid(root) == ownPid;
                    bool prevOwn = lastNonDialogRoot != IntPtr.Zero && W32.GetPid(lastNonDialogRoot) == ownPid;
                    bool mainShown = IsMainWindowShown();
                    bool fromOwn = mainShown;
                    snap.OwnApp = fromOwn;
                    if (fromOwn)
                    {
                        FocusedSelection sel = null;
                        try { sel = selectionProvider != null ? selectionProvider() : null; } catch { sel = null; }
                        if (sel != null && !string.IsNullOrEmpty(sel.Path))
                        {
                            snap.OwnItem = true;
                            snap.Path = sel.Path;
                            snap.IsDir = sel.IsDir;
                        }
                    }
                    snapshots[root] = snap;
                    DebugDiag.Trace(LogTag, "dialog_open hwnd=0x" + root.ToInt64().ToString("X") + " kind=" + info.Kind
                        + " title=\"" + info.Title + "\" dialogOwnPid=" + dialogOwnProcess + " prevForegroundOwn=" + prevOwn
                        + " mainVisible=" + mainShown
                        + " snapshot=" + (snap.OwnItem ? ((snap.IsDir ? "dir:" : "file:") + snap.Path) : (fromOwn ? "own_no_selection" : "none"))
                        + " explorer=" + (CurrentExplorerPath() ?? "(none)"));
                }
                Decision d = ResolveTarget(root);
                TryAutoLocate(root, d);
                return;
            }

            // 未能识别的 #32770 不要覆盖 lastNonDialogRoot（否则会污染“上一个前台软件”的判断）
            if (W32.ClassName(root) == "#32770") return;

            lastNonDialogRoot = root;
            if (IsExplorerRoot(root))
            {
                try { pollerRefresh.Set(); } catch { }
            }
            DebugDiag.Trace(LogTag, "foreground_non_dialog hwnd=0x" + root.ToInt64().ToString("X")
                + " class=" + W32.ClassName(root) + " own=" + (W32.GetPid(root) == ownPid));
        }

        /// <summary>EveryNothing 主窗口当前是否有窗体（收进系统托盘时 Hide() 会让 IsWindowVisible 变为 false）。</summary>
        private bool IsMainWindowShown()
        {
            try { return mainHwnd != IntPtr.Zero && W32.IsWindow(mainHwnd) && W32.IsWindowVisible(mainHwnd); }
            catch { return false; }
        }

        private Decision ResolveTarget(IntPtr dialogHwnd)
        {
            string ownPath = null;
            bool ownIsDir = false;
            DialogSnapshot snap = null;
            snapshots.TryGetValue(dialogHwnd, out snap);

            // 每次定位时按“当前”状态实时判定：收进托盘 → 只用资源管理器；有窗体 → 实时读取 EveryNothing 当前聚焦/选中的项。
            if (IsMainWindowShown())
            {
                FocusedSelection sel = null;
                try { sel = selectionProvider != null ? selectionProvider() : null; } catch { sel = null; }
                if (sel != null && !string.IsNullOrEmpty(sel.Path))
                {
                    if (snap != null)
                    {
                        snap.OwnItem = true;
                        snap.OwnApp = true;
                        snap.Path = sel.Path;
                        snap.IsDir = sel.IsDir;
                    }
                    ownPath = sel.Path;
                    ownIsDir = sel.IsDir;
                }
            }

            if (ownPath != null)
            {
                string norm = PathUtil.NormalizePathSyntax(ownPath);
                if (norm != null)
                {
                    if (ownIsDir)
                    {
                        Decision d = new Decision();
                        d.Source = "own_app_dir";
                        d.Folder = norm;
                        d.FileName = null;
                        d.Raw = ownPath;
                        return d;
                    }
                    string parent = PathUtil.ParentDir(norm);
                    if (parent != null)
                    {
                        Decision d = new Decision();
                        d.Source = "own_app_file";
                        d.Folder = parent;
                        d.FileName = System.IO.Path.GetFileName(norm);
                        d.Raw = ownPath;
                        return d;
                    }
                }
            }

            string ep = CurrentExplorerPath();
            if (!string.IsNullOrEmpty(ep))
            {
                string t = PathUtil.ResolveNavigationTarget(ep, true);
                if (t != null)
                {
                    Decision d = new Decision();
                    d.Source = "explorer";
                    d.Folder = t;
                    d.FileName = null;
                    d.Raw = ep;
                    return d;
                }
            }
            return null;
        }

        private void ProcessRightClick(int x, int y)
        {
            IntPtr fg = W32.RootWindow(W32.GetForegroundWindow());
            W32.POINT pt = new W32.POINT();
            pt.X = x; pt.Y = y;
            IntPtr hit = W32.WindowFromPoint(pt);
            if (fg == IntPtr.Zero || hit == IntPtr.Zero || W32.RootWindow(hit) != fg)
            {
                DialogNavigator.ReplayRightClick(x, y);
                return;
            }
            DialogInfo info = DialogDetector.Inspect(fg);
            if (info == null)
            {
                DialogNavigator.ReplayRightClick(x, y);
                return;
            }
            string why;
            bool blank = UiaProbe.IsBlank(fg, x, y, out why);
            if (!blank)
            {
                DebugDiag.Trace(LogTag, "rightclick_not_blank at=(" + x + "," + y + ") " + why);
                DialogNavigator.ReplayRightClick(x, y);
                return;
            }
            ExecuteJump(fg, "rightclick_blank", "(" + x + "," + y + ") " + why);
        }

        private void ExecuteJump(IntPtr dialogHwnd, string trigger, string detail)
        {
            Decision d = ResolveTarget(dialogHwnd);
            if (d == null)
            {
                DebugDiag.Trace(LogTag, "jump_no_target trigger=" + trigger + " detail=" + detail);
                return;
            }
            // 选择文件夹类对话框没有“文件名”输入框：本 APP 聚焦的是文件时也只定位到其父目录
            try
            {
                DialogInfo dinfo = DialogDetector.Inspect(dialogHwnd);
                if ((dinfo != null && dinfo.Kind == "folder") || DialogDetector.IsLegacyFolderBrowser(dialogHwnd) || UiaProbe.IsModernFolderPicker(dialogHwnd))
                    d.FileName = null;
            }
            catch { }
            Stopwatch sw = Stopwatch.StartNew();

            // 方案 B：优先用原生 Hook DLL 在目标进程内直接调用 IShellBrowser::BrowseObject
            if (nativeHook != null && nativeHook.IsReady)
            {
                NativeNavigationResult nr = null;
                for (int attempt = 0; attempt < 5; attempt++)
                {
                    nr = nativeHook.Navigate(dialogHwnd, d.Folder, d.FileName);
                    if (nr != null && nr.Ok) break;
                    // 对话框刚打开时 SHELLDLL_DefView / IShellBrowser 可能尚未就绪，短重试
                    if (nr != null && (nr.Code == 10 || nr.Code == 11))
                    {
                        Thread.Sleep(70);
                        continue;
                    }
                    break;
                }
                if (nr != null && nr.Ok)
                {
                    DebugDiag.Trace(LogTag, "jump trigger=" + trigger + " method=native source=" + d.Source + " raw=" + d.Raw
                        + " folder=" + d.Folder + " file=" + (d.FileName ?? "") + " state=ok ok=1"
                        + " ms=" + sw.ElapsedMilliseconds + " detail=" + nr.Detail);
                    return;
                }
                DebugDiag.Trace(LogTag, "native_nav_failed trigger=" + trigger + " folder=" + d.Folder
                    + " file=" + (d.FileName ?? "") + " code=" + (nr != null ? nr.Code : -999)
                    + " extra=" + (nr != null ? nr.Extra : 0)
                    + " folderOk=" + (nr != null && nr.FolderOk) + " detail=" + (nr != null ? nr.Detail : "null")
                    + " -> fallback UIA");
                // 原生导航失败：回退到旧 UIA 方式（保证功能可用）
            }

            NavOutcome outcome = DialogNavigator.Navigate(dialogHwnd, d.Folder, d.FileName);
            DebugDiag.Trace(LogTag, "jump trigger=" + trigger + " method=uia source=" + d.Source + " raw=" + d.Raw
                + " folder=" + d.Folder + " file=" + (d.FileName ?? "") + " state=" + outcome.State
                + " ok=" + (outcome.Ok.HasValue ? (outcome.Ok.Value ? "1" : "0") : "?")
                + " ms=" + sw.ElapsedMilliseconds + " detail=" + outcome.Detail);
        }

        // ================================================================ 轮询线程（资源管理器路径）

        private static bool IsExplorerRoot(IntPtr root)
        {
            if (root == IntPtr.Zero) return false;
            string c = W32.ClassName(root);
            return c == "CabinetWClass" || c == "ExploreWClass";
        }

        private static bool TrackedExplorerAlive(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            try
            {
                return W32.IsWindow(hwnd) && W32.IsWindowVisible(hwnd) && IsExplorerRoot(hwnd);
            }
            catch { return false; }
        }

        private static bool IsNonFilesystemExplorerTitle(string title)
        {
            string t = (title ?? "").Trim();
            if (t.Length == 0) return false;
            string[] suffixes = { " - 文件资源管理器", " - File Explorer" };
            foreach (string s in suffixes)
            {
                if (t.EndsWith(s, StringComparison.OrdinalIgnoreCase))
                {
                    t = t.Substring(0, t.Length - s.Length).Trim();
                    break;
                }
            }
            string l = t.ToLowerInvariant();
            switch (l)
            {
                case "此电脑":
                case "主文件夹":
                case "图库":
                case "网络":
                case "回收站":
                case "控制面板":
                case "快速访问":
                case "this pc":
                case "home":
                case "gallery":
                case "network":
                case "recycle bin":
                case "control panel":
                case "quick access":
                    return true;
            }
            return false;
        }

        private static string OneLine(string s)
        {
            return (s ?? "").Replace("\r", " ").Replace("\n", " ");
        }

        private Dictionary<IntPtr, string> QueryExplorerPaths()
        {
            Dictionary<IntPtr, string> map = new Dictionary<IntPtr, string>();
            try
            {
                if (shellApp == null)
                {
                    Type shellType = Type.GetTypeFromProgID("Shell.Application");
                    if (shellType == null) return map;
                    shellApp = Activator.CreateInstance(shellType);
                }
                dynamic windows = shellApp.Windows();
                if (windows == null) return map;
                int count = (int)windows.Count;
                for (int i = 0; i < count; i++)
                {
                    try
                    {
                        dynamic w = windows.Item(i);
                        if (w == null) continue;
                        long rawHwnd = Convert.ToInt64(w.HWND);
                        string url = "";
                        try { url = Convert.ToString(w.LocationURL) ?? ""; } catch { url = ""; }
                        string path = PathUtil.UrlToShellPath(url);
                        if (rawHwnd != 0 && path != null) map[new IntPtr(rawHwnd)] = path;
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                try { DebugDiag.Trace(LogTag, "shellwindows error: " + ex.GetType().Name + ": " + ex.Message); } catch { }
            }
            return map;
        }

        private void SetExplorer(IntPtr hwnd, string path, string source)
        {
            string normalized = PathUtil.NormalizePathSyntax(path);
            if (normalized == null) return;
            bool changed = false;
            lock (explorerLock)
            {
                if (!string.Equals(explorerPath, normalized, StringComparison.OrdinalIgnoreCase) || explorerHwnd != hwnd)
                {
                    changed = true;
                    explorerPath = normalized;
                    explorerHwnd = hwnd;
                    explorerSource = source;
                    explorerUpdated = DateTime.Now;
                }
            }
            if (changed)
            {
                DebugDiag.Trace(LogTag, "explorer_track source=" + source + " hwnd=0x" + hwnd.ToInt64().ToString("X")
                    + " path=" + normalized);
            }
        }

        private void ClearExplorerPath(string reason)
        {
            bool had;
            lock (explorerLock)
            {
                had = explorerPath != null;
                explorerPath = null;
                explorerHwnd = IntPtr.Zero;
                explorerMiss = 0;
            }
            if (had) DebugDiag.Trace(LogTag, "explorer_path_cleared reason=" + OneLine(reason));
        }

        private void ReapClosedExplorer()
        {
            IntPtr tracked;
            lock (explorerLock) tracked = explorerHwnd;
            if (tracked != IntPtr.Zero && !TrackedExplorerAlive(tracked))
            {
                lock (explorerLock)
                {
                    if (explorerHwnd == tracked) explorerHwnd = IntPtr.Zero;
                }
                DebugDiag.Trace(LogTag, "explorer_closed keep_last=" + (CurrentExplorerPath() ?? "(none)"));
            }
        }

        private void RefreshTrackedExplorer(string source)
        {
            IntPtr tracked;
            lock (explorerLock) tracked = explorerHwnd;
            if (tracked == IntPtr.Zero || !TrackedExplorerAlive(tracked)) return;
            Dictionary<IntPtr, string> map = QueryExplorerPaths();
            string path;
            if (map.TryGetValue(tracked, out path) && path != null) SetExplorer(tracked, path, source);
        }

        private void PollExplorerOnce()
        {
            ReapClosedExplorer();
            IntPtr fg = W32.RootWindow(W32.GetForegroundWindow());
            if (IsExplorerRoot(fg))
            {
                Dictionary<IntPtr, string> map = QueryExplorerPaths();
                string path;
                if (map.TryGetValue(fg, out path) && path != null)
                {
                    lock (explorerLock) explorerMiss = 0;
                    SetExplorer(fg, path, "poll_fg");
                    return;
                }
                string title = W32.Title(fg);
                if (IsNonFilesystemExplorerTitle(title))
                {
                    int miss;
                    lock (explorerLock) { explorerMiss++; miss = explorerMiss; }
                    if (miss >= 2) ClearExplorerPath("non_filesystem:" + title);
                }
                else
                {
                    lock (explorerLock) explorerMiss = 0;
                }
                return;
            }
            lock (explorerLock) explorerMiss = 0;
            RefreshTrackedExplorer("poll_bg");
        }

        private void InitializeExplorer()
        {
            try
            {
                IntPtr fg = W32.RootWindow(W32.GetForegroundWindow());
                if (IsExplorerRoot(fg))
                {
                    Dictionary<IntPtr, string> map = QueryExplorerPaths();
                    string path;
                    if (map.TryGetValue(fg, out path) && path != null) SetExplorer(fg, path, "init_fg");
                    else
                    {
                        string title = W32.Title(fg);
                        if (IsNonFilesystemExplorerTitle(title)) ClearExplorerPath("init_non_filesystem:" + title);
                    }
                }
                if (CurrentExplorerPath() == null)
                {
                    Dictionary<IntPtr, string> map = QueryExplorerPaths();
                    if (map.Count > 0)
                    {
                        List<IntPtr> tops = W32.TopLevelWindows();
                        for (int i = 0; i < tops.Count; i++)
                        {
                            IntPtr h = tops[i];
                            if (!IsExplorerRoot(h)) continue;
                            if (!W32.IsWindowVisible(h) || W32.IsIconic(h)) continue;
                            string path;
                            if (map.TryGetValue(h, out path) && path != null)
                            {
                                SetExplorer(h, path, "init_topmost");
                                break;
                            }
                        }
                    }
                }
                DebugDiag.Trace(LogTag, "init_explorer path=" + (CurrentExplorerPath() ?? "(none)"));
            }
            catch (Exception ex)
            {
                try { DebugDiag.Trace(LogTag, "init_explorer error: " + ex.Message); } catch { }
            }
        }

        private void PollerThreadMain()
        {
            InitializeExplorer();
            WaitHandle[] handles = new WaitHandle[] { pollerRefresh, stopEvent.WaitHandle };
            while (!stopEvent.IsSet && !disposed)
            {
                try
                {
                    int idx = WaitHandle.WaitAny(handles, 300);
                    if (stopEvent.IsSet || disposed) break;
                    PollExplorerOnce();
                }
                catch (Exception ex)
                {
                    try { DebugDiag.Trace(LogTag, "poller error: " + ex.Message); } catch { }
                }
            }
        }

        // ================================================================ 释放

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { queue.CompleteAdding(); } catch { }
            try { if (workerThread != null && workerThread.IsAlive) workerThread.Join(1500); } catch { }
            try { if (nativeHook != null) { nativeHook.Dispose(); nativeHook = null; } } catch { }
            try { stopEvent.Set(); } catch { }
            try { pollerRefresh.Set(); } catch { }
            try { if (pollerThread != null && pollerThread.IsAlive) pollerThread.Join(1500); } catch { }
            try { if (hookThreadId != 0) W32.PostThreadMessage(hookThreadId, (uint)W32.WM_QUIT, IntPtr.Zero, IntPtr.Zero); } catch { }
            try { if (hookThread != null && hookThread.IsAlive) hookThread.Join(1500); } catch { }
            DebugDiag.Trace(LogTag, "stopped");
        }
    }
}