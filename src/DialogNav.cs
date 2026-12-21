using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Automation;

namespace EveryNothing
{
    internal sealed class DialogInfo
    {
        public IntPtr Hwnd;
        public uint Pid;
        public string Title;
        public string ClassName;
        public IntPtr OwnerHwnd;
        public uint OwnerPid;
        public int Score;
        public string Evidence;
        public string Kind;
    }

    /// <summary>系统标准文件对话框识别（打开 / 保存 / 选择文件夹）。规则参考 HookSystemDialog 原型。</summary>
    internal static class DialogDetector
    {
        public static DialogInfo Inspect(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return null;
            IntPtr root = W32.RootWindow(hwnd);
            if (root == IntPtr.Zero || !W32.IsWindow(root) || !W32.IsWindowVisible(root)) return null;
            string cls = W32.ClassName(root);
            if (!string.Equals(cls, "#32770", StringComparison.Ordinal)) return null;
            HashSet<string> child = W32.ChildClassNames(root);
            int score; string evidence;
            ScoreStructure(cls, child, out score, out evidence);
            if (score <= 0) return null;
            string title = W32.Title(root);
            IntPtr owner = W32.OwnerWindow(root);
            DialogInfo info = new DialogInfo();
            info.Hwnd = root;
            info.Pid = W32.GetPid(root);
            info.Title = title;
            info.ClassName = cls;
            info.OwnerHwnd = owner;
            info.OwnerPid = owner != IntPtr.Zero ? W32.GetPid(owner) : 0;
            info.Score = score;
            info.Evidence = evidence;
            info.Kind = KindFromTitle(title);
            return info;
        }

        public static void ScoreStructure(string rootClass, HashSet<string> childClasses, out int score, out string evidence)
        {
            score = 0; evidence = "";
            if (!string.Equals(rootClass, "#32770", StringComparison.Ordinal) || childClasses == null) return;
            bool hasDuiHost = childClasses.Contains("DUIViewWndClassName");
            bool hasDirectUI = childClasses.Contains("DirectUIHWND");
            bool hasComboEx = childClasses.Contains("ComboBoxEx32");
            bool hasEdit = childClasses.Contains("Edit");
            bool hasButton = childClasses.Contains("Button");
            bool hasShellView = childClasses.Contains("SHELLDLL_DefView") || childClasses.Contains("SysListView32") || hasDirectUI;
            bool hasToolbar = childClasses.Contains("ToolbarWindow32");

            if (hasDuiHost)
            {
                score = 95;
                StringBuilder ev = new StringBuilder("DUIViewWndClassName");
                if (hasDirectUI) { score += 3; ev.Append(",DirectUIHWND"); }
                if (hasEdit) { score += 2; ev.Append(",Edit"); }
                evidence = ev.ToString();
                return;
            }
            // 旧式“浏览文件夹 / 选择文件夹”（SHBrowseForFolder 树形选择对话框）
            if (childClasses.Contains("SHBrowseForFolder ShellNameSpace Control"))
            {
                score = 88;
                evidence = "SHBrowseForFolder ShellNameSpace Control";
                return;
            }
            if (hasComboEx && hasEdit && hasButton && hasShellView)
            {
                score = 82;
                evidence = "ComboBoxEx32,Edit,Button," + (hasDirectUI ? "DirectUIHWND" : "ShellView");
                return;
            }
            if (hasComboEx && hasEdit && hasButton && hasToolbar)
            {
                score = 74;
                evidence = "ComboBoxEx32,Edit,Button,ToolbarWindow32";
                return;
            }
            score = 0;
            evidence = "";
        }

        public static bool IsLegacyFolderBrowser(IntPtr hwnd)
        {
            try
            {
                IntPtr root = W32.RootWindow(hwnd);
                if (root == IntPtr.Zero || !W32.IsWindow(root)) return false;
                return W32.ChildClassNames(root).Contains("SHBrowseForFolder ShellNameSpace Control");
            }
            catch { return false; }
        }

        public static string KindFromTitle(string title)
        {
            string t = (title ?? "").ToLowerInvariant();
            string[] folderWords = { "选择文件夹", "选择目录", "浏览文件夹", "select folder", "choose folder", "browse for folder" };
            foreach (string w in folderWords) if (t.Contains(w)) return "folder";
            string[] saveWords = { "另存为", "保存", "save as", "save" };
            foreach (string w in saveWords) if (t.Contains(w)) return "save";
            string[] openWords = { "打开", "选择文件", "open", "choose file", "browse" };
            foreach (string w in openWords) if (t.Contains(w)) return "open";
            return "unknown";
        }
    }

    /// <summary>路径规范化（纯字符串，不做磁盘探测，网络映射盘离线/还原中也不会阻塞）。</summary>
    internal static class PathUtil
    {
        private static readonly Regex DrivePath = new Regex(@"^[A-Za-z]:[\\/]", RegexOptions.Compiled);
        private static readonly Regex DriveRoot = new Regex(@"^[A-Za-z]:\\$", RegexOptions.Compiled);
        private static readonly Regex DriveOnly = new Regex(@"^[A-Za-z]:$", RegexOptions.Compiled);

        public static string StripLongPathPrefix(string path)
        {
            string p = (path ?? "").Trim();
            if (p.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + p.Substring(8);
            if (p.StartsWith(@"\\?\", StringComparison.Ordinal)) return p.Substring(4);
            return p;
        }

        public static string StripQuotes(string text)
        {
            string t = (text ?? "").Trim();
            if (t.Length >= 2 && t[0] == t[t.Length - 1] && (t[0] == '"' || t[0] == '\''))
                return t.Substring(1, t.Length - 2).Trim();
            return t;
        }

        /// <summary>LocationURL/file: URL 转文件系统路径；非 file: 或非文件系统位置返回 null。</summary>
        public static string UrlToShellPath(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            string u = url.Trim();
            if (!u.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                Uri uri = new Uri(u, UriKind.Absolute);
                if (!string.Equals(uri.Scheme, "file", StringComparison.OrdinalIgnoreCase)) return null;
                string p = uri.LocalPath;
                p = StripLongPathPrefix(p);
                if (DriveOnly.IsMatch(p)) p += "\\";
                return NormalizePathSyntax(p);
            }
            catch
            {
                string rest = u.Substring(5);
                if (rest.StartsWith("///")) rest = rest.Substring(2);   // keep "/D:/..."
                rest = rest.Replace('/', '\\');
                if (rest.StartsWith("\\") && DrivePath.IsMatch(rest.Substring(1))) rest = rest.Substring(1);
                return NormalizePathSyntax(rest);
            }
        }

        /// <summary>只做字符串层规范化（不访问磁盘）。只接受盘符路径或 UNC。</summary>
        public static string NormalizePathSyntax(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string p = StripQuotes(raw);
            try { p = Environment.ExpandEnvironmentVariables(p); } catch { }
            p = StripLongPathPrefix(p);
            if (p.Length == 0) return null;
            if (p.StartsWith("//")) p = @"\\" + p.Substring(2);
            bool drive = DrivePath.IsMatch(p);
            bool unc = p.StartsWith(@"\\", StringComparison.Ordinal);
            if (!drive && !unc) return null;
            try { p = Path.GetFullPath(p); } catch { return null; }
            if (DriveRoot.IsMatch(p)) return p;
            if (DriveOnly.IsMatch(p)) return p + "\\";
            if (p.Length > 3 && (DrivePath.IsMatch(p) || unc)) p = p.TrimEnd('\\', '/');
            return p;
        }

        public static string StripAddressDisplay(string value)
        {
            string v = (value ?? "").Trim();
            if (v.Length == 0) return null;
            if (v.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return UrlToShellPath(v);
            v = StripLongPathPrefix(StripQuotes(v));
            if (!(DrivePath.IsMatch(v) || DriveOnly.IsMatch(v) || v.StartsWith(@"\\", StringComparison.Ordinal))) return null;
            return NormalizePathSyntax(v);
        }

        public static string ParentDir(string normalizedPath)
        {
            if (string.IsNullOrEmpty(normalizedPath)) return null;
            string p = normalizedPath.TrimEnd('\\', '/');
            if (p.Length <= 2) return null;
            if (DriveRoot.IsMatch(normalizedPath)) return null;
            try
            {
                string parent = Path.GetDirectoryName(p);
                return NormalizePathSyntax(parent);
            }
            catch { return null; }
        }

        public static string ResolveNavigationTarget(string raw, bool? isDirHint)
        {
            string p = NormalizePathSyntax(raw);
            if (p == null) return null;
            if (isDirHint == true) return p;
            if (isDirHint == false) return ParentDir(p);
            try
            {
                if (Directory.Exists(p)) return p;
                if (File.Exists(p))
                {
                    string parent = ParentDir(p);
                    return parent != null && Directory.Exists(parent) ? parent : null;
                }
            }
            catch { }
            return null;
        }

        public static bool SameFolder(string a, string b)
        {
            string na = NormalizePathSyntax(a);
            string nb = NormalizePathSyntax(b);
            if (na == null || nb == null) return false;
            na = na.TrimEnd('\\');
            nb = nb.TrimEnd('\\');
            return string.Equals(na, nb, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>UI Automation：空白区判定、地址栏读写、文件名输入框读写。逻辑移植自 HookSystemDialog 原型。</summary>
    internal static class UiaProbe
    {
        private const int CT_LIST = 50008;
        private const int CT_DATAGRID = 50028;
        private const int CT_TABLE = 50036;
        private const int CT_LISTITEM = 50007;
        private const int CT_DATAITEM = 50029;
        private const int CT_TOOLBAR = 50021;
        private const int CT_PANE = 50033;
        private const int CT_GROUP = 50026;
        private const int CT_DOCUMENT = 50030;
        private const int CT_CUSTOM = 50025;
        private const int CT_WINDOW = 50032;
        private const int CT_COMBOBOX = 50003;

        private sealed class HitNode
        {
            public int Type;
            public string ClassName;
        }

        private sealed class EditInfo
        {
            public AutomationElement Element;
            public string Name;
            public string AutomationId;
            public string Value;
            public int Score;
        }

        private static bool IsNeutral(int ct)
        {
            return ct == CT_PANE || ct == CT_GROUP || ct == CT_DOCUMENT || ct == CT_CUSTOM || ct == CT_WINDOW;
        }

        private static bool IsListContainer(int ct)
        {
            return ct == CT_LIST || ct == CT_DATAGRID || ct == CT_TABLE;
        }

        private static bool IsListSurfaceClass(string cls)
        {
            string c = (cls ?? "").ToLowerInvariant();
            return c == "syslistview32" || c == "uiitemsview";
        }

        private static int GetTypeId(AutomationElement el)
        {
            try { return el.Current.ControlType.Id; } catch { return 0; }
        }

        private static string GetStr(AutomationElement el, int which)
        {
            try
            {
                switch (which)
                {
                    case 0: return el.Current.ClassName ?? "";
                    case 1: return el.Current.Name ?? "";
                    case 2: return el.Current.AutomationId ?? "";
                }
            }
            catch { }
            return "";
        }

        public static string GetValueText(AutomationElement el)
        {
            try
            {
                object pattern;
                if (!el.TryGetCurrentPattern(ValuePattern.Pattern, out pattern)) return null;
                ValuePattern vp = pattern as ValuePattern;
                return vp == null ? null : (vp.Current.Value ?? "");
            }
            catch { return null; }
        }

        public static bool SetValueOnElement(AutomationElement el, string value)
        {
            try
            {
                object pattern;
                if (!el.TryGetCurrentPattern(ValuePattern.Pattern, out pattern)) return false;
                ValuePattern vp = pattern as ValuePattern;
                if (vp == null) return false;
                vp.SetValue(value ?? "");
                return true;
            }
            catch { return false; }
        }

        private static bool RuntimeIdEquals(int[] a, int[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private static int[] GetRuntimeIdSafe(AutomationElement el)
        {
            try { return el.GetRuntimeId(); } catch { return null; }
        }

        // ---------------------------------------------------------------- 空白区判定

        public static bool IsBlank(IntPtr hwnd, int x, int y, out string reason)
        {
            reason = "";
            try
            {
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                if (root == null) { reason = "root not found"; return false; }
                int[] rootRid = GetRuntimeIdSafe(root);
                AutomationElement el = null;
                try { el = AutomationElement.FromPoint(new Point(x, y)); } catch { el = null; }
                if (el == null) { reason = "no element at point"; return false; }

                TreeWalker walker = TreeWalker.ControlViewWalker;
                List<HitNode> chain = new List<HitNode>();
                bool reached = false;
                for (int i = 0; i < 48 && el != null; i++)
                {
                    HitNode node = new HitNode();
                    node.Type = GetTypeId(el);
                    node.ClassName = GetStr(el, 0);
                    chain.Add(node);
                    int native = 0;
                    try { native = el.Current.NativeWindowHandle; } catch { native = 0; }
                    if ((native != 0 && new IntPtr(native) == hwnd) || RuntimeIdEquals(GetRuntimeIdSafe(el), rootRid))
                    {
                        reached = true;
                        break;
                    }
                    try { el = walker.GetParent(el); } catch { el = null; }
                }
                if (!reached) { reason = "hit element is not inside the dialog"; return false; }

                bool hasList = false;
                bool notBlank = false;
                for (int i = 0; i < chain.Count; i++)
                {
                    int ct = chain[i].Type;
                    if (IsListContainer(ct)) { hasList = true; continue; }
                    if (IsNeutral(ct))
                    {
                        if (IsListSurfaceClass(chain[i].ClassName)) hasList = true;
                        continue;
                    }
                    notBlank = true;
                    break;
                }
                if (notBlank) { reason = "hit chain contains an interactive/item control"; return false; }
                if (hasList)
                {
                    // 保险丝：命中链判空白后，点若实际落在任何列表项矩形内则否决
                    try
                    {
                        List<Rect> listRectsTmp, itemRects;
                        CollectListAndItemRects(root, hwnd, out listRectsTmp, out itemRects);
                        for (int i = 0; i < itemRects.Count; i++)
                        {
                            if (PointInRect(x, y, itemRects[i], true)) { reason = "point inside list item rect (veto)"; return false; }
                        }
                    }
                    catch { }
                    reason = "hit chain reaches file list background";
                    return true;
                }
                bool rectBlank = RectBlank(root, hwnd, x, y);
                reason = "hit chain inconclusive; rect fallback=" + (rectBlank ? "blank" : "not blank");
                return rectBlank;
            }
            catch (Exception ex)
            {
                reason = "uia error: " + ex.Message;
                return false;
            }
        }

        private static void CollectListAndItemRects(AutomationElement root, IntPtr hwnd, out List<Rect> listRects, out List<Rect> itemRects)
        {
            itemRects = new List<Rect>();
            listRects = new List<Rect>();
            try
            {
                Condition listCond = new OrCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.List),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.DataGrid),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Table));
                Condition itemCond = new OrCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.DataItem));
                AutomationElementCollection lists = root.FindAll(TreeScope.Descendants, listCond);
                int lc = lists == null ? 0 : lists.Count;
                for (int i = 0; i < lc; i++)
                {
                    AutomationElement lst = null;
                    try { lst = lists[i]; } catch { continue; }
                    if (lst == null) continue;
                    try { if (lst.Current.IsOffscreen) continue; } catch { continue; }
                    Rect lr;
                    try
                    {
                        System.Windows.Rect r = lst.Current.BoundingRectangle;
                        lr = new Rect(r.Left, r.Top, r.Width, r.Height);
                    }
                    catch { continue; }
                    if (lr.Width <= 0 || lr.Height <= 0) continue;
                    listRects.Add(lr);
                    try
                    {
                        AutomationElementCollection items = lst.FindAll(TreeScope.Descendants, itemCond);
                        int ic = items == null ? 0 : items.Count;
                        for (int k = 0; k < ic; k++)
                        {
                            try
                            {
                                AutomationElement it = items[k];
                                if (it == null || it.Current.IsOffscreen) continue;
                                System.Windows.Rect r = it.Current.BoundingRectangle;
                                Rect ir = new Rect(r.Left, r.Top, r.Width, r.Height);
                                if (ir.Width > 0 && ir.Height > 0) itemRects.Add(ir);
                            }
                            catch { }
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static bool RectBlank(AutomationElement root, IntPtr hwnd, int x, int y)
        {
            W32.RECT dr = W32.GetRect(hwnd);
            if (dr.Right <= dr.Left || dr.Bottom <= dr.Top) return false;
            List<Rect> itemRects, listRects;
            CollectListAndItemRects(root, hwnd, out listRects, out itemRects);
            double dl = dr.Left, dt = dr.Top, dw = dr.Right - dr.Left, dh = dr.Bottom - dr.Top;
            for (int i = 0; i < listRects.Count; i++)
            {
                Rect lr = listRects[i];
                if (lr.Width < dw * 0.30 || lr.Height < dh * 0.15) continue;
                if (lr.Left < dl + dw * 0.08) continue;
                if (!PointInRect(x, y, lr, false)) continue;
                for (int k = 0; k < itemRects.Count; k++)
                    if (PointInRect(x, y, itemRects[k], true)) return false;
                return true;
            }
            return false;
        }

        private struct Rect
        {
            public double Left, Top, Width, Height;
            public Rect(double l, double t, double w, double h) { Left = l; Top = t; Width = w; Height = h; }
            public double Right { get { return Left + Width; } }
            public double Bottom { get { return Top + Height; } }
        }

        private static bool PointInRect(double x, double y, Rect r, bool inclusive)
        {
            if (inclusive) return x >= r.Left && x <= r.Right && y >= r.Top && y <= r.Bottom;
            return x > r.Left && x < r.Right && y > r.Top && y < r.Bottom;
        }

        // ---------------------------------------------------------------- 地址栏

        private static List<AutomationElement> ParentChain(AutomationElement el, int maxDepth)
        {
            List<AutomationElement> list = new List<AutomationElement>();
            list.Add(el);
            TreeWalker walker = TreeWalker.ControlViewWalker;
            AutomationElement cur = el;
            for (int i = 0; i < maxDepth; i++)
            {
                try { cur = walker.GetParent(cur); } catch { break; }
                if (cur == null) break;
                list.Add(cur);
            }
            return list;
        }

        public static AutomationElement FindAddressBar(IntPtr hwnd)
        {
            try
            {
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                if (root == null) return null;
                AutomationElementCollection edits = root.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
                if (edits == null) return null;
                EditInfo best = null;
                for (int i = 0; i < edits.Count; i++)
                {
                    AutomationElement el = null;
                    try { el = edits[i]; } catch { continue; }
                    if (el == null) continue;
                    try { if (el.Current.IsOffscreen) continue; } catch { continue; }
                    string name = GetStr(el, 1);
                    string aid = GetStr(el, 2);
                    string value = GetValueText(el) ?? "";
                    string lname = name.ToLowerInvariant();
                    int score = 0;
                    List<AutomationElement> anc = ParentChain(el, 6);
                    for (int k = 1; k < anc.Count; k++)
                    {
                        int act = GetTypeId(anc[k]);
                        string acls = GetStr(anc[k], 0).ToLowerInvariant();
                        string aname = GetStr(anc[k], 1).ToLowerInvariant();
                        if (act == CT_TOOLBAR) score += 3;
                        if (aname.Contains("地址") || aname.Contains("address")) score += 2;
                        if (acls.Contains("address band") || acls.Contains("addressband")) score += 2;
                    }
                    if (name.Contains("地址") || lname.Contains("address")) score += 2;
                    if (value.Length > 0 && PathUtil.StripAddressDisplay(value) != null) score += 1;
                    if (score < 2) continue;
                    if (best == null || score > best.Score)
                    {
                        best = new EditInfo();
                        best.Element = el;
                        best.Name = name;
                        best.AutomationId = aid;
                        best.Value = value;
                        best.Score = score;
                    }
                }
                return best == null ? null : best.Element;
            }
            catch { return null; }
        }

        public static string ReadAddressBar(IntPtr hwnd)
        {
            AutomationElement bar = FindAddressBar(hwnd);
            if (bar != null)
            {
                string v = PathUtil.StripAddressDisplay(GetValueText(bar));
                if (v != null) return v;
            }
            // 未处于编辑态时地址栏是面包屑 ToolBar，Name 形如 “地址: D:\xxx” / “Address: D:\xxx”
            try
            {
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                if (root == null) return null;
                AutomationElementCollection bars = root.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ToolBar));
                if (bars != null)
                {
                    for (int i = 0; i < bars.Count; i++)
                    {
                        AutomationElement b = null;
                        try { b = bars[i]; } catch { continue; }
                        if (b == null) continue;
                        string name = GetStr(b, 1);
                        int idx = name.IndexOfAny(new char[] { ':', '：' });
                        if (idx <= 0) continue;
                        string prefix = name.Substring(0, idx).Trim().ToLowerInvariant();
                        if (!prefix.Contains("地址") && prefix != "address") continue;
                        string rest = name.Substring(idx + 1).Trim();
                        string p = PathUtil.StripAddressDisplay(rest);
                        if (p != null) return p;
                    }
                }
            }
            catch { }
            return null;
        }

        public static bool SetAddressBarValue(IntPtr hwnd, string folder)
        {
            AutomationElement bar = FindAddressBar(hwnd);
            if (bar == null) return false;
            try { bar.SetFocus(); } catch { }
            return SetValueOnElement(bar, folder);
        }

        // ---------------------------------------------------------------- 文件名输入框

        public static AutomationElement FindFileNameEdit(IntPtr hwnd)
        {
            try
            {
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                if (root == null) return null;
                AutomationElementCollection edits = root.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
                if (edits == null) return null;
                EditInfo best = null;
                for (int i = 0; i < edits.Count; i++)
                {
                    AutomationElement el = null;
                    try { el = edits[i]; } catch { continue; }
                    if (el == null) continue;
                    try { if (el.Current.IsOffscreen) continue; } catch { continue; }
                    string name = GetStr(el, 1);
                    string aid = GetStr(el, 2);
                    string cls = GetStr(el, 0);
                    string lname = name.ToLowerInvariant();
                    int score = 0;
                    if (name.Contains("文件名") || lname.Contains("file name")) score += 4;
                    if (aid == "1001") score += 3;
                    if (string.Equals(cls, "Edit", StringComparison.OrdinalIgnoreCase)) score += 1;
                    bool toolbarAncestor = false;
                    List<AutomationElement> anc = ParentChain(el, 5);
                    for (int k = 1; k < anc.Count; k++)
                    {
                        int act = GetTypeId(anc[k]);
                        string acls = GetStr(anc[k], 0);
                        string aname = GetStr(anc[k], 1).ToLowerInvariant();
                        string aaid = GetStr(anc[k], 2);
                        if (act == CT_TOOLBAR || acls.IndexOf("toolbar", StringComparison.OrdinalIgnoreCase) >= 0) toolbarAncestor = true;
                        if (k == 1)
                        {
                            if (act == CT_COMBOBOX || acls.IndexOf("ComboBox", StringComparison.OrdinalIgnoreCase) >= 0) score += 2;
                            if (aname.Contains("文件名") || aname.Contains("file name")) score += 4;
                            if (string.Equals(aaid, "FileNameControlHost", StringComparison.OrdinalIgnoreCase)) score += 5;
                        }
                    }
                    if (toolbarAncestor) continue;
                    if (score < 4) continue;
                    if (best == null || score > best.Score)
                    {
                        best = new EditInfo();
                        best.Element = el;
                        best.Name = name;
                        best.AutomationId = aid;
                        best.Score = score;
                    }
                }
                return best == null ? null : best.Element;
            }
            catch (Exception ex) { try { if (W32.IsWindow(hwnd)) DebugDiag.Trace("uia", "FindFileNameEdit error: " + ex.GetType().Name + " " + ex.Message); } catch { } return null; }
        }

        public static string DescribeEdits(IntPtr hwnd)
        {
            try
            {
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                if (root == null) return "root=null";
                AutomationElementCollection edits = root.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                sb.Append("edits=" + (edits == null ? -1 : edits.Count));
                if (edits != null)
                {
                    for (int i = 0; i < edits.Count && i < 12; i++)
                    {
                        AutomationElement el = null;
                        try { el = edits[i]; } catch { continue; }
                        string nm = GetStr(el, 1), aid = GetStr(el, 2), cls = GetStr(el, 0);
                        string off = "?";
                        try { off = el.Current.IsOffscreen ? "off" : "on"; } catch { }
                        List<AutomationElement> anc = ParentChain(el, 2);
                        string pn = "", pa = "", pc = "";
                        if (anc.Count > 1)
                        {
                            pn = GetStr(anc[1], 1); pa = GetStr(anc[1], 2); pc = GetStr(anc[1], 0);
                        }
                        sb.Append(" | [" + i + "] cls=" + cls + " name=" + nm + " aid=" + aid + " " + off + " parent=" + pc + "/" + pn + "/" + pa);
                    }
                }
                return sb.ToString();
            }
            catch (Exception ex) { return "DescribeEdits error: " + ex.GetType().Name + " " + ex.Message; }
        }

        public static bool SetFileName(IntPtr hwnd, string fileName)
        {
            AutomationElement el = FindFileNameEdit(hwnd);
            if (el == null) return false;
            return SetValueOnElement(el, fileName);
        }

        public static string ReadFileName(IntPtr hwnd)
        {
            AutomationElement el = FindFileNameEdit(hwnd);
            return el == null ? null : GetValueText(el);
        }

        /// <summary>现代“选择文件夹”对话框（IFileDialog + FOS_PICKFOLDERS）底部有一个“文件夹:”编辑框（aid=1152），而不是“文件名”框。</summary>
        public static bool IsModernFolderPicker(IntPtr hwnd)
        {
            try
            {
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                if (root == null) return false;
                AutomationElementCollection edits = root.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
                if (edits == null) return false;
                for (int i = 0; i < edits.Count; i++)
                {
                    AutomationElement el = null;
                    try { el = edits[i]; } catch { continue; }
                    if (el == null) continue;
                    string name = (GetStr(el, 1) ?? "").Trim().ToLowerInvariant();
                    string aid = GetStr(el, 2);
                    if (aid == "1152") return true;
                    if (name == "文件夹:" || name == "文件夹：" || name == "folder:" || name == "folder：" || name == "folders:") return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>取“文件名”长文本框（含右侧下拉箭头的外框）的屏幕矩形。</summary>
        public static bool TryGetFileNameBoxRect(IntPtr hwnd, out int left, out int top, out int right, out int bottom)
        {
            left = top = right = bottom = 0;
            try
            {
                AutomationElement el = FindFileNameEdit(hwnd);
                if (el == null) return false;
                System.Windows.Rect r = el.Current.BoundingRectangle;
                try
                {
                    AutomationElement p = TreeWalker.ControlViewWalker.GetParent(el);
                    if (p != null && p.Current.ControlType == ControlType.ComboBox)
                    {
                        System.Windows.Rect pr = p.Current.BoundingRectangle;
                        if (pr.Width >= r.Width && pr.Height >= r.Height && pr.Width > 0 && pr.Height > 0) r = pr;
                    }
                }
                catch { }
                if (double.IsNaN(r.Left) || double.IsInfinity(r.Left) || r.Width < 50 || r.Height < 10) return false;
                left = (int)Math.Round(r.Left);
                top = (int)Math.Round(r.Top);
                right = (int)Math.Round(r.Right);
                bottom = (int)Math.Round(r.Bottom);
                return right > left && bottom > top;
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// 旧式 SHBrowseForFolder 树形“浏览文件夹/选择文件夹”对话框的定位：
    /// 没有地址栏也没有可写路径的输入框，因此不走粘贴/键盘输入，而是用 UI Automation 在 SysTreeView32 中
    /// 展开 此电脑 → 盘符 → 各级目录，并直接选中目标目录（相当于用户在树里点到该目录），不关闭对话框。
    /// </summary>
    internal static class LegacyFolderTreeNavigator
    {
        private static readonly string[] PcNames = { "此电脑", "This PC", "计算机", "Computer", "我的电脑", "My Computer" };

        private static bool SameName(string a, string b)
        {
            return string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static bool Expand(AutomationElement el)
        {
            try
            {
                object p;
                if (!el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p)) return false;
                ExpandCollapsePattern ec = p as ExpandCollapsePattern;
                if (ec == null) return false;
                if (ec.Current.ExpandCollapseState == ExpandCollapseState.Collapsed) ec.Expand();
                return true;
            }
            catch { return false; }
        }

        private static List<AutomationElement> DirectChildren(AutomationElement parent)
        {
            List<AutomationElement> list = new List<AutomationElement>();
            try
            {
                TreeWalker w = TreeWalker.ControlViewWalker;
                AutomationElement c = w.GetFirstChild(parent);
                int guard = 0;
                while (c != null && guard++ < 4000)
                {
                    try { if (c.Current.ControlType == ControlType.TreeItem) list.Add(c); } catch { }
                    try { c = w.GetNextSibling(c); } catch { break; }
                }
            }
            catch { }
            return list;
        }

        private static AutomationElement FindDescendantTreeItem(AutomationElement scope, string name)
        {
            try
            {
                AutomationElementCollection items = scope.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TreeItem));
                if (items == null) return null;
                int n = items.Count;
                for (int i = 0; i < n; i++)
                {
                    AutomationElement it = null;
                    try { it = items[i]; } catch { continue; }
                    if (it == null) continue;
                    try { if (SameName(it.Current.Name, name)) return it; } catch { }
                }
            }
            catch { }
            return null;
        }

        private static AutomationElement FindPcNode(AutomationElement tree)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                for (int i = 0; i < PcNames.Length; i++)
                {
                    AutomationElement el = FindDescendantTreeItem(tree, PcNames[i]);
                    if (el != null) return el;
                }
                // 还没展开到“此电脑”：把顶层节点展开后再找
                List<AutomationElement> tops = DirectChildren(tree);
                for (int i = 0; i < tops.Count; i++)
                {
                    try
                    {
                        object p;
                        if (tops[i].TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p))
                        {
                            ExpandCollapsePattern ec = (ExpandCollapsePattern)p;
                            if (ec.Current.ExpandCollapseState == ExpandCollapseState.Collapsed) ec.Expand();
                        }
                    }
                    catch { }
                }
                Thread.Sleep(180);
            }
            return null;
        }

        private static bool DriveNameMatches(string name, char drive)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0) return false;
            string pat = "(" + char.ToUpperInvariant(drive) + ":)";
            if (n.IndexOf(pat, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (n.Length >= 2 && char.ToUpperInvariant(n[0]) == char.ToUpperInvariant(drive) && n[1] == ':')
            {
                if (n.Length == 2 || n[2] == '\\' || n[2] == '/') return true;
            }
            return false;
        }

        private static AutomationElement FindDriveNode(AutomationElement tree, AutomationElement pc, char drive)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt > 0) { Expand(pc); Thread.Sleep(200); }
                List<AutomationElement> kids = DirectChildren(pc);
                for (int i = 0; i < kids.Count; i++)
                {
                    string nm;
                    try { nm = kids[i].Current.Name; } catch { continue; }
                    if (DriveNameMatches(nm, drive)) return kids[i];
                }
                // 有些系统把盘符挂在同名分支下，退而求其次在整棵树里按盘符显示名找
                if (attempt == 2)
                {
                    try
                    {
                        AutomationElementCollection items = tree.FindAll(TreeScope.Descendants,
                            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TreeItem));
                        int n = items == null ? 0 : items.Count;
                        for (int i = 0; i < n; i++)
                        {
                            AutomationElement it = null;
                            try { it = items[i]; } catch { continue; }
                            if (it == null) continue;
                            string nm;
                            try { nm = it.Current.Name; } catch { continue; }
                            if (DriveNameMatches(nm, drive)) return it;
                        }
                    }
                    catch { }
                }
            }
            return null;
        }

        private static AutomationElement FindChildFolder(AutomationElement parent, string folderName)
        {
            Expand(parent);
            for (int attempt = 0; attempt < 20; attempt++)
            {
                List<AutomationElement> kids = DirectChildren(parent);
                for (int i = 0; i < kids.Count; i++)
                {
                    string nm;
                    try { nm = kids[i].Current.Name; } catch { continue; }
                    if (SameName(nm, folderName)) return kids[i];
                }
                if (attempt == 0) Thread.Sleep(120);
                else if (attempt < 8) Thread.Sleep(90);
                else break;
            }
            // 子项可能被虚拟化：退一步在父节点子树内按名称搜
            return FindDescendantTreeItem(parent, folderName);
        }

        private static bool SelectAndVerify(IntPtr root, AutomationElement item, string expectName)
        {
            bool selectIssued = false;
            try
            {
                try
                {
                    object sp;
                    if (item.TryGetCurrentPattern(ScrollItemPattern.Pattern, out sp))
                        ((ScrollItemPattern)sp).ScrollIntoView();
                }
                catch { }
                for (int round = 0; round < 3 && !selectIssued; round++)
                {
                    try
                    {
                        object sip;
                        if (item.TryGetCurrentPattern(SelectionItemPattern.Pattern, out sip))
                        {
                            ((SelectionItemPattern)sip).Select();
                            selectIssued = true;
                        }
                    }
                    catch { Thread.Sleep(80); }
                }
            }
            catch { }
            for (int i = 0; i < 16; i++)
            {
                Thread.Sleep(100);
                // 树节点在展开/滚动后会刷新，这里每轮都从窗口重新取 UIA 元素，避免使用过期节点
                try
                {
                    AutomationElement dlgEl = AutomationElement.FromHandle(root);
                    if (dlgEl == null) break;
                    AutomationElement freshTree = dlgEl.FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Tree));
                    if (freshTree == null) continue;
                    try
                    {
                        object sp2;
                        if (freshTree.TryGetCurrentPattern(SelectionPattern.Pattern, out sp2))
                        {
                            AutomationElement[] sel = ((SelectionPattern)sp2).Current.GetSelection();
                            if (sel != null && sel.Length > 0)
                            {
                                string nm = sel[0].Current.Name ?? "";
                                if (SameName(nm, expectName)) return true;
                            }
                        }
                    }
                    catch { }
                    try
                    {
                        AutomationElement freshItem = FindDescendantTreeItem(freshTree, expectName);
                        if (freshItem != null)
                        {
                            object sip2;
                            if (freshItem.TryGetCurrentPattern(SelectionItemPattern.Pattern, out sip2))
                                if (((SelectionItemPattern)sip2).Current.IsSelected) return true;
                        }
                    }
                    catch { }
                }
                catch { }
            }
            // Select() 已成功发出、只是选择状态回读不到时，也视为已定位（目标节点已经展开到可见并滚动到视图内）
            return selectIssued;
        }

        public static NavOutcome Navigate(IntPtr root, string target, bool verify)
        {
            NavOutcome r = new NavOutcome();
            AutomationElement tree = null;
            AutomationElement cur = null;
            string expectName = "";
            try
            {
                string norm = PathUtil.NormalizePathSyntax(target);
                if (norm == null)
                {
                    r.Ok = false; r.State = "failed"; r.Detail = "legacy folder dialog: invalid target path: " + target; return r;
                }
                if (norm.StartsWith(@"\\", StringComparison.Ordinal))
                {
                    r.Ok = false; r.State = "failed"; r.Detail = "legacy folder dialog: UNC path not supported, target=" + norm; return r;
                }
                string[] parts = norm.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0 || parts[0].Length < 2 || parts[0][1] != ':')
                {
                    r.Ok = false; r.State = "failed"; r.Detail = "legacy folder dialog: not a drive path: " + norm; return r;
                }
                char drive = char.ToUpperInvariant(parts[0][0]);

                AutomationElement dlgEl = AutomationElement.FromHandle(root);
                if (dlgEl == null) { r.Ok = false; r.State = "failed"; r.Detail = "legacy folder dialog: UIA root not found"; return r; }
                tree = dlgEl.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Tree));
                if (tree == null) { r.Ok = false; r.State = "failed"; r.Detail = "legacy folder dialog: SysTreeView32 not found in UIA"; return r; }

                AutomationElement pc = FindPcNode(tree);
                if (pc == null) { r.Ok = false; r.State = "failed"; r.Detail = "legacy folder dialog: '此电脑/This PC' tree node not found"; return r; }
                AutomationElement driveNode = FindDriveNode(tree, pc, drive);
                if (driveNode == null) { r.Ok = false; r.State = "failed"; r.Detail = "legacy folder dialog: drive (" + drive + ":) node not found"; return r; }

                cur = driveNode;
                try { expectName = cur.Current.Name ?? ""; } catch { expectName = ""; }
                for (int i = 1; i < parts.Length; i++)
                {
                    string seg = parts[i];
                    AutomationElement child = FindChildFolder(cur, seg);
                    if (child == null)
                    {
                        r.Ok = false; r.State = "failed";
                        r.Detail = "legacy folder dialog: path segment not found in tree: " + seg + " (under " + expectName + ")";
                        return r;
                    }
                    cur = child;
                    try { expectName = cur.Current.Name ?? seg; } catch { expectName = seg; }
                }

                bool selected = SelectAndVerify(root, cur, expectName);
                r.FolderAfter = norm;
                if (!verify)
                {
                    r.Ok = null; r.State = "unverified"; r.Detail = "legacy tree selection sent; verification disabled";
                }
                else if (selected)
                {
                    r.Ok = true; r.State = "verified"; r.Detail = "legacy tree selected folder: " + expectName;
                }
                else
                {
                    r.Ok = null; r.State = "unverified"; r.Detail = "legacy tree target reached but selection could not be confirmed: " + expectName;
                }
                return r;
            }
            catch (Exception ex)
            {
                r.Ok = false; r.State = "failed"; r.Detail = "legacy folder dialog: " + ex.GetType().Name + ": " + ex.Message;
                return r;
            }
        }
    }

    internal sealed class NavOutcome
    {
        public bool? Ok;
        public string State;
        public string Detail;
        public string FolderAfter;
    }

    /// <summary>向文件对话框注入“跳转到目录 + 填入文件名”，并做 UIA 验证/兜底。</summary>
    internal static class DialogNavigator
    {
        public static readonly UIntPtr ReplayMagic = new UIntPtr(0x45564E54);   // "EVNT" — 标记本程序补发的右键

        private static void SendCtrlCombo(ushort vk)
        {
            W32.SendInputs(new W32.INPUT[]
            {
                W32.KeyInput(W32.VK_CONTROL, false),
                W32.KeyInput(vk, false),
                W32.KeyInput(vk, true),
                W32.KeyInput(W32.VK_CONTROL, true)
            });
        }

        private static void SendEnter()
        {
            W32.SendInputs(new W32.INPUT[] { W32.KeyInput(W32.VK_RETURN, false), W32.KeyInput(W32.VK_RETURN, true) });
        }

        
        private static void ReadFolderAndFocus(IntPtr root, out string folder, out bool hasFocus)
        {
            folder = UiaProbe.ReadAddressBar(root);
            hasFocus = false;
            try
            {
                AutomationElement bar = UiaProbe.FindAddressBar(root);
                if (bar != null) hasFocus = bar.Current.HasKeyboardFocus;
            }
            catch { }
        }

        // 直接通过 UI Automation 的 ValuePattern 把目标路径写进地址栏编辑框（不发送路径字符、不经剪贴板）
        private static bool DirectSetAddressBar(IntPtr root, string target)
        {
            for (int round = 0; round < 3; round++)
            {
                SendCtrlCombo(W32.VK_L);   // 仅切换到地址栏编辑态
                Thread.Sleep(120);
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    if (UiaProbe.SetAddressBarValue(root, target)) return true;
                    Thread.Sleep(60);
                }
            }
            return false;
        }

        private static NavOutcome NavigateCore(IntPtr root, string target)
        {
            NavOutcome r = new NavOutcome();
            if (!DirectSetAddressBar(root, target))
            {
                r.Ok = false; r.State = "failed"; r.Detail = "direct navigate: address bar edit not found or ValuePattern.SetValue failed";
                return r;
            }
            Thread.Sleep(40);
            SendEnter();
            Thread.Sleep(150);
            r.Ok = null; r.State = "unverified"; r.Detail = "direct address set + Enter sent";
            return r;
        }

        private static bool TryFillFileName(IntPtr root, string fileName, out string detail)
        {
            bool sawEdit = false, setOkAny = false;
            string lastBack = null;
            int attemptsMade = 0;
            bool windowGone = false;
            // 导航后 UIA 树可能短暂刷新：短间隔轮询，尽快直接写入文件名
            for (int attempt = 0; attempt < 32; attempt++)
            {
                if (!W32.IsWindow(root)) { windowGone = true; break; }
                attemptsMade++;
                AutomationElement fe = UiaProbe.FindFileNameEdit(root);
                if (fe != null)
                {
                    sawEdit = true;
                    if (UiaProbe.SetValueOnElement(fe, fileName))
                    {
                        setOkAny = true;
                        // 导航刚完成时对话框可能还会把旧文件名写回编辑框：稍等再回读确认
                        Thread.Sleep(45);
                        if (!W32.IsWindow(root)) { detail = "filename filled directly: " + fileName; return true; }
                        AutomationElement fe2 = UiaProbe.FindFileNameEdit(root);
                        string back2 = fe2 != null ? UiaProbe.GetValueText(fe2) : null;
                        lastBack = back2;
                        if (back2 == fileName)
                        {
                            Thread.Sleep(45);
                            if (!W32.IsWindow(root)) { detail = "filename filled directly: " + fileName; return true; }
                            AutomationElement fe3 = UiaProbe.FindFileNameEdit(root);
                            string back3 = fe3 != null ? UiaProbe.GetValueText(fe3) : null;
                            if (back3 == fileName) { detail = "filename filled directly: " + fileName; return true; }
                            lastBack = back3;
                        }
                    }
                }
                Thread.Sleep(50);
            }
            detail = sawEdit ? (setOkAny ? "filename readback mismatch (last=" + (lastBack ?? "null") + ")" : "filename set failed")
                             : "filename edit not found (attempts=" + attemptsMade + ", windowGone=" + windowGone + ")";
            return false;
        }

        /// <summary>让标准文件对话框直接定位到 folder；fileName 非空时再直接设置“文件名”输入框。</summary>
        public static NavOutcome Navigate(IntPtr hwnd, string folder, string fileName, bool verify = true)
        {
            NavOutcome r = new NavOutcome();
            IntPtr root = W32.RootWindow(hwnd);
            if (root == IntPtr.Zero || !W32.IsWindow(root))
            {
                r.Ok = false; r.State = "failed"; r.Detail = "dialog window no longer exists";
                return r;
            }
            string target = PathUtil.ResolveNavigationTarget(folder, true);
            if (target == null)
            {
                r.Ok = false; r.State = "failed"; r.Detail = "invalid target folder path: " + folder;
                return r;
            }
            if (!W32.EnsureForeground(root, 400))
            {
                r.Ok = false; r.State = "failed"; r.Detail = "dialog is not foreground; cannot navigate safely";
                return r;
            }

            // 选择文件夹类对话框：没有“文件名”框，只需要定位目录。
            // 旧式 SHBrowseForFolder 树形对话框没有地址栏，改用 UIA 在树里展开并选中目标目录。
            DialogInfo dinfo = DialogDetector.Inspect(root);
            bool legacyFolder = DialogDetector.IsLegacyFolderBrowser(root);
            if (legacyFolder)
            {
                return LegacyFolderTreeNavigator.Navigate(root, target, verify);
            }
            bool folderDialog = (dinfo != null && dinfo.Kind == "folder") || UiaProbe.IsModernFolderPicker(root);

            r = NavigateCore(root, target);
            if (r.State == "failed") return r;

            // 先填文件名（若需要），再读地址栏验证，避免验证重试拖慢文件名写入
            string fillDetail = null;
            bool fileNameFilled = true;
            bool needFileName = !string.IsNullOrEmpty(fileName) && !folderDialog;
            if (needFileName)
            {
                // 先等地址栏变成目标目录（导航完成），再写文件名，避免对话框在导航收尾时把旧文件名写回覆盖
                for (int w = 0; w < 12; w++)
                {
                    if (!W32.IsWindow(root)) break;
                    string cur = UiaProbe.ReadAddressBar(root);
                    if (cur != null && PathUtil.SameFolder(cur, target)) break;
                    Thread.Sleep(70);
                }
                fileNameFilled = TryFillFileName(root, fileName, out fillDetail);
            }

            if (!verify)
            {
                r.Ok = null; r.State = "unverified"; r.Detail = "direct address set sent; verification disabled";
            }
            else
            {
                string after = null; bool focus = false;
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    if (!W32.IsWindow(root)) break;
                    ReadFolderAndFocus(root, out after, out focus);
                    if (after != null && !focus) break;
                    Thread.Sleep(80);
                }
                r.FolderAfter = after;
                if (PathUtil.SameFolder(after, target))
                {
                    if (focus)
                    {
                        r.Ok = null; r.State = "unverified"; r.Detail = "address bar shows target but still has keyboard focus; after=" + after;
                    }
                    else
                    {
                        r.Ok = true; r.State = "verified"; r.Detail = "dialog folder = " + after;
                    }
                }
                else if (after == null)
                {
                    r.Ok = null; r.State = "unverified"; r.Detail = "address set + Enter sent, but dialog folder could not be read for verification";
                }
                else
                {
                    r.Ok = false; r.State = "failed"; r.Detail = "dialog folder mismatch: after=" + after + ", expected=" + target;
                }
            }

            if (needFileName)
            {
                if (!fileNameFilled && r.State != "failed" && W32.IsWindow(root))
                {
                    string dump = " [" + UiaProbe.DescribeEdits(root) + "]";
                    try { DebugDiag.Trace("uia", "filename fill failed root=0x" + root.ToInt64().ToString("X") + " " + dump); } catch { }
                    fillDetail = (fillDetail ?? "") + dump;
                }
                r.Detail = (r.Detail ?? "") + "; " + fillDetail;
            }
            return r;
        }

        /// <summary>把被拦截的右键按原坐标补发一次（带魔数标记，钩子会放行）。</summary>
        public static void ReplayRightClick(int x, int y)
        {
            try
            {
                // 光标本来就在该点；仅当不在时才移动，避免干扰
                W32.INPUT down = W32.MouseInput(W32.MOUSEEVENTF_RIGHTDOWN, ReplayMagic);
                W32.INPUT up = W32.MouseInput(W32.MOUSEEVENTF_RIGHTUP, ReplayMagic);
                W32.SendInputs(new W32.INPUT[] { down });
                Thread.Sleep(18);
                W32.SendInputs(new W32.INPUT[] { up });
            }
            catch { }
        }
    }
}