using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace EveryNothing
{
    internal sealed class ScanProgress
    {
        public long Nodes;
        public long Dirs;
        public long ReusedDirs;
        public volatile string CurrentDir;
        public volatile bool Finished;
        public string Error;
        /// <summary>扫描过程中周期性回调的部分索引快照（仅在需要边扫描边显示时设置）。</summary>
        public Action<FileIndex> Snapshot;
    }

    internal struct DirTask
    {
        public string Path;
        public int NewParent;
        public long MTime;
        public int OldNode;
    }

    internal static class Scanner
    {
        private static readonly IntPtr INVALID_HANDLE = new IntPtr(-1);

        public static int ThreadCount
        {
            get
            {
                int n = Environment.ProcessorCount;
                int t = n + 4;
                if (t < 6) t = 6;
                if (t > 16) t = 16;
                return t;
            }
        }

        /// <summary>网络路径按“延迟”特性提高并发度，本地盘保持适中。</summary>
        public static int ThreadCountFor(IList<string> roots)
        {
            int n = Environment.ProcessorCount;
            bool network = false;
            foreach (string r in roots)
            {
                if (r.StartsWith(@"\\")) { network = true; break; }
                try
                {
                    if (r.Length >= 2 && r[1] == ':' && GetDriveType(r.Substring(0, 2) + "\\") == 4) { network = true; break; }
                }
                catch { }
            }
            if (network) return Math.Min(16, Math.Max(8, n + 4));
            return Math.Min(16, Math.Max(6, n));
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int GetDriveType(string root);

        public static long GetDirMTime(string path)
        {
            string p = path;
            if (p.Length > 3) p = p.TrimEnd('\\');
            else if (p.Length == 3 && p[1] == ':') p = p.Substring(0, 2);
            WIN32_FIND_DATA fd;
            IntPtr h = Native.FindFirstFileExW(Native.LongPath(p), Native.FindExInfoBasic, out fd, 0, IntPtr.Zero, Native.FIND_FIRST_EX_LARGE_FETCH);
            if (h == INVALID_HANDLE) return 0;
            Native.FindClose(h);
            return ((long)fd.ftLastWriteTimeHigh << 32) | fd.ftLastWriteTimeLow;
        }

        /// <summary>去掉被其它根目录包含的根。</summary>
        public static List<string> NormalizeRoots(IEnumerable<string> roots)
        {
            List<string> list = new List<string>();
            foreach (string r in roots)
            {
                string s = (r ?? "").Trim();
                if (s.Length == 0) continue;
                if (!Path.IsPathRooted(s)) continue;
                if (!s.EndsWith("\\")) s += "\\";
                bool dup = false;
                foreach (string e in list)
                    if (string.Equals(e, s, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                if (!dup) list.Add(s);
            }
            List<string> result = new List<string>();
            foreach (string a in list)
            {
                bool covered = false;
                foreach (string b in list)
                {
                    if (ReferenceEquals(a, b) || string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) continue;
                    if (a.StartsWith(b, StringComparison.OrdinalIgnoreCase) && b.Length < a.Length) { covered = true; break; }
                }
                if (!covered) result.Add(a);
            }
            return result;
        }

        public static FileIndex Build(IList<string> roots, FileIndex old, ScanProgress prog, CancellationToken ct)
        {
            return Build(roots, old, prog, ct, 0);
        }

        public static FileIndex Build(IList<string> roots, FileIndex old, ScanProgress prog, CancellationToken ct, int forcedThreads)
        {
            List<string> rs = NormalizeRoots(roots);
            int estimate = old != null && old.Count > 0 ? (int)(old.Count * 1.05) + 4096 : 1 << 20;
            NodeStore store = new NodeStore(estimate);
            ChildIndex oldChildren = null;
            if (old != null && old.Count > 0) oldChildren = new ChildIndex(old);

            if (rs.Count == 0)
            {
                prog.Finished = true;
                FileIndex empty = store.ToIndex();
                empty.Roots = new string[0];
                empty.ScannedAt = DateTime.Now.Ticks;
                return empty;
            }

            ConcurrentQueueX queue = new ConcurrentQueueX();
            object sync = new object();
            int pending = 0;
            int workersLeft = 0;

            Action<DirTask> enqueue = t =>
            {
                lock (sync) { pending++; }
                queue.Enqueue(t);
                lock (sync) { Monitor.Pulse(sync); }
            };

            // 根节点
            foreach (string root in rs)
            {
                long mt = GetDirMTime(root);
                string label = root;
                int oldRoot = -1;
                if (old != null)
                {
                    for (int i = 0; i < old.Count; i++)
                    {
                        if (old.IsDead(i)) continue;
                        if (old.Parent[i] < 0 && string.Equals(old.Name[i], label, StringComparison.OrdinalIgnoreCase)) { oldRoot = i; break; }
                    }
                }
                int nid = store.Add(label, -1, true, 0, mt, mt, mt, Native.FILE_ATTRIBUTE_DIRECTORY);
                Interlocked.Increment(ref prog.Nodes);
                enqueue(new DirTask { Path = root, NewParent = nid, MTime = mt, OldNode = oldRoot });
            }

            int threadCount = forcedThreads > 0 ? forcedThreads : ThreadCountFor(rs);
            Thread[] threads = new Thread[threadCount];
            for (int i = 0; i < threadCount; i++)
            {
                Thread th = new Thread(() =>
                {
                    try
                    {
                        while (true)
                        {
                            DirTask task;
                            lock (sync)
                            {
                                while (queue.Count == 0 && pending > 0)
                                {
                                    Monitor.Wait(sync, 50);
                                    if (ct.IsCancellationRequested) return;
                                }
                                if (queue.Count == 0) return;
                                task = queue.Dequeue();
                            }
                            if (ct.IsCancellationRequested) { lock (sync) { pending--; Monitor.PulseAll(sync); } return; }
                            try
                            {
                                if (task.OldNode >= 0 && old != null && old.IsDir(task.OldNode) && old.MTime[task.OldNode] == task.MTime && task.MTime != 0)
                                {
                                    Interlocked.Increment(ref prog.ReusedDirs);
                                    // 该目录自己的节点已由上层创建，这里只复制它的子树
                                    CopyChildren(old, oldChildren, task.OldNode, task.NewParent, store, prog);
                                }
                                else
                                {
                                    Enumerate(task, store, old, oldChildren, prog, enqueue, ct);
                                }
                            }
                            catch (Exception) { }
                            lock (sync) { pending--; Monitor.PulseAll(sync); }
                        }
                    }
                    finally { Interlocked.Decrement(ref workersLeft); }
                });
                th.IsBackground = true;
                th.Priority = ThreadPriority.BelowNormal;
                threads[i] = th;
                workersLeft++;
            }
            // 扫描中定期发布“已提交节点”的只读快照，供界面边扫描边显示结果
            ManualResetEventSlim pubStop = null;
            Thread pubThread = null;
            if (prog.Snapshot != null)
            {
                pubStop = new ManualResetEventSlim(false);
                pubThread = new Thread(() =>
                {
                    int last = 0;
                    while (true)
                    {
                        int wait = last > 1000000 ? 2000 : (last > 200000 ? 1000 : 400);
                        if (pubStop.Wait(wait)) break;
                        if (ct.IsCancellationRequested) break;
                        try
                        {
                            int safe = store.StablePrefix(last);
                            if (safe <= last) continue;
                            last = safe;
                            FileIndex snap = store.ToIndex(safe);
                            snap.Roots = rs.ToArray();
                            snap.ScannedAt = DateTime.Now.Ticks;
                            prog.Snapshot(snap);
                        }
                        catch { }
                    }
                });
                pubThread.IsBackground = true;
                pubThread.Priority = ThreadPriority.BelowNormal;
                pubThread.Start();
            }

            foreach (Thread th in threads) th.Start();
            foreach (Thread th in threads) th.Join();
            if (pubStop != null)
            {
                pubStop.Set();
                if (pubThread != null) pubThread.Join(500);
            }

            prog.Finished = true;
            FileIndex final = store.ToIndex();
            final.Roots = rs.ToArray();
            final.ScannedAt = DateTime.Now.Ticks;
            return final;
        }

        /// <summary>把 oldId 的所有子节点（连同各自子树）复制到 newParent 下面。oldId 自身不复制。</summary>
        private static void CopyChildren(FileIndex old, ChildIndex oc, int oldId, int newParent, NodeStore store, ScanProgress prog)
        {
            int s = oc.ChildStart(oldId), e = oc.ChildEnd(oldId);
            for (int k = s; k < e; k++)
            {
                int oc2 = oc.Items[k];
                if (old.IsDead(oc2)) continue;
                bool dir = old.IsDir(oc2);
                if (dir && FileIndex.IsRecycleName(old.Name[oc2])) continue;   // 回收站目录不进索引
                int nid = store.Add(old.Name[oc2], newParent, dir, old.Size[oc2], old.MTime[oc2], old.CTime[oc2], old.ATime[oc2], old.Attr[oc2]);
                Interlocked.Increment(ref prog.Nodes);
                if (dir) CopyChildren(old, oc, oc2, nid, store, prog);
            }
        }

        private static int FindOldChild(FileIndex old, ChildIndex oc, int oldParent, string name)
        {
            if (oldParent < 0 || oc == null) return -1;
            int s = oc.ChildStart(oldParent), e = oc.ChildEnd(oldParent);
            for (int k = s; k < e; k++)
            {
                string n = old.Name[oc.Items[k]];
                if (n.Length == name.Length && string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
                {
                    int id = oc.Items[k];
                    if (old.IsDead(id)) continue;
                    if (old.IsDir(id)) return id;
                }
            }
            return -1;
        }

        private static void Enumerate(DirTask task, NodeStore store, FileIndex old, ChildIndex oc,
            ScanProgress prog, Action<DirTask> enqueue, CancellationToken ct)
        {
            Interlocked.Increment(ref prog.Dirs);
            prog.CurrentDir = task.Path;

            string pattern = task.Path.EndsWith("\\") ? task.Path + "*" : task.Path + "\\*";
            WIN32_FIND_DATA fd;
            IntPtr h = Native.FindFirstFileExW(Native.LongPath(pattern), Native.FindExInfoBasic, out fd, 0, IntPtr.Zero, Native.FIND_FIRST_EX_LARGE_FETCH);
            if (h == INVALID_HANDLE) return;

            try
            {
                int oldParent = task.OldNode;
                do
                {
                    string name = fd.cFileName;
                    if (name == null) continue;
                    if (name.Length == 0) continue;
                    if (name[0] == '.' && (name.Length == 1 || (name.Length == 2 && name[1] == '.'))) continue;

                    bool isDir = (fd.dwFileAttributes & Native.FILE_ATTRIBUTE_DIRECTORY) != 0;
                    if (isDir && FileIndex.IsRecycleName(name)) continue;   // 跳过共享回收站 / Windows 回收站
                    long size = isDir ? 0L : (((long)fd.nFileSizeHigh << 32) | fd.nFileSizeLow);
                    long mt = ((long)fd.ftLastWriteTimeHigh << 32) | fd.ftLastWriteTimeLow;
                    long ctime = ((long)fd.ftCreationTimeHigh << 32) | fd.ftCreationTimeLow;
                    long atime = ((long)fd.ftLastAccessTimeHigh << 32) | fd.ftLastAccessTimeLow;

                    int nid = store.Add(name, task.NewParent, isDir, size, mt, ctime, atime, fd.dwFileAttributes);
                    Interlocked.Increment(ref prog.Nodes);

                    if (isDir)
                    {
                        if ((fd.dwFileAttributes & Native.FILE_ATTRIBUTE_REPARSE_POINT) != 0) continue; // 不递归 junction/符号链接
                        string childPath = task.Path.EndsWith("\\") ? task.Path + name : task.Path + "\\" + name;
                        int oldChild = FindOldChild(old, oc, oldParent, name);
                        enqueue(new DirTask { Path = childPath, NewParent = nid, MTime = mt, OldNode = oldChild });
                    }
                    if (ct.IsCancellationRequested) break;
                }
                while (Native.FindNextFileW(h, out fd));
            }
            finally
            {
                Native.FindClose(h);
            }
        }
    }

    /// <summary>轻量并发队列（避免 ConcurrentQueue 的额外装箱开销）。</summary>
    internal sealed class ConcurrentQueueX
    {
        private readonly Queue<DirTask> q = new Queue<DirTask>(1024);
        private readonly object sync = new object();

        public int Count { get { lock (sync) return q.Count; } }
        public void Enqueue(DirTask t) { lock (sync) { q.Enqueue(t); } }
        public DirTask Dequeue() { lock (sync) { return q.Dequeue(); } }
    }
}


