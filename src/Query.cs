using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace EveryNothing
{
    /// <summary>把用户输入编译成可高速执行的匹配器。</summary>
    internal sealed class CompiledQuery
    {
        public string Raw = "";
        public string[] SubTerms = new string[0];
        public bool[] SubInPath = new bool[0];
        public string[] WildTerms = new string[0];
        public string[] NegTerms = new string[0];
        public string[][] ExtGroups = new string[0][];
        public PathChain[] PathChains = new PathChain[0];
        public WildPath[] WildPaths = new WildPath[0];
        /// <summary>以“盘符:”开头的路径条件：必须从路径开头严格匹配。</summary>
        public AnchoredPath[] AnchoredPaths = new AnchoredPath[0];
        /// <summary>菜单栏文件类型分类（文档/图片/视频/音频/其他）编译后的过滤条件。</summary>
        public sealed class CategoryFilter
        {
            public string Name = "";
            public string[] Patterns = new string[0];         // 名称需匹配其中之一
            public string[] ExcludePatterns = new string[0];  // 非空：名称不能匹配其中任何一个（“其他”=其余文件）
        }

        /// <summary>用户配置的过滤规则（分号 ; 分隔的通配符），名称命中的条目直接不显示。</summary>
        public string[] FilterPatterns = new string[0];
        /// <summary>过滤规则的键，用于匹配索引上缓存的排除掩码。</summary>
        public string FilterKey = "";
        public string[] CategoryPatterns = new string[0];
        public string[] CategoryExcludePatterns = new string[0];
        public string CategoryKey = "";
        // 分类通配符预拆成 *.ext 扩展名表 + 其他通配符，匹配时扩展名只做长度/字符比较，不逐个跑通配符
        public string[] CategoryExts = new string[0];
        public string[] CategoryOtherPats = new string[0];
        public string[] CategoryExcludeExts = new string[0];
        public string[] CategoryExcludeOtherPats = new string[0];
        public bool FilesOnly;
        public bool FoldersOnly;

        /// <summary>只有一个名称子串条件（无其他约束）时的快速路径标记（分类掩码由 SearchEngine 单独处理）。</summary>
        public bool IsSimpleSingleTerm
        {
            get
            {
                return SubTerms.Length == 1 && SubTerms[0].Length > 0 && !SubInPath[0]
                    && WildTerms.Length == 0 && NegTerms.Length == 0 && ExtGroups.Length == 0
                    && PathChains.Length == 0 && WildPaths.Length == 0 && AnchoredPaths.Length == 0
                    && !FilesOnly && !FoldersOnly;
            }
        }

        public bool HasCategory
        {
            get { return CategoryPatterns.Length > 0 || CategoryExcludePatterns.Length > 0; }
        }

        /// <summary>只带过滤规则、没有任何搜索条件（空搜索框）。</summary>
        public bool IsFilterOnly
        {
            get
            {
                return IsBaseQuery && CategoryPatterns.Length == 0 && CategoryExcludePatterns.Length == 0;
            }
        }

        /// <summary>没有任何搜索词/扩展名/路径条件，只受过滤规则和分类限制（空搜索框的查询）。</summary>
        public bool IsBaseQuery
        {
            get
            {
                return SubTerms.Length == 0 && WildTerms.Length == 0 && NegTerms.Length == 0
                    && ExtGroups.Length == 0 && PathChains.Length == 0 && WildPaths.Length == 0
                    && AnchoredPaths.Length == 0 && !FilesOnly && !FoldersOnly;
            }
        }

        /// <summary>next 的匹配结果是否一定包含于 prev 的匹配结果（逐字输入时用来只筛上一轮结果）。</summary>
        public static bool CanNarrow(CompiledQuery prev, CompiledQuery next)
        {
            if (prev == null || next == null) return false;
            // 类型/分类限制只能是“新增”才算收窄；改变或取消分类过滤不算
            if (prev.FilesOnly && !next.FilesOnly) return false;
            if (prev.FoldersOnly && !next.FoldersOnly) return false;
            if (prev.CategoryKey != next.CategoryKey) return false;
            if (prev.FilterKey != next.FilterKey) return false;
            if (!PrefixOf(prev.WildTerms, next.WildTerms)) return false;
            if (!PrefixOf(prev.NegTerms, next.NegTerms)) return false;
            if (prev.ExtGroups.Length > next.ExtGroups.Length) return false;
            for (int k = 0; k < prev.ExtGroups.Length; k++)
                if (!SameArr(prev.ExtGroups[k], next.ExtGroups[k])) return false;
            if (prev.PathChains.Length > next.PathChains.Length) return false;
            for (int k = 0; k < prev.PathChains.Length; k++)
                if (!string.Equals(prev.PathChains[k].Key, next.PathChains[k].Key, StringComparison.Ordinal)) return false;
            if (prev.WildPaths.Length > next.WildPaths.Length) return false;
            for (int k = 0; k < prev.WildPaths.Length; k++)
                if (!string.Equals(prev.WildPaths[k].Key, next.WildPaths[k].Key, StringComparison.Ordinal)) return false;
            if (prev.AnchoredPaths.Length > next.AnchoredPaths.Length) return false;
            for (int k = 0; k < prev.AnchoredPaths.Length; k++)
                if (!string.Equals(prev.AnchoredPaths[k].Key, next.AnchoredPaths[k].Key, StringComparison.Ordinal)) return false;
            if (next.SubTerms.Length < prev.SubTerms.Length) return false;
            for (int k = 0; k < prev.SubTerms.Length; k++)
            {
                if (prev.SubInPath[k] != next.SubInPath[k]) return false;
                if (!next.SubTerms[k].StartsWith(prev.SubTerms[k], StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        private static bool PrefixOf(string[] prev, string[] next)
        {
            if (prev.Length > next.Length) return false;
            for (int i = 0; i < prev.Length; i++)
                if (!string.Equals(prev[i], next[i], StringComparison.Ordinal)) return false;
            return true;
        }

        private static bool SameArr(string[] a, string[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (!string.Equals(a[i], b[i], StringComparison.Ordinal)) return false;
            return true;
        }

        public sealed class WildPath
        {
            public string[] Ancestors;   // 需要依次出现在祖先链上的路径分段（不含目标自身）
            public string Pattern;       // 目标自身名称的通配符
            public bool LeadSep;         // 词以分隔符开头：第一个祖先分段必须对齐目录名开头
            public string Key;           // 规范化键，用于 CanNarrow 比较
        }

        /// <summary>不含盘符的路径条件（如 \Windows\ 或 财务部\2024）。</summary>
        public sealed class PathChain
        {
            public string[] Parts;
            public bool LeadSep;         // 词以 \ 或 / 开头：首段从目录名开头对齐
            public bool TrailSep;        // 词以 \ 或 / 结尾：末段对齐目录名结尾
            public string Key;
        }

        /// <summary>以“盘符:”开头的路径条件：整个路径必须从开头（盘符根）严格前缀匹配。</summary>
        public sealed class AnchoredPath
        {
            public string Key;
            public string Drive;         // 如 "C:"
            public string[] Rest;        // 盘符之后的路径分段
            public bool TrailingSep;     // 以分隔符结尾：末段需完整匹配目录名
            public bool LastIsWildcard;  // 末段含通配符且不以分隔符结尾：匹配节点自身名称
        }

        [ThreadStatic] private static int[] t_ancChain;

        public bool IsEmpty
            {
                get
                {
                    return SubTerms.Length == 0 && WildTerms.Length == 0 && ExtGroups.Length == 0
                        && PathChains.Length == 0 && WildPaths.Length == 0 && AnchoredPaths.Length == 0
                        && FilterPatterns.Length == 0
                        && CategoryPatterns.Length == 0 && CategoryExcludePatterns.Length == 0
                        && !FilesOnly && !FoldersOnly;
                }
            }

        public static CompiledQuery Parse(string text, bool matchPathDefault, string filter = null, CategoryFilter category = null)
        {
            CompiledQuery q = new CompiledQuery();
            q.Raw = text ?? "";
            if (category != null)
            {
                q.CategoryPatterns = category.Patterns ?? new string[0];
                q.CategoryExcludePatterns = category.ExcludePatterns ?? new string[0];
                if (q.CategoryPatterns.Length > 0 || q.CategoryExcludePatterns.Length > 0)
                {
                    q.CategoryKey = (category.Name ?? "") + "\u0002" + string.Join("\u0001", q.CategoryPatterns)
                        + "\u0003" + string.Join("\u0001", q.CategoryExcludePatterns);
                    List<string> catExts = new List<string>(), catOther = new List<string>();
                    SplitExtPatterns(q.CategoryPatterns, catExts, catOther);
                    q.CategoryExts = catExts.ToArray();
                    q.CategoryOtherPats = catOther.ToArray();
                    catExts.Clear(); catOther.Clear();
                    SplitExtPatterns(q.CategoryExcludePatterns, catExts, catOther);
                    q.CategoryExcludeExts = catExts.ToArray();
                    q.CategoryExcludeOtherPats = catOther.ToArray();
                }
            }
            if (!string.IsNullOrEmpty(filter))
            {
                List<string> fp = new List<string>();
                foreach (string p in filter.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string t = p.Trim();
                    if (t.Length > 0) fp.Add(t);
                }
                q.FilterPatterns = fp.ToArray();
                q.FilterKey = string.Join("\u0001", q.FilterPatterns);
            }
            List<string> sub = new List<string>(), neg = new List<string>(), wild = new List<string>();
            List<bool> subPath = new List<bool>();
            List<string[]> exts = new List<string[]>();
            List<PathChain> chains = new List<PathChain>();
            List<WildPath> wildPaths = new List<WildPath>();
            List<AnchoredPath> anchored = new List<AnchoredPath>();

            foreach (string token in Tokenize(q.Raw))
            {
                string t = token;
                if (t.Length == 0) continue;
                bool negative = false;
                if (t.Length > 1 && (t[0] == '!' || t[0] == '-')) { negative = true; t = t.Substring(1); }
                if (t.Length == 0) continue;

                string low = t.ToLowerInvariant();
                // ---- file: / folder: 过滤器（Everything 语法）----
                if (low.StartsWith("file:") || low.StartsWith("folder:"))
                {
                    bool folder = low.StartsWith("folder:");
                    if (folder) q.FoldersOnly = true; else q.FilesOnly = true;
                    string body = t.Substring(folder ? 7 : 5);
                    if (body.Length > 0)
                    {
                        // file:xxx / folder:xxx 后面还可以跟条件
                        if (negative) neg.Add(body);
                        else AddTerm(body, false, matchPathDefault, sub, subPath, wild, chains, wildPaths, anchored);
                    }
                    // 如果同时出现 file: 和 folder: 则不冲突处理：二者都要求 → 无结果（Match 中自然过滤）
                    continue;
                }
                // ---- ext: / *.pdf ----
                if (low.StartsWith("ext:") || low.StartsWith("*.", StringComparison.Ordinal))
                {
                    string body = low.StartsWith("ext:") ? t.Substring(4) : t;
                    string[] parts = body.Split(new[] { ';', ',', '|', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    List<string> list = new List<string>();
                    foreach (string p in parts)
                    {
                        string e = p.Trim().TrimStart('*').TrimStart('.');
                        if (e.Length > 0) list.Add(e.ToLowerInvariant());
                    }
                    if (list.Count > 0) { if (negative) neg.Add(body); else exts.Add(list.ToArray()); }
                    continue;
                }
                if (low.StartsWith("path:"))
                {
                    string body = t.Substring(5);
                    if (body.Length > 0)
                    {
                        if (negative) neg.Add(body);
                        else AddPathTerm(body, chains, wildPaths, anchored);
                    }
                    continue;
                }
                if (negative) { neg.Add(t); continue; }
                AddTerm(t, false, matchPathDefault, sub, subPath, wild, chains, wildPaths, anchored);
            }

            q.SubTerms = sub.ToArray();
            q.SubInPath = subPath.ToArray();
            q.WildTerms = wild.ToArray();
            q.NegTerms = neg.ToArray();
            q.ExtGroups = exts.ToArray();
            q.PathChains = chains.ToArray();
            q.WildPaths = wildPaths.ToArray();
            q.AnchoredPaths = anchored.ToArray();
            return q;
        }

        private static void AddTerm(string t, bool negative, bool matchPathDefault,
            List<string> sub, List<bool> subPath, List<string> wild, List<PathChain> chains,
            List<WildPath> wildPaths, List<AnchoredPath> anchored)
        {
            if (t.Length == 0) return;
            // 含路径分隔符 → 路径条件（可能最后一段是通配符，如 W:\采购部\*.pdf）
            if (t.IndexOf('\\') >= 0 || t.IndexOf('/') >= 0)
            {
                AddPathTerm(t, chains, wildPaths, anchored);
                return;
            }
            if (t.IndexOf('*') >= 0 || t.IndexOf('?') >= 0) { wild.Add(t); return; }
            sub.Add(t);
            subPath.Add(matchPathDefault);
        }

        private static bool HasWildcard(string s)
        {
            return s != null && (s.IndexOf('*') >= 0 || s.IndexOf('?') >= 0);
        }

        private static bool IsAsciiLetter(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
        }

        private static void AddPathTerm(string t, List<PathChain> chains, List<WildPath> wildPaths,
            List<AnchoredPath> anchored)
        {
            bool leadingSep = t.Length > 0 && (t[0] == '\\' || t[0] == '/');
            bool trailingSep = t.Length > 0 && (t[t.Length - 1] == '\\' || t[t.Length - 1] == '/');
            // 盘符 + 冒号开头（如 C:\Windows\）：必须从路径开头严格匹配
            if (t.Length >= 3 && IsAsciiLetter(t[0]) && t[1] == ':' && (t[2] == '\\' || t[2] == '/'))
            {
                string norm = t.Replace('/', '\\');
                string[] rawParts = norm.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
                AnchoredPath ap = new AnchoredPath();
                ap.Drive = rawParts[0];
                ap.Rest = new string[rawParts.Length - 1];
                Array.Copy(rawParts, 1, ap.Rest, 0, ap.Rest.Length);
                ap.TrailingSep = trailingSep;
                ap.LastIsWildcard = !trailingSep && ap.Rest.Length > 0 && HasWildcard(ap.Rest[ap.Rest.Length - 1]);
                ap.Key = "A|" + norm.ToLowerInvariant();
                anchored.Add(ap);
                return;
            }
            string[] parts = t.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                PathChain empty = new PathChain();
                empty.Parts = new[] { t };
                empty.LeadSep = leadingSep;
                empty.TrailSep = trailingSep;
                empty.Key = "C|0|0|" + t.ToLowerInvariant();
                chains.Add(empty);
                return;
            }

            string last = parts[parts.Length - 1];
            if (!trailingSep && HasWildcard(last))
            {
                // 最后一段是通配符：它匹配节点自身名称，前面的分段匹配祖先链
                WildPath wp = new WildPath();
                wp.Pattern = last;
                wp.Ancestors = new string[parts.Length - 1];
                Array.Copy(parts, 0, wp.Ancestors, 0, parts.Length - 1);
                wp.LeadSep = leadingSep;
                wp.Key = "W|" + (leadingSep ? "1" : "0") + "|" + string.Join("\\", parts).ToLowerInvariant();
                wildPaths.Add(wp);
                return;
            }
            PathChain pc = new PathChain();
            pc.Parts = parts;
            pc.LeadSep = leadingSep;
            pc.TrailSep = trailingSep;
            pc.Key = "C|" + (leadingSep ? "1" : "0") + (trailingSep ? "1" : "0") + "|" + string.Join("\\", parts).ToLowerInvariant();
            chains.Add(pc);
        }

        public bool Match(FileIndex idx, int i)
        {
            if (idx.IsDead(i)) return false;
            if (FilesOnly && idx.IsDir(i)) return false;
            if (FoldersOnly && !idx.IsDir(i)) return false;

            string name = idx.Name[i];

            if (FilterPatterns.Length > 0)
            {
                byte[] mask = idx.ExcludedMask;
                // 过滤掩码可能只覆盖实时追加前的前缀：掩码内的直接读字节，越界的新节点回退到规则匹配
                if (mask != null && idx.ExcludedMaskKey == FilterKey && i < mask.Length)
                {
                    if (mask[i] != 0) return false;
                }
                else
                {
                    for (int k = 0; k < FilterPatterns.Length; k++)
                        if (WildcardMatch(name, FilterPatterns[k])) return false;
                }
            }

            // 菜单栏文件类型分类：优先用预计算的分类掩码；“其他”=不能命中其余分类的任何格式
            if (CategoryPatterns.Length > 0 || CategoryExcludePatterns.Length > 0)
            {
                byte[] cm = idx.CategoryMask;
                if (cm != null && idx.CategoryMaskKey == CategoryKey && cm.Length >= idx.Count)
                {
                    if (i >= cm.Length || cm[i] == 0) return false;
                }
                else
                {
                    if (idx.IsDir(i)) return false;
                    if (CategoryPatterns.Length > 0)
                    {
                        if (!MatchExtension(name, CategoryExts) && !MatchAnyPattern(name, CategoryOtherPats)) return false;
                    }
                    else
                    {
                        if (MatchExtension(name, CategoryExcludeExts) || MatchAnyPattern(name, CategoryExcludeOtherPats)) return false;
                    }
                }
            }

            for (int k = 0; k < SubTerms.Length; k++)
            {
                if (name.IndexOf(SubTerms[k], StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (SubInPath[k] && ChainMatchFrom(idx, i, Single(SubTerms[k]), false, false)) continue;
                return false;
            }
            for (int k = 0; k < WildTerms.Length; k++)
                if (!WildcardMatch(name, WildTerms[k])) return false;
            for (int k = 0; k < NegTerms.Length; k++)
                if (name.IndexOf(NegTerms[k], StringComparison.OrdinalIgnoreCase) >= 0) return false;

            if (ExtGroups.Length > 0)
            {
                string ext = GetExtension(name);
                bool ok = false;
                for (int g = 0; g < ExtGroups.Length && !ok; g++)
                {
                    string[] grp = ExtGroups[g];
                    for (int e = 0; e < grp.Length; e++)
                        if (string.Equals(grp[e], ext, StringComparison.OrdinalIgnoreCase)) { ok = true; break; }
                }
                if (!ok) return false;
            }

            for (int k = 0; k < AnchoredPaths.Length; k++)
                if (!AnchoredMatch(idx, i, AnchoredPaths[k])) return false;

            for (int k = 0; k < PathChains.Length; k++)
                if (!ChainMatch(idx, i, PathChains[k])) return false;

            for (int k = 0; k < WildPaths.Length; k++)
            {
                WildPath wp = WildPaths[k];
                if (!WildcardMatch(name, wp.Pattern)) return false;
                if (wp.Ancestors.Length > 0 && !ChainMatchFrom(idx, idx.Parent[i], wp.Ancestors, wp.LeadSep, true)) return false;
            }

            return true;
        }

        private static IEnumerable<string> Tokenize(string text)
        {
            StringBuilder sb = new StringBuilder();
            bool inQuote = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"') { inQuote = !inQuote; continue; }
                if (!inQuote && char.IsWhiteSpace(c))
                {
                    if (sb.Length > 0) { yield return sb.ToString(); sb.Length = 0; }
                    continue;
                }
                sb.Append(c);
            }
            if (sb.Length > 0) yield return sb.ToString();
        }

        private static string[] Single(string s) { return new[] { s }; }

        /// <summary>向上逐级匹配路径分段（不构造完整路径字符串）。</summary>
        public static bool ChainMatch(FileIndex idx, int node, PathChain pc)
        {
            return ChainMatchFrom(idx, node, pc.Parts, pc.LeadSep, pc.TrailSep);
        }

        /// <summary>不含盘符的路径条件：逐级向上按分段匹配（允许分段之间隔着若干层目录）。
        /// 分段按其在词中的位置对齐目录名边界：开头带 \ 的首段需从目录名开头匹配，
        /// 后面还有分段（或以 \ 结尾）的末段需匹配到目录名结尾，其余为子串匹配。</summary>
        public static bool ChainMatchFrom(FileIndex idx, int start, string[] parts, bool leadSep, bool tailSep)
        {
            if (parts.Length == 0) return true;
            if (start < 0) return false;
            int m = parts.Length;
            int k = m - 1;
            for (int p = start; p >= 0 && k >= 0; p = idx.Parent[p])
            {
                string name = idx.Name[p];
                if (name == null) continue;
                // 根节点名称可能自带多段路径（如 UNC 根 "\\server\share\" 或 "D:\Folder\"），拆成虚拟分段逐段匹配
                if (name.IndexOf('\\') >= 0 || name.IndexOf('/') >= 0)
                {
                    string[] segs = name.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int s = segs.Length - 1; s >= 0 && k >= 0; s--)
                        if (PartMatchesSegment(segs[s], parts[k], k, m, leadSep, tailSep)) k--;
                    continue;
                }
                if (PartMatchesSegment(name, parts[k], k, m, leadSep, tailSep)) k--;
            }
            return k < 0;
        }

        /// <summary>路径分段是否匹配某个目录名（按边界对齐要求做全名/前缀/后缀/子串比较）。</summary>
        private static bool PartMatchesSegment(string name, string part, int k, int m, bool leadSep, bool tailSep)
        {
            bool alignStart = k > 0 || leadSep;
            bool alignEnd = k < m - 1 || tailSep;
            bool wild = HasWildcard(part);
            if (alignStart && alignEnd)
                return wild ? WildcardMatch(name, part) : string.Equals(name, part, StringComparison.OrdinalIgnoreCase);
            if (wild)
            {
                if (alignStart) return WildcardMatch(name, part.EndsWith("*", StringComparison.Ordinal) ? part : part + "*");
                return WildcardMatch(name, part.StartsWith("*", StringComparison.Ordinal) ? part : "*" + part);
            }
            if (alignStart) return name.StartsWith(part, StringComparison.OrdinalIgnoreCase);
            if (alignEnd) return name.EndsWith(part, StringComparison.OrdinalIgnoreCase);
            return name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>目录名是否完整匹配一个路径分段（不含通配符时按目录名整体相等比较）。</summary>
        private static bool SegmentFullMatch(string name, string part)
        {
            if (name == null) return false;
            if (HasWildcard(part)) return WildcardMatch(name, part);
            return string.Equals(name, part, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>盘符锚定路径：从索引根（如 C:\）开始逐段严格前缀匹配，不允许在路径中间出现。</summary>
        private static bool AnchoredMatch(FileIndex idx, int node, AnchoredPath ap)
        {
            int[] chain = t_ancChain;
            if (chain == null) { chain = new int[64]; t_ancChain = chain; }
            int depth = 0;
            int p = node;
            while (p >= 0 && depth < 100000)
            {
                if (depth >= chain.Length)
                {
                    Array.Resize(ref chain, chain.Length * 2);
                    t_ancChain = chain;
                }
                chain[depth++] = p;
                p = idx.Parent[p];
            }
            if (depth == 0) return false;

            // 根节点名称形如 "C:\" 或 "D:\Folder\"
            string rootName = idx.Name[chain[depth - 1]];
            if (rootName == null) return false;
            string[] rootParts = rootName.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (rootParts.Length == 0 || !string.Equals(rootParts[0], ap.Drive, StringComparison.OrdinalIgnoreCase)) return false;
            int r = rootParts.Length - 1;          // 根节点自身带有的子目录层数

            string[] rest = ap.Rest;
            int m = rest.Length;
            if (m == 0) return true;               // 仅 "C:\"：该盘下所有条目

            // 路径分段序列：先根节点自带的子目录，再逐层到目标节点；长度 L = r + (depth - 1)
            int L = r + depth - 1;

            if (ap.LastIsWildcard)
            {
                if (L < m) return false;           // 祖先层数 L-1 需容纳前 m-1 段
                for (int j = 0; j < m - 1; j++)
                {
                    string seg = j < r ? rootParts[j + 1] : idx.Name[chain[depth - j + r - 2]];
                    if (!SegmentFullMatch(seg, rest[j])) return false;
                }
                string targetName = idx.Name[node];
                return targetName != null && WildcardMatch(targetName, rest[m - 1]);
            }

            if (L < m) return false;
            for (int j = 0; j < m - 1; j++)
            {
                string seg = j < r ? rootParts[j + 1] : idx.Name[chain[depth - j + r - 2]];
                if (!SegmentFullMatch(seg, rest[j])) return false;
            }
            string lastName = (m - 1) < r ? rootParts[m] : idx.Name[chain[depth - (m - 1) + r - 2]];
            string lastSeg = rest[m - 1];
            if (ap.TrailingSep) return SegmentFullMatch(lastName, lastSeg);
            if (HasWildcard(lastSeg)) return lastName != null && WildcardMatch(lastName, lastSeg);
            return lastName != null && lastName.StartsWith(lastSeg, StringComparison.OrdinalIgnoreCase);
        }

        public static string GetExtension(string name)
        {
            int dot = name.LastIndexOf('.');
            if (dot <= 0) return "";
            if (dot == name.Length - 1) return "";
            return name.Substring(dot + 1);
        }

        /// <summary>把 *.ext 形式的模式拆成小写扩展名（不含点），其余通配符原样保留。</summary>
        private static void SplitExtPatterns(string[] pats, List<string> exts, List<string> other)
        {
            for (int k = 0; k < pats.Length; k++)
            {
                string s = (pats[k] ?? "").Trim();
                if (s.Length < 3) { if (s.Length > 0) other.Add(s); continue; }
                if (s[0] == '*' && s[1] == '.' && s.IndexOf('*', 2) < 0 && s.IndexOf('?') < 0)
                {
                    string e = s.Substring(2).ToLowerInvariant();
                    if (!exts.Contains(e)) exts.Add(e);
                }
                else if (!other.Contains(s)) other.Add(s);
            }
        }

        /// <summary>名称的扩展名是否在给定的小写扩展名表中（不分配字符串）。</summary>
        public static bool MatchExtension(string name, string[] exts)
        {
            if (name == null || exts.Length == 0) return false;
            int dot = name.LastIndexOf('.');
            if (dot < 0 || dot == name.Length - 1) return false;
            int len = name.Length - dot - 1;
            for (int k = 0; k < exts.Length; k++)
            {
                string e = exts[k];
                if (e.Length != len) continue;
                bool ok = true;
                for (int j = 0; j < len; j++)
                {
                    if (char.ToLowerInvariant(name[dot + 1 + j]) != e[j]) { ok = false; break; }
                }
                if (ok) return true;
            }
            return false;
        }

        /// <summary>名称是否匹配模式列表中的任意一个；*.ext 形式走快速后缀比较。</summary>
        public static bool MatchAnyPattern(string name, string[] pats)
        {
            if (name == null) return false;
            for (int k = 0; k < pats.Length; k++)
            {
                string p = pats[k];
                if (p.Length >= 2 && p[0] == '*' && p[1] == '.' && p.IndexOf('*', 1) < 0 && p.IndexOf('?') < 0)
                {
                    int suf = p.Length - 1;
                    if (name.Length >= suf)
                    {
                        int off = name.Length - suf;
                        bool ok = true;
                        for (int j = 0; j < suf; j++)
                        {
                            if (char.ToLowerInvariant(name[off + j]) != char.ToLowerInvariant(p[j + 1])) { ok = false; break; }
                        }
                        if (ok) return true;
                    }
                    continue;
                }
                if (WildcardMatch(name, p)) return true;
            }
            return false;
        }

        public static bool WildcardMatch(string s, string pat)
        {
            int si = 0, pi = 0, star = -1, mark = 0;
            while (si < s.Length)
            {
                if (pi < pat.Length && (pat[pi] == '?' || CharEq(pat[pi], s[si]))) { si++; pi++; }
                else if (pi < pat.Length && pat[pi] == '*') { star = pi++; mark = si; }
                else if (star >= 0) { pi = star + 1; si = ++mark; }
                else return false;
            }
            while (pi < pat.Length && pat[pi] == '*') pi++;
            return pi == pat.Length;
        }

        private static bool CharEq(char a, char b)
        {
            if (a == b) return true;
            return char.ToLowerInvariant(a) == char.ToLowerInvariant(b);
        }
    }

    internal static class SearchEngine
    {
        private const int ChunkSize = 1 << 16;

        /// <summary>并行线程数，0 = 自动（CPU 核心数）。</summary>
        public static int MaxThreads = 0;

        private static int Threads
        {
            get
            {
                if (MaxThreads > 0) return MaxThreads;
                return Environment.ProcessorCount;
            }
        }

        public static int[] Identity(int n)
        {
            int[] a = new int[n];
            for (int i = 0; i < n; i++) a[i] = i;
            return a;
        }

        /// <summary>为索引按当前过滤规则构建一次性的排除掩码（1 = 排除），之后每次匹配只需读一个字节。</summary>
        public static byte[] EnsureFilterMask(FileIndex idx, CompiledQuery q)
        {
            if (q.FilterPatterns.Length == 0) return null;
            byte[] m = idx.ExcludedMask;
            if (m != null && idx.ExcludedMaskKey == q.FilterKey) return m;
            lock (idx)
            {
                m = idx.ExcludedMask;
                if (m != null && idx.ExcludedMaskKey == q.FilterKey) return m;
                int n = idx.Count;
                byte[] mask = new byte[n];
                string[] pats = q.FilterPatterns;
                string[] names = idx.Name;
                byte[] dead = idx.Dead;
                int threads = Threads;
                int chunk = Math.Max(1024, (n + threads * 4 - 1) / (threads * 4));
                int blocks = (n + chunk - 1) / chunk;
                Parallel.For(0, blocks, b =>
                {
                    int from = b * chunk, to = Math.Min(n, from + chunk);
                    for (int i = from; i < to; i++)
                    {
                        if (dead != null && dead[i] != 0) { mask[i] = 1; continue; }
                        string nm = names[i];
                        if (nm == null) continue;
                        for (int k = 0; k < pats.Length; k++)
                            if (CompiledQuery.WildcardMatch(nm, pats[k])) { mask[i] = 1; break; }
                    }
                });
                if (idx.Count != n) return mask;   // 构建期间索引有实时追加，先不挂到 idx 上，避免长度不匹配
                idx.ExcludedMaskKey = q.FilterKey;
                idx.ExcludedMask = mask;
                return mask;
            }
        }

        /// <summary>按当前菜单分类构建一次性的掩码（1 = 属于该分类的文件），之后每次匹配只看一个字节。</summary>
        public static byte[] EnsureCategoryMask(FileIndex idx, CompiledQuery q)
        {
            if (!q.HasCategory) return null;
            byte[] m = idx.CategoryMask;
            if (m != null && idx.CategoryMaskKey == q.CategoryKey) return m;
            lock (idx)
            {
                m = idx.CategoryMask;
                if (m != null && idx.CategoryMaskKey == q.CategoryKey) return m;
                int n = idx.Count;
                byte[] mask = new byte[n];
                string[] names = idx.Name;
                byte[] flags = idx.Flags;
                byte[] dead = idx.Dead;
                bool useInclude = q.CategoryPatterns.Length > 0;
                string[] incExts = q.CategoryExts, incOther = q.CategoryOtherPats;
                string[] excExts = q.CategoryExcludeExts, excOther = q.CategoryExcludeOtherPats;
                int threads = Threads;
                int chunk = Math.Max(1024, (n + threads * 4 - 1) / (threads * 4));
                int blocks = (n + chunk - 1) / chunk;
                Parallel.For(0, blocks, b =>
                {
                    int from = b * chunk, to = Math.Min(n, from + chunk);
                    for (int i = from; i < to; i++)
                    {
                        if (dead != null && dead[i] != 0) continue;
                        if ((flags[i] & FileIndex.FlagDir) != 0) continue;
                        string nm = names[i];
                        if (nm == null) continue;
                        bool ok = useInclude
                            ? (CompiledQuery.MatchExtension(nm, incExts) || CompiledQuery.MatchAnyPattern(nm, incOther))
                            : !(CompiledQuery.MatchExtension(nm, excExts) || CompiledQuery.MatchAnyPattern(nm, excOther));
                        if (ok) mask[i] = 1;
                    }
                });
                if (idx.Count != n) return mask;   // 构建期间索引有实时追加，先不挂到 idx 上
                idx.CategoryMaskKey = q.CategoryKey;
                idx.CategoryMask = mask;
                return mask;
            }
        }

        /// <summary>多线程扫描全部条目，返回匹配的索引（按索引顺序）。</summary>
        public static int[] Search(FileIndex idx, CompiledQuery q, CancellationToken ct)
        {
            int n = idx.Count;
            if (q.IsEmpty)
            {
                byte[] d0 = idx.Dead;
                if (d0 == null)
                {
                    return Identity(n);
                }
                int live = 0;
                for (int i = 0; i < n; i++) if (d0[i] == 0) live++;
                int[] id = new int[live];
                int pos = 0;
                for (int i = 0; i < n; i++) if (d0[i] == 0) id[pos++] = i;
                return id;
            }
            EnsureFilterMask(idx, q);
            byte[] catMask = EnsureCategoryMask(idx, q);
            bool hasCat = q.HasCategory;
            bool simple = q.IsSimpleSingleTerm && (!hasCat || (catMask != null && idx.CategoryMaskKey == q.CategoryKey && catMask.Length >= n));
            string term = simple ? q.SubTerms[0] : null;
            byte[] mask = idx.ExcludedMask;
            bool maskOk = mask != null && idx.ExcludedMaskKey == q.FilterKey && mask.Length >= n;
            bool catOk = catMask != null && idx.CategoryMaskKey == q.CategoryKey && catMask.Length >= n;
            byte[] dead = idx.Dead;
            string[] names = idx.Name;
            int chunks = (n + ChunkSize - 1) / ChunkSize;
            if (chunks <= 0) chunks = 1;
            List<int>[] buckets = new List<int>[chunks];
            ParallelOptions po = new ParallelOptions();
            po.CancellationToken = ct;
            po.MaxDegreeOfParallelism = Threads;
            try
            {
                Parallel.For(0, chunks, po, c =>
                {
                    int from = c * ChunkSize;
                    int to = Math.Min(n, from + ChunkSize);
                    List<int> list = new List<int>(64);
                    if (simple)
                    {
                        for (int i = from; i < to; i++)
                        {
                            if (dead != null && dead[i] != 0) continue;
                            if (maskOk && mask[i] != 0) continue;
                            if (catOk && catMask[i] == 0) continue;
                            string nm = names[i];
                            if (nm == null) continue;
                            if (nm.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) list.Add(i);
                        }
                    }
                    else
                    {
                        for (int i = from; i < to; i++)
                            if (q.Match(idx, i)) list.Add(i);
                    }
                    buckets[c] = list;
                });
            }
            catch (OperationCanceledException) { return new int[0]; }

            return Combine(buckets);
        }

        /// <summary>按给定顺序数组(order，例如按名称升序排好的全量顺序，或上一轮已排序的结果)筛选匹配项，
        /// 结果保持 order 的相对顺序，因此无需再排序。</summary>
        public static int[] SearchOrdered(FileIndex idx, CompiledQuery q, int[] order, CancellationToken ct)
        {
            if (order == null) return new int[0];
            int total = order.Length;
            if (total == 0) return new int[0];
            EnsureFilterMask(idx, q);
            int n = idx.Count;
            byte[] catMask = EnsureCategoryMask(idx, q);
            bool hasCat = q.HasCategory;
            bool simple = q.IsSimpleSingleTerm && (!hasCat || (catMask != null && idx.CategoryMaskKey == q.CategoryKey && catMask.Length >= n));
            string term = simple ? q.SubTerms[0] : null;
            byte[] mask = idx.ExcludedMask;
            bool maskOk = mask != null && idx.ExcludedMaskKey == q.FilterKey && mask.Length >= n;
            bool catOk = catMask != null && idx.CategoryMaskKey == q.CategoryKey && catMask.Length >= n;
            byte[] dead = idx.Dead;
            string[] names = idx.Name;
            int chunks = (total + ChunkSize - 1) / ChunkSize;
            if (chunks <= 0) chunks = 1;
            List<int>[] buckets = new List<int>[chunks];
            ParallelOptions po = new ParallelOptions();
            po.CancellationToken = ct;
            po.MaxDegreeOfParallelism = Threads;
            try
            {
                Parallel.For(0, chunks, po, c =>
                {
                    int from = c * ChunkSize;
                    int to = Math.Min(total, from + ChunkSize);
                    List<int> list = new List<int>(64);
                    if (simple)
                    {
                        for (int p = from; p < to; p++)
                        {
                            int node = order[p];
                            if ((uint)node >= (uint)n) continue;
                            if (dead != null && dead[node] != 0) continue;
                            if (maskOk && mask[node] != 0) continue;
                            if (catOk && catMask[node] == 0) continue;
                            string nm = names[node];
                            if (nm == null) continue;
                            if (nm.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) list.Add(node);
                        }
                    }
                    else
                    {
                        for (int p = from; p < to; p++)
                        {
                            int node = order[p];
                            if ((uint)node >= (uint)n) continue;
                            if (q.Match(idx, node)) list.Add(node);
                        }
                    }
                    buckets[c] = list;
                });
            }
            catch (OperationCanceledException) { return new int[0]; }

            return Combine(buckets);
        }

        private static int[] Combine(List<int>[] buckets)
        {
            int total = 0;
            for (int c = 0; c < buckets.Length; c++) if (buckets[c] != null) total += buckets[c].Count;
            int[] result = new int[total];
            int pos = 0;
            for (int c = 0; c < buckets.Length; c++)
            {
                List<int> b = buckets[c];
                if (b == null || b.Count == 0) continue;
                b.CopyTo(result, pos);
                pos += b.Count;
            }
            return result;
        }

        /// <summary>资源管理器风格的自然排序：忽略大小写 + 数字按数值比较 + 中文回退到本地化比较。</summary>
        public static int CompareName(string x, string y)
        {
            int nx = x.Length, ny = y.Length;
            int i = 0, j = 0;
            while (i < nx && j < ny)
            {
                char cx = x[i], cy = y[j];
                if (cx == cy) { i++; j++; continue; }

                char lx = char.ToLowerInvariant(cx), ly = char.ToLowerInvariant(cy);
                if (lx == ly) { i++; j++; continue; }

                if (cx >= '0' && cx <= '9' && cy >= '0' && cy <= '9')
                {
                    int si = i, sj = j;
                    long vx = 0, vy = 0;
                    while (i < nx && x[i] >= '0' && x[i] <= '9') { if (vx < 100000000000L) vx = vx * 10 + (x[i] - '0'); i++; }
                    while (j < ny && y[j] >= '0' && y[j] <= '9') { if (vy < 100000000000L) vy = vy * 10 + (y[j] - '0'); j++; }
                    if (vx != vy) return vx < vy ? -1 : 1;
                    int lenX = i - si, lenY = j - sj;
                    if (lenX != lenY) return lenX < lenY ? -1 : 1;
                    continue;
                }

                if (lx < 128 && ly < 128) return lx < ly ? -1 : 1;

                return string.Compare(x, y, StringComparison.CurrentCultureIgnoreCase);
            }
            if (i < nx) return 1;
            if (j < ny) return -1;
            return 0;
        }

        /// <summary>比较两个名称的扩展名（不分配字符串）。</summary>
        public static int CompareExtension(string a, string b)
        {
            int da = a.LastIndexOf('.'), db = b.LastIndexOf('.');
            int la = da <= 0 ? 0 : a.Length - da - 1;
            int lb = db <= 0 ? 0 : b.Length - db - 1;
            int ia = da <= 0 ? 0 : da + 1, ib = db <= 0 ? 0 : db + 1;
            int n = Math.Min(la, lb);
            for (int k = 0; k < n; k++)
            {
                char ca = char.ToLowerInvariant(a[ia + k]);
                char cb = char.ToLowerInvariant(b[ib + k]);
                if (ca != cb) return ca < cb ? -1 : 1;
            }
            return la.CompareTo(lb);
        }

        // 列 ID 常量（与 MainForm 的列定义一致）
        public const int ColName = 0, ColPath = 1, ColSize = 2, ColExt = 3, ColType = 4, ColModified = 5,
            ColCreated = 6, ColAccessed = 7, ColAttr = 8, ColRecentlyChanged = 9, ColRunCount = 10, ColDateRun = 11, ColFileList = 12;

        public static Comparison<int> MakeComparator(FileIndex idx, int column, bool desc)
        {
            Comparison<int> cmp;
            switch (column)
            {
                case ColPath:
                    cmp = (a, b) => idx.ComparePath(a, b);
                    break;
                case ColSize:
                    cmp = (a, b) =>
                    {
                        long d = idx.Size[a] - idx.Size[b];
                        if (d != 0) return d < 0 ? -1 : 1;
                        return 0;
                    };
                    break;
                case ColExt:
                    cmp = (a, b) =>
                    {
                        int c = CompareExtension(idx.Name[a], idx.Name[b]);
                        if (c != 0) return c;
                        return CompareName(idx.Name[a], idx.Name[b]);
                    };
                    break;
                case ColType:
                    cmp = (a, b) =>
                    {
                        // 类型由扩展名决定：先按扩展名，再按名称
                        int c = CompareExtension(idx.Name[a], idx.Name[b]);
                        if (c != 0) return c;
                        return CompareName(idx.Name[a], idx.Name[b]);
                    };
                    break;
                case ColModified:
                case ColRecentlyChanged:
                    cmp = (a, b) =>
                    {
                        long d = idx.MTime[a] - idx.MTime[b];
                        if (d != 0) return d < 0 ? -1 : 1;
                        return 0;
                    };
                    break;
                case ColCreated:
                    cmp = (a, b) =>
                    {
                        long d = idx.CTime[a] - idx.CTime[b];
                        if (d != 0) return d < 0 ? -1 : 1;
                        return 0;
                    };
                    break;
                case ColAccessed:
                    cmp = (a, b) =>
                    {
                        long d = idx.ATime[a] - idx.ATime[b];
                        if (d != 0) return d < 0 ? -1 : 1;
                        return 0;
                    };
                    break;
                case ColAttr:
                    cmp = (a, b) =>
                    {
                        uint x = idx.Attr[a], y = idx.Attr[b];
                        if (x != y) return x < y ? -1 : 1;
                        return 0;
                    };
                    break;
                case ColRunCount:
                case ColDateRun:
                case ColFileList:
                    cmp = (a, b) => 0;
                    break;
                default:
                    cmp = (a, b) => CompareName(idx.Name[a], idx.Name[b]);
                    break;
            }
            if (!desc) return cmp;
            return (a, b) => cmp(b, a);
        }

        /// <summary>并行归并排序，600 万条约 1 秒内完成。</summary>
        public static void Sort(int[] a, Comparison<int> cmp)
        {
            int n = a.Length;
            if (n < 2) return;
            if (n < (1 << 17)) { Array.Sort(a, cmp); return; }

            int threads = Threads;
            if (threads > n / (1 << 15)) threads = Math.Max(1, n / (1 << 15));
            int chunk = (n + threads - 1) / threads;

            Parallel.For(0, threads, t =>
            {
                int s = t * chunk;
                int e = Math.Min(n, s + chunk);
                if (e - s > 1) Array.Sort(a, s, e - s, Comparer<int>.Create(cmp));
            });

            int[] buf = new int[n];
            int width = chunk;
            while (width < n)
            {
                int w2 = width * 2;
                int pairs = (n + w2 - 1) / w2;
                Parallel.For(0, pairs, p =>
                {
                    int lo = p * w2;
                    int mid = Math.Min(n, lo + width);
                    int hi = Math.Min(n, lo + w2);
                    if (mid >= hi) { Array.Copy(a, lo, buf, lo, hi - lo); return; }
                    int i = lo, j = mid, k = lo;
                    while (i < mid && j < hi) buf[k++] = cmp(a[i], a[j]) <= 0 ? a[i++] : a[j++];
                    while (i < mid) buf[k++] = a[i++];
                    while (j < hi) buf[k++] = a[j++];
                });
                Array.Copy(buf, a, n);
                width = w2;
            }
        }
    }
}