using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace EveryNothing
{
    /// <summary>本机与映射网络盘文件系统实时变化：把 FileSystemWatcher 上报的路径批量应用到内存索引（新增/删除/修改/改名），
    /// 不重扫整盘，也不重建整张索引。</summary>
    internal static class LivePatch
    {
        private static readonly IntPtr INVALID_HANDLE = new IntPtr(-1);

        public static bool IsLocalRoot(string root)
        {
            if (string.IsNullOrEmpty(root)) return false;
            if (root.StartsWith(@"\\", StringComparison.Ordinal)) return true;   // UNC 网络路径（支持文件系统通知）
            if (root.Length >= 2 && root[1] == ':')
            {
                try
                {
                    DriveInfo di = new DriveInfo(root.Substring(0, 1));
                    // 固定磁盘 + 映射的网络驱动器（如 W:\）都启用实时监听
                    return di.IsReady && (di.DriveType == DriveType.Fixed || di.DriveType == DriveType.Network);
                }
                catch { return false; }
            }
            return false;
        }

        public static List<string> GetLocalRoots(IEnumerable<string> roots)
        {
            List<string> res = new List<string>();
            foreach (string r in roots)
            {
                string s = (r ?? "").Trim();
                if (s.Length == 0) continue;
                if (!IsLocalRoot(s)) continue;
                if (!s.EndsWith("\\")) s += "\\";
                bool dup = false;
                foreach (string e in res) if (string.Equals(e, s, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                if (!dup) res.Add(s);
            }
            return res;
        }

        private struct Stat
        {
            public bool IsDir;
            public long Size, MTime, CTime, ATime;
            public uint Attr;
        }

        private static bool TryStat(string path, out Stat s)
        {
            s = new Stat();
            string p = path.TrimEnd('\\');
            if (p.Length == 2 && p[1] == ':') p += "\\";
            WIN32_FIND_DATA fd;
            IntPtr h = Native.FindFirstFileExW(Native.LongPath(p), Native.FindExInfoBasic, out fd, 0, IntPtr.Zero, Native.FIND_FIRST_EX_LARGE_FETCH);
            if (h == INVALID_HANDLE) return false;
            Native.FindClose(h);
            s.IsDir = (fd.dwFileAttributes & Native.FILE_ATTRIBUTE_DIRECTORY) != 0;
            s.Size = s.IsDir ? 0L : (((long)fd.nFileSizeHigh << 32) | fd.nFileSizeLow);
            s.MTime = ((long)fd.ftLastWriteTimeHigh << 32) | fd.ftLastWriteTimeLow;
            s.CTime = ((long)fd.ftCreationTimeHigh << 32) | fd.ftCreationTimeLow;
            s.ATime = ((long)fd.ftLastAccessTimeHigh << 32) | fd.ftLastAccessTimeLow;
            s.Attr = fd.dwFileAttributes;
            return true;
        }

        private sealed class Ctx
        {
            public FileIndex idx;
            public int count, cap;
            public byte[] dead;
            public bool deadTouched;
            public int changed;
            public bool needFull;
            public List<string> localRoots;
            public Dictionary<int, Dictionary<string, int>> childCache = new Dictionary<int, Dictionary<string, int>>();
            public Dictionary<string, int> rootMap;
            // 细粒度变化记录：界面据此判断当前搜索结果是否真的受影响，以及哪些行需要刷新元数据
            public List<int> deadIds;
            public List<int> addedIds;
            public List<int> metaIds;

            public bool IsDead(int id)
            {
                byte[] d = dead;
                return d != null && (uint)id < (uint)d.Length && d[id] != 0;
            }

            public Dictionary<string, int> ChildrenOf(int parent)
            {
                Dictionary<string, int> map;
                if (childCache.TryGetValue(parent, out map)) return map;
                map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                string[] names = idx.Name;
                int[] pars = idx.Parent;
                byte[] d = dead;
                for (int i = 0; i < count; i++)
                {
                    if (pars[i] != parent) continue;
                    if (d != null && d[i] != 0) continue;
                    string nm = names[i];
                    if (nm != null) map[nm] = i;
                }
                childCache[parent] = map;
                return map;
            }

            public int ResolveDir(string dirPath)
            {
                string dp = dirPath;
                if (dp.Length > 3) dp = dp.TrimEnd('\\');
                foreach (string r in localRoots)
                {
                    string rt = r.TrimEnd('\\');   // 如 "C:"
                    if (!string.Equals(dp, rt, StringComparison.OrdinalIgnoreCase)
                        && !dp.StartsWith(rt + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                    if (rootMap == null)
                    {
                        rootMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                        for (int i = 0; i < count; i++)
                            if (idx.Parent[i] < 0 && idx.Name[i] != null && !IsDead(i)) rootMap[idx.Name[i]] = i;
                    }
                    int cur;
                    if (!rootMap.TryGetValue(r, out cur)) return -1;
                    if (string.Equals(dp, rt, StringComparison.OrdinalIgnoreCase)) return cur;
                    string rem = dp.Substring(rt.Length + 1);
                    foreach (string seg in rem.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        int nxt;
                        if (!ChildrenOf(cur).TryGetValue(seg, out nxt)) return -1;
                        if (IsDead(nxt)) return -1;
                        cur = nxt;
                    }
                    return cur;
                }
                return -1;
            }

            public bool deadChanged;

            public void MarkDead(int node)
            {
                if (dead == null) { dead = new byte[cap]; deadTouched = true; }
                else if (!deadTouched) { dead = (byte[])dead.Clone(); deadTouched = true; }
                if (node < 0 || node >= count) return;
                if (dead[node] == 0)
                {
                    dead[node] = 1;
                    deadChanged = true;
                    if (deadIds != null) deadIds.Add(node);
                }
                int[] pars = idx.Parent;
                for (int i = node + 1; i < count; i++)
                {
                    int p = pars[i];
                    if ((uint)p < (uint)count && dead[p] != 0 && dead[i] == 0)
                    {
                        dead[i] = 1;
                        deadChanged = true;
                        if (deadIds != null) deadIds.Add(i);
                    }
                }
            }

            public int AddNode(int parent, string name, Stat st)
            {
                if (count >= cap) { needFull = true; return -1; }
                int id = count++;
                idx.Name[id] = name;
                idx.Parent[id] = parent;
                idx.Flags[id] = st.IsDir ? FileIndex.FlagDir : (byte)0;
                idx.Size[id] = st.Size;
                idx.MTime[id] = st.MTime;
                idx.CTime[id] = st.CTime;
                idx.ATime[id] = st.ATime;
                idx.Attr[id] = st.Attr;
                if (addedIds != null) addedIds.Add(id);
                return id;
            }

            public int AddTree(string fullPath, string name, int parent, Stat st)
            {
                int id = AddNode(parent, name, st);
                if (id < 0) return -1;
                changed++;
                if (!st.IsDir) return id;
                if ((st.Attr & Native.FILE_ATTRIBUTE_REPARSE_POINT) != 0) return id;
                string pattern = fullPath.EndsWith("\\") ? fullPath + "*" : fullPath + "\\*";
                WIN32_FIND_DATA fd;
                IntPtr h = Native.FindFirstFileExW(Native.LongPath(pattern), Native.FindExInfoBasic, out fd, 0, IntPtr.Zero, Native.FIND_FIRST_EX_LARGE_FETCH);
                if (h == INVALID_HANDLE) return id;
                try
                {
                    do
                    {
                        string cn = fd.cFileName;
                        if (string.IsNullOrEmpty(cn)) continue;
                        if (cn == "." || cn == "..") continue;
                        if (needFull) break;
                        bool cd = (fd.dwFileAttributes & Native.FILE_ATTRIBUTE_DIRECTORY) != 0;
                        Stat cs = new Stat();
                        cs.IsDir = cd;
                        cs.Size = cd ? 0L : (((long)fd.nFileSizeHigh << 32) | fd.nFileSizeLow);
                        cs.MTime = ((long)fd.ftLastWriteTimeHigh << 32) | fd.ftLastWriteTimeLow;
                        cs.CTime = ((long)fd.ftCreationTimeHigh << 32) | fd.ftCreationTimeLow;
                        cs.ATime = ((long)fd.ftLastAccessTimeHigh << 32) | fd.ftLastAccessTimeLow;
                        cs.Attr = fd.dwFileAttributes;
                        AddTree(fullPath + "\\" + cn, cn, id, cs);
                    }
                    while (Native.FindNextFileW(h, out fd));
                }
                finally { Native.FindClose(h); }
                return id;
            }

            public void ProcessPath(string path)
            {
                if (needFull) return;
                int slash = path.LastIndexOf('\\');
                if (slash < 2) return;
                string parentPath = path.Substring(0, slash);
                string leaf = path.Substring(slash + 1);
                if (leaf.Length == 0) return;
                int parentId = ResolveDir(parentPath);
                if (parentId < 0) return;

                Stat st;
                bool exists = TryStat(path, out st);
                Dictionary<string, int> kids = ChildrenOf(parentId);
                int oldId;
                bool had = kids.TryGetValue(leaf, out oldId) && !IsDead(oldId);

                if (exists)
                {
                    if (had)
                    {
                        if (idx.IsDir(oldId) == st.IsDir)
                        {
                            if (idx.Size[oldId] != st.Size || idx.MTime[oldId] != st.MTime || idx.CTime[oldId] != st.CTime
                                || idx.ATime[oldId] != st.ATime || idx.Attr[oldId] != st.Attr
                                || !string.Equals(idx.Name[oldId], leaf, StringComparison.Ordinal))
                            {
                                idx.Name[oldId] = leaf;
                                idx.Size[oldId] = st.Size;
                                idx.MTime[oldId] = st.MTime;
                                idx.CTime[oldId] = st.CTime;
                                idx.ATime[oldId] = st.ATime;
                                idx.Attr[oldId] = st.Attr;
                                changed++;
                                if (metaIds != null) metaIds.Add(oldId);
                            }
                        }
                        else
                        {
                            // 文件↔目录类型改变：旧节点及子树作废，按新类型重建
                            MarkDead(oldId);
                            int nid = AddTree(path, leaf, parentId, st);
                            if (nid >= 0) kids[leaf] = nid;
                        }
                    }
                    else
                    {
                        int nid = AddTree(path, leaf, parentId, st);
                        if (nid >= 0) kids[leaf] = nid;
                    }
                }
                else
                {
                    if (had)
                    {
                        MarkDead(oldId);
                        kids.Remove(leaf);
                        changed++;
                    }
                }
            }
        }

        /// <summary>一批实时变化的细粒度结果：哪些节点被标墓碑、哪些节点是新增的、哪些节点的元数据（大小/时间/属性）变了。</summary>
        internal sealed class PatchDetail
        {
            public List<int> DeadIds = new List<int>();
            public List<int> AddedIds = new List<int>();
            public List<int> MetaIds = new List<int>();
        }

        /// <summary>把一批变化路径应用到索引。返回改动条数；needFullScan=true 表示索引容量已满等，需要退回常规扫描。</summary>
        public static int Apply(FileIndex idx, IList<string> paths, out bool needFullScan)
        {
            int oldCount;
            bool deadChanged;
            return Apply(idx, paths, out needFullScan, out oldCount, out deadChanged, null);
        }

        /// <summary>带增量信息的版本：oldCount 为应用前的节点数（之后追加的节点为 [oldCount, idx.Count)），deadChanged 表示有节点/子树被标墓碑。</summary>
        public static int Apply(FileIndex idx, IList<string> paths, out bool needFullScan, out int oldCount, out bool deadChanged)
        {
            return Apply(idx, paths, out needFullScan, out oldCount, out deadChanged, null);
        }

        /// <summary>完整版本：额外通过 detail 返回发生墓碑/新增/元数据修改的节点号。</summary>
        public static int Apply(FileIndex idx, IList<string> paths, out bool needFullScan, out int oldCount, out bool deadChanged, PatchDetail detail)
        {
            needFullScan = false;
            oldCount = idx != null ? idx.Count : 0;
            deadChanged = false;
            if (idx == null || paths == null || paths.Count == 0 || idx.Name == null) return 0;

            List<string> localRoots = new List<string>();
            foreach (string r in idx.Roots)
            {
                string s = r ?? "";
                if (!s.EndsWith("\\")) s += "\\";
                if (IsLocalRoot(s)) localRoots.Add(s);
            }
            if (localRoots.Count == 0) return 0;

            List<string> work = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in paths)
            {
                if (string.IsNullOrEmpty(raw)) continue;
                string p;
                try { p = Path.GetFullPath(raw); } catch { continue; }
                p = p.TrimEnd('\\');
                if (p.Length < 4) continue;                 // 跳过盘符根（如 C:\）
                if (FileIndex.IsRecyclePath(p)) continue;   // 共享回收站目录不进入索引，避免已删文件仍被搜到
                bool inRoot = false;
                foreach (string r in localRoots)
                    if (p.StartsWith(r, StringComparison.OrdinalIgnoreCase)) { inRoot = true; break; }
                if (!inRoot) continue;
                if (seen.Add(p)) work.Add(p);
            }
            if (work.Count == 0) return 0;
            work.Sort((a, b) => a.Length.CompareTo(b.Length));   // 父路径先处理

            Ctx c = new Ctx();
            c.idx = idx;
            c.count = idx.Count;
            c.cap = Math.Min(idx.Name.Length, Math.Min(idx.Parent.Length, Math.Min(idx.Flags.Length,
                Math.Min(idx.Attr.Length, Math.Min(idx.MTime.Length, Math.Min(idx.CTime.Length, Math.Min(idx.ATime.Length, idx.Size.Length)))))));
            c.dead = idx.Dead;
            c.localRoots = localRoots;
            if (detail != null)
            {
                c.deadIds = detail.DeadIds;
                c.addedIds = detail.AddedIds;
                c.metaIds = detail.MetaIds;
            }

            try
            {
                foreach (string path in work)
                {
                    if (c.needFull) break;
                    c.ProcessPath(path);
                }
            }
            catch { }

            if (c.count != idx.Count) Volatile.Write(ref idx.Count, c.count);
            if (c.deadTouched) idx.Dead = c.dead;
            deadChanged = c.deadChanged;
            if (c.changed > 0)
            {
                idx.ScannedAt = DateTime.Now.Ticks;
                // 过滤/分类掩码不在这里清空：掩码是“前缀缓存”，新增节点超过掩码长度时会自动回退到规则匹配，
                // 新墓碑由搜索时的 dead 检查过滤；保留掩码避免每次实时补丁后重建 500 万级掩码导致搜索持续卡顿。
            }
            needFullScan = c.needFull;
            return c.changed;
        }
    }
}