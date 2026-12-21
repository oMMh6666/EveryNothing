using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace EveryNothing
{
    /// <summary>索引：扁平数组 + 父指针，6M 条目约 400~600MB 常驻内存。</summary>
    internal sealed class FileIndex
    {
        public string[] Name;
        public int[] Parent;
        public byte[] Flags;      // bit0 = 目录
        public long[] Size;
        public long[] MTime;      // 修改时间，原始 FILETIME（UTC 100ns）
        public long[] CTime;      // 创建时间
        public long[] ATime;      // 访问时间
        public uint[] Attr;       // 文件属性位（FILE_ATTRIBUTE_*）
        public int Count;
        public string[] Roots = new string[0];
        public long ScannedAt;    // 本地 ticks
        /// <summary>按过滤规则预计算的排除掩码（1 = 被过滤掉），只对当前 FilterKey 有效；不落盘。</summary>
        public byte[] ExcludedMask;
        public string ExcludedMaskKey;
        /// <summary>菜单栏文件类型分类的预计算掩码（1 = 属于当前分类，仅文件）；不落盘。</summary>
        public byte[] CategoryMask;
        public string CategoryMaskKey;
        /// <summary>实时补丁产生的墓碑标记（1 = 已删除，不参与搜索）；不落盘，下次全量扫描自然清理。</summary>
        public byte[] Dead;
        /// <summary>索引文件里持久化的“按名称升序”节点顺序（EVIDX005），用于启动时免重新排序、秒出结果。</summary>
        public int[] SavedOrder;

        public const byte FlagDir = 1;

        public bool IsDead(int i)
        {
            byte[] d = Dead;
            return d != null && (uint)i < (uint)d.Length && d[i] != 0;
        }

        /// <summary>回收站/共享回收目录名（Synology #recycle、QNAP @Recycle、Windows $RECYCLE.BIN）。</summary>
        public static bool IsRecycleName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return string.Equals(name, "#recycle", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "@recycle", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "$recycle.bin", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsRecyclePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string p = path.TrimEnd('\\');
            return p.EndsWith("\\#recycle", StringComparison.OrdinalIgnoreCase)
                || p.EndsWith("\\@recycle", StringComparison.OrdinalIgnoreCase)
                || p.EndsWith("\\$recycle.bin", StringComparison.OrdinalIgnoreCase)
                || p.IndexOf("\\#recycle\\", StringComparison.OrdinalIgnoreCase) >= 0
                || p.IndexOf("\\@recycle\\", StringComparison.OrdinalIgnoreCase) >= 0
                || p.IndexOf("\\$recycle.bin\\", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>把旧索引里已经收录的回收站目录及其子树标记为墓碑（不再参与搜索）。</summary>
        public int MarkRecycleDead()
        {
            int n = Count;
            if (n <= 0 || Name == null || Parent == null) return 0;
            byte[] d = Dead;
            if (d == null || d.Length < n)
            {
                byte[] nd = new byte[Math.Max(n, Name.Length)];
                if (d != null && d.Length > 0) Array.Copy(d, nd, Math.Min(d.Length, n));
                Dead = nd;
                d = nd;
            }
            int changed = 0;
            for (int i = 0; i < n; i++)
            {
                if (d[i] != 0) continue;
                bool bad = IsRecycleName(Name[i]);
                if (!bad)
                {
                    int p = Parent[i];
                    if (p >= 0 && p < i) bad = d[p] != 0;
                    else if (p >= 0 && p < n)
                    {
                        // 防御父节点编号在子节点之后的情况
                        int guard = 0;
                        for (int q = p; q >= 0 && q < n && guard++ < 10000; q = Parent[q])
                            if (IsRecycleName(Name[q])) { bad = true; break; }
                    }
                }
                if (bad) { d[i] = 1; changed++; }
            }
            return changed;
        }

        public FileIndex(int capacity)
        {
            Name = new string[capacity];
            Parent = new int[capacity];
            Flags = new byte[capacity];
            Size = new long[capacity];
            MTime = new long[capacity];
            CTime = new long[capacity];
            ATime = new long[capacity];
            Attr = new uint[capacity];
        }

        public bool IsDir(int i) { return (Flags[i] & FlagDir) != 0; }

        [ThreadStatic] private static int[] t_chainA;
        [ThreadStatic] private static int[] t_chainB;
        [ThreadStatic] private static int[] t_pathChain;
        [ThreadStatic] private static char[] t_pathBuf;

        /// <summary>构造完整路径（用于显示/复制，只对可见行调用）。</summary>
        public string GetPath(int i)
        {
            if (Name == null || Parent == null || i < 0 || i >= Count) return "";
            int[] chain = t_pathChain;
            if (chain == null) { chain = new int[128]; t_pathChain = chain; }
            int depth = 0;
            for (int p = i; p >= 0 && p < Count; p = Parent[p])
            {
                if (depth >= chain.Length) Array.Resize(ref chain, chain.Length * 2);
                chain[depth++] = p;
                if (depth > 100000) break;   // 防御异常父链成环
            }
            if (depth == 0) return "";

            int need = 0;
            for (int k = 0; k < depth; k++)
            {
                string s = Name[chain[k]];
                need += (s == null ? 1 : s.Length) + 1;
            }
            char[] buf = t_pathBuf;
            if (buf == null || buf.Length < need)
            {
                buf = new char[need + 256];
                t_pathBuf = buf;
            }
            int pos = buf.Length;
            for (int k = 0; k < depth; k++)
            {
                int p = chain[k];
                string nm = Name[p] ?? "?";
                if (k != 0)
                {
                    char last = nm.Length > 0 ? nm[nm.Length - 1] : '\\';
                    if (last != '\\' && pos > 0) buf[--pos] = '\\';
                }
                if (nm.Length > pos) nm = nm.Substring(0, pos);
                pos -= nm.Length;
                nm.CopyTo(0, buf, pos, nm.Length);
            }
            return new string(buf, pos, buf.Length - pos);
        }

        /// <summary>路径比较（从根逐段比较，无字符串分配）。</summary>
        public int ComparePath(int a, int b)
        {
            if (a == b) return 0;
            if (t_chainA == null) { t_chainA = new int[64]; t_chainB = new int[64]; }

            int da = 0;
            for (int p = a; p >= 0 && da < 64; p = Parent[p]) da++;
            int db = 0;
            for (int p = b; p >= 0 && db < 64; p = Parent[p]) db++;
            if (da >= 64 || db >= 64)
                return string.Compare(GetPath(a), GetPath(b), StringComparison.CurrentCultureIgnoreCase);

            int k = da;
            for (int p = a; p >= 0 && k > 0; p = Parent[p]) t_chainA[--k] = p;
            k = db;
            for (int p = b; p >= 0 && k > 0; p = Parent[p]) t_chainB[--k] = p;

            int min = da < db ? da : db;
            for (int n = 0; n < min; n++)
            {
                int c = string.Compare(Name[t_chainA[n]], Name[t_chainB[n]], StringComparison.CurrentCultureIgnoreCase);
                if (c != 0) return c;
            }
            return da.CompareTo(db);
        }

        public static string FormatDate(long ft)
        {
            if (ft <= 0) return "";
            try { return DateTime.FromFileTime(ft).ToString("yyyy/MM/dd HH:mm"); }
            catch { return ""; }
        }

        public static string FormatSize(long bytes, bool isDir)
        {
            if (isDir) return "";
            if (bytes < 1024) return bytes.ToString(CultureInfo.CurrentCulture) + " 字节";
            double v = bytes / 1024.0;
            if (v < 1024) return v.ToString("0.0", CultureInfo.CurrentCulture) + " KB";
            v /= 1024.0;
            if (v < 1024) return v.ToString("0.0", CultureInfo.CurrentCulture) + " MB";
            v /= 1024.0;
            if (v < 1024) return v.ToString("0.00", CultureInfo.CurrentCulture) + " GB";
            return (v / 1024.0).ToString("0.00", CultureInfo.CurrentCulture) + " TB";
        }

        /// <summary>属性列：与 Everything 类似，用字母表示 FILE_ATTRIBUTE_* 位。</summary>
        public static string FormatAttributes(uint a)
        {
            if (a == 0) return "";
            StringBuilder sb = new StringBuilder(8);
            if ((a & 0x20) != 0) sb.Append('A');    // Archive
            if ((a & 0x800) != 0) sb.Append('C');   // Compressed
            if ((a & 0x10) != 0) sb.Append('D');    // Directory
            if ((a & 0x4000) != 0) sb.Append('E');  // Encrypted
            if ((a & 0x2) != 0) sb.Append('H');     // Hidden
            if ((a & 0x2000) != 0) sb.Append('I');  // Not content indexed
            if ((a & 0x400) != 0) sb.Append('L');   // Reparse point
            if ((a & 0x1000) != 0) sb.Append('O');  // Offline
            if ((a & 0x200) != 0) sb.Append('P');   // Sparse
            if ((a & 0x1) != 0) sb.Append('R');     // Read-only
            if ((a & 0x4) != 0) sb.Append('S');     // System
            if ((a & 0x100) != 0) sb.Append('T');   // Temporary
            return sb.ToString();
        }
    }

    /// <summary>并行追加用的节点存储（分段加锁扩容）。</summary>
    internal sealed class NodeStore
    {
        public string[] Name;
        public int[] Parent;
        public byte[] Flags;
        public long[] Size;
        public long[] MTime;
        public long[] CTime;
        public long[] ATime;
        public uint[] Attr;
        public int Count;
        private byte[] Committed;   // 1 = 该节点字段已写完，可安全对外提供快照
        private readonly object sync = new object();

        public NodeStore(int capacity)
        {
            if (capacity < 1024) capacity = 1024;
            Name = new string[capacity];
            Parent = new int[capacity];
            Flags = new byte[capacity];
            Size = new long[capacity];
            MTime = new long[capacity];
            CTime = new long[capacity];
            ATime = new long[capacity];
            Attr = new uint[capacity];
            Committed = new byte[capacity];
        }

        private void Grow(int need)
        {
            lock (sync)
            {
                if (need <= Name.Length) return;
                long nc = Name.Length + (Name.Length >> 1) + 1024;
                if (nc < need) nc = need;
                if (nc > int.MaxValue - 16) nc = int.MaxValue - 16;
                int cap = (int)nc;
                Array.Resize(ref Name, cap);
                Array.Resize(ref Parent, cap);
                Array.Resize(ref Flags, cap);
                Array.Resize(ref Size, cap);
                Array.Resize(ref MTime, cap);
                Array.Resize(ref CTime, cap);
                Array.Resize(ref ATime, cap);
                Array.Resize(ref Attr, cap);
                Array.Resize(ref Committed, cap);
            }
        }

        public int Add(string name, int parent, bool isDir, long size, long mtime, long ctime, long atime, uint attr)
        {
            int id = Interlocked.Increment(ref Count) - 1;
            while (true)
            {
                string[] nm = Name; int[] pa = Parent; byte[] fl = Flags; long[] sz = Size, mt = MTime, ct = CTime, at = ATime; uint[] ar = Attr; byte[] cm = Committed;
                if (id >= nm.Length) { Grow(id + 1024); continue; }
                nm[id] = name;
                pa[id] = parent;
                fl[id] = isDir ? FileIndex.FlagDir : (byte)0;
                sz[id] = size;
                mt[id] = mtime;
                ct[id] = ctime;
                at[id] = atime;
                ar[id] = attr;
                // 期间若发生扩容，数组会被整体替换，写入可能落在旧数组上 → 重写一次
                if (ReferenceEquals(nm, Name) && ReferenceEquals(pa, Parent) && ReferenceEquals(fl, Flags)
                    && ReferenceEquals(sz, Size) && ReferenceEquals(mt, MTime) && ReferenceEquals(ct, CTime)
                    && ReferenceEquals(at, ATime) && ReferenceEquals(ar, Attr) && ReferenceEquals(cm, Committed))
                {
                    Volatile.Write(ref Committed[id], 1);
                    return id;
                }
            }
        }

        /// <summary>返回 [from, Count) 内从 from 起连续已提交的节点前缀末尾（用于扫描中生成一致快照）。</summary>
        public int StablePrefix(int from)
        {
            if (from < 0) from = 0;
            while (true)
            {
                int c = Volatile.Read(ref Count);
                byte[] cm = Committed;
                if (cm == null) return from;
                int n = from;
                int lim = Math.Min(c, cm.Length);
                while (n < lim && Volatile.Read(ref cm[n]) != 0) n++;
                if (n >= c) return n;
                if (n >= cm.Length) continue;   // 期间扩容，重新读取新数组
                return n;
            }
        }

        public FileIndex ToIndex()
        {
            return ToIndex(Volatile.Read(ref Count));
        }

        /// <summary>生成只包含前 count 个已提交节点的快照；数组与 NodeStore 共享（避免扫描中频繁复制大数组）。</summary>
        public FileIndex ToIndex(int count)
        {
            FileIndex idx = new FileIndex(1);
            lock (sync)
            {
                idx.Name = Name;
                idx.Parent = Parent;
                idx.Flags = Flags;
                idx.Size = Size;
                idx.MTime = MTime;
                idx.CTime = CTime;
                idx.ATime = ATime;
                idx.Attr = Attr;
                idx.Count = Math.Max(0, Math.Min(count, Name.Length));
            }
            return idx;
        }
    }

    /// <summary>父节点 -> 子节点 的 CSR 索引，用于增量刷新时复用旧子树。</summary>
    internal sealed class ChildIndex
    {
        public readonly int[] Start;   // bucket 0 = 根(parent=-1)
        public readonly int[] Items;

        public ChildIndex(FileIndex idx)
        {
            int n = idx.Count;
            int buckets = n + 2;              // bucket = parent + 1，0 号桶给根
            Start = new int[buckets];
            Items = new int[n];
            int[] cnt = new int[buckets];
            for (int i = 0; i < n; i++)
                cnt[idx.Parent[i] + 1]++;
            int acc = 0;
            for (int p = 0; p < buckets; p++)
            {
                Start[p] = acc;
                acc += cnt[p];
            }
            int[] cur = new int[buckets];
            Array.Copy(Start, cur, buckets);
            for (int i = 0; i < n; i++)
            {
                int p = idx.Parent[i] + 1;
                Items[cur[p]++] = i;
            }
        }

        /// <summary>节点 node 的子节点区间 [ChildStart, ChildEnd)。</summary>
        public int ChildStart(int node) { return Start[node + 1]; }
        public int ChildEnd(int node) { return Start[node + 2]; }
    }

    internal static class IndexIO
    {
        // 当前唯一索引格式：EVIDX005（墓碑掩码 + 名称升序表）。不再兼容旧版本格式。
        private const string Magic = "EVIDX005";

        private static int[] BuildNameOrder(FileIndex idx)
        {
            int n = idx.Count;
            int[] order = SearchEngine.Identity(n);
            if (n > 1) SearchEngine.Sort(order, SearchEngine.MakeComparator(idx, 0, false));
            return order;
        }

        public static void Save(string path, FileIndex idx, int[] nameOrderHint = null, bool keepOrderOnIndex = false)
        {
            string tmp = path + ".tmp";
            using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            using (BinaryWriter w = new BinaryWriter(fs, Encoding.UTF8))
            {
                w.Write(Encoding.ASCII.GetBytes(Magic));
                w.Write(idx.Count);
                w.Write(idx.ScannedAt);
                w.Write(idx.Roots.Length);
                for (int i = 0; i < idx.Roots.Length; i++) w.Write(idx.Roots[i]);
                // 实时补丁墓碑掩码（1 = 已删除，不参与搜索）；全量重建后会清零
                byte[] dead = idx.Dead;
                if (dead == null)
                {
                    byte[] zeros = new byte[idx.Count];
                    w.Write(zeros);
                }
                else
                {
                    byte[] dm = new byte[idx.Count];
                    int len = Math.Min(idx.Count, dead.Length);
                    Array.Copy(dead, dm, len);
                    w.Write(dm);
                }

                for (int i = 0; i < idx.Count; i++)
                {
                    w.Write(idx.Flags[i]);
                    w.Write(idx.Parent[i]);
                    w.Write(idx.Size[i]);
                    w.Write(idx.MTime[i]);
                    w.Write(idx.CTime[i]);
                    w.Write(idx.ATime[i]);
                    w.Write(idx.Attr[i]);
                    w.Write(idx.Name[i]);
                }
                // 名称升序排列（供下次启动直接显示，免去 580 万条排序等待）
                int[] order = (nameOrderHint != null && nameOrderHint.Length == idx.Count) ? nameOrderHint : BuildNameOrder(idx);
                if (keepOrderOnIndex) idx.SavedOrder = order;
                byte[] ob = new byte[idx.Count * 4];
                Buffer.BlockCopy(order, 0, ob, 0, ob.Length);
                w.Write(ob);
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        private static int ReadInt32(byte[] b, ref int p) { int v = b[p] | (b[p + 1] << 8) | (b[p + 2] << 16) | (b[p + 3] << 24); p += 4; return v; }
        private static long ReadInt64(byte[] b, ref int p) { long v = (uint)ReadInt32(b, ref p); v |= ((long)(uint)ReadInt32(b, ref p)) << 32; return v; }
        private static int Read7Bit(byte[] b, ref int p)
        {
            int v = 0, shift = 0;
            while (true) { byte x = b[p++]; v |= (x & 0x7F) << shift; if ((x & 0x80) == 0) break; shift += 7; }
            return v;
        }

        public static FileIndex Load(string path)
        {
            if (!File.Exists(path)) return null;
            // 一次性读入并按字节手动解析：比 BinaryReader 逐字段/逐字符串调用快数倍
            byte[] b = File.ReadAllBytes(path);
            if (b.Length < 16) return null;
            string mg = Encoding.ASCII.GetString(b, 0, 8);
            if (mg != Magic) return null;
            int p = 8;
            int count = ReadInt32(b, ref p);
            if (count < 0 || count > 200_000_000) return null;
            long scanned = ReadInt64(b, ref p);
            int rootN = ReadInt32(b, ref p);
            if (rootN < 0 || rootN > 4096) return null;
            string[] roots = new string[rootN];
            for (int i = 0; i < rootN; i++)
            {
                int len = Read7Bit(b, ref p);
                roots[i] = Encoding.UTF8.GetString(b, p, len);
                p += len;
            }
            if (p + count > b.Length) return null;
            // 预留余量给实时补丁追加新文件，避免每次新增都整表扩容
            FileIndex idx = new FileIndex(count + 65536);
            idx.Dead = new byte[idx.Name.Length];
            Array.Copy(b, p, idx.Dead, 0, count);
            p += count;
            // 两遍解析：第一遍只搬数值字段并记下每个名字在字节块中的偏移，第二遍多线程并行解码 UTF-8 名字
            int[] nameOff = new int[count];
            int[] nameLen = new int[count];
            for (int i = 0; i < count; i++)
            {
                idx.Flags[i] = b[p++];
                idx.Parent[i] = ReadInt32(b, ref p);
                idx.Size[i] = ReadInt64(b, ref p);
                idx.MTime[i] = ReadInt64(b, ref p);
                idx.CTime[i] = ReadInt64(b, ref p);
                idx.ATime[i] = ReadInt64(b, ref p);
                idx.Attr[i] = (uint)ReadInt32(b, ref p);
                int len = Read7Bit(b, ref p);
                nameOff[i] = p;
                nameLen[i] = len;
                p += len;
            }
            if (count > 0)
            {
                Parallel.For(0, count, i =>
                {
                    idx.Name[i] = Encoding.UTF8.GetString(b, nameOff[i], nameLen[i]);
                });
            }
            if (p + count * 4 > b.Length) return null;
            int[] order = new int[count];
            Buffer.BlockCopy(b, p, order, 0, count * 4);
            idx.SavedOrder = order;
            idx.Count = count;
            idx.Roots = roots;
            idx.ScannedAt = scanned;
            return idx;
        }
    }
}