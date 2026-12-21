using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace EveryNothing
{
    /// <summary>文件类型分类（菜单栏“文档/图片/视频/音频/其他”），配置在 exe 同目录的 config.json。</summary>
    internal sealed class FileCategory
    {
        public string Name;
        public string Patterns;   // 分号 ; 分隔的通配符，如 *.doc;*.docx;*.pdf
        public FileCategory(string name, string patterns) { Name = name; Patterns = patterns ?? ""; }
        public string[] GetPatterns()
        {
            if (string.IsNullOrEmpty(Patterns)) return new string[0];
            List<string> list = new List<string>();
            foreach (string p in Patterns.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = p.Trim();
                if (t.Length > 0 && !list.Contains(t)) list.Add(t);
            }
            return list.ToArray();
        }
    }

    internal sealed class Config
    {
        public List<string> Roots = new List<string>();
        public int RefreshMinutes = 15;
        public bool ScanOnStart = true;
        public int ScanThreads = 0;   // 0 = 自动（网络路径自动提高并发）
        public int SearchThreads = 0; // 0 = 自动（等于 CPU 核心数）
        public bool MatchPath = false;
        /// <summary>资源管理器追踪：工具菜单勾选项，默认关闭；启用后跟踪资源管理器目录并在标准文件对话框中提供定位。</summary>
        public bool ExplorerTrack = false;
        public int SortColumn = 0;    // 列 ID（见 SearchEngine.Col* 常量）
        public bool SortDesc = false;
        public bool ShowStatusBar = true;
        /// <summary>不显示的过滤规则：分号 ; 分隔的通配符，如 *.lnk;~*.*</summary>
        public string Filter = "*.lnk;~*.*";
        public List<int> Columns = new List<int> { 0, 1, 2, 5 };
        public int[] Widths = new int[13];
        public Rectangle Bounds = new Rectangle(120, 80, 1080, 700);
        public bool Maximized = false;
        /// <summary>调试追踪：为 1 时把扫描/实时补丁/删除等关键动作写入 debug\debug.log，便于排查索引不同步问题。</summary>
        public bool DebugTrace = false;
        /// <summary>文件类型分类（来自 config.json，缺失时用内置默认并自动生成文件）。</summary>
        public List<FileCategory> Categories = new List<FileCategory>();

        /// <summary>默认分类列表（顺序即菜单顺序；老配置文件缺少的分类会自动补齐）。</summary>
        public static List<FileCategory> DefaultCategories()
        {
            return new List<FileCategory>
            {
                new FileCategory("文档", "*.doc;*.docx;*.docm;*.dot;*.dotx;*.txt;*.rtf;*.odt;*.wps;*.wpt;*.pdf;*.ofd;*.xls;*.xlsx;*.xlsm;*.xlsb;*.csv;*.et;*.ppt;*.pptx;*.pptm;*.pps;*.ppsx;*.dps;*.md;*.markdown;*.epub;*.mobi;*.azw3;*.tex"),
                new FileCategory("图片", "*.jpg;*.jpeg;*.jfif;*.png;*.gif;*.bmp;*.tif;*.tiff;*.webp;*.ico;*.svg;*.psd;*.psb;*.ai;*.cdr;*.eps;*.raw;*.cr2;*.cr3;*.nef;*.arw;*.dng;*.orf;*.rw2;*.heic;*.heif;*.avif;*.tga;*.xcf;*.sketch"),
                new FileCategory("视频", "*.mp4;*.m4v;*.mkv;*.avi;*.mov;*.wmv;*.flv;*.f4v;*.rm;*.rmvb;*.mpg;*.mpeg;*.ts;*.m2ts;*.mts;*.3gp;*.3g2;*.webm;*.vob;*.ogv;*.asf;*.divx;*.mxf;*.m4s"),
                new FileCategory("音频", "*.mp3;*.wav;*.flac;*.ape;*.aac;*.ogg;*.oga;*.wma;*.m4a;*.m4b;*.opus;*.alac;*.aiff;*.aif;*.amr;*.ac3;*.dts;*.mid;*.midi;*.mka;*.dsf;*.dff;*.wv"),
                new FileCategory("代码", "*.cs;*.java;*.c;*.cc;*.cpp;*.cxx;*.h;*.hh;*.hpp;*.hxx;*.inl;*.m;*.mm;*.swift;*.go;*.rs;*.py;*.pyw;*.pyi;*.rb;*.php;*.js;*.jsx;*.ts;*.tsx;*.mjs;*.cjs;*.vue;*.svelte;*.html;*.htm;*.css;*.scss;*.sass;*.less;*.xml;*.json;*.jsonc;*.yaml;*.yml;*.toml;*.ini;*.cfg;*.conf;*.properties;*.sql;*.sh;*.bash;*.zsh;*.bat;*.cmd;*.ps1;*.psm1;*.psd1;*.lua;*.pl;*.pm;*.r;*.scala;*.kt;*.kts;*.groovy;*.gradle;*.dart;*.vb;*.fs;*.csproj;*.sln;*.vbproj;*.fsproj;*.asm;*.s;*.v;*.sv;*.vhd;*.vhdl;*.cmake;*.mk;*.proto;*.thrift;*.graphql;*.dockerfile"),
                new FileCategory("压缩包", "*.zip;*.zipx;*.rar;*.7z;*.tar;*.gz;*.tgz;*.bz2;*.tbz;*.tbz2;*.xz;*.txz;*.zst;*.lz4;*.lzma;*.lz;*.z;*.cab;*.arj;*.lzh;*.lha;*.ace;*.iso;*.jar;*.war"),
                new FileCategory("其他", ""),   // 留空 = 不属于以上任一分类的其余文件
            };
        }

        public static string CategoriesPath { get { return Path.Combine(AppDir, "config.json"); } }

        /// <summary>当前分类名列表（顺序即菜单顺序）。</summary>
        public string[] CategoryNames
        {
            get { return Categories.ConvertAll(x => x.Name).ToArray(); }
        }

        /// <summary>把一段类型文本（分号、换行、空白分隔）规范化为去重并排序后的分号串；不带通配符的扩展名自动补成 *.ext。</summary>
        public static string NormalizePatterns(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> list = new List<string>();
            foreach (string raw in text.Split(new[] { ';', '\r', '\n', ' ', '\t', '，', '、', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = raw.Trim();
                if (t.Length == 0) continue;
                if (t.IndexOf('*') < 0 && t.IndexOf('?') < 0)
                    t = t[0] == '.' ? "*" + t : "*." + t;
                if (seen.Add(t)) list.Add(t);
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return string.Join(";", list.ToArray());
        }

        /// <summary>把分号串拆成多行文本（供编辑框显示，一行一个类型）。</summary>
        public static string PatternsToLines(string patterns)
        {
            if (string.IsNullOrEmpty(patterns)) return "";
            List<string> parts = new List<string>();
            foreach (string p in patterns.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = p.Trim();
                if (t.Length > 0) parts.Add(t);
            }
            return string.Join("\r\n", parts.ToArray());
        }

        private static string JsonEscape(string s)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char c in s ?? "")
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        public static string BuildDefaultCategoriesJson(List<FileCategory> cats)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"_说明\": \"文件类型分类配置：数组顺序即菜单栏顺序；patterns 为分号 ; 分隔的通配符（不区分大小写）；可在 工具→选项→编辑分类筛选 中修改，或手工改本文件后重启生效。其他 的 patterns 留空表示不属于其余分类的全部文件。\",");
            sb.AppendLine("  \"categories\": [");
            for (int i = 0; i < cats.Count; i++)
            {
                sb.Append("    { \"name\": \"").Append(JsonEscape(cats[i].Name))
                  .Append("\", \"patterns\": \"").Append(JsonEscape(cats[i].Patterns)).Append("\" }")
                  .AppendLine(i < cats.Count - 1 ? "," : "");
            }
            sb.AppendLine("  ]");
            sb.AppendLine("}");
            return sb.ToString();
        }

        public static void SaveCategoriesJson(List<FileCategory> cats)
        {
            try { File.WriteAllText(CategoriesPath, BuildDefaultCategoriesJson(cats), new UTF8Encoding(false)); } catch { }
        }

        private static void LoadCategories(Config c)
        {
            List<FileCategory> defs = DefaultCategories();
            try
            {
                if (!File.Exists(CategoriesPath))
                {
                    c.Categories = defs;
                    SaveCategoriesJson(defs);   // 首次运行自动生成带内置分类的 config.json，方便用户直接改
                    return;
                }
                string text = File.ReadAllText(CategoriesPath, Encoding.UTF8);
                Dictionary<string, object> root = MiniJson.Parse(text) as Dictionary<string, object>;
                List<object> arr = null;
                if (root != null) { object v; if (root.TryGetValue("categories", out v)) arr = v as List<object>; }
                if (arr == null) { c.Categories = defs; return; }
                List<FileCategory> parsed = new List<FileCategory>();
                foreach (object o in arr)
                {
                    Dictionary<string, object> d = o as Dictionary<string, object>;
                    if (d == null) continue;
                    object nm = null, pt = null;
                    if (!d.TryGetValue("name", out nm) || nm == null) continue;
                    d.TryGetValue("patterns", out pt);
                    string pats;
                    if (pt is List<object>)
                    {
                        List<string> parts = new List<string>();
                        foreach (object x in (List<object>)pt) { string s = x as string; if (!string.IsNullOrEmpty(s)) parts.Add(s.Trim()); }
                        pats = string.Join(";", parts.ToArray());
                    }
                    else pats = pt == null ? "" : Convert.ToString(pt);
                    parsed.Add(new FileCategory(Convert.ToString(nm).Trim(), pats));
                }
                // 保留用户在 config.json 里的顺序和名称，只补上缺失的内置分类（如老配置没有“代码”）
                List<FileCategory> result = new List<FileCategory>();
                foreach (FileCategory p in parsed)
                {
                    if (string.IsNullOrEmpty(p.Name)) continue;
                    if (result.Exists(x => string.Equals(x.Name, p.Name, StringComparison.OrdinalIgnoreCase))) continue;
                    result.Add(p);
                }
                if (result.Count == 0) { c.Categories = defs; return; }
                foreach (FileCategory d in defs)
                {
                    if (result.Exists(x => string.Equals(x.Name, d.Name, StringComparison.OrdinalIgnoreCase))) continue;
                    int pos = result.FindIndex(x => string.Equals(x.Name, "其他", StringComparison.Ordinal));
                    if (pos < 0) result.Add(new FileCategory(d.Name, d.Patterns));
                    else result.Insert(pos, new FileCategory(d.Name, d.Patterns));
                }
                c.Categories = result;
            }
            catch { c.Categories = defs; }
        }

        /// <summary>重新读取同目录 config.json 的分类配置；返回分类顺序/名称/规则是否有变化。</summary>
        public bool ReloadCategories()
        {
            List<FileCategory> old = new List<FileCategory>(Categories);
            LoadCategories(this);
            if (old.Count != Categories.Count) return true;
            for (int i = 0; i < old.Count; i++)
            {
                if (!string.Equals(old[i].Name, Categories[i].Name, StringComparison.Ordinal)) return true;
                if (!string.Equals(old[i].Patterns ?? "", Categories[i].Patterns ?? "", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>按分类名生成查询用的分类过滤条件（null = 不过滤）。“其他”未配置具体格式时取其余分类的补集。</summary>
        public CompiledQuery.CategoryFilter BuildCategoryFilter(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            CompiledQuery.CategoryFilter cf = new CompiledQuery.CategoryFilter();
            cf.Name = name;
            FileCategory found = Categories.Find(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            string[] pats = found != null ? found.GetPatterns() : new string[0];
            if (string.Equals(name, "其他", StringComparison.Ordinal) && pats.Length == 0)
            {
                List<string> excl = new List<string>();
                foreach (FileCategory fc in Categories)
                {
                    if (string.Equals(fc.Name, "其他", StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (string p in fc.GetPatterns()) if (!excl.Contains(p)) excl.Add(p);
                }
                cf.ExcludePatterns = excl.ToArray();
            }
            else cf.Patterns = pats;
            return cf;
        }

        public static readonly int[] DefaultWidths = { 320, 420, 110, 70, 140, 150, 150, 150, 90, 150, 70, 150, 160 };
        public const int ColumnCount = 13;

        public Config()
        {
            for (int i = 0; i < Widths.Length; i++) Widths[i] = DefaultWidths[i];
        }

        public static string AppDir
        {
            get
            {
                string p = Application.ExecutablePath;
                return Path.GetDirectoryName(p);
            }
        }

        public static string IniPath { get { return Path.Combine(AppDir, "EveryNothing.ini"); } }
        public static string IndexPath { get { return Path.Combine(AppDir, "EveryNothing.idx"); } }
        public static string IconCachePath { get { return Path.Combine(AppDir, "EveryNothing.icons"); } }

        public static Config Load()
        {
            Config c = new Config();
            bool loaded = false;
            bool sawSortBy = false;
            bool sawColumns = false;
            try
            {
                if (File.Exists(IniPath))
                {
                    loaded = true;
                    foreach (string line in File.ReadAllLines(IniPath, Encoding.UTF8))
                    {
                        string s = line.Trim();
                        if (s.Length == 0 || s[0] == ';' || s[0] == '[') continue;
                        int eq = s.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = s.Substring(0, eq).Trim().ToLowerInvariant();
                        string v = s.Substring(eq + 1).Trim();
                        switch (k)
                        {
                            case "roots":
                                c.Roots.Clear();
                                foreach (string r in v.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                                    c.Roots.Add(r.Trim());
                                break;
                            case "refresh_minutes": c.RefreshMinutes = ParseInt(v, c.RefreshMinutes); break;
                            case "scan_threads": c.ScanThreads = ParseInt(v, 0); break;
                            case "search_threads": c.SearchThreads = ParseInt(v, 0); break;
                            case "scan_on_start": c.ScanOnStart = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                            case "match_path": c.MatchPath = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                            case "explorer_track": c.ExplorerTrack = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                            case "sort_by": c.SortColumn = Clamp(ParseInt(v, 0), 0, ColumnCount - 1); sawSortBy = true; break;
                            case "sort_column":
                                if (!sawSortBy)
                                {
                                    // 旧版本：0 名称, 1 路径, 2 大小, 3 修改日期 → 新列 ID 映射
                                    int old = ParseInt(v, 0);
                                    c.SortColumn = old == 3 ? 5 : Clamp(old, 0, 2);
                                }
                                break;
                            case "sort_desc": c.SortDesc = v == "1"; break;
                            case "show_statusbar": c.ShowStatusBar = v == "1"; break;
                            case "filter": c.Filter = v; break;
                            case "columns":
                                {
                                    List<int> cols = new List<int>();
                                    foreach (string p in v.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                                    {
                                        int id;
                                        if (int.TryParse(p.Trim(), out id) && id >= 0 && id < ColumnCount && !cols.Contains(id)) cols.Add(id);
                                    }
                                    if (cols.Count > 0) { cols.Sort(); c.Columns = cols; sawColumns = true; }
                                }
                                break;
                            case "widths":
                                {
                                    string[] p = v.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                                    for (int i = 0; i < p.Length && i < ColumnCount; i++)
                                    {
                                        int w;
                                        if (int.TryParse(p[i].Trim(), out w)) c.Widths[i] = Clamp(w, 20, 4000);
                                    }
                                }
                                break;
                            case "maximized": c.Maximized = v == "1"; break;
                            case "debug_trace": c.DebugTrace = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                            case "window":
                                try
                                {
                                    string[] p = v.Split(',');
                                    if (p.Length == 4)
                                        c.Bounds = new Rectangle(int.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]));
                                }
                                catch { }
                                break;
                        }
                    }
                }
            }
            catch { }

            if (!loaded || c.Roots.Count == 0)
            {
                c.Roots.Clear();
                // 无配置时的默认索引根：只保留系统盘 C:\（存在时），不再自动加入 W:\ 和用户目录
                if (Directory.Exists("C:\\")) c.Roots.Add("C:\\");
            }
            if (!sawColumns) c.Columns = new List<int> { 0, 1, 2, 5 };
            if (c.SortColumn < 0 || c.SortColumn >= ColumnCount) c.SortColumn = 0;
            LoadCategories(c);
            return c;
        }

        private static int Clamp(int v, int lo, int hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }

        private static int ParseInt(string s, int def)
        {
            int v;
            return int.TryParse(s, out v) ? v : def;
        }

        public void Save()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("; EveryNothing 配置文件（可手工编辑，保存后重启程序生效）");
                sb.AppendLine("; roots: 要建立索引的目录，多个用分号 ; 分隔，支持网络盘符和 UNC 路径");
                sb.AppendLine("; columns: 显示的列 ID（0 名称 1 路径 2 大小 3 扩展名 4 类型 5 修改时间 6 创建时间 7 访问时间 8 属性 9 最近修改时间 10 运行次数 11 最近打开时间 12 文件列表名）");
                sb.AppendLine("[EveryNothing]");
                sb.AppendLine("roots=" + string.Join(";", Roots.ToArray()));
                sb.AppendLine("refresh_minutes=" + RefreshMinutes);
                sb.AppendLine("scan_on_start=" + (ScanOnStart ? "1" : "0"));
                sb.AppendLine("scan_threads=" + ScanThreads);
                sb.AppendLine("search_threads=" + SearchThreads);
                sb.AppendLine("match_path=" + (MatchPath ? "1" : "0"));
                sb.AppendLine("explorer_track=" + (ExplorerTrack ? "1" : "0"));
                sb.AppendLine("sort_by=" + SortColumn);
                sb.AppendLine("sort_desc=" + (SortDesc ? "1" : "0"));
                sb.AppendLine("show_statusbar=" + (ShowStatusBar ? "1" : "0"));
                sb.AppendLine("; filter: 不显示的文件/文件夹名过滤规则，多个通配符用分号 ; 分隔，如 *.lnk;~*.*");
                sb.AppendLine("filter=" + (Filter ?? ""));
                sb.AppendLine("columns=" + string.Join(",", Columns.ConvertAll(x => x.ToString()).ToArray()));
                sb.AppendLine("widths=" + string.Join(",", Array.ConvertAll(Widths, x => x.ToString())));
                sb.AppendLine("maximized=" + (Maximized ? "1" : "0"));
                sb.AppendLine("window=" + Bounds.X + "," + Bounds.Y + "," + Bounds.Width + "," + Bounds.Height);
                sb.AppendLine("; debug_trace: 1 = 把扫描/实时补丁/删除等动作写入 debug\\debug.log（排查索引不同步用，平时保持 0）");
                sb.AppendLine("debug_trace=" + (DebugTrace ? "1" : "0"));
                File.WriteAllText(IniPath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }

    /// <summary>极简 JSON 读取器：只用于解析 config.json（对象/数组/字符串/数字/布尔/null），不引入额外依赖。</summary>
    internal static class MiniJson
    {
        public static object Parse(string s)
        {
            int i = 0;
            return ParseValue(s ?? "", ref i);
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            if (i < s.Length && s[i] == '\uFEFF') i++;
        }

        private static object ParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{')
            {
                i++;
                Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                while (i < s.Length)
                {
                    SkipWs(s, ref i);
                    if (i >= s.Length) break;
                    if (s[i] == '}') { i++; break; }
                    if (s[i] == ',') { i++; continue; }
                    string key = ParseString(s, ref i);
                    if (key == null) { i++; continue; }
                    SkipWs(s, ref i);
                    if (i < s.Length && s[i] == ':') i++;
                    object val = ParseValue(s, ref i);
                    d[key] = val;
                }
                return d;
            }
            if (c == '[')
            {
                i++;
                List<object> list = new List<object>();
                while (i < s.Length)
                {
                    SkipWs(s, ref i);
                    if (i >= s.Length) break;
                    if (s[i] == ']') { i++; break; }
                    if (s[i] == ',') { i++; continue; }
                    list.Add(ParseValue(s, ref i));
                }
                return list;
            }
            if (c == '"') return ParseString(s, ref i);
            int start = i;
            while (i < s.Length && s[i] != ',' && s[i] != '}' && s[i] != ']' && !char.IsWhiteSpace(s[i])) i++;
            string tok = s.Substring(start, i - start);
            if (tok == "true") return true;
            if (tok == "false") return false;
            if (tok == "null") return null;
            double num;
            if (double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out num)) return num;
            return tok;
        }

        private static string ParseString(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length || s[i] != '"') return null;
            i++;
            StringBuilder sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') break;
                if (c == '\\' && i < s.Length)
                {
                    char e = s[i++];
                    switch (e)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'u':
                            if (i + 4 <= s.Length)
                            {
                                int code;
                                if (int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                {
                                    sb.Append((char)code);
                                    i += 4;
                                }
                            }
                            break;
                        default: sb.Append(e); break;
                    }
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }
    }
}