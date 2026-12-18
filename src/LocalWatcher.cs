using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace EveryNothing
{
    /// <summary>本机/映射网络目录实时监听：用 FileSystemWatcher（ReadDirectoryChangesW）收集变化路径，
    /// 空闲 0.5 秒后合并成一批交给回调（最长攒 1.5 秒），保证嘈杂目录持续有事件时也不会拖延网络盘变化。</summary>
    internal sealed class LocalWatcher : IDisposable
    {
        public Action<string[]> BatchReady;
        public Action Overflow;

        private readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        private readonly Dictionary<string, byte> pending = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        private readonly object sync = new object();
        private Thread thread;
        private volatile bool stop;
        private int lastEventTick;
        private const string OverflowKey = "\u0001OVERFLOW";

        public int WatcherCount { get { return watchers.Count; } }

        private static readonly string[] NoisyDirs =
        {
            "\\appdata\\local\\temp\\", "\\appdata\\local\\microsoft\\windows\\inetcache\\",
            "\\appdata\\local\\microsoft\\windows\\webcache\\", "\\appdata\\local\\mozilla\\",
            "\\appdata\\local\\google\\chrome\\", "\\appdata\\local\\microsoft\\edge\\",
            "\\appdata\\local\\packages\\", "\\appdata\\local\\crashdumps\\",
            "\\appdata\\local\\npm-cache\\", "\\appdata\\local\\pip\\cache\\",
            "\\appdata\\local\\doubaowork\\", "\\appdata\\local\\doubao\\", "\\appdata\\local\\workbuddy\\",
            "\\.workbuddy\\", "\\.workbuddy-ai\\", "\\.doubao\\", "\\appdata\\local\\@genieworkbuddy-desktop-updater\\",
            "\\appdata\\local\\microsoft\\clr_v4", "\\appdata\\local\\d3dscache\\",
            "\\windows\\temp\\", "\\windows\\logs\\", "\\windows\\softwaredistribution\\",
            "\\$recycle.bin\\", "\\#recycle\\", "\\@recycle\\", "\\system volume information\\", "\\$windows.~bt\\", "\\$windows.~ws\\",
        };

        public static bool IsNoisy(string path)
        {
            string p = (path ?? "").ToLowerInvariant();
            for (int i = 0; i < NoisyDirs.Length; i++)
                if (p.IndexOf(NoisyDirs[i], StringComparison.Ordinal) >= 0) return true;
            // 本程序自己的索引/缓存文件写入不触发重新搜索
            if (p.EndsWith("everynothing.idx", StringComparison.Ordinal) || p.EndsWith("everynothing.idx.tmp", StringComparison.Ordinal)
                || p.EndsWith("everynothing.icons", StringComparison.Ordinal) || p.EndsWith("everynothing.icons.tmp", StringComparison.Ordinal))
                return true;
            return false;
        }

        public LocalWatcher(IEnumerable<string> localRoots)
        {
            foreach (string root in localRoots)
            {
                try
                {
                    FileSystemWatcher w = new FileSystemWatcher(root);
                    w.IncludeSubdirectories = true;
                    w.Filter = "*";
                    w.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size
                        | NotifyFilters.LastWrite | NotifyFilters.CreationTime | NotifyFilters.Attributes;
                    w.InternalBufferSize = 64 * 1024;
                    w.Created += (s, e) => AddPath(e.FullPath);
                    w.Deleted += (s, e) => AddPath(e.FullPath);
                    w.Changed += (s, e) => AddPath(e.FullPath);
                    w.Renamed += (s, e) => { AddPath(e.OldFullPath); AddPath(e.FullPath); };
                    w.Error += (s, e) =>
                    {
                        try
                        {
                            lock (sync) { pending[OverflowKey] = 0; Monitor.Pulse(sync); }
                        }
                        catch { }
                    };
                    watchers.Add(w);
                }
                catch { }
            }
        }

        public void Start()
        {
            if (watchers.Count == 0) return;
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.BelowNormal;
            thread.Name = "EveryNothing.LocalWatcher";
            thread.Start();
            foreach (FileSystemWatcher w in watchers)
            {
                try { w.EnableRaisingEvents = true; } catch { }
            }
        }

        private void AddPath(string p)
        {
            if (string.IsNullOrEmpty(p)) return;
            if (IsNoisy(p)) return;
            lock (sync)
            {
                pending[p] = 0;
                lastEventTick = Environment.TickCount;
                Monitor.Pulse(sync);
            }
        }

        private void Loop()
        {
            const int QuietMs = 500;
            const int MaxBatchMs = 1500;
            while (!stop)
            {
                lock (sync)
                {
                    while (!stop && pending.Count == 0) Monitor.Wait(sync, 500);
                }
                if (stop) break;
                int firstTick = Environment.TickCount;
                // 攒批：最后一次事件后安静 0.5 秒，或总时长到 1.5 秒就处理
                while (!stop)
                {
                    Thread.Sleep(150);
                    lock (sync)
                    {
                        if (pending.Count == 0) break;
                        int now = Environment.TickCount;
                        if (unchecked(now - lastEventTick) >= QuietMs || unchecked(now - firstTick) >= MaxBatchMs) break;
                    }
                }
                List<string> batch = null;
                bool overflow = false;
                lock (sync)
                {
                    if (pending.Count > 0)
                    {
                        batch = new List<string>(pending.Count);
                        foreach (string k in pending.Keys)
                        {
                            if (k == OverflowKey) overflow = true;
                            else batch.Add(k);
                        }
                        pending.Clear();
                    }
                }
                try { if (overflow && Overflow != null) Overflow(); } catch { }
                try { if (batch != null && batch.Count > 0 && BatchReady != null) BatchReady(batch.ToArray()); } catch { }
            }
        }

        public void Dispose()
        {
            stop = true;
            lock (sync) { Monitor.PulseAll(sync); }
            foreach (FileSystemWatcher w in watchers)
            {
                try { w.EnableRaisingEvents = false; w.Dispose(); } catch { }
            }
            watchers.Clear();
            Thread t = thread;
            if (t != null && t.IsAlive) { try { t.Join(500); } catch { } }
            thread = null;
        }
    }
}