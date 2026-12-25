using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace EveryNothing
{
    internal sealed class MainForm : Form
    {
        private sealed class ColDef
        {
            public int Id;
            public string Title;
            public HorizontalAlignment Align;
            public ColDef(int id, string title, HorizontalAlignment align) { Id = id; Title = title; Align = align; }
        }

        // 列定义：ID 与 SearchEngine.Col* 及 Config 的 columns/widths 顺序一致
        private static readonly ColDef[] Cols =
        {
            new ColDef(0, "名称", HorizontalAlignment.Left),
            new ColDef(1, "路径", HorizontalAlignment.Left),
            new ColDef(2, "大小", HorizontalAlignment.Right),
            new ColDef(3, "扩展名", HorizontalAlignment.Left),
            new ColDef(4, "类型", HorizontalAlignment.Left),
            new ColDef(5, "修改时间", HorizontalAlignment.Left),
            new ColDef(6, "创建时间", HorizontalAlignment.Left),
            new ColDef(7, "访问时间", HorizontalAlignment.Left),
            new ColDef(8, "属性", HorizontalAlignment.Left),
            new ColDef(9, "最近修改时间", HorizontalAlignment.Left),
            new ColDef(10, "运行次数", HorizontalAlignment.Right),
            new ColDef(11, "最近打开时间", HorizontalAlignment.Left),
            new ColDef(12, "文件列表名", HorizontalAlignment.Left),
        };

        private readonly Config cfg;

        private FileIndex index;
        private int[] view = new int[0];
        // 当前 view 里的节点号属于哪一个 FileIndex 实例。索引被新一次扫描整体替换后节点号会全部重排，
        // 只有同一个实例的节点号才能跨结果比较（例如实时补丁后按节点号还原滚动位置）。
        private FileIndex viewSourceIndex;
        private volatile int[] cachedNameOrder;
        private readonly object baseCacheLock = new object();
        private volatile int[] cachedBaseOrder;      // 空搜索框 + 只应用过滤规则时的结果（按名称升序）
        private volatile int[] cachedBaseOrderDesc;  // 同上，按名称降序
        private volatile string cachedBaseFilterKey;
        private int cachedBaseNodesCount;            // cachedBaseOrder 已覆盖的节点前缀长度（实时追加的节点从该位置起增量并入）
        private volatile bool baseCacheDeadDirty;    // 实时补丁新增过墓碑，下次使用/刷新 base 缓存时剔除
        private volatile bool liveStructuralDirty;   // 实时补丁有新增/删除节点，需要清空分类缓存和上一轮结果
        // 实时补丁的细粒度变化集合（由监听线程在 livePatchLock 内累积，UI 线程在 OnLiveIndexPatched 里取走）：
        // 用来判断当前搜索结果到底有没有被这次补丁影响——没影响就不重建列表、不整窗刷新，避免列头闪烁和滚动条跳动
        private readonly HashSet<int> liveDeadNodes = new HashSet<int>();
        private readonly HashSet<int> liveAddedNodes = new HashSet<int>();
        private readonly HashSet<int> liveMetaNodes = new HashSet<int>();
        // 当前显示结果（非虚拟模式）的“节点号 → 行号”映射；结果集太大时为 null，走保守逻辑
        private Dictionary<int, int> viewIdRow;
        private const int ViewIdRowLimit = 50000;
        private bool searchInFlight;
        private bool liveRefreshPending;
        // 各分类下“空搜索框”的结果缓存（键 = FilterKey + 分类键 + 方向），清空搜索框时直接取用
        private readonly Dictionary<string, int[]> categoryBaseCache = new Dictionary<string, int[]>();
        private readonly object categoryBaseLock = new object();
        private static int[] ReverseOrder(int[] a)
        {
            int n = a.Length;
            int[] r = new int[n];
            for (int i = 0; i < n; i++) r[i] = a[n - 1 - i];
            return r;
        }
        // 上一轮已应用到界面的完整结果，用于逐字输入时做增量收窄（结果子集，顺序不变）
        private int[] lastResultOrder;
        private CompiledQuery lastResultQuery;
        private FileIndex lastResultIndex;
        private int lastResultSortCol;
        private bool lastResultSortDesc;
        private int sortCol;
        private bool sortDesc;
        private long lastSearchMs = -1;
        private string lastQuery = null;

        private List<int> visibleCols;

        private CancellationTokenSource searchCts;
        private int searchGen;

        private ScanProgress progress;
        private Thread scanThread;
        private CancellationTokenSource scanCts;
        private int scanGen;
        private bool progressiveInstalled;
        private ProgressiveSnap pendingProgressive;
        private int progressiveQueued;
        private int loadGen;
        private LocalWatcher localWatcher;
        private readonly object livePatchLock = new object();
        private readonly object indexIoLock = new object();
        private volatile bool indexDirty;        // 实时补丁改过内存索引、尚未写回磁盘
        private volatile bool persistSaving;
        private volatile bool rootsRebuildRequested;
        private int liveChangeVersion;
        private readonly List<string> pendingLocalPaths = new List<string>();
        private readonly object pendingLocalLock = new object();

        private MenuStrip menu;
        private ToolStripMenuItem viewMenu;
        private ToolStripMenuItem miMatchPath;
        private ToolStripMenuItem miStatusBar;
        private ToolStripMenuItem miExplorerTrack;
        private ExplorerTrackService explorerTracker;
        private volatile FocusedSelection lastTrackedSelection;
        private IntPtr lvHandleForTracker;
        private string activeCategory;   // 菜单栏“文档/图片/视频/音频/其他”当前选中的分类，null = 不限制
        private readonly List<ToolStripMenuItem> categoryMenus = new List<ToolStripMenuItem>();
        private System.Windows.Forms.Timer categoryCfgTimer;
        private DateTime categoryCfgWrite = DateTime.MinValue;
        private long categoryCfgLen = -1;
        private bool categoryCfgPending;
        private DateTime categoryCfgPendingWrite = DateTime.MinValue;
        private long categoryCfgPendingLen = -2;
                private Font catFontBold;
        private int searchEnterTick;
        private readonly List<ToolStripMenuItem> miSortCols = new List<ToolStripMenuItem>();

        private Panel searchPanel;
        private Panel searchBox;
        private TextBox search;
        private HeaderListView lv;
        private StatusStrip status;
        private ToolStripStatusLabel stLeft, stScan, stMid, stRight;

        private ImageList icons;
        private readonly Dictionary<string, int> iconMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private ExeIconCache exeIcons;
        private readonly Dictionary<string, string> typeMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Icon genericIcon;

        private System.Windows.Forms.Timer debounceTimer, statusTimer, refreshTimer, persistTimer, paintFixTimer;

        private NotifyIcon trayIcon;
        private ContextMenuStrip trayMenu;
        private TrayHook trayHook;
        private System.Windows.Forms.Timer showTimer;
        private bool exiting;
        private bool trayTipShown;
        private bool wasMinimized;
        private bool pendingListSync;
        private bool loadingIndex;
        private bool firstResultsShown;
        private bool keepViewOnNextSearch;   // 实时补丁刷新时保留滚动位置，不跳回顶部

        /// <summary>通知已运行实例“把主窗口显示出来”的注册消息（单例唤醒用）。</summary>
        public const string ShowWindowMessageName = "EveryNothing_ShowWindow_9C1F";
        private static readonly int ShowWindowMessage = Native.RegisterWindowMessage(ShowWindowMessageName);

        public MainForm(Config config)
        {
            cfg = config;
            sortCol = cfg.SortColumn;
            sortDesc = cfg.SortDesc;
            visibleCols = new List<int>();
            foreach (int id in cfg.Columns) if (id >= 0 && id < Cols.Length && !visibleCols.Contains(id)) visibleCols.Add(id);
            visibleCols.Sort();
            if (visibleCols.Count == 0) visibleCols.Add(0);

            Text = "EveryNothing";
            Font = SystemFonts.MessageBoxFont;
            // 不用 WinForms 自动缩放（它只按控件边界放大，内边距/列宽反而容易错乱）：
            // 布局全部靠 Dock + 下面的 Dpi.Scale 换算，150%/200% 下不会挤在一起
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = Dpi.Scale(cfg.Bounds);
            MinimumSize = new Size(Dpi.Scale(560), Dpi.Scale(320));
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            genericIcon = SystemIcons.Application;
            InitTray();

            BuildUi();
            ApplyConfigToUi();
            DebugDiag.SetContextProvider(CaptureDebugState);
            try { DebugDiag.EnableTrace(cfg.DebugTrace); } catch { }
            DebugDiag.Trace("app", "MainForm 初始化完成，roots=" + string.Join(";", cfg.Roots.ToArray()) + "，index=" + (index == null ? "null" : index.Count.ToString()) + "，debugTrace=" + cfg.DebugTrace);

            Load += (s, e) =>
            {
                if (cfg.Maximized) WindowState = FormWindowState.Maximized;
                Rectangle b = Bounds;
                if (Screen.AllScreens.Length > 0)
                {
                    bool visible = false;
                    foreach (Screen sc in Screen.AllScreens)
                        if (sc.WorkingArea.IntersectsWith(b)) { visible = true; break; }
                    if (!visible) { StartPosition = FormStartPosition.CenterScreen; Location = new Point(80, 60); }
                    else
                    {
                        // 换了缩放比例/显示器后旧窗口可能比当前工作区还大：收敛到工作区内，避免超出屏幕
                        Rectangle wa = Screen.FromRectangle(b).WorkingArea;
                        int w = Math.Min(Width, wa.Width), h = Math.Min(Height, wa.Height);
                        if (w != Width || h != Height) ClientSize = new Size(Math.Max(100, w - (Width - ClientSize.Width)), Math.Max(100, h - (Height - ClientSize.Height)));
                        if (Right > wa.Right) Left = wa.Right - Width;
                        if (Bottom > wa.Bottom) Top = wa.Bottom - Height;
                        if (Left < wa.Left) Left = wa.Left;
                        if (Top < wa.Top) Top = wa.Top;
                    }
                }
                DebugDiag.Event("ui", "MainForm Load，bounds=" + Bounds + "，state=" + WindowState + "，theme=" + (Theme.Dark ? "dark" : "light") + "，searchThreads=" + cfg.SearchThreads + "，scanThreads=" + cfg.ScanThreads + "，dpiScale=" + Dpi.Factor.ToString("0.##"));
                ApplyDpiMetrics();
                ApplyTheme();
                StartLocalWatcher();
                ApplyExplorerTrackState();
                BeginInvoke(new Action(() => { try { search.Focus(); } catch { } }));
                BeginLoadIndex();
            };

            FormClosing += OnClosing;

            // 点击任务栏大图标（程序最小化时）由系统直接还原窗口，不走 ShowFromTray；
            // 这里同样套上短暂的防点击穿透保护，避免还原瞬间的那一下点到菜单栏。
            Resize += (s, e) =>
            {
                if (WindowState == FormWindowState.Minimized) wasMinimized = true;
                else if (wasMinimized)
                {
                    wasMinimized = false;
                    InputGuard.Arm(400);
                    // 最小化期间后台刷新结果时不要动原生列表（窗口客户区为 0×0，填行/TopItem 容易失效或抛 NRE）；
                    // 这里先记下待同步，等窗口恢复后再把 view 同步进列表并重画，避免“有对象数但列表空白”。
                    try
                    {
                        BeginInvoke(new Action(() =>
                        {
                            try
                            {
                                SyncPendingList();
                                ForceVisibleRedraw(-1);
                                SchedulePaintFix();
                                if (lv != null && lv.IsHandleCreated) lv.InvalidateScrollBars();
                            }
                            catch { }
                        }));
                    }
                    catch { }
                }
            };
        }

        private void BuildUi()
        {
            SuspendLayout();

            // ---- 结果列表 ----
            lv = new HeaderListView();
            lv.Dock = DockStyle.Fill;
            lv.View = View.Details;
            lv.VirtualMode = true;
            lv.FullRowSelect = true;
            lv.HideSelection = false;
            lv.MultiSelect = true;
            lv.ShowItemToolTips = true;
            lv.BorderStyle = BorderStyle.None;
            lv.Font = Font;
            lv.RetrieveVirtualItem += OnRetrieveItem;
            lv.ColumnClick += OnColumnClick;
            lv.HeaderContextMenu += (s, e) => ShowHeaderMenu();
            lv.MouseDoubleClick += (s, e) => { if (e.Button == MouseButtons.Left) OpenSelected(false); };
            lv.KeyDown += OnListKeyDown;
            lv.MouseDown += OnListMouseDown;
            lv.MouseMove += OnListMouseMove;
            lv.MouseUp += OnListMouseUp;
            lv.Resize += (s, e) =>
            {
                // 横向滚动条出现/消失也会触发 Resize，但只改变高度不改变宽度；
                // 只有真正宽度变了才重新分配拉伸列，避免滚动条显隐引起列宽来回抖动
                try { if (lv.ClientSize.Width != lastLayoutWidth) LayoutColumns(); } catch { }
            };
            lv.SelectedIndexChanged += (s, e) => { UpdateStatusText(); RefreshTrackerSelectionCache(); };
            lv.HandleCreated += (s, e) => { try { lvHandleForTracker = lv.Handle; } catch { } };

            icons = new ImageList();
            icons.ColorDepth = ColorDepth.Depth32Bit;
            icons.ImageSize = new Size(Dpi.Scale(16), Dpi.Scale(16));
            icons.TransparentColor = Color.Transparent;
            lv.SmallImageList = icons;
            exeIcons = new ExeIconCache(icons, Config.IconCachePath);

            // ---- 搜索栏 ----
            searchPanel = new Panel();
            searchPanel.Dock = DockStyle.Top;
            // 这里是 96 DPI 设计值，高 DPI 下由 AutoScaleMode.Dpi 统一放大（内边距在 Load 里按实际 DPI 再校准一次）
            searchPanel.Height = 30;
            searchPanel.Padding = new Padding(6, 3, 6, 3);
            searchPanel.BackColor = SystemColors.Control;

            searchBox = new Panel();
            searchBox.Dock = DockStyle.Fill;
            searchBox.BackColor = SystemColors.Window;
            searchBox.Padding = new Padding(6, 2, 4, 2);
            searchBox.Paint += PaintSearchBorder;
            searchBox.Resize += (s, e) => LayoutSearchBox();

            search = new TextBox();
            search.BorderStyle = BorderStyle.None;
            // 单行 TextBox 默认 AutoSize=true 会把高度锁死在字体首选高度（96 DPI 下约 17px），
            // 即使 Dock=Fill 也不会撑满搜索框，导致光标/文字顶在搜索框上沿、下缘被裁切；
            // 关闭 AutoSize 后由 Dock 撑满内层区域，原生单行 EDIT 会在可用高度内垂直居中绘制。
            search.AutoSize = false;
            search.Dock = DockStyle.Fill;
            search.Font = new Font(Font.FontFamily, Font.Size + 1.0f);
            search.TextChanged += (s, e) =>
            {
                UpdateCaption();
                debounceTimer.Stop(); debounceTimer.Start();
            };
            search.KeyDown += OnSearchKeyDown;
            // 记录获得焦点的时刻：用于区分“这一次点击刚让搜索框获得焦点”和“点之前焦点就已经在搜索框里”
            search.Enter += (s, e) => { searchEnterTick = Environment.TickCount; };
            // 左键点击搜索框：只在未获得焦点时（第一次点击进入焦点）自动全选；
            // 已经聚焦时不再全选，让单击照常定位光标到字符串中间
            search.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                bool focused = search.Focused;
                bool justEntered = focused && unchecked(Environment.TickCount - searchEnterTick) < 80;
                if (focused && !justEntered) return;
                try { BeginInvoke(new Action(() => { if (search != null && search.IsHandleCreated) search.SelectAll(); })); } catch { }
            };
            // 点到搜索框四周的边框/内边距区域：聚焦搜索框，仅在之前未聚焦时全选
            searchBox.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                bool wasFocused = search.Focused;
                try { search.Focus(); if (!wasFocused) search.SelectAll(); } catch { }
            };

            searchBox.Controls.Add(search);
            searchPanel.Controls.Add(searchBox);
            UpdateCategoryIcon();

            // ---- 状态栏 ----
            status = new StatusStrip();
            status.Font = Font;
            status.SizingGrip = true;
            stLeft = new ToolStripStatusLabel("正在启动…");
            stLeft.AutoSize = false;
            stLeft.Width = Dpi.Scale(260);
            stLeft.TextAlign = ContentAlignment.MiddleLeft;
            stScan = new ToolStripStatusLabel("");
            stScan.AutoSize = true;
            stScan.TextAlign = ContentAlignment.MiddleLeft;
            stScan.Margin = new Padding(Dpi.Scale(12), 3, 0, 2);
            stScan.ForeColor = Color.FromArgb(214, 110, 0);
            stScan.Visible = false;
            stMid = new ToolStripStatusLabel("");
            stMid.Spring = true;
            stMid.TextAlign = ContentAlignment.MiddleLeft;
            stRight = new ToolStripStatusLabel("");
            stRight.AutoSize = false;
            stRight.Width = Dpi.Scale(130);
            stRight.TextAlign = ContentAlignment.MiddleRight;
            status.Items.Add(stLeft);
            status.Items.Add(stScan);
            status.Items.Add(stMid);
            status.Items.Add(stRight);

            // ---- 菜单 ----
            menu = BuildMenu();

            Controls.Add(lv);
            Controls.Add(searchPanel);
            Controls.Add(status);
            Controls.Add(menu);
            MainMenuStrip = menu;
            // 分类项使用 ToolStripItemAlignment.Right 原生右对齐，随菜单栏宽度自动调整

            ResumeLayout(false);
            PerformLayout();

            debounceTimer = new System.Windows.Forms.Timer();
            debounceTimer.Interval = 45;
            debounceTimer.Tick += (s, e) => { debounceTimer.Stop(); DoSearch(); };

            // 虚拟列表在改列宽/换结果后偶发“可见页空白、动鼠标才刷出来”：
            // 等原生控件布局稳定后再兜底强制重取一次可见行并重绘
            paintFixTimer = new System.Windows.Forms.Timer();
            paintFixTimer.Interval = 140;
            paintFixTimer.Tick += (s, e) => { paintFixTimer.Stop(); try { ForceVisibleRedraw(-1); } catch { } };

            statusTimer = new System.Windows.Forms.Timer();
            statusTimer.Interval = 250;
            statusTimer.Tick += (s, e) => UpdateStatusText();
            statusTimer.Start();

            refreshTimer = new System.Windows.Forms.Timer();
            refreshTimer.Tick += (s, e) =>
            {
                if (cfg.RefreshMinutes > 0) StartScan(false);
            };

            // 实时补丁的结果不立即落盘：每分钟检查一次，只有本程序当前没被使用（不在前台/已收进托盘）时才写回索引
            persistTimer = new System.Windows.Forms.Timer();
            persistTimer.Interval = 60000;
            persistTimer.Tick += (s, e) => TryPersistLiveIndex();
            persistTimer.Start();

            RebuildColumns();
            StartCategoryWatch();
        }

        /// <summary>WinForms 的 AutoScaleMode.Dpi 只按比例放大控件边界，内边距/工具条项目宽度等
        /// 需要在窗口加载后按实际 DPI 再校准一次，保证 150%/200% 下不会挤在一起。</summary>
        private void ApplyDpiMetrics()
        {
            try
            {
                if (searchPanel != null)
                {
                    searchPanel.Height = Dpi.Scale(30);
                    searchPanel.Padding = new Padding(Dpi.Scale(6), Dpi.Scale(3), Dpi.Scale(6), Dpi.Scale(3));
                }
                if (stLeft != null) stLeft.Width = Dpi.Scale(260);
                if (stRight != null) stRight.Width = Dpi.Scale(130);
                LayoutSearchBox();
                UpdateCategoryIcon();
                LayoutColumns();
            }
            catch (Exception ex) { DebugDiag.Report(ex, "ApplyDpiMetrics"); }
        }

        private void PaintSearchBorder(object sender, PaintEventArgs e)
        {
            Control c = (Control)sender;
            using (Pen p = new Pen(Theme.SearchBorder))
                e.Graphics.DrawRectangle(p, 0, 0, c.Width - 1, c.Height - 1);
            // 启用分类筛选时在输入框最前面画一个漏斗图标，提示当前处于分类筛选状态
            if (!string.IsNullOrEmpty(activeCategory))
            {
                try
                {
                    int size = Dpi.Scale(13);
                    int top = Math.Max(Dpi.Scale(2), (c.Height - size) / 2);
                    int x = Dpi.Scale(7);
                    int w = Dpi.Scale(2);      // 漏斗上沿高度
                    int mid = Dpi.Scale(7);    // 漏斗收口位置
                    Color col = Theme.Dark ? Color.FromArgb(130, 185, 255) : Color.FromArgb(0, 84, 166);
                    using (SolidBrush br = new SolidBrush(col))
                    {
                        e.Graphics.FillRectangle(br, x, top, size, w);
                        Point[] pts = new Point[]
                        {
                            new Point(x + Dpi.Scale(1), top + w),
                            new Point(x + size - Dpi.Scale(1), top + w),
                            new Point(x + Dpi.Scale(8), top + mid),
                            new Point(x + Dpi.Scale(8), top + size - Dpi.Scale(1)),
                            new Point(x + Dpi.Scale(5), top + size - Dpi.Scale(1)),
                            new Point(x + Dpi.Scale(5), top + mid)
                        };
                        e.Graphics.FillPolygon(br, pts);
                    }
                }
                catch { }
            }
        }

        /// <summary>计算搜索输入框高度并在搜索框内垂直居中定位（含边框留白，随字体和 DPI 自适应）。</summary>
        private void LayoutSearchBox()
        {
            if (searchBox == null || search == null) return;
            int left = string.IsNullOrEmpty(activeCategory) ? Dpi.Scale(6) : Dpi.Scale(24);
            int right = Dpi.Scale(4);
            int boxH = searchBox.ClientSize.Height;
            // PreferredHeight 为字体首选高度（未加额外余量时 96 DPI 下约 17px，原生光标线约 19px）；
            // 额外留 2×缩放系数 的余量，再取整分配到上下内边距，使编辑行在搜索框内居中且底部不被裁切。
            int textH = Math.Max(1, search.PreferredHeight + Dpi.Scale(2));
            int extra = Math.Max(0, boxH - textH);
            int top = Math.Max(1, (extra + 1) / 2);
            int bottom = Math.Max(1, boxH - textH - top);
            Padding pad = new Padding(left, top, right, bottom);
            if (searchBox.Padding != pad) searchBox.Padding = pad;
            searchBox.Invalidate();
        }

        /// <summary>分类筛选开启时给搜索框左侧留出图标位置，关闭时恢复普通无图标文本框。</summary>
        private void UpdateCategoryIcon()
        {
            if (searchBox == null) return;
            LayoutSearchBox();
        }

        private void UpdateCaption()
        {
            try
            {
                string t = search != null ? search.Text : "";
                Text = string.IsNullOrEmpty(t) ? "EveryNothing" : t + " - EveryNothing";
            }
            catch { }
        }

        private ToolStripMenuItem Item(string text, EventHandler onClick, Keys shortcut)
        {
            ToolStripMenuItem mi = new ToolStripMenuItem(text);
            if (onClick != null) mi.Click += onClick;
            if (shortcut != Keys.None) mi.ShortcutKeys = shortcut;
            mi.Font = Font;
            return mi;
        }

        private ToolStripMenuItem ItemDisplay(string text, EventHandler onClick, string shortcutText)
        {
            ToolStripMenuItem mi = new ToolStripMenuItem(text);
            if (onClick != null) mi.Click += onClick;
            mi.ShortcutKeyDisplayString = shortcutText;
            mi.Font = Font;
            return mi;
        }

        private MenuStrip BuildMenu()
        {
            MenuStrip ms = new MenuStrip();
            ms.Font = Font;

            ToolStripMenuItem file = new ToolStripMenuItem("文件(&F)");
            file.DropDownItems.Add(Item("刷新索引(&R)", (s, e) => StartScan(true), Keys.F5));
            file.DropDownItems.Add(Item("导出结果(&E)…", (s, e) => ExportCsv(), Keys.None));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(Item("退出(&X)", (s, e) => ExitApplication(), Keys.None));

            ToolStripMenuItem edit = new ToolStripMenuItem("编辑(&E)");
            edit.DropDownItems.Add(ItemDisplay("打开(&O)", (s, e) => OpenSelected(false), "Enter"));
            edit.DropDownItems.Add(Item("打开路径(&P)", (s, e) => OpenSelected(true), Keys.None));
            edit.DropDownItems.Add(new ToolStripSeparator());
            edit.DropDownItems.Add(ItemDisplay("复制完整路径(&C)", (s, e) => CopySelected(true), "Ctrl+C"));
            edit.DropDownItems.Add(ItemDisplay("复制名称(&N)", (s, e) => CopySelected(false), "Ctrl+Shift+C"));
            edit.DropDownItems.Add(new ToolStripSeparator());
            edit.DropDownItems.Add(ItemDisplay("全选(&A)", (s, e) => SelectAll(), "Ctrl+A"));
            edit.DropDownItems.Add(Item("反向选择(&I)", (s, e) => InvertSelection(), Keys.None));

            viewMenu = new ToolStripMenuItem("视图(&V)");

            ToolStripMenuItem searchMenu = new ToolStripMenuItem("搜索(&S)");
            miMatchPath = Item("匹配路径(&P)", (s, e) =>
            {
                cfg.MatchPath = !cfg.MatchPath;
                miMatchPath.Checked = cfg.MatchPath;
                DoSearch();
            }, Keys.None);
            searchMenu.DropDownItems.Add(ItemDisplay("定位到搜索框", (s, e) => { try { search.Focus(); search.SelectAll(); } catch { } }, "Alt+D"));
            searchMenu.DropDownItems.Add(miMatchPath);
            searchMenu.DropDownItems.Add(Item("清空搜索条件(&L)", (s, e) => { search.Text = ""; DoSearch(); }, Keys.None));

            ToolStripMenuItem tools = new ToolStripMenuItem("工具(&T)");
            tools.DropDownItems.Add(Item("选项(&O)…", (s, e) => ShowOptions(), Keys.None));
            tools.DropDownItems.Add(Item("编辑分类筛选(&C)…", (s, e) => EditCategories(), Keys.None));
            tools.DropDownItems.Add(new ToolStripSeparator());
            tools.DropDownItems.Add(Item("立即增量刷新(&U)", (s, e) => StartScan(false), Keys.None));
            tools.DropDownItems.Add(Item("重建索引（全量）(&R)", (s, e) => StartScan(true), Keys.None));
            tools.DropDownItems.Add(new ToolStripSeparator());
            // 放在“工具”菜单最下方，上方用分隔线隔开（checkbox，默认不勾选）
            miExplorerTrack = Item("资源管理器追踪(&E)", (s, e) =>
            {
                cfg.ExplorerTrack = !cfg.ExplorerTrack;
                miExplorerTrack.Checked = cfg.ExplorerTrack;
                ApplyExplorerTrackState();
            }, Keys.None);
            tools.DropDownItems.Add(miExplorerTrack);

            ToolStripMenuItem help = new ToolStripMenuItem("帮助(&H)");
            help.DropDownItems.Add(Item("使用说明(&H)", (s, e) => ShowHelp(), Keys.None));
            help.DropDownItems.Add(Item("关于(&A)…", (s, e) => ShowAbout(), Keys.None));

            ms.Items.Add(file);
            ms.Items.Add(edit);
            ms.Items.Add(viewMenu);
            ms.Items.Add(searchMenu);
            ms.Items.Add(tools);
            ms.Items.Add(help);

            // 菜单栏最右侧的文件类型分类（单选，再次点击已选中的项取消分类过滤；顺序与内容来自 config.json）
            // 固定在右侧，由 MenuStrip 原生右对齐布局处理缩放，避免用空白项撑宽度在缩放时错位/溢出
            AddCategoryMenuItems(ms);
            UpdateCategoryChecks();
            return ms;
        }

        /// <summary>重建并挂载右侧分类菜单项。Right 对齐的项按添加顺序从右往左排，因此倒序添加以保持配置里的从左到右顺序。</summary>
        private void AddCategoryMenuItems(MenuStrip ms)
        {
            CategoryMenuItems();
            for (int i = categoryMenus.Count - 1; i >= 0; i--) ms.Items.Add(categoryMenus[i]);
        }

        private void CategoryMenuItems()
        {
            categoryMenus.Clear();
            if (catFontBold == null) catFontBold = new Font(Font, FontStyle.Bold);
            foreach (string catName in cfg.CategoryNames)
            {
                string name = catName;
                ToolStripMenuItem cmi = new ToolStripMenuItem(name);
                cmi.Font = Font;
                cmi.Alignment = ToolStripItemAlignment.Right;
                cmi.Click += (s, e) => ToggleCategory(name);
                categoryMenus.Add(cmi);
            }
        }

        /// <summary>分类编辑保存后按新顺序重建菜单栏右侧的分类项。</summary>
        private void RebuildCategoryMenus()
        {
            if (menu == null) return;
            foreach (ToolStripMenuItem old in categoryMenus) menu.Items.Remove(old);
            AddCategoryMenuItems(menu);
            if (activeCategory != null && Array.IndexOf(cfg.CategoryNames, activeCategory) < 0)
                activeCategory = null;
            UpdateCategoryChecks();
            UpdateCategoryIcon();
        }

        /// <summary>监听同目录 config.json 的变化：文件改动后自动重新读取分类并重建菜单，无需重启。</summary>
        private void StartCategoryWatch()
        {
            SampleCategoryConfigStamp();
            categoryCfgTimer = new System.Windows.Forms.Timer();
            categoryCfgTimer.Interval = 500;
            categoryCfgTimer.Tick += (s, e) => CheckCategoryConfigChanged();
            categoryCfgTimer.Start();
        }

        private void SampleCategoryConfigStamp()
        {
            try
            {
                FileInfo fi = new FileInfo(Config.CategoriesPath);
                if (fi.Exists)
                {
                    categoryCfgWrite = fi.LastWriteTimeUtc;
                    categoryCfgLen = fi.Length;
                }
                else
                {
                    categoryCfgWrite = DateTime.MinValue;
                    categoryCfgLen = -1;
                }
            }
            catch { }
        }

        private void CheckCategoryConfigChanged()
        {
            try
            {
                FileInfo fi = new FileInfo(Config.CategoriesPath);
                DateTime wt = fi.Exists ? fi.LastWriteTimeUtc : DateTime.MinValue;
                long len = fi.Exists ? fi.Length : -1;
                if (wt == categoryCfgWrite && len == categoryCfgLen)
                {
                    categoryCfgPending = false;
                    return;
                }
                // 等文件时间/大小连续两次检查一致，避开编辑器正在写文件的中间状态
                if (!categoryCfgPending || wt != categoryCfgPendingWrite || len != categoryCfgPendingLen)
                {
                    categoryCfgPending = true;
                    categoryCfgPendingWrite = wt;
                    categoryCfgPendingLen = len;
                    return;
                }
                categoryCfgPending = false;
                categoryCfgWrite = wt;
                categoryCfgLen = len;
                if (!cfg.ReloadCategories()) return;
                DebugDiag.Trace("config", "检测到 config.json 变化，重建分类菜单：" + string.Join(" / ", cfg.CategoryNames));
                RebuildCategoryMenus();
                DoSearch();
            }
            catch (Exception ex) { DebugDiag.Report(ex, "CheckCategoryConfigChanged"); }
        }

        private void ToggleCategory(string name)
        {
            activeCategory = string.Equals(activeCategory, name, StringComparison.Ordinal) ? null : name;
            UpdateCategoryChecks();
            UpdateCategoryIcon();
            DoSearch();
        }

        private void UpdateCategoryChecks()
        {
            Color activeColor = Theme.Dark ? Color.FromArgb(130, 185, 255) : Color.FromArgb(0, 84, 166);
            string[] catNames = cfg.CategoryNames;
            for (int i = 0; i < categoryMenus.Count && i < catNames.Length; i++)
            {
                bool on = string.Equals(activeCategory, catNames[i], StringComparison.Ordinal);
                ToolStripMenuItem mi = categoryMenus[i];
                mi.Checked = on;
                mi.Font = on && catFontBold != null ? catFontBold : Font;
                mi.ForeColor = on ? activeColor : Theme.PanelText;
            }
        }

        /// <summary>重建“视图”菜单（排序列随当前显示的列变化）。</summary>
        private void RebuildViewMenu()
        {
            if (viewMenu == null) return;
            viewMenu.DropDownItems.Clear();
            miSortCols.Clear();
            foreach (int id in visibleCols)
            {
                int col = id;
                ToolStripMenuItem mi = Item(Cols[id].Title + "(&" + (char)('0' + Math.Min(9, miSortCols.Count + 1)) + ")",
                    (s, e) => { sortCol = col; sortDesc = false; UpdateSortChecks(); DoSearch(); }, Keys.None);
                miSortCols.Add(mi);
                viewMenu.DropDownItems.Add(mi);
            }
            viewMenu.DropDownItems.Add(new ToolStripSeparator());
            viewMenu.DropDownItems.Add(Item("升序/降序切换(&T)", (s, e) => { sortDesc = !sortDesc; UpdateSortChecks(); DoSearch(); }, Keys.None));
            viewMenu.DropDownItems.Add(new ToolStripSeparator());
            miStatusBar = Item("状态栏(&B)", (s, e) => { cfg.ShowStatusBar = !cfg.ShowStatusBar; status.Visible = cfg.ShowStatusBar; miStatusBar.Checked = cfg.ShowStatusBar; }, Keys.None);
            viewMenu.DropDownItems.Add(miStatusBar);
        }

        private void ApplyConfigToUi()
        {
            status.Visible = cfg.ShowStatusBar;
            if (miStatusBar != null) miStatusBar.Checked = cfg.ShowStatusBar;
            if (miMatchPath != null) miMatchPath.Checked = cfg.MatchPath;
            if (miExplorerTrack != null) miExplorerTrack.Checked = cfg.ExplorerTrack;
            UpdateSortChecks();
            LayoutColumns();
        }

        /// <summary>根据 cfg.ExplorerTrack 启动或停止“资源管理器追踪”服务（勾选后才装钩子、显示浮层按钮）。</summary>
        private void ApplyExplorerTrackState()
        {
            if (miExplorerTrack != null) miExplorerTrack.Checked = cfg.ExplorerTrack;
            try
            {
                if (cfg.ExplorerTrack)
                {
                    if (explorerTracker == null)
                    {
                        ExplorerTrackService svc = new ExplorerTrackService(Handle, GetFocusedSelectionForTracker);
                        svc.Start();
                        explorerTracker = svc;
                        if (stMid != null) stMid.Text = "资源管理器追踪已启用：打开/聚焦系统文件对话框时自动定位（也可在对话框空白处右键手动定位）";
                    }
                }
                else
                {
                    if (explorerTracker != null)
                    {
                        ExplorerTrackService old = explorerTracker;
                        explorerTracker = null;
                        old.Dispose();
                    }
                    if (stMid != null) stMid.Text = "资源管理器追踪已关闭";
                }
            }
            catch (Exception ex)
            {
                DebugDiag.Trace("extrack", "ApplyExplorerTrackState error: " + ex.Message);
                try { if (explorerTracker != null) { ExplorerTrackService old = explorerTracker; explorerTracker = null; old.Dispose(); } } catch { }
            }
        }

        /// <summary>供追踪服务读取当前结果列表中聚焦/选中的目录或文件；无选中项返回 null。</summary>
        internal FocusedSelection GetFocusedSelectionForTracker()
        {
            try
            {
                if (IsDisposed || Disposing) return null;
                FileIndex idx = index;
                int[] v = view;
                if (idx != null && v != null && v.Length > 0)
                {
                    IntPtr lh = lvHandleForTracker;
                    if (lh == IntPtr.Zero && !InvokeRequired && lv != null && lv.IsHandleCreated) lh = lv.Handle;
                    int row = ReadFocusedRowFromHandle(lh);
                    if (row < 0 && !InvokeRequired && lv != null)
                    {
                        try { if (lv.SelectedIndices.Count > 0) row = lv.SelectedIndices[0]; } catch { row = -1; }
                    }
                    if (row >= 0 && row < v.Length)
                    {
                        int node = v[row];
                        if (node >= 0 && node < idx.Count)
                        {
                            string path = idx.GetPath(node);
                            if (!string.IsNullOrEmpty(path))
                            {
                                FocusedSelection sel = new FocusedSelection();
                                sel.Path = path;
                                sel.IsDir = idx.IsDir(node);
                                return sel;
                            }
                        }
                    }
                }
                // 跨线程读取超时/失败时用 UI 线程维护的最近一次选中快照兜底
                FocusedSelection cached = lastTrackedSelection;
                if (cached != null && !string.IsNullOrEmpty(cached.Path)) return cached;
                return null;
            }
            catch { return null; }
        }

        /// <summary>只读取已缓存的 ListView 句柄，不跨线程访问 WinForms 控件属性（模态文件对话框期间也可用）。</summary>
        private static int ReadFocusedRowFromHandle(IntPtr lh)
        {
            if (lh == IntPtr.Zero) return -1;
            try
            {
                const int LVM_GETNEXTITEM = 0x1000 + 12;
                const int LVNI_FOCUSED = 0x1, LVNI_SELECTED = 0x2;
                IntPtr result;
                if (SendMessageTimeout(lh, LVM_GETNEXTITEM, new IntPtr(-1), new IntPtr(LVNI_FOCUSED | LVNI_SELECTED),
                        0x0002 /*SMTO_ABORTIFHUNG*/, 250, out result) != IntPtr.Zero)
                {
                    int row = (int)result.ToInt64();
                    if (row >= 0) return row;
                }
                if (SendMessageTimeout(lh, LVM_GETNEXTITEM, new IntPtr(-1), new IntPtr(LVNI_FOCUSED),
                        0x0002, 250, out result) != IntPtr.Zero)
                {
                    int row = (int)result.ToInt64();
                    if (row >= 0) return row;
                }
                if (SendMessageTimeout(lh, LVM_GETNEXTITEM, new IntPtr(-1), new IntPtr(LVNI_SELECTED),
                        0x0002, 250, out result) != IntPtr.Zero)
                {
                    int row = (int)result.ToInt64();
                    if (row >= 0) return row;
                }
            }
            catch { }
            return -1;
        }

        /// <summary>UI 线程更新最近一次列表聚焦/选中项，供追踪服务在模态对话框期间兜底读取。</summary>
        private void RefreshTrackerSelectionCache()
        {
            try
            {
                if (InvokeRequired) return;
                if (lv == null || !lv.IsHandleCreated) { lastTrackedSelection = null; return; }
                lvHandleForTracker = lv.Handle;
                FileIndex idx = index;
                int[] v = view;
                if (idx == null || v == null || v.Length == 0) { lastTrackedSelection = null; return; }
                int row = ReadFocusedRowFromHandle(lv.Handle);
                if (row < 0)
                {
                    try { if (lv.SelectedIndices.Count > 0) row = lv.SelectedIndices[0]; } catch { row = -1; }
                }
                if (row < 0 || row >= v.Length) { lastTrackedSelection = null; return; }
                int node = v[row];
                if (node < 0 || node >= idx.Count) { lastTrackedSelection = null; return; }
                string path = idx.GetPath(node);
                if (string.IsNullOrEmpty(path)) { lastTrackedSelection = null; return; }
                FocusedSelection sel = new FocusedSelection();
                sel.Path = path;
                sel.IsDir = idx.IsDir(node);
                lastTrackedSelection = sel;
            }
            catch { lastTrackedSelection = null; }
        }

        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam,
            uint flags, uint timeout, out IntPtr result);

        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

        private void UpdateSortChecks()
        {
            for (int k = 0; k < miSortCols.Count; k++)
            {
                if (k < visibleCols.Count) miSortCols[k].Checked = (visibleCols[k] == sortCol);
            }
            for (int i = 0; i < lv.Columns.Count && i < visibleCols.Count; i++)
            {
                string baseName = Cols[visibleCols[i]].Title;
                lv.Columns[i].Text = (visibleCols[i] == sortCol) ? baseName + (sortDesc ? " ▼" : " ▲") : baseName;
            }
        }

        /// <summary>把当前列宽写回配置（按列 ID 保存）。</summary>
        private void CaptureWidths()
        {
            if (cfg.Widths == null || cfg.Widths.Length < Cols.Length) cfg.Widths = new int[Cols.Length];
            for (int i = 0; i < lv.Columns.Count && i < visibleCols.Count; i++)
            {
                int w = lv.Columns[i].Width;
                int id = visibleCols[i];
                if (w >= Dpi.Scale(20) && id >= 0 && id < cfg.Widths.Length) cfg.Widths[id] = Dpi.Unscale(w);
            }
        }

        /// <summary>按 visibleCols 重建 ListView 列。</summary>
        private void RebuildColumns()
        {
            lv.BeginUpdate();
            try
            {
                lv.Columns.Clear();
                foreach (int id in visibleCols)
                {
                    ColDef d = Cols[id];
                    int w = Dpi.Scale(cfg.Widths[id]);
                    if (w < Dpi.Scale(20)) w = Dpi.Scale(Config.DefaultWidths[id]);
                    lv.Columns.Add(d.Title, w, d.Align);
                }
            }
            finally { lv.EndUpdate(); }
            RebuildViewMenu();
            UpdateSortChecks();
            if (lv.IsHandleCreated)
            {
                ReapplyHeaderTheme();
                // 列变了：让原生 ListView 重新向 RetrieveVirtualItem 取所有可见行
                try
                {
                    if (view != null && view.Length > 0)
                    {
                        lv.VirtualListSize = view.Length;
                        Native.RedrawItems(lv.Handle, 0, view.Length - 1);
                    }
                }
                catch { }
                lv.Invalidate();
            }
        }

        private int lastLayoutWidth = -1;

        /// <summary>窗口宽度变化时，让“路径”列（没有则“名称”）吃掉剩余宽度。</summary>
        private void LayoutColumns()
        {
            if (lv == null || lv.Columns.Count == 0) return;
            int stretch = visibleCols.IndexOf(1);
            if (stretch < 0) stretch = visibleCols.IndexOf(0);
            if (stretch < 0) return;
            int total = lv.ClientSize.Width;
            lastLayoutWidth = total;
            int other = 0;
            for (int i = 0; i < lv.Columns.Count; i++)
                if (i != stretch) other += lv.Columns[i].Width;
            int w = total - other - Dpi.Scale(2);
            if (w < Dpi.Scale(100)) w = Dpi.Scale(100);
            if (lv.Columns[stretch].Width != w) lv.Columns[stretch].Width = w;
        }

        /// <summary>自适应栏目大小：按列头 + 抽样内容测宽。</summary>
        private void AutoFitColumns()
        {
            try { AutoFitColumnsCore(); }
            catch { /* 自适应列宽失败绝不能导致整个界面崩溃 */ }
        }

        private void AutoFitColumnsCore()
        {
            int[] v = view;
            FileIndex idx = index;
            if (v == null || idx == null || v.Length == 0 || lv.Columns.Count == 0 || !lv.IsHandleCreated) return;
            int n = v.Length;
            int count = idx.Count;
            int sampleCount = Math.Min(90, n);
            int step = Math.Max(1, n / Math.Max(1, sampleCount));
            List<int> sample = new List<int>(sampleCount + 48);
            for (int i = 0; i < n && sample.Count < sampleCount; i += step)
            {
                int node = v[i];
                if (node >= 0 && node < count) sample.Add(node);
            }
            int top = 0;
            try { top = (int)Native.SendMessage(lv.Handle, Native.LVM_GETTOPINDEX, IntPtr.Zero, IntPtr.Zero); } catch { top = 0; }
            // 虚拟列表（LVS_OWNERDATA）在尚未完成布局/正在刷新时可能返回 -1，直接用来索引 view 会越界
            if (top < 0 || top >= n) top = 0;
            for (int i = top; i < n && i < top + 24; i++)
            {
                int node = v[i];
                if (node >= 0 && node < count) sample.Add(node);
            }

            lv.BeginUpdate();
            try
            {
                using (Graphics g = lv.CreateGraphics())
                {
                    for (int c = 0; c < lv.Columns.Count && c < visibleCols.Count; c++)
                    {
                        int id = visibleCols[c];
                        if (id < 0 || id >= Cols.Length) continue;
                        ColDef d = Cols[id];
                        int maxW = Dpi.Scale(id == 1 ? 700 : 500);
                        // 列头文字可能带排序箭头 ▲/▼，按带箭头的长度预留宽度
                        int hw = TextRenderer.MeasureText(g, d.Title + " ▼", lv.Font, new Size(4000, 100), TextFormatFlags.NoPadding).Width + Dpi.Scale(22);
                        int w = Math.Max(Dpi.Scale(44), hw);
                        int extra = Dpi.Scale(id == 0 ? 28 : 6);   // 名称列还要算上 16px 图标
                        for (int k = 0; k < sample.Count; k++)
                        {
                            string text = CellText(id, sample[k]);
                            if (string.IsNullOrEmpty(text)) continue;
                            int tw = TextRenderer.MeasureText(g, text, lv.Font, new Size(4000, 100), TextFormatFlags.NoPadding).Width + extra + Dpi.Scale(14);
                            if (tw > w) w = tw;
                            if (w >= maxW) { w = maxW; break; }
                        }
                        if (w < Dpi.Scale(44)) w = Dpi.Scale(44);
                        if (w > maxW) w = maxW;
                        if (lv.Columns[c].Width != w) lv.Columns[c].Width = w;
                    }
                }
                // 必须在同一个 BeginUpdate 内完成“路径/名称”拉伸列宽：
                // 否则各列先按内容变宽时总宽可能瞬间超出窗口，原生 ListView 会先闪出横向滚动条，
                // EndUpdate 后再收回，表现为滚动条无故出现又消失
                LayoutColumns();
            }
            finally { lv.EndUpdate(); }
            CaptureWidths();
            // 改列宽会让原生 ListView（尤其开启 LVS_EX_DOUBLEBUFFER 时）只重画局部，
            // 行内容可能残留为空白直到鼠标扫过才逐行触发重绘；这里统一强制重取可见行并整窗重画，
            // 再延迟兜底重绘一次（列宽变化后原生布局是异步完成的，立刻刷可能被随后的布局覆盖成空白）
            ForceVisibleRedraw();
            SchedulePaintFix();
        }

        private void SchedulePaintFix()
        {
            if (paintFixTimer == null) return;
            try { paintFixTimer.Stop(); paintFixTimer.Start(); } catch { }
        }

        /// <summary>强制 ListView 重新向 RetrieveVirtualItem 取当前可见页的行数据并立即整窗重绘。</summary>
        private void ForceVisibleRedraw(int topOverride = -1)
        {
            if (lv == null || !lv.IsHandleCreated) return;
            try
            {
                int n = view != null ? view.Length : 0;
                if (n > 0)
                {
                    int top = 0;
                    if (topOverride >= 0) top = topOverride;
                    else { try { top = (int)Native.SendMessage(lv.Handle, Native.LVM_GETTOPINDEX, IntPtr.Zero, IntPtr.Zero); } catch { top = 0; } }
                    if (top < 0 || top >= n) top = 0;
                    if (!lv.VirtualMode && lv.Items.Count > 0 && top >= lv.Items.Count)
                    {
                        try { Native.SendMessage(lv.Handle, Native.LVM_ENSUREVISIBLE, IntPtr.Zero, IntPtr.Zero); } catch { }
                        top = 0;
                    }
                    int rows = 0;
                    try { rows = (int)Native.SendMessage(lv.Handle, Native.LVM_GETCOUNTPERPAGE, IntPtr.Zero, IntPtr.Zero); } catch { rows = 0; }
                    // 再用窗口高度估算一遍取较大值：ListView 刚换完数据时 GETCOUNTPERPAGE 可能返回 0/-1
                    int byHeight = 0;
                    try { byHeight = lv.ClientSize.Height / Math.Max(12, lv.Font.Height + 4) + 8; } catch { byHeight = 0; }
                    if (byHeight > rows) rows = byHeight;
                    if (rows < 20) rows = 20;
                    if (rows > 600) rows = 600;
                    int last = Math.Min(n - 1, top + rows);
                    Native.RedrawItems(lv.Handle, top, last);
                }
            }
            catch { }
            // 只失效 ListView 客户区并立即重画：不能调用 Control.Refresh()/Invalidate(true)，那会带
            // RDW_ALLCHILDREN 把自绘列头（SysHeader32 子窗口）也每次都重画一遍，造成列头周期性闪烁/撕裂。
            // 列头只在列宽/列顺序/排序箭头真正变化时才重画。
            try { lv.Invalidate(false); lv.Update(); } catch { }
        }

        private void ToggleColumn(int id)
        {
            if (!lv.IsHandleCreated) return;
            CaptureWidths();
            if (visibleCols.Contains(id))
            {
                if (visibleCols.Count <= 1) return;   // 至少保留一列
                visibleCols.Remove(id);
            }
            else
            {
                visibleCols.Add(id);
                visibleCols.Sort();
            }
            RebuildColumns();
            LayoutColumns();
        }

        private void ShowHeaderMenu()
        {
            CaptureWidths();
            ContextMenuStrip cm = NewContextMenu();
            ToolStripMenuItem fit = new ToolStripMenuItem("自适应栏目大小(&S)");
            fit.Click += (s, e) => AutoFitColumns();
            cm.Items.Add(fit);

            ToolStripMenuItem auto = new ToolStripMenuItem("自动调整列宽(&A)");
            auto.ShortcutKeyDisplayString = "Ctrl+Num +";
            auto.Click += (s, e) => AutoFitColumns();
            cm.Items.Add(auto);
            cm.Items.Add(new ToolStripSeparator());

            foreach (ColDef d in Cols)
            {
                int id = d.Id;
                ToolStripMenuItem mi = new ToolStripMenuItem(d.Title);
                mi.Checked = visibleCols.Contains(id);
                mi.Click += (s, e) => ToggleColumn(id);
                cm.Items.Add(mi);
            }
            if (Theme.Dark) Theme.StyleItems(cm.Items);
            cm.Show(Cursor.Position);
        }

        private ContextMenuStrip NewContextMenu()
        {
            ContextMenuStrip cm = new ContextMenuStrip();
            cm.Font = Font;
            cm.Renderer = ToolStripManager.Renderer;
            cm.BackColor = Theme.MenuBack;
            cm.ForeColor = Theme.PanelText;
            return cm;
        }

        // ---------------- 主题 ----------------

        protected override void WndProc(ref Message m)
        {
            if (ShowWindowMessage != 0 && m.Msg == ShowWindowMessage)
            {
                // 第二个实例启动时通过这条消息让已有实例把窗口（可能藏在托盘里）叫出来
                ShowFromTray();
                return;
            }
            base.WndProc(ref m);
            if (m.Msg == 0x001A && m.LParam != IntPtr.Zero)   // WM_SETTINGCHANGE
            {
                string s = null;
                try { s = Marshal.PtrToStringUni(m.LParam); } catch { }
                if (s != null && s.IndexOf("ImmersiveColorSet", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    // 主题始终跟随系统，系统切换深浅色时立即刷新界面
                    try { BeginInvoke(new Action(ApplyTheme)); } catch { }
                }
            }
        }

        private void ApplyTheme()
        {
            Theme.Dark = Theme.SystemPrefersDark();
            ToolStripRenderer r = Theme.CreateRenderer();
            ToolStripManager.Renderer = r;

            BackColor = Theme.PanelBack;
            ForeColor = Theme.PanelText;
            Theme.StyleMenus(menu, r);
            Theme.StyleMenus(status, r);
            UpdateCategoryChecks();   // StyleMenus 会重置所有菜单项前景色，这里重新标出当前选中的分类
            StyleTrayMenu();

            searchPanel.BackColor = Theme.PanelBack;
            searchBox.BackColor = Theme.InputBack;
            search.BackColor = Theme.InputBack;
            search.ForeColor = Theme.InputText;
            searchBox.Invalidate();

            lv.BackColor = Theme.WindowBack;
            lv.ForeColor = Theme.PanelText;
            lv.OwnerDrawHeader = Theme.Dark;   // 句柄未创建时也先记下，OnHandleCreated 会按其套用自绘列头

            if (IsHandleCreated) NativeTheme.SetTitleBarDark(Handle, Theme.Dark);
            if (lv.IsHandleCreated)
            {
                NativeTheme.SetControlTheme(lv.Handle, Theme.Dark);
                ReapplyHeaderTheme();
                lv.InvalidateScrollBars();
            }
            lv.Invalidate();
        }

        private void ReapplyHeaderTheme()
        {
            try
            {
                lv.OwnerDrawHeader = Theme.Dark;
                lv.RefreshHeaderStyle();
            }
            catch { }
        }

        // ---------------- 索引加载 / 扫描 ----------------

        private void BeginLoadIndex()
        {
            int gen = ++loadGen;
            loadingIndex = true;
            stLeft.Text = "加载数据库…";
            Task.Run(() =>
            {
                FileIndex idx = null;
                Stopwatch loadSw = Stopwatch.StartNew();
                try { idx = IndexIO.Load(Config.IndexPath); }
                catch (Exception ex) { DebugDiag.Report(ex, "IndexIO.Load"); }
                loadSw.Stop();
                DebugDiag.Event("index", "读取索引耗时 " + loadSw.ElapsedMilliseconds + "ms，结果=" + (idx == null ? "null" : idx.Count + " 项"));
                BeginInvoke(new Action(() =>
                {
                    if (gen != loadGen) return;
                    loadingIndex = false;
                    if (idx != null) InstallIndex(idx, true);
                    else { UpdateStatusText(); }
                    if (cfg.ScanOnStart || idx == null) StartScan(false);
                    if (cfg.RefreshMinutes > 0)
                    {
                        refreshTimer.Interval = cfg.RefreshMinutes * 60000;
                        refreshTimer.Start();
                    }
                }));
            });
        }

        private void StartScan(bool full)
        {
            if (scanThread != null && scanThread.IsAlive)
            {
                if (index == null || !firstResultsShown) stMid.Text = "已在扫描中…";
                return;
            }
            if (cfg.Roots.Count == 0) { MessageBox.Show(this, "没有设置索引目录，请先在“工具 → 选项”中添加。", "EveryNothing"); return; }

            FileIndex basis = full ? null : index;
            int myScanGen = ++scanGen;
            bool progressive = index == null;   // 首次无索引扫描：边扫描边把已索引结果刷到界面
            progressiveInstalled = false;
            Interlocked.Exchange(ref pendingProgressive, null);
            Interlocked.Exchange(ref progressiveQueued, 0);
            ScanProgress prog = new ScanProgress();
            progress = prog;
            if (progressive)
            {
                prog.Snapshot = snap => QueueProgressive(myScanGen, snap);
            }
            scanCts = new CancellationTokenSource();
            CancellationToken ct = scanCts.Token;
            // 只有首次启动、界面还没出结果时才显示“更新数据库…”；已有结果后扫描在后台静默进行，不再改写状态栏
            if (index == null || !firstResultsShown)
            {
                try { stMid.Text = "更新数据库…"; } catch { }
            }
            DebugDiag.Event("scan", "启动扫描 full=" + full + "，basis=" + (basis == null ? "null" : basis.Count.ToString()) + "，progressive=" + progressive);
            Thread th = new Thread(() =>
            {
                FileIndex ni = null;
                Stopwatch scanSw = Stopwatch.StartNew();
                try { ni = Scanner.Build(cfg.Roots, basis, prog, ct, cfg.ScanThreads); }
                catch (Exception ex)
                {
                    prog.Error = ex.Message;
                    DebugDiag.Report(ex, "Scanner.Build(full=" + full + ", basis=" + (basis == null ? -1 : basis.Count) + ")");
                }
                scanSw.Stop();
                if (ct.IsCancellationRequested || prog.Error != null)
                {
                    prog.Finished = true;
                    DebugDiag.Event("scan", "扫描结束(失败/取消) 耗时=" + scanSw.ElapsedMilliseconds + "ms，error=" + (prog.Error ?? ""));
                    try
                    {
                        BeginInvoke(new Action(() =>
                        {
                            if (myScanGen != scanGen) return;
                            scanGen++;
                            progressiveInstalled = false;
                            Interlocked.Exchange(ref pendingProgressive, null);
                            stMid.Text = prog.Error != null ? "扫描失败：" + prog.Error : "扫描已取消";
                            UpdateScanStatusLabel();
                        }));
                    }
                    catch { }
                    return;
                }
                lock (indexIoLock)
                {
                    try { IndexIO.Save(Config.IndexPath, ni, null, true); indexDirty = false; }
                    catch (Exception ex) { DebugDiag.Report(ex, "IndexIO.Save(scan, count=" + (ni == null ? -1 : ni.Count) + ")"); }
                }
                DebugDiag.Event("scan", "扫描完成 " + (ni == null ? -1 : ni.Count) + " 项，耗时 " + scanSw.ElapsedMilliseconds + "ms");
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (myScanGen != scanGen) return;
                        scanGen++;   // 作废尚未执行的渐进快照
                        progressiveInstalled = false;
                        Interlocked.Exchange(ref pendingProgressive, null);
                        InstallIndex(ni, false);
                    }));
                }
                catch { }
            });
            th.IsBackground = true;
            th.Priority = ThreadPriority.BelowNormal;
            scanThread = th;
            th.Start();
            UpdateScanStatusLabel();
        }

        private sealed class ProgressiveSnap
        {
            public int Gen;
            public FileIndex Index;
        }

        /// <summary>扫描线程回调：合并到“最新一张待应用快照”，避免 UI 处理慢时堆积。</summary>
        private void QueueProgressive(int gen, FileIndex snap)
        {
            if (snap == null || gen != scanGen) return;
            Interlocked.Exchange(ref pendingProgressive, new ProgressiveSnap { Gen = gen, Index = snap });
            if (Interlocked.Exchange(ref progressiveQueued, 1) == 0)
            {
                try { BeginInvoke(new Action(ApplyPendingProgressive)); }
                catch { Interlocked.Exchange(ref progressiveQueued, 0); }
            }
        }

        private void ApplyPendingProgressive()
        {
            Interlocked.Exchange(ref progressiveQueued, 0);
            ProgressiveSnap ps = Interlocked.Exchange(ref pendingProgressive, null);
            if (ps == null || ps.Gen != scanGen || ps.Index == null) return;
            try { InstallProgressiveIndex(ps.Index); }
            catch (Exception ex) { DebugDiag.Report(ex, "InstallProgressiveIndex"); }
            if (Volatile.Read(ref pendingProgressive) != null && Interlocked.Exchange(ref progressiveQueued, 1) == 0)
            {
                try { BeginInvoke(new Action(ApplyPendingProgressive)); }
                catch { Interlocked.Exchange(ref progressiveQueued, 0); }
            }
        }

        /// <summary>首次扫描中的轻量安装：边扫描边显示已有结果，不落盘、不做全量排序。</summary>
        private void InstallProgressiveIndex(FileIndex ni)
        {
            if (ni == null || ni.Count == 0) return;
            bool first = !progressiveInstalled;
            if (first)
            {
                progressiveInstalled = true;
                cachedNameOrder = null;
                lock (baseCacheLock)
                {
                    cachedBaseOrder = null;
                    cachedBaseOrderDesc = null;
                    cachedBaseFilterKey = null;
                    cachedBaseNodesCount = 0;
                    baseCacheDeadDirty = false;
                }
                lock (categoryBaseLock) { categoryBaseCache.Clear(); }
            }
            else
            {
                // 节点号在扫描中只追加不重排：保留 base 缓存，DoSearch 会增量并入新增节点
                cachedNameOrder = null;
                lock (categoryBaseLock) { categoryBaseCache.Clear(); }
            }
            keepViewOnNextSearch = firstResultsShown && !first;
            index = ni;
            indexDirty = false;
            liveStructuralDirty = false;
            viewIdRow = null;
            lock (livePatchLock) { liveDeadNodes.Clear(); liveAddedNodes.Clear(); liveMetaNodes.Clear(); }
            lastResultOrder = null;
            lastResultQuery = null;
            lastResultIndex = null;
            DoSearch();
            UpdateStatusText();
        }

        /// <summary>启动/重启本机盘实时监听（FileSystemWatcher）；网络盘不监听，仍按定时刷新。</summary>
        private void StartLocalWatcher()
        {
            try
            {
                if (localWatcher != null) { try { localWatcher.Dispose(); } catch { } localWatcher = null; }
                List<string> localRoots = LivePatch.GetLocalRoots(cfg.Roots);
                DebugDiag.Trace("watch", "启动实时监听，roots=" + string.Join(";", localRoots.ToArray()) + "（配置 roots=" + string.Join(";", cfg.Roots.ToArray()) + "）");
                if (localRoots.Count == 0) return;
                LocalWatcher w = new LocalWatcher(localRoots);
                w.BatchReady = OnLocalPathsChanged;
                w.Overflow = OnWatcherOverflow;
                w.Start();
                localWatcher = w;
                DebugDiag.Trace("watch", "实时监听已启动，watcher 数=" + w.WatcherCount);
            }
            catch { }
        }

        /// <summary>监听线程回调：把一批本机变化路径直接补进内存索引（不重扫网络盘）。
        /// 索引还没加载好或常规扫描正在进行时先记下来，等索引装好后补应用，避免漏掉扫描期间的变化。</summary>
        private void OnLocalPathsChanged(string[] paths)
        {
            if (paths == null || paths.Length == 0) return;
            FileIndex idx = index;
            if (idx == null)
            {
                lock (pendingLocalLock) { pendingLocalPaths.AddRange(paths); }
                return;
            }
            Thread st = scanThread;
            if (st != null && st.IsAlive)
            {
                // 扫描期间：先立即补到当前索引让界面马上看到，同时记一份，扫描装上新索引后再补一次防止漏掉
                lock (pendingLocalLock) { pendingLocalPaths.AddRange(paths); }
            }
            ApplyLocalPaths(paths);
        }

        private void ApplyLocalPaths(string[] paths)
        {
            lock (livePatchLock)
            {
                FileIndex idx = index;
                if (idx == null) return;
                bool needFull = false;
                int changed = 0;
                int patchOldCount = idx.Count;
                bool deadChanged = false;
                LivePatch.PatchDetail detail = new LivePatch.PatchDetail();
                try { changed = LivePatch.Apply(idx, paths, out needFull, out patchOldCount, out deadChanged, detail); }
                catch (Exception ex) { changed = 0; DebugDiag.Report(ex, "LivePatch.Apply(paths=" + (paths == null ? 0 : paths.Length) + ")"); }
                if (needFull) OnWatcherOverflow();
                if (changed == 0 && paths != null && paths.Length > 0)
                {
                    // 没产生任何改动：最常见的原因是索引里还没有这个盘/目录的根节点（比如新加了 F:\，
                    // 索引还是旧扫描的结果），这类路径会被静默丢弃。开追踪时把第一条记下来便于定位。
                    for (int i = 0; i < paths.Length; i++)
                    {
                        if (string.IsNullOrEmpty(paths[i])) continue;
                        if (!IndexCoversPath(idx, paths[i]))
                        {
                            DebugDiag.Trace("live", "丢弃路径（索引缺少该根节点）：path=" + paths[i] + "，索引 roots=" + RootsText(idx));
                            break;
                        }
                    }
                }
                if (changed > 0)
                {
                    if (deadChanged)
                    {
                        lock (baseCacheLock) baseCacheDeadDirty = true;
                    }
                    if (deadChanged || idx.Count != patchOldCount) liveStructuralDirty = true;
                    for (int i = 0; i < detail.DeadIds.Count; i++) liveDeadNodes.Add(detail.DeadIds[i]);
                    for (int i = 0; i < detail.AddedIds.Count; i++) liveAddedNodes.Add(detail.AddedIds[i]);
                    for (int i = 0; i < detail.MetaIds.Count; i++) liveMetaNodes.Add(detail.MetaIds[i]);
                    indexDirty = true;
                    unchecked { liveChangeVersion++; }
                    DebugDiag.Trace("live", "应用本机变化 changed=" + changed + "，dead=" + deadChanged + "，count=" + patchOldCount + "→" + idx.Count + "，paths=" + (paths == null ? 0 : paths.Length) + "，first=" + (paths != null && paths.Length > 0 ? paths[0] : ""));
                    try { BeginInvoke(new Action(() => OnLiveIndexPatched(idx))); } catch { }
                }
            }
        }

        /// <summary>索引里是否有覆盖该路径的根节点（如 F:\）。没有的话实时补丁会静默丢弃这条路径。</summary>
        private static bool IndexCoversPath(FileIndex idx, string path)
        {
            if (idx == null || idx.Roots == null || path == null) return false;
            foreach (string r in idx.Roots)
            {
                string s = r ?? "";
                if (s.Length == 0) continue;
                if (!s.EndsWith("\\")) s += "\\";
                if (path.StartsWith(s, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static string RootsText(FileIndex idx)
        {
            if (idx == null || idx.Roots == null) return "(无)";
            return string.Join(";", idx.Roots);
        }

        /// <summary>返回配置里有、但当前索引里没有的根目录（例如刚把 F:\ 加进来、索引还是旧的一次扫描结果）。</summary>
        private static List<string> MissingConfiguredRoots(Config cfg, FileIndex idx)
        {
            List<string> missing = new List<string>();
            if (idx == null) return missing;
            foreach (string r in Scanner.NormalizeRoots(cfg.Roots))
            {
                bool found = false;
                if (idx.Roots != null)
                {
                    string want = r.TrimEnd('\\');
                    foreach (string x in idx.Roots)
                        if (string.Equals((x ?? "").TrimEnd('\\'), want, StringComparison.OrdinalIgnoreCase)) { found = true; break; }
                }
                if (!found) missing.Add(r);
            }
            return missing;
        }

        /// <summary>把扫描/加载期间攒下的本机变化补应用到刚装好的索引上。</summary>
        private void DrainPendingLocalPaths()
        {
            string[] arr = null;
            lock (pendingLocalLock)
            {
                if (pendingLocalPaths.Count == 0) return;
                arr = pendingLocalPaths.ToArray();
                pendingLocalPaths.Clear();
            }
            Task.Run(() => ApplyLocalPaths(arr));
        }

        /// <summary>本程序当前是否正在被使用（前台/有焦点/选项对话框打开）；在使用时不落盘，避免抢磁盘和覆盖。</summary>
        private bool IsAppActive()
        {
            try
            {
                if (!Visible || WindowState == FormWindowState.Minimized) return false;
                if (ContainsFocus) return true;
                if (Native.GetForegroundWindow() == Handle) return true;
                Form af = Form.ActiveForm;
                if (af != null && (af == this || af.Owner == this)) return true;
                foreach (Form f in Application.OpenForms)
                    if (f != this && f.Visible && f.Owner == this) return true;
            }
            catch { }
            return false;
        }

        /// <summary>空闲时把实时补丁后的内存索引写回磁盘（带墓碑掩码），正在使用或正在扫描时不写。</summary>
        private void TryPersistLiveIndex()
        {
            if (!indexDirty || persistSaving) return;
            Thread st = scanThread;
            if (st != null && st.IsAlive) return;
            if (progress != null && !progress.Finished) return;
            if (IsAppActive()) return;
            FileIndex idx = index;
            if (idx == null) return;
            persistSaving = true;
            Task.Run(() =>
            {
                try
                {
                    lock (indexIoLock)
                    {
                        Thread st2 = scanThread;
                        if (st2 != null && st2.IsAlive) return;
                        if (progress != null && !progress.Finished) return;
                        lock (livePatchLock)
                        {
                            if (!ReferenceEquals(idx, index)) return;
                            int ver = liveChangeVersion;
                            idx.ScannedAt = DateTime.Now.Ticks;
                            int[] orderHint = cachedNameOrder;
                            if (orderHint != null && orderHint.Length != idx.Count) orderHint = null;
                            try
                            {
                                IndexIO.Save(Config.IndexPath, idx, orderHint);
                                if (ver == liveChangeVersion) indexDirty = false;
                            }
                            catch (Exception ex) { DebugDiag.Report(ex, "IndexIO.Save(persistLive, count=" + idx.Count + ")"); }
                        }
                    }
                }
                finally { persistSaving = false; }
            });
        }

        private void OnWatcherOverflow()
        {
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (scanThread == null || !scanThread.IsAlive) StartScan(false);
                }));
            }
            catch { }
        }

        /// <summary>UI 线程：实时补丁改完内存索引后，重建过滤/分类缓存并刷新当前结果。
        /// 注意不要走 InstallIndex 的全量后台排序：小批量实时变化很频繁，反复全量排序会占满线程池，
        /// 导致当前搜索迟迟不出结果。这里只清派生缓存后立即按当前查询重搜一次（匹配结果本身仍会按当前列排序）。</summary>
        private void OnLiveIndexPatched(FileIndex idx)
        {
            if (!ReferenceEquals(idx, index)) return;
            if (liveRefreshQueued) return;
            liveRefreshQueued = true;
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 120;
            t.Tick += (s, e) =>
            {
                try { t.Stop(); t.Dispose(); } catch { }
                liveRefreshQueued = false;
                if (!ReferenceEquals(idx, index)) return;
                try
                {
                    bool structural = liveStructuralDirty;
                    liveStructuralDirty = false;
                    HashSet<int> deadSnap = null, addedSnap = null, metaSnap = null;
                    lock (livePatchLock)
                    {
                        if (liveDeadNodes.Count > 0) deadSnap = new HashSet<int>(liveDeadNodes);
                        if (liveAddedNodes.Count > 0) addedSnap = new HashSet<int>(liveAddedNodes);
                        if (liveMetaNodes.Count > 0) metaSnap = new HashSet<int>(liveMetaNodes);
                        liveDeadNodes.Clear();
                        liveAddedNodes.Clear();
                        liveMetaNodes.Clear();
                    }
                    // 有节点增删时分类缓存失效；仅修改大小/时间等元数据时保留，
                    // 这样清空搜索框仍直接命中已排序的 base 缓存，不必每次实时补丁都重扫 500 万条。
                    // cachedNameOrder 保留为前缀顺序，尾部实时新增节点由搜索结果合并逻辑增量补上。
                    if (structural) lock (categoryBaseLock) { categoryBaseCache.Clear(); }
                    SyncBaseCache(idx);
                    string when = idx.ScannedAt > 0 ? new DateTime(idx.ScannedAt).ToString("MM-dd HH:mm") : "?";
                    string mid = "索引已更新：" + idx.Count.ToString("N0") + " 项  " + when;
                    if (stMid.Text != mid) stMid.Text = mid;
                    // 判断这次补丁是否需要重建当前列表：
                    //  - 元数据变化（大小/时间/属性）且按名称排序：匹配结果和顺序都不变，只刷新受影响的行；
                    //  - 节点增删但新增/删除的节点都不在当前结果里：当前结果和顺序也不变，不重建列表、不整窗刷新
                    //    （以前只要有一批本机文件增删就无条件 DoSearch + Clear/逐条重灌 + 多次整窗 Refresh，
                    //      表现为列头隔一会儿闪一下、滚动条跟着跳动）。
                    //  - 按其他列排序（大小/时间等）时排序键可能依赖元数据/新节点，保守走重搜。
                    bool needSearch;
                    if (sortCol != 0) needSearch = true;
                    else if (!structural) needSearch = false;
                    else needSearch = LivePatchAffectsCurrentResults(idx, deadSnap, addedSnap);
                    if (!needSearch)
                    {
                        ApplyLiveMetadataToRows(metaSnap);
                        if (structural)
                            DebugDiag.Trace("live", "实时补丁未影响当前结果（added=" + (addedSnap == null ? 0 : addedSnap.Count)
                                + "，dead=" + (deadSnap == null ? 0 : deadSnap.Count) + "），跳过列表重建");
                        return;
                    }
                    lastResultOrder = null;
                    lastResultQuery = null;
                    lastResultIndex = null;
                    keepViewOnNextSearch = true;
                    DoSearch(true);
                }
                catch (Exception ex) { DebugDiag.Report(ex, "OnLiveIndexPatched.Refresh"); }
            };
            t.Start();
        }

        private bool liveRefreshQueued;

        /// <summary>UI 线程：判断这批实时补丁（新增/删除节点）是否会改变当前显示的结果集。
        /// 只有在当前结果就是当前查询、当前索引、按名称升序的完整结果时才做精确判断，其余情况保守返回 true（重搜）。</summary>
        private bool LivePatchAffectsCurrentResults(FileIndex idx, HashSet<int> deadSnap, HashSet<int> addedSnap)
        {
            if (lastResultOrder == null || lastResultQuery == null || lastResultIndex == null) return true;
            if (!ReferenceEquals(lastResultIndex, idx) || !ReferenceEquals(viewSourceIndex, idx)) return true;
            if (!ReferenceEquals(view, lastResultOrder)) return true;
            if (sortCol != 0 || lastResultSortCol != 0) return true;
            CompiledQuery q = lastResultQuery;
            if (addedSnap != null && addedSnap.Count > 0)
            {
                foreach (int id in addedSnap)
                {
                    if ((uint)id >= (uint)idx.Count) continue;
                    try { if (q.Match(idx, id)) return true; } catch { return true; }
                }
            }
            if (deadSnap != null && deadSnap.Count > 0)
            {
                Dictionary<int, int> map = viewIdRow;
                if (map == null) return true;   // 大结果集没有行号映射，保守处理
                foreach (int id in deadSnap)
                    if (map.ContainsKey(id)) return true;
            }
            return false;
        }

        /// <summary>UI 线程：把实时补丁修改了元数据（大小/时间/属性）的行就地刷新，不重建列表、不刷新列头。
        /// 元数据变化全部不在当前结果里时什么都不做。</summary>
        private void ApplyLiveMetadataToRows(HashSet<int> meta)
        {
            if (lv == null || !lv.IsHandleCreated) return;
            if (meta == null || meta.Count == 0) return;
            try
            {
                Dictionary<int, int> map = viewIdRow;
                if (map == null || view == null || !ReferenceEquals(viewSourceIndex, index)) return;
                if (lv.VirtualMode)
                {
                    // 虚拟模式（大结果集）没有预先建好的行对象：只对可见页重取行数据并重画客户区（不含列头）
                    ForceVisibleRedraw(-1);
                    SchedulePaintFix();
                    return;
                }
                List<int> rows = new List<int>();
                foreach (int id in meta)
                {
                    int r;
                    if (map.TryGetValue(id, out r)) rows.Add(r);
                }
                if (rows.Count == 0) return;
                rows.Sort();
                int cols = lv.Columns.Count;
                int cnt = lv.Items.Count;
                for (int k = 0; k < rows.Count; k++)
                {
                    int row = rows[k];
                    if (row < 0 || row >= cnt) continue;
                    try
                    {
                        ListViewItem old = lv.Items[row];
                        ListViewItem fresh = BuildItem(row, cols);
                        if (old == null || fresh == null) continue;
                        if (old.Text != fresh.Text) old.Text = fresh.Text;
                        try { if (old.ImageIndex != fresh.ImageIndex) old.ImageIndex = fresh.ImageIndex; } catch { }
                        int sub = Math.Min(old.SubItems.Count, fresh.SubItems.Count);
                        for (int c = 1; c < sub; c++)
                        {
                            if (old.SubItems[c].Text != fresh.SubItems[c].Text) old.SubItems[c].Text = fresh.SubItems[c].Text;
                        }
                    }
                    catch { }
                }
            }
            catch (Exception ex) { DebugDiag.Report(ex, "ApplyLiveMetadataToRows"); }
        }

        /// <summary>把实时补丁造成的节点增删增量合并进“空搜索框”升序缓存，避免清空搜索框时重扫几百万条。
        /// 只在 UI 线程调用。</summary>
        private void SyncBaseCache(FileIndex idx)
        {
            if (idx == null) return;
            lock (baseCacheLock)
            {
            int[] old = cachedBaseOrder;
            if (old == null)
            {
                cachedBaseNodesCount = 0;
                baseCacheDeadDirty = false;
                return;
            }
            CompiledQuery bq = CompiledQuery.Parse("", cfg.MatchPath, cfg.Filter);
            if (cachedBaseFilterKey != bq.FilterKey)
            {
                cachedBaseOrder = null;
                cachedBaseOrderDesc = null;
                cachedBaseFilterKey = null;
                cachedBaseNodesCount = 0;
                baseCacheDeadDirty = false;
                return;
            }
            bool deadDirty = baseCacheDeadDirty;
            int from = cachedBaseNodesCount;
            if (from < 0 || from > idx.Count)
            {
                cachedBaseOrder = null;
                cachedBaseOrderDesc = null;
                cachedBaseNodesCount = 0;
                baseCacheDeadDirty = false;
                return;
            }
            bool added = from < idx.Count;
            if (!added && !deadDirty) return;

            int[] filtered = old;
            if (deadDirty)
            {
                int live = 0;
                int total = old.Length;
                for (int i = 0; i < total; i++)
                {
                    int node = old[i];
                    if ((uint)node < (uint)idx.Count && !idx.IsDead(node)) live++;
                }
                if (live != total)
                {
                    int[] f = new int[live];
                    int p = 0;
                    for (int i = 0; i < total; i++)
                    {
                        int node = old[i];
                        if ((uint)node < (uint)idx.Count && !idx.IsDead(node)) f[p++] = node;
                    }
                    filtered = f;
                }
            }

            List<int> add = new List<int>();
            if (added)
            {
                string[] pats = bq.FilterPatterns;
                int now = idx.Count;
                for (int id = from; id < now; id++)
                {
                    if (idx.IsDead(id)) continue;
                    string nm = idx.Name[id];
                    if (nm == null) continue;
                    bool excluded = false;
                    for (int k = 0; k < pats.Length; k++)
                        if (CompiledQuery.WildcardMatch(nm, pats[k])) { excluded = true; break; }
                    if (!excluded) add.Add(id);
                }
                if (add.Count > 1)
                {
                    add.Sort((a, b) =>
                    {
                        int c = SearchEngine.CompareName(idx.Name[a], idx.Name[b]);
                        return c != 0 ? c : a.CompareTo(b);
                    });
                }
            }

            int[] merged;
            if (add.Count == 0)
            {
                merged = filtered;
            }
            else
            {
                merged = new int[filtered.Length + add.Count];
                int src = 0, dst = 0;
                for (int k = 0; k < add.Count; k++)
                {
                    int id = add[k];
                    string nm = idx.Name[id];
                    int lo = src, hi = filtered.Length;
                    while (lo < hi)
                    {
                        int mid = lo + ((hi - lo) >> 1);
                        int c = SearchEngine.CompareName(idx.Name[filtered[mid]], nm);
                        if (c <= 0) lo = mid + 1; else hi = mid;
                    }
                    int cnt = lo - src;
                    if (cnt > 0) { Array.Copy(filtered, src, merged, dst, cnt); dst += cnt; src = lo; }
                    merged[dst++] = id;
                }
                if (src < filtered.Length) Array.Copy(filtered, src, merged, dst, filtered.Length - src);
            }

            cachedBaseOrder = merged;
            cachedBaseOrderDesc = null;   // 降序缓存按需从升序结果反转，几毫秒即可
            cachedBaseFilterKey = bq.FilterKey;
            cachedBaseNodesCount = idx.Count;
            baseCacheDeadDirty = false;
            }
        }

        private void InstallIndex(FileIndex ni, bool fromDisk)
        {
            // 已经显示过结果后，任何索引重装（实时补丁 / 定时刷新扫描）都保留当前滚动位置，不跳回顶部
            if (firstResultsShown) keepViewOnNextSearch = true;
            index = ni;
            int recycleMarked = 0;
            // 旧索引里可能已经收录了网络盘 #recycle / 本地 $RECYCLE.BIN 中的已删文件副本：
            // 启动加载/扫描安装时统一标成墓碑，避免删除后的文件仍能被搜到
            try { if ((recycleMarked = ni.MarkRecycleDead()) > 0) indexDirty = true; } catch (Exception ex) { DebugDiag.Report(ex, "FileIndex.MarkRecycleDead"); }
            // 索引文件里带有上次保存的名称升序顺序：直接拿来做首屏搜索，启动时无需再等排序
            cachedNameOrder = (ni.SavedOrder != null && ni.SavedOrder.Length == ni.Count) ? ni.SavedOrder : null;
            ni.SavedOrder = null;
            lock (baseCacheLock)
            {
                cachedBaseOrder = null;
                cachedBaseOrderDesc = null;
                cachedBaseFilterKey = null;
                cachedBaseNodesCount = 0;
                baseCacheDeadDirty = false;
            }
            liveStructuralDirty = false;
            viewIdRow = null;
            lock (livePatchLock) { liveDeadNodes.Clear(); liveAddedNodes.Clear(); liveMetaNodes.Clear(); }
            lock (categoryBaseLock) { categoryBaseCache.Clear(); }
            lastResultOrder = null;
            lastResultQuery = null;
            lastResultIndex = null;
            FileIndex snapshot = ni;
            string curFilter = cfg.Filter;
            bool curMatchPath = cfg.MatchPath;
            string[] curCats = cfg.CategoryNames;
            int snapCount = snapshot.Count;
            byte[] deadRefAtStart = snapshot.Dead;
            int[] preNameOrder = cachedNameOrder;
            Task.Run(() =>
            {
                // 只有索引对象被整体替换才作废预计算；实时补丁在同一对象尾部追加/标墓碑时，
                // 已有预计算前缀仍然有效（追加节点由 SyncBaseCache 增量并入），不能因为一次本机改动就放弃排序和掩码。
                Func<bool> stale = () => !ReferenceEquals(index, snapshot);
                // 1) 全量按名称升序排好：默认视图下的搜索直接在这个顺序上筛，结果天然有序、不用每键重排
                int[] arr;
                if (preNameOrder != null && preNameOrder.Length == snapCount)
                {
                    arr = preNameOrder;
                }
                else
                {
                    arr = SearchEngine.Identity(snapCount);
                    SearchEngine.Sort(arr, SearchEngine.MakeComparator(snapshot, 0, false));
                }
                if (stale()) return;
                // 2) 预先算好过滤规则的排除掩码（5.8M 条一次约 160ms），避免第一次按键时才去算
                CompiledQuery bq = null;
                try
                {
                    bq = CompiledQuery.Parse("", curMatchPath, curFilter);
                    SearchEngine.EnsureFilterMask(snapshot, bq);
                }
                catch (Exception ex) { DebugDiag.Report(ex, "InstallIndex.PrepareFilterMask(count=" + snapCount + ")"); }
                if (stale()) return;
                cachedNameOrder = arr;
                // 3) 空搜索框（仅应用过滤规则）的结果也预先筛好，清空搜索框时零延迟
                try
                {
                    if (bq == null) return;
                    int[] baseArr = SearchEngine.SearchOrdered(snapshot, bq, arr, CancellationToken.None);
                    bool nodesChanged = snapshot.Count != snapCount;
                    bool deadChanged = !ReferenceEquals(deadRefAtStart, snapshot.Dead);
                    if (!stale() && cfg.Filter == curFilter)
                    {
                        lock (baseCacheLock)
                        {
                            cachedBaseFilterKey = bq.FilterKey;
                            cachedBaseOrderDesc = deadChanged || nodesChanged ? null : ReverseOrder(baseArr);
                            cachedBaseOrder = baseArr;
                            cachedBaseNodesCount = snapCount;
                            if (deadChanged) baseCacheDeadDirty = true;
                        }
                    }
                    // 4) 各分类下的“空搜索框”结果也提前算好缓存：选中分类后清空搜索框可立即显示，不再等“搜索中…”
                    foreach (string cname in curCats)
                    {
                        if (stale() || cfg.Filter != curFilter || snapshot.Count != snapCount || !ReferenceEquals(deadRefAtStart, snapshot.Dead)) break;
                        CompiledQuery.CategoryFilter cf = cfg.BuildCategoryFilter(cname);
                        if (cf == null) continue;
                        CompiledQuery cq = CompiledQuery.Parse("", curMatchPath, curFilter, cf);
                        if (!cq.IsBaseQuery || cq.CategoryKey.Length == 0) continue;
                        int[] cbase = SearchEngine.SearchOrdered(snapshot, cq, arr, CancellationToken.None);
                        int[] cbaseDesc = ReverseOrder(cbase);
                        if (stale() || cfg.Filter != curFilter || snapshot.Count != snapCount || !ReferenceEquals(deadRefAtStart, snapshot.Dead)) break;
                        string ckey = cq.FilterKey + "\u0004" + cq.CategoryKey;
                        lock (categoryBaseLock)
                        {
                            categoryBaseCache[ckey + "\u0005A"] = cbase;
                            categoryBaseCache[ckey + "\u0005D"] = cbaseDesc;
                        }
                    }
                }
                catch (Exception ex) { DebugDiag.Report(ex, "InstallIndex.PrepareBaseOrder(count=" + snapCount + ")"); }
            });

            DoSearch();
            string when = ni.ScannedAt > 0 ? new DateTime(ni.ScannedAt).ToString("MM-dd HH:mm") : "?";
            stMid.Text = (fromDisk ? "索引：" : "索引已更新：") + ni.Count.ToString("N0") + " 项  " + when;
            DebugDiag.Trace("index", "安装索引 count=" + ni.Count + "，fromDisk=" + fromDisk + "，scannedAt=" + when
                + "，recycleMarkedDead=" + recycleMarked + "，索引 roots=" + RootsText(ni));
            DrainPendingLocalPaths();
            // 配置里的根目录必须都在索引里，否则该盘（如新加的 F:\）的实时增删补丁会被静默丢弃：
            // 删除后仍能搜到、新建的文件搜不到，都是这个原因。缺根时补一次扫描把根建出来。
            try
            {
                List<string> missing = MissingConfiguredRoots(cfg, ni);
                if (missing.Count > 0)
                {
                    DebugDiag.Trace("index", "索引缺少配置的根目录：" + string.Join(";", missing.ToArray()) + " → 触发补扫");
                    if (!rootsRebuildRequested)
                    {
                        rootsRebuildRequested = true;
                        BeginInvoke(new Action(() =>
                        {
                            rootsRebuildRequested = false;
                            if (scanThread == null || !scanThread.IsAlive) StartScan(false);
                        }));
                    }
                }
                else rootsRebuildRequested = false;
            }
            catch { }
        }

        // ---------------- 搜索与显示 ----------------

        private void DoSearch(bool liveRefresh = false)
        {
            if (index == null) { view = new int[0]; lv.VirtualListSize = 0; searchInFlight = false; return; }
            // 实时补丁触发的刷新：如果后台已有搜索在跑，不取消它，等它应用完再合并刷新一次，
            // 避免本机文件频繁变动时搜索被反复取消、清空搜索框一直出不来结果。
            if (liveRefresh && searchInFlight) { liveRefreshPending = true; return; }
            bool keepScroll = keepViewOnNextSearch;
            keepViewOnNextSearch = false;
            liveRefreshPending = false;
            int gen = ++searchGen;
            if (searchCts != null) { try { searchCts.Cancel(); } catch { } }
            searchCts = new CancellationTokenSource();
            CancellationToken ct = searchCts.Token;
            searchInFlight = false;

            string txt = search.Text;
            lastQuery = txt;
            DebugDiag.Event("search", "开始 text=\"" + ClipForLog(txt, 120) + "\" category=" + (activeCategory ?? "") + " sort=" + sortCol + (sortDesc ? " desc" : " asc") + " index=" + (index == null ? -1 : index.Count));
            FileIndex idx = index;
            CompiledQuery q = CompiledQuery.Parse(txt, cfg.MatchPath, cfg.Filter, cfg.BuildCategoryFilter(activeCategory));
            int sc = sortCol;
            bool sd = sortDesc;
            int[] nameOrder = cachedNameOrder;
            int[] baseOrder;
            string baseKey;
            lock (baseCacheLock)
            {
                baseOrder = cachedBaseOrder;
                baseKey = cachedBaseFilterKey;
            }
            int[] prevOrder = lastResultOrder;
            CompiledQuery prevQuery = lastResultQuery;
            FileIndex prevIndex = lastResultIndex;
            int prevSc = lastResultSortCol;
            bool prevSd = lastResultSortDesc;

            // 清空搜索框（含选中分类、名称升序/降序的情况）：结果已在后台预筛/增量维护的缓存里 →
            // 直接同步应用，不经过后台任务，不会显示“搜索中…”，也不会停顿
            if (q.IsBaseQuery && sc == 0)
            {
                SyncBaseCache(idx);
                int[] cached = null;
                lock (baseCacheLock)
                {
                    baseOrder = cachedBaseOrder;
                    baseKey = cachedBaseFilterKey;
                    if (q.CategoryKey.Length == 0)
                    {
                        if (baseOrder != null && baseKey == q.FilterKey)
                        {
                            if (!sd) cached = baseOrder;
                            else
                            {
                                cached = cachedBaseOrderDesc;
                                if (cached == null)
                                {
                                    cached = ReverseOrder(baseOrder);
                                    cachedBaseOrderDesc = cached;
                                }
                            }
                        }
                    }
                }
                if (q.CategoryKey.Length != 0)
                {
                    string ckey = q.FilterKey + "\u0004" + q.CategoryKey + (sd ? "\u0005D" : "\u0005A");
                    lock (categoryBaseLock)
                    {
                        int[] arr;
                        if (categoryBaseCache.TryGetValue(ckey, out arr)) cached = arr;
                    }
                }
                if (cached != null)
                {
                    ApplyResults(cached, 0, q.IsEmpty, idx, q, sc, sd, keepScroll);
                    return;
                }
            }

            int startCount = idx.Count;
            int verStart = liveChangeVersion;
            searchInFlight = true;
            Task.Run(() =>
            {
                Stopwatch sw = Stopwatch.StartNew();
                int[] res;
                bool usedCache = false;
                try
                {
                    if (q.IsFilterOnly && sc == 0 && !sd)
                    {
                        // 预计算可能刚在本线程启动后才发布，重新读一次缓存
                        lock (baseCacheLock)
                        {
                            if (cachedBaseOrder != null && cachedBaseFilterKey == q.FilterKey)
                            {
                                baseOrder = cachedBaseOrder;
                                baseKey = cachedBaseFilterKey;
                            }
                        }
                    }
                    if (q.IsFilterOnly && sc == 0 && !sd && baseOrder != null && baseKey == q.FilterKey)
                    {
                        // 空搜索框 / 纯过滤条件：直接用预筛好的名称升序结果
                        res = baseOrder;
                        usedCache = true;
                    }
                    else if (prevOrder != null && ReferenceEquals(prevIndex, idx) && prevQuery != null
                             && prevSc == sc && prevSd == sd && CompiledQuery.CanNarrow(prevQuery, q))
                    {
                        // 逐字输入（或在词尾追加条件）：新结果一定是上一轮结果的子集，
                        // 只需在上一轮结果里筛一遍，且相对顺序不变 → 不用扫描全库、也不用重新排序
                        res = SearchEngine.SearchOrdered(idx, q, prevOrder, ct);
                    }
                    else if (sc == 0 && !sd && nameOrder != null && nameOrder.Length > 0 && nameOrder.Length <= idx.Count)
                    {
                        // 默认名称升序：在预排好的名称顺序上筛，结果天然有序，省掉每键一次的整表排序
                        res = SearchEngine.SearchOrdered(idx, q, nameOrder, ct);
                        // 名称顺序可能只覆盖实时追加前的前缀：尾部新节点单独筛出并按名称并入
                        if (nameOrder.Length < idx.Count && !ct.IsCancellationRequested)
                        {
                            List<int> extra = new List<int>();
                            for (int id = nameOrder.Length; id < idx.Count; id++)
                                if (q.Match(idx, id)) extra.Add(id);
                            if (extra.Count > 0)
                            {
                                extra.Sort((a, b) =>
                                {
                                    int c = SearchEngine.CompareName(idx.Name[a], idx.Name[b]);
                                    return c != 0 ? c : a.CompareTo(b);
                                });
                                int[] merged = new int[res.Length + extra.Count];
                                int ri = 0, ei = 0, mi = 0;
                                while (ri < res.Length && ei < extra.Count)
                                {
                                    int c = SearchEngine.CompareName(idx.Name[res[ri]], idx.Name[extra[ei]]);
                                    if (c < 0 || (c == 0 && res[ri] <= extra[ei])) merged[mi++] = res[ri++];
                                    else merged[mi++] = extra[ei++];
                                }
                                while (ri < res.Length) merged[mi++] = res[ri++];
                                while (ei < extra.Count) merged[mi++] = extra[ei++];
                                res = merged;
                            }
                        }
                    }
                    else
                    {
                        res = SearchEngine.Search(idx, q, ct);
                        if (ct.IsCancellationRequested) return;
                        if (sc >= 0 && res.Length > 1)
                        {
                            SearchEngine.Sort(res, SearchEngine.MakeComparator(idx, sc, sd));
                        }
                        if (ct.IsCancellationRequested) return;
                    }
                }
                catch (OperationCanceledException) { return; }
                catch (Exception ex)
                {
                    DebugDiag.Report(ex, "SearchTask(text=\"" + ClipForLog(txt, 80) + "\", gen=" + gen + ")");
                    try
                    {
                        BeginInvoke(new Action(() =>
                        {
                            if (gen != searchGen) return;
                            searchInFlight = false;
                            if (liveRefreshPending) { liveRefreshPending = false; keepViewOnNextSearch = true; DoSearch(true); }
                        }));
                    }
                    catch { }
                    return;
                }
                sw.Stop();
                long ms = usedCache ? 0 : sw.ElapsedMilliseconds;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (gen != searchGen) return;
                        searchInFlight = false;
                        // 空搜索框（名称升序）刚算出的完整结果顺手存为 base 缓存，下次清空搜索框直接命中
                        if (res != null && q.IsBaseQuery && q.CategoryKey.Length == 0 && sc == 0 && !sd
                            && ReferenceEquals(idx, index) && idx.Count == startCount && liveChangeVersion == verStart)
                        {
                            lock (baseCacheLock)
                            {
                                cachedBaseOrder = res;
                                cachedBaseOrderDesc = null;
                                cachedBaseFilterKey = q.FilterKey;
                                cachedBaseNodesCount = startCount;
                                baseCacheDeadDirty = false;
                            }
                        }
                        ApplyResults(res, ms, q.IsEmpty, idx, q, sc, sd, keepScroll);
                        if (liveRefreshPending)
                        {
                            liveRefreshPending = false;
                            keepViewOnNextSearch = true;
                            DoSearch(true);
                        }
                    }));
                }
                catch { }
            });
        }

        private void ApplyResults(int[] order, long ms, bool unfiltered)
        {
            ApplyResults(order, ms, unfiltered, index, null, sortCol, sortDesc);
        }

        private void ApplyResults(int[] order, long ms, bool unfiltered, FileIndex sourceIndex,
            CompiledQuery q, int sc, bool sd, bool keepScroll = false)
        {
            if (order == null) order = new int[0];
            Stopwatch applySw = Stopwatch.StartNew();
            DebugDiag.Event("apply", "开始 rows=" + order.Length + "，keepScroll=" + keepScroll + "，text=\"" + ClipForLog(lastQuery ?? "", 80) + "\"");
            // 结果里的节点号属于产生它的那版索引；若索引已换新而结果未作废，直接丢弃，避免用旧节点号访问新索引
            if (sourceIndex != null && !ReferenceEquals(sourceIndex, index)) return;
            // 实时补丁触发刷新时：记住当前顶部那一行对应的文件节点，刷新后仍定位到它，不跳回顶部
            // 同时记住当前选中的文件节点，刷新（索引更新/结果重算）后在新结果里恢复选中状态
            int keepTop = 0;
            int anchorId = -1;
            HashSet<int> selectedNodes = null;
            if (keepScroll && lv != null && lv.IsHandleCreated)
            {
                try
                {
                    int oldN = view != null ? view.Length : 0;
                    keepTop = (int)Native.SendMessage(lv.Handle, Native.LVM_GETTOPINDEX, IntPtr.Zero, IntPtr.Zero);
                    if (keepTop < 0 || keepTop >= oldN) keepTop = 0;
                    if (oldN > 0) anchorId = view[keepTop];
                    ListView.SelectedIndexCollection sel = lv.SelectedIndices;
                    if (sel != null && sel.Count > 0 && view != null)
                    {
                        HashSet<int> ids = new HashSet<int>();
                        for (int si = 0; si < sel.Count; si++)
                        {
                            int idx = sel[si];
                            if (idx >= 0 && idx < view.Length) ids.Add(view[idx]);
                        }
                        if (ids.Count > 0) selectedNodes = ids;
                    }
                }
                catch { keepTop = 0; anchorId = -1; selectedNodes = null; }
                // 节点号只在同一个 FileIndex 实例里有意义：若旧结果来自被替换掉的旧索引
                // （例如启动后的那次扫描完成，InstallIndex 换上了节点号全部重排的新索引），
                // 用旧节点号去新结果里找位置会落到毫不相干的行，表现为“过一会儿列表自己跳到中间”。
                // 这种情况退回按行号 keepTop 定位。
                if (!ReferenceEquals(viewSourceIndex, sourceIndex)) { anchorId = -1; selectedNodes = null; }
            }
            firstResultsShown = true;
            view = order;
            viewSourceIndex = sourceIndex;
            // 维护“节点号 → 行号”映射（结果集不大时），实时补丁据此判断墓碑节点是否在当前结果里、元数据变化的行号
            try
            {
                if (order.Length <= ViewIdRowLimit)
                {
                    Dictionary<int, int> m = new Dictionary<int, int>(order.Length);
                    for (int i = 0; i < order.Length; i++) m[order[i]] = i;
                    viewIdRow = m;
                }
                else viewIdRow = null;
            }
            catch { viewIdRow = null; }
            // 把旧选中节点映射到新结果里的行号（只选中刷新后仍然存在的那些节点）
            List<int> restoreSelection = null;
            if (selectedNodes != null && selectedNodes.Count > 0 && order.Length > 0)
            {
                List<int> rs = new List<int>();
                for (int i = 0; i < order.Length && rs.Count < selectedNodes.Count; i++)
                    if (selectedNodes.Contains(order[i])) rs.Add(i);
                if (rs.Count > 0) restoreSelection = rs;
            }
            lastSearchMs = ms;
            // 记下这一轮完整结果，作为下一次按键增量收窄的基准
            lastResultOrder = order;
            lastResultQuery = q;
            lastResultIndex = sourceIndex;
            lastResultSortCol = sc;
            lastResultSortDesc = sd;
            // 选中分类且搜索框为空的结果缓存起来，下次清空搜索框可直接取用
            if (q != null && q.IsBaseQuery && sc == 0 && q.CategoryKey.Length > 0)
            {
                string ckey = q.FilterKey + "\u0004" + q.CategoryKey + (sd ? "\u0005D" : "\u0005A");
                // 兜底：若这一轮是未命中缓存时现算出来的，补存一份（空搜索框现算的场景极少）
                lock (categoryBaseLock)
                {
                    if (ReferenceEquals(sourceIndex, index))
                        categoryBaseCache[ckey] = order;
                }
            }

            // 最小化 / 窗口客户区为 0 时不要操作原生 ListView：此刻插入/清空行或设置 TopItem
            // 会留下空白列表，甚至触发 ListView.set_TopItem 的 NullReferenceException。
            // 先更新 view 与状态栏，等窗口恢复后在 Resize 里把 view 同步进列表。
            if (WindowState == FormWindowState.Minimized || (lv != null && lv.IsHandleCreated && lv.ClientSize.Height <= 0 && WindowState != FormWindowState.Normal))
            {
                pendingListSync = true;
                UpdateStatusText();
                DebugDiag.Event("apply", "窗口最小化，延后同步列表 rows=" + order.Length + "，耗时=" + applySw.ElapsedMilliseconds + "ms");
                return;
            }

            // 注意：不要先把 VirtualListSize 设成 0 再设回去。
            pendingListSync = false;
            // 原生 ListView 在 LVS_OWNERDATA 下会缓存旧行数据，count 归零再变大时
            // 不会重新请求可见行，导致顶部一片空白直到滚动。这里改为：
            // 直接设新计数 → 清空选择 → 仅对当前可见页 LVM_REDRAWITEMS 强制重取 → 滚回顶部 → 重绘。
            // （以前传 0..N-1 让 ListView 遍历数百万行，每按一键都在 UI 线程白耗几十上百毫秒）
            lv.HoldOverlays = true;   // 换数据期间覆盖层不隐藏，别露出原生滚动条
            lv.BeginUpdate();
            try
            {
                // 切换 VirtualMode / 清空 Items 之前必须先清掉选中项：
                // VirtualMode 切换会让 WinForms 销毁并重建原生 Handle，OnHandleDestroyed 会遍历 SelectedItems；
                // 若此时还残留旧索引（如第 20 项）而列表已清空/变小，会抛 InvalidArgument “index 无效”
                try { if (lv.IsHandleCreated) Native.ClearSelection(lv.Handle); } catch { }
                const int NonVirtualLimit = 3000;
                bool useVirtual = order.Length > NonVirtualLimit;
                if (!useVirtual)
                {
                    // 结果较少时改用普通（非虚拟）模式直接填行：原生虚拟列表在小结果集下偶发空白不重绘
                    if (lv.VirtualMode)
                    {
                        lv.VirtualMode = false;
                        // VirtualMode 切换会重建原生句柄，新句柄不继承旧的 WM_SETREDRAW=0：这里补关一次，
                        // 否则逐条填行的这几十~几百毫秒里原生白底滚动条会直接画到屏幕上闪一下
                        try { Native.SendMessage(lv.Handle, 0x000B, IntPtr.Zero, IntPtr.Zero); } catch { }
                    }
                    lv.Items.Clear();
                    int cols = lv.Columns.Count;
                    for (int i = 0; i < order.Length; i++)
                    {
                        ListViewItem it = BuildItem(i, cols);
                        if (it != null) lv.Items.Add(it);
                    }
                    if (keepScroll)
                    {
                        int newTop = keepTop;
                        if (anchorId >= 0)
                        {
                            int p = Array.IndexOf(order, anchorId);
                            if (p >= 0) newTop = p;
                        }
                        if (newTop >= order.Length) newTop = order.Length - 1;
                        if (newTop < 0) newTop = 0;
                        // lv.Items[i] 在一次快速刷新里可能返回 null（行还没建好/已作废），直接赋给 TopItem 会抛
                        // “未将对象引用设置到对象的实例”，这里判空后再定位
                        if (newTop > 0 && newTop < lv.Items.Count)
                        {
                            // 窗口最小化 / 句柄重建期间 lv.TopItem 内部会抛 NullReferenceException，
                            // 且该异常发生在属性 setter 内部，单纯判断 item != null 挡不住；失败则回退原生消息定位。
                            try
                            {
                                ListViewItem it = lv.Items[newTop];
                                if (it != null) lv.TopItem = it;
                                else Native.SendMessage(lv.Handle, Native.LVM_ENSUREVISIBLE, (IntPtr)newTop, IntPtr.Zero);
                            }
                            catch
                            {
                                try
                                {
                                    if (lv.IsHandleCreated)
                                        Native.SendMessage(lv.Handle, Native.LVM_ENSUREVISIBLE, (IntPtr)newTop, IntPtr.Zero);
                                }
                                catch { }
                            }
                        }
                        else if (lv.Items.Count > 0)
                        {
                            try { lv.EnsureVisible(0); } catch { }
                        }
                    }
                    else if (lv.Items.Count > 0)
                    {
                        lv.EnsureVisible(0);
                    }
                }
                else
                {
                    if (!lv.VirtualMode)
                    {
                        lv.Items.Clear();
                        lv.VirtualMode = true;
                        try { Native.SendMessage(lv.Handle, 0x000B, IntPtr.Zero, IntPtr.Zero); } catch { }   // 同上：重建句柄后先关重绘
                    }
                    lv.VirtualListSize = order.Length;
                    if (keepScroll)
                    {
                        int newTop = keepTop;
                        if (anchorId >= 0)
                        {
                            int p = Array.IndexOf(order, anchorId);
                            if (p >= 0) newTop = p;
                        }
                        if (newTop >= order.Length) newTop = order.Length - 1;
                        if (newTop < 0) newTop = 0;
                        // 虚拟模式下 Items 集合为空，不能访问 lv.Items[newTop]；用 LVM_ENSUREVISIBLE 定位锚点行
                        if (newTop > 0) Native.SendMessage(lv.Handle, Native.LVM_ENSUREVISIBLE, (IntPtr)newTop, IntPtr.Zero);
                        else { try { lv.EnsureVisible(0); } catch { } }
                    }
                    else
                    {
                        try { Native.ClearSelection(lv.Handle); } catch { }
                        try { lv.EnsureVisible(0); } catch { }
                    }
                }
            }
            finally { lv.EndUpdate(); }
            lv.HoldOverlays = false;
            try { lv.InvalidateScrollBars(); } catch { }   // 立刻按新状态摆好自绘滚动条（别等定时器那一拍）
            // 清空选择是为了安全切换 VirtualMode；切换/填充完成后把刷新前选中的文件恢复选中
            if (restoreSelection != null && restoreSelection.Count > 0 && lv.IsHandleCreated)
            {
                try
                {
                    for (int i = 0; i < restoreSelection.Count; i++)
                    {
                        int idx = restoreSelection[i];
                        if (idx >= 0 && idx < order.Length) Native.SelectItem(lv.Handle, idx);
                    }
                }
                catch { }
            }
            // 换完 VirtualListSize 后统一：只对可见页 LVM_REDRAWITEMS 强制重取行数据 + 整窗刷新。
            // 只刷可见页是为了避免对几百万行遍历；但范围必须覆盖整个可见区（含 GETCOUNTPERPAGE 异常时按窗口高度兜底），
            // 否则会出现“结果没立即渲染、鼠标移动才一行行刷出来”的情况。
            // 新查询已经 EnsureVisible(0) 回顶部：直接按顶部第 0 行重绘，
            // 避免在虚拟列表里 LVM_GETTOPINDEX 尚未同步时读到旧滚动位置、漏刷顶部可见页导致一片空白。
            ForceVisibleRedraw(keepScroll ? -1 : 0);
            SchedulePaintFix();
            // 虚拟列表偶发“结果已换但可见行没立即取数据、要动鼠标才刷出来”：
            // 消息队列下一拍再按实际滚动位置兜底重绘一次（只刷可见页，开销很小）
            try
            {
                BeginInvoke(new Action(() =>
                {
                    try { if (view != null && view.Length > 0) ForceVisibleRedraw(-1); } catch { }
                }));
            }
            catch { }

            UpdateStatusText();
            DebugDiag.Event("apply", "完成 rows=" + order.Length + "，耗时=" + applySw.ElapsedMilliseconds + "ms，virtual=" + lv.VirtualMode + "，top=" + SafeTopIndex());
        }

        /// <summary>窗口最小化期间结果被更新时只改了 view；恢复窗口后把当前 view 重新填进列表。</summary>
        private void SyncPendingList()
        {
            if (!pendingListSync) return;
            pendingListSync = false;
            if (lv == null || !lv.IsHandleCreated) return;
            int[] v = view ?? new int[0];
            int cols = lv.Columns.Count;
            if (cols < 1) cols = visibleCols.Count > 0 ? visibleCols.Count : 1;
            lv.HoldOverlays = true;
            lv.BeginUpdate();
            try
            {
                try { Native.ClearSelection(lv.Handle); } catch { }
                const int NonVirtualLimit = 3000;
                bool useVirtual = v.Length > NonVirtualLimit;
                if (!useVirtual)
                {
                    if (lv.VirtualMode)
                    {
                        lv.VirtualMode = false;
                        try { Native.SendMessage(lv.Handle, 0x000B, IntPtr.Zero, IntPtr.Zero); } catch { }
                    }
                    lv.Items.Clear();
                    for (int i = 0; i < v.Length; i++)
                    {
                        ListViewItem it = BuildItem(i, cols);
                        if (it != null) lv.Items.Add(it);
                    }
                    if (lv.Items.Count > 0) { try { lv.EnsureVisible(0); } catch { } }
                }
                else
                {
                    if (!lv.VirtualMode)
                    {
                        lv.Items.Clear();
                        lv.VirtualMode = true;
                        try { Native.SendMessage(lv.Handle, 0x000B, IntPtr.Zero, IntPtr.Zero); } catch { }
                    }
                    lv.VirtualListSize = v.Length;
                    try { lv.EnsureVisible(0); } catch { }
                }
            }
            finally { lv.EndUpdate(); }
            lv.HoldOverlays = false;
            try { lv.InvalidateScrollBars(); } catch { }
            ForceVisibleRedraw(0);
            SchedulePaintFix();
            UpdateStatusText();
        }

        private string SafeTopIndex()
        {
            try
            {
                if (lv == null || !lv.IsHandleCreated) return "?";
                return ((int)Native.SendMessage(lv.Handle, Native.LVM_GETTOPINDEX, IntPtr.Zero, IntPtr.Zero)).ToString();
            }
            catch { return "?"; }
        }

        private void UpdateStatusText()
        {
            UpdateScanStatusLabel();
            if (index == null)
            {
                if (loadingIndex) stLeft.Text = "加载数据库…";
                else if (progress != null && !progress.Finished) stLeft.Text = "更新数据库…";
                else stLeft.Text = "无索引";
                return;
            }
            // 搜索过程中不显示“搜索中…”，始终直接显示当前结果的对象数（新结果一到立即刷新计数）
            // 但首次结果尚未出来前，索引虽已载入、view 还是空的，此时不能显示“0 个对象”，继续显示“加载数据库…”
            if (!firstResultsShown)
            {
                if (stLeft.Text != "加载数据库…") stLeft.Text = "加载数据库…";
            }
            else
            {
                // 状态栏只显示对象数，不显示毫秒耗时（避免每次刷新时文字/宽度变化造成闪烁）
                string left = view.Length.ToString("N0") + " 个对象";
                if (stLeft.Text != left) stLeft.Text = left;
            }

            if (progress != null && !progress.Finished && (progressiveInstalled || index == null || !firstResultsShown))
            {
                stMid.Text = "更新数据库… " + (progress.CurrentDir ?? "") + "   已索引 " + Interlocked.Read(ref progress.Nodes).ToString("N0")
                    + "   目录 " + Interlocked.Read(ref progress.Dirs).ToString("N0");
            }
            int sel = 0;
            try { if (lv.IsHandleCreated && view.Length > 0) sel = Native.GetSelectedCount(lv.Handle); } catch { }
            string right = sel > 1 ? "选中 " + sel.ToString("N0") + " 项" : "";
            if (stRight.Text != right) stRight.Text = right;
        }

        /// <summary>扫描（含后台全量重建）进行中时在状态栏显著提示，结果不完整；结束后自动隐藏。</summary>
        private void UpdateScanStatusLabel()
        {
            try
            {
                if (stScan == null) return;
                bool scanning = (progress != null && !progress.Finished) || (scanThread != null && scanThread.IsAlive);
                if (scanning)
                {
                    const string msg = "正在扫描中，目前结果不完整…";
                    if (stScan.Text != msg) stScan.Text = msg;
                    if (!stScan.Visible) stScan.Visible = true;
                }
                else if (stScan.Visible)
                {
                    stScan.Visible = false;
                    stScan.Text = "";
                }
            }
            catch { }
        }

        private string TypeName(string name, bool isDir)
        {
            if (isDir) return "文件夹";
            name = name ?? "";
            string ext = CompiledQuery.GetExtension(name);
            if (ext == null) ext = "";
            string t;
            if (typeMap.TryGetValue(ext, out t)) return t;
            try { t = Native.GetTypeName(ext); } catch { t = ""; }
            if (string.IsNullOrEmpty(t))
                t = ext.Length > 0 ? ext.ToUpperInvariant() + " 文件" : "文件";
            if (typeMap.Count < 2000) typeMap[ext] = t;
            return t;
        }

        /// <summary>取某列在某行的显示文本。</summary>
        private string CellText(int colId, int n)
        {
            FileIndex idx = index;
            if (idx == null || n < 0 || n >= idx.Count) return "";
            string[] names = idx.Name;
            byte[] flags = idx.Flags;
            long[] sizes = idx.Size, mtimes = idx.MTime, ctimes = idx.CTime, atimes = idx.ATime;
            uint[] attrs = idx.Attr;
            if (names == null || flags == null || sizes == null || mtimes == null || ctimes == null || atimes == null || attrs == null
                || n >= names.Length || n >= flags.Length || n >= sizes.Length || n >= mtimes.Length || n >= ctimes.Length || n >= atimes.Length || n >= attrs.Length)
                return "";
            bool isDir = idx.IsDir(n);
            switch (colId)
            {
                case 0: return idx.Name[n] ?? "";
                case 1: return idx.GetPath(n);
                case 2: return FileIndex.FormatSize(idx.Size[n], isDir);
                case 3: return isDir ? "" : CompiledQuery.GetExtension(idx.Name[n] ?? "");
                case 4: return TypeName(idx.Name[n] ?? "", isDir);
                case 5: return FileIndex.FormatDate(idx.MTime[n]);
                case 6: return FileIndex.FormatDate(idx.CTime[n]);
                case 7: return FileIndex.FormatDate(idx.ATime[n]);
                case 8: return FileIndex.FormatAttributes(idx.Attr[n]);
                case 9: return FileIndex.FormatDate(idx.MTime[n]);   // 最近修改时间（无 USN 日志，按修改时间显示）
                case 10: return "";   // 运行次数（无运行历史）
                case 11: return "";   // 最近打开时间
                case 12: return "";   // 文件列表名
            }
            return "";
        }

        /// <summary>构造一行“全空”的 ListViewItem，子项数严格等于当前 ListView 列数。</summary>
        private ListViewItem MakeEmptyRow()
        {
            int cols = 1;
            try { cols = lv.Columns.Count; } catch { }
            if (cols < 1) cols = 1;
            ListViewItem item = new ListViewItem("");
            for (int c = 1; c < cols; c++) item.SubItems.Add("");
            return item;
        }

        private void OnRetrieveItem(object sender, RetrieveVirtualItemEventArgs e)
        {
            try { OnRetrieveItemCore(e); }
            catch (Exception ex)
            {
                try { DebugDiag.Report(ex, "RetrieveVirtualItem(itemIndex=" + e.ItemIndex + ")"); } catch { }
                try { e.Item = MakeEmptyRow(); } catch { }
            }
        }

        private void OnRetrieveItemCore(RetrieveVirtualItemEventArgs e)
        {
            int cols;
            try { cols = lv.Columns.Count; } catch { cols = visibleCols.Count; }
            if (cols < 1) cols = visibleCols.Count > 0 ? visibleCols.Count : 1;
            ListViewItem item = BuildItem(e.ItemIndex, cols);
            e.Item = item ?? MakeEmptyRow();
        }

        /// <summary>按 view[i] 构造一行 ListViewItem（虚拟模式/小结果集普通模式共用）。</summary>
        private ListViewItem BuildItem(int i, int cols)
        {
            // 原生 ListView（LVS_OWNERDATA）要求返回的 ListViewItem 子项数必须等于列数，
            // 否则抛 “RetrieveVirtualListItem 事件需要每个 ListView 列的列表视图子项”。
            if (cols < 1) cols = 1;
            int[] v = view;
            if (v == null || i < 0 || i >= v.Length || index == null || visibleCols.Count == 0)
                return null;
            int n = v[i];
            if (n < 0 || n >= index.Count) return null;

            int firstId = 0 < visibleCols.Count ? visibleCols[0] : -1;
            string first = firstId >= 0 ? CellText(firstId, n) : "";
            ListViewItem item = new ListViewItem(first ?? "");
            for (int c = 1; c < cols; c++)
            {
                int id = c < visibleCols.Count ? visibleCols[c] : -1;
                string text = id >= 0 ? CellText(id, n) : "";
                item.SubItems.Add(text ?? "");
            }
            bool isDir = index.IsDir(n);
            try
            {
                string nm = index.Name[n];
                string ext = CompiledQuery.GetExtension(nm);
                if (!isDir && string.Equals(ext, "exe", StringComparison.OrdinalIgnoreCase) && exeIcons != null)
                {
                    // .exe：显示程序自己的图标（按 路径 + 修改时间 缓存），不是通用未知文件图标
                    string path = index.GetPath(n);
                    item.ImageIndex = exeIcons.Get(path, index.MTime[n], GetIconIndex(nm, false));
                }
                else item.ImageIndex = GetIconIndex(nm, isDir);
            }
            catch { item.ImageIndex = -1; }
            return item;
        }

        private int GetIconIndex(string name, bool isDir)
        {
            string key = isDir ? "<dir>" : CompiledQuery.GetExtension(name ?? "").ToLowerInvariant();
            int idx;
            if (iconMap.TryGetValue(key, out idx)) return idx;
            if (iconMap.Count > 300) return 0;
            try
            {
                SHFILEINFO sfi = new SHFILEINFO();
                uint attrs = isDir ? Native.FILE_ATTRIBUTE_DIRECTORY : Native.FILE_ATTRIBUTE_NORMAL;
                string path = isDir ? "folder" : "file." + key;
                IntPtr r = Native.SHGetFileInfo(path, attrs, ref sfi, (uint)Marshal.SizeOf(typeof(SHFILEINFO)),
                    Native.SHGFI_ICON | Native.SHGFI_SMALLICON | Native.SHGFI_USEFILEATTRIBUTES);
                if (r == IntPtr.Zero || sfi.hIcon == IntPtr.Zero)
                {
                    iconMap[key] = 0;
                    if (icons.Images.Count == 0) icons.Images.Add(genericIcon.ToBitmap());
                    return 0;
                }
                using (Icon ic = Icon.FromHandle(sfi.hIcon))
                {
                    Bitmap bmp = ic.ToBitmap();
                    icons.Images.Add(bmp);
                    idx = icons.Images.Count - 1;
                }
                DestroyIcon(sfi.hIcon);
                iconMap[key] = idx;
                return idx;
            }
            catch
            {
                if (icons.Images.Count == 0) icons.Images.Add(genericIcon.ToBitmap());
                iconMap[key] = 0;
                return 0;
            }
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr h);

        // ---------------- 交互 ----------------


        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            bool inSearch = search != null && search.Focused;
            // Alt+D：定位到搜索框并全选内容（全局生效，焦点在列表或窗口任意位置都可以）
            if (keyData == (Keys.Alt | Keys.D))
            {
                try { search.Focus(); search.SelectAll(); } catch { }
                return true;
            }
            if (keyData == Keys.Escape)
            {
                if (search.Text.Length > 0) { search.Text = ""; DoSearch(); }
                return true;
            }
            if (keyData == (Keys.Control | Keys.Add) || keyData == (Keys.Control | Keys.Oemplus))
            {
                AutoFitColumns();
                return true;
            }
            if (inSearch)
            {
                // 搜索框是普通文本框：Ctrl+A/C/X/V/Z、右键菜单、输入法全部走原生行为
                if (keyData == (Keys.Control | Keys.A)) { search.SelectAll(); return true; }
                return base.ProcessCmdKey(ref msg, keyData);
            }
            if (keyData == (Keys.Control | Keys.A)) { SelectAll(); return true; }
            if (keyData == (Keys.Control | Keys.C)) { CopySelected(true); return true; }
            if (keyData == (Keys.Control | Keys.Shift | Keys.C)) { CopySelected(false); return true; }
            if (keyData == Keys.F5) { StartScan(true); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void OnSearchKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                debounceTimer.Stop();
                DoSearch();
            }
            else if (e.KeyCode == Keys.Down && view.Length > 0)
            {
                e.SuppressKeyPress = true;
                lv.Focus();
                try { Native.SelectItem(lv.Handle, 0); } catch { }
            }
            else if (e.KeyCode == Keys.Escape)
            {
                search.Text = "";
                DoSearch();
            }
        }

        private void OnColumnClick(object sender, ColumnClickEventArgs e)
        {
            if (e.Column < 0 || e.Column >= visibleCols.Count) return;
            int id = visibleCols[e.Column];
            if (id == sortCol) sortDesc = !sortDesc;
            else { sortCol = id; sortDesc = false; }
            UpdateSortChecks();
            DoSearch();
        }

        private void OnListKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                OpenSelected(e.Control);
            }
            else if (e.KeyCode == Keys.Delete)
            {
                e.SuppressKeyPress = true;
                DeleteSelected();
            }
            else if (e.Control && e.KeyCode == Keys.A)
            {
                e.SuppressKeyPress = true;
                SelectAll();
            }
            else if (e.Control && e.KeyCode == Keys.C)
            {
                e.SuppressKeyPress = true;
                CopySelected(true);
            }
            else if (e.KeyCode == Keys.Back)
            {
                e.SuppressKeyPress = true;
                search.Focus();
            }
        }

        private bool listDragPending;
        private Point listDragStart;
        private int listDragStartRow = -1;

        private void OnListMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                // 虚拟列表在部分系统下不会触发 ListView.ItemDrag，这里自己做拖动阈值检测
                ListViewHitTestInfo dragHit = lv.HitTest(e.Location);
                listDragStart = e.Location;
                listDragStartRow = dragHit.Item != null ? dragHit.Item.Index : -1;
                listDragPending = dragHit.Item != null;
                return;
            }
            listDragPending = false;
            if (e.Button != MouseButtons.Right) return;
            ListViewHitTestInfo hit = lv.HitTest(e.Location);
            if (hit.Item == null) return;
            if (!hit.Item.Selected)
            {
                try
                {
                    Native.ClearSelection(lv.Handle);
                    Native.SelectItem(lv.Handle, hit.Item.Index);
                }
                catch { }
            }
            ShowContextMenu(e.Location);
        }

        private void OnListMouseMove(object sender, MouseEventArgs e)
        {
            if (!listDragPending || e.Button != MouseButtons.Left) return;
            Size dragSize = SystemInformation.DragSize;
            if (Math.Abs(e.X - listDragStart.X) < dragSize.Width
                && Math.Abs(e.Y - listDragStart.Y) < dragSize.Height) return;
            listDragPending = false;
            StartListDrag();
        }

        private void OnListMouseUp(object sender, MouseEventArgs e)
        {
            listDragPending = false;
        }

        /// <summary>把选中的一行或多行结果以标准文件拖放格式（CF_HDROP / FileDrop）拖到其他程序。</summary>
        private void StartListDrag()
        {
            if (view == null || view.Length == 0) return;
            List<int> rows = new List<int>();
            try
            {
                foreach (int i in lv.SelectedIndices)
                    if (i >= 0 && i < view.Length) rows.Add(i);
            }
            catch { }
            if (rows.Count == 0 && listDragStartRow >= 0 && listDragStartRow < view.Length)
                rows.Add(listDragStartRow);
            if (rows.Count == 0) return;
            rows.Sort();
            FileIndex src = viewSourceIndex ?? index;
            if (src == null) return;
            string[] paths = new string[rows.Count];
            int count = 0;
            for (int k = 0; k < rows.Count; k++)
            {
                string p = src.GetPath(view[rows[k]]);
                if (!string.IsNullOrEmpty(p)) paths[count++] = p;
            }
            if (count == 0) return;
            if (count != paths.Length) Array.Resize(ref paths, count);
            try
            {
                DataObject data = new DataObject();
                data.SetData(DataFormats.FileDrop, paths);
                lv.DoDragDrop(data, DragDropEffects.Copy);
            }
            catch (Exception ex)
            {
                try { stMid.Text = "拖出失败：" + ex.Message; } catch { }
            }
        }

        private void ShowContextMenu(Point pt)
        {
            ContextMenuStrip cm = NewContextMenu();
            cm.Items.Add(Item("打开", (s, e) => OpenSelected(false), Keys.None));
            cm.Items.Add(Item("打开路径", (s, e) => OpenSelected(true), Keys.None));
            cm.Items.Add(new ToolStripSeparator());
            cm.Items.Add(Item("复制完整路径", (s, e) => CopySelected(true), Keys.None));
            cm.Items.Add(Item("复制名称", (s, e) => CopySelected(false), Keys.None));
            cm.Items.Add(new ToolStripSeparator());
            cm.Items.Add(Item("属性", (s, e) => ShowProperties(), Keys.None));
            cm.Items.Add(Item("删除…", (s, e) => DeleteSelected(), Keys.None));
            if (Theme.Dark) Theme.StyleItems(cm.Items);
            cm.Show(lv, pt);
        }

        private List<int> SelectedNodes()
        {
            List<int> list = new List<int>();
            foreach (int i in lv.SelectedIndices)
                if (i >= 0 && i < view.Length) list.Add(view[i]);
            return list;
        }

        private void SelectAll()
        {
            if (view.Length == 0) return;
            try { Native.SelectAll(lv.Handle); } catch { }
            UpdateStatusText();
        }

        private void InvertSelection()
        {
            stMid.Text = "提示：虚拟列表不支持反向选择，可用 !关键词 排除";
        }

        private void OpenSelected(bool openPath)
        {
            List<int> sel = SelectedNodes();
            if (sel.Count == 0) return;
            int n = sel[0];
            string path = index.GetPath(n);
            try
            {
                if (openPath || sel.Count > 1)
                {
                    if (index.IsDir(n)) Process.Start("explorer.exe", "\"" + path + "\"");
                    else Process.Start("explorer.exe", "/select,\"" + path + "\"");
                    if (sel.Count > 1 && !openPath)
                    {
                        for (int i = 1; i < sel.Count; i++)
                        {
                            string p = index.GetPath(sel[i]);
                            if (!index.IsDir(sel[i])) Process.Start(new ProcessStartInfo(p) { UseShellExecute = true });
                        }
                    }
                }
                else
                {
                    if (index.IsDir(n))
                    {
                        // 目录路径末尾没有反斜杠时，若同目录下恰好有同名 .exe（如 LiteSMB 与 LiteSMB.exe），
                        // ShellExecute 会优先解析成同名程序而不是文件夹；目录一律显式交给 explorer 打开。
                        Process.Start("explorer.exe", "\"" + path + "\"");
                    }
                    else Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                stMid.Text = "打开失败：" + ex.Message;
            }
        }

        private void CopySelected(bool fullPath)
        {
            List<int> sel = SelectedNodes();
            if (sel.Count == 0) return;
            StringBuilder sb = new StringBuilder();
            foreach (int n in sel)
            {
                if (sb.Length > 0) sb.AppendLine();
                sb.Append(fullPath ? index.GetPath(n) : index.Name[n]);
            }
            try { Clipboard.SetText(sb.ToString()); }
            catch { }
        }

        private void ShowProperties()
        {
            List<int> sel = SelectedNodes();
            if (sel.Count == 0) return;
            string path = index.GetPath(sel[0]);
            Native.ShowFileProperties(Handle, path);
        }

        private void DeleteSelected()
        {
            List<int> sel = SelectedNodes();
            if (sel.Count == 0) return;
            string first = index.GetPath(sel[0]);
            string msg = sel.Count == 1
                ? "确定要把\r\n" + first + "\r\n删除到回收站吗？"
                : "确定要把选中的 " + sel.Count + " 个项目删除到回收站吗？";
            if (MessageBox.Show(this, msg, "EveryNothing", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;

            int ok = 0, fail = 0;
            List<string> deleted = new List<string>();
            foreach (int n in sel)
            {
                string p = index.GetPath(n);
                try
                {
                    if (index.IsDir(n))
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(p,
                            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    else
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(p,
                            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    ok++;
                    deleted.Add(p);
                }
                catch { fail++; }
            }
            // 删完立刻把这几条路径当作“本机变化”补进索引（LivePatch 会发现文件已不存在 → 标墓碑），
            // 不再单纯依赖 FileSystemWatcher：回收站删除、网络盘、watcher 缓冲区丢失都不会让删掉的文件继续出现在结果里。
            if (deleted.Count > 0)
            {
                DebugDiag.Trace("delete", "删除到回收站 " + deleted.Count + " 项，立即应用墓碑：" + deleted[0]
                    + "，索引覆盖=" + IndexCoversPath(index, deleted[0]));
                // 放到后台线程应用（与 watcher 回调同一条路径），几百个文件的大批量删除也不会卡住界面
                string[] dead = deleted.ToArray();
                Task.Run(() =>
                {
                    try { ApplyLocalPaths(dead); }
                    catch (Exception ex) { DebugDiag.Report(ex, "DeleteSelected.ApplyLocalPaths(count=" + dead.Length + ")"); }
                });
                // 索引里根本没有这个盘的根节点时，LivePatch 无从下手，补一次扫描（下一次扫描会把已删文件排除在外）
                try
                {
                    List<string> missing = MissingConfiguredRoots(cfg, index);
                    if (missing.Count > 0 && (scanThread == null || !scanThread.IsAlive))
                    {
                        DebugDiag.Trace("delete", "删除后索引仍缺少根目录：" + string.Join(";", missing.ToArray()) + " → 触发补扫");
                        StartScan(false);
                    }
                }
                catch { }
            }
            stMid.Text = "已删除 " + ok + " 项" + (fail > 0 ? "，失败 " + fail + " 项" : "");
            DoSearch();
        }

        private void ExportCsv()
        {
            if (view.Length == 0) return;
            try { RefreshTrackerSelectionCache(); } catch { }
            SaveFileDialog dlg = new SaveFileDialog();
            dlg.Filter = "CSV 文件 (*.csv)|*.csv";
            dlg.FileName = "EveryNothing-结果.csv";
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                using (StreamWriter sw = new StreamWriter(dlg.FileName, false, new UTF8Encoding(true)))
                {
                    sw.WriteLine("名称,路径,大小,修改时间");
                    for (int i = 0; i < view.Length; i++)
                    {
                        int n = view[i];
                        sw.Write("\"" + index.Name[n].Replace("\"", "\"\"") + "\",");
                        sw.Write("\"" + index.GetPath(n).Replace("\"", "\"\"") + "\",");
                        sw.Write(index.IsDir(n) ? "" : index.Size[n].ToString());
                        sw.Write(",");
                        sw.WriteLine(FileIndex.FormatDate(index.MTime[n]));
                    }
                }
                stMid.Text = "已导出 " + view.Length.ToString("N0") + " 行";
            }
            catch (Exception ex) { MessageBox.Show(this, "导出失败：" + ex.Message, "EveryNothing"); }
        }

        private void EditCategories()
        {
            using (CategoriesForm cf = new CategoriesForm(cfg))
            {
                if (cf.ShowDialog(this) == DialogResult.OK)
                {
                    lock (categoryBaseLock) { categoryBaseCache.Clear(); }
                    RebuildCategoryMenus();
                    ApplyTheme();
                    DoSearch();
                }
            }
        }

        private void ShowOptions()
        {
            CaptureWidths();
            using (OptionsForm f = new OptionsForm(cfg, index))
            {
                if (f.ShowDialog(this) == DialogResult.OK)
                {
                    SearchEngine.MaxThreads = cfg.SearchThreads;
                    miMatchPath.Checked = cfg.MatchPath;
                    ApplyTheme();
                    DoSearch();
                    if (cfg.RefreshMinutes > 0)
                    {
                        refreshTimer.Interval = cfg.RefreshMinutes * 60000;
                        refreshTimer.Start();
                    }
                    else refreshTimer.Stop();
                    if (f.NeedsRebuild) { StartScan(true); StartLocalWatcher(); }   // 索引目录改了：重新扫描并重建本机监听
                    cfg.Save();
                }
            }
        }

        private void ShowHelp()
        {
            MessageBox.Show(this,
                "搜索语法：\r\n" +
                "  空格分隔多个关键词 = 同时满足（AND）\r\n" +
                "  \"完整词组\" = 精确短语\r\n" +
                "  file:xxx = 只搜文件（file: 单独用 = 只要文件）\r\n" +
                "  folder:xxx = 只搜文件夹\r\n" +
                "  ext:doc;xlsx  或  *.pdf = 按扩展名过滤\r\n" +
                "  W:\\采购部 *.pdf = 路径 + 文件名混写（含 \\ 的词按路径匹配）\r\n" +
                "  W:\\采购部\\*.pdf = 路径 + 通配符\r\n" +
                "  财务\\2024 = 路径中包含该层级\r\n" +
                "  !草稿 或 -草稿 = 排除包含该词的项目\r\n" +
                "  * 和 ? = 通配符\r\n\r\n" +
                "快捷键：F5 刷新索引，Enter 打开，Ctrl+Enter 定位到文件夹，Ctrl+A 全选，Del 删除，Ctrl+Num + 自动调整列宽。\r\n" +
                "列头右键：自适应栏目大小 / 自动调整列宽 / 勾选要显示的列。\r\n" +
                "关闭窗口（右上角 ×）会收进系统托盘不退出；双击托盘图标恢复，托盘右键“退出”或“文件 → 退出”才真正退出。\r\n" +
                "程序单例运行：重复启动只会唤醒已运行的那个窗口。\r\n\r\n" +
                "索引目录在“工具 → 选项”里设置，W:\\ 等网络盘建议配合 15 分钟的增量刷新使用。",
                "使用说明", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void ShowAbout()
        {
            MessageBox.Show(this,
                "EveryNothing 1.3\r\n\r\n" +
                "本地索引式文件名搜索工具，针对网络盘（SMB）优化。\r\n" +
                "索引文件：" + Config.IndexPath + "\r\n" +
                "配置文件：" + Config.IniPath + "\r\n\r\n" +
                "当前条目：" + (index != null ? index.Count.ToString("N0") : "0"),
                "关于 EveryNothing", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // ---------------- 系统托盘 / 单例唤醒 ----------------

        private void InitTray()
        {
            try
            {
                trayMenu = new ContextMenuStrip();
                trayMenu.Font = Font;
                trayMenu.Items.Add(Item("显示主窗口(&O)", (s, e) => ShowFromTray(), Keys.None));
                trayMenu.Items.Add(new ToolStripSeparator());
                trayMenu.Items.Add(Item("退出(&X)", (s, e) => ExitApplication(), Keys.None));
                StyleTrayMenu();

                trayIcon = new NotifyIcon();
                trayIcon.Icon = Icon ?? SystemIcons.Application;
                trayIcon.Text = "EveryNothing";
                // 不挂 ContextMenuStrip，避免框架自己按它的规则弹菜单；
                // 托盘消息直接由 TrayHook 拦截原始 lParam 判定左/右键，最可靠。
                trayIcon.Visible = true;
                HookTrayWindow();

                showTimer = new System.Windows.Forms.Timer();
                showTimer.Interval = 180;
                showTimer.Tick += (s, e) => { showTimer.Stop(); DoShowFromTray(); };
            }
            catch { trayIcon = null; trayMenu = null; }
        }

        /// <summary>把 NotifyIcon 内部的消息窗口接到自己的 WndProc 上，直接看原始鼠标消息：
        /// WM_LBUTTONUP / WM_LBUTTONDBLCLK = 恢复窗口，WM_RBUTTONUP = 弹菜单。</summary>
        private void HookTrayWindow()
        {
            try
            {
                FieldInfo fi = typeof(NotifyIcon).GetField("window", BindingFlags.Instance | BindingFlags.NonPublic);
                object nw = fi == null ? null : fi.GetValue(trayIcon);
                if (nw == null) return;
                PropertyInfo pi = nw.GetType().GetProperty("Handle", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                IntPtr h = pi == null ? IntPtr.Zero : (IntPtr)pi.GetValue(nw, null);
                if (h == IntPtr.Zero) return;
                trayHook = new TrayHook(this);
                trayHook.AssignHandle(h);
            }
            catch { trayHook = null; }
        }

        /// <summary>托盘消息钩子：0x800 = NotifyIcon 的托盘消息，lParam 低 16 位是原始鼠标消息。</summary>
        private sealed class TrayHook : NativeWindow
        {
            private readonly MainForm form;
            public TrayHook(MainForm f) { form = f; }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x800)
                {
                    int mouse = (int)(m.LParam.ToInt64() & 0xFFFF);
                    switch (mouse)
                    {
                        case 0x0202:   // WM_LBUTTONUP
                        case 0x0203:   // WM_LBUTTONDBLCLK
                            form.BeginInvokeShowFromTray();
                            return;    // 吞掉，绝不让它变成菜单
                        case 0x0205:   // WM_RBUTTONUP
                            form.BeginInvokeTrayMenu();
                            return;
                        case 0x0201:   // WM_LBUTTONDOWN
                        case 0x0204:   // WM_RBUTTONDOWN
                            return;
                    }
                }
                base.WndProc(ref m);
            }
        }

        internal void BeginInvokeShowFromTray() { ShowFromTray(); }

        
        /// <summary>延迟到当前托盘消息处理完再弹菜单：右键处理过程中 Shell 仍占着鼠标捕获，
        /// 当场 Show 的菜单会被这同一击立刻关掉（第一次点右键不出现，第二次才出来）。</summary>
        internal void BeginInvokeTrayMenu()
        {
            try
            {
                if (IsHandleCreated) BeginInvoke(new Action(ShowTrayMenu));
            }
            catch { }
        }

        private void StyleTrayMenu()
        {
            if (trayMenu == null) return;
            try
            {
                trayMenu.Opened -= OnTrayMenuOpened;
                trayMenu.Opened += OnTrayMenuOpened;
                trayMenu.Renderer = ToolStripManager.Renderer;
                trayMenu.BackColor = Theme.MenuBack;
                trayMenu.ForeColor = Theme.PanelText;
                Theme.StyleItems(trayMenu.Items);
                foreach (ToolStripItem it in trayMenu.Items)
                {
                    it.ForeColor = Theme.PanelText;
                    it.BackColor = Theme.MenuBack;
                }
            }
            catch { }
        }

        private void OnTrayMenuOpened(object sender, EventArgs e)
        {
            // 弹出后把菜单窗口标成工具窗口（WS_EX_TOOLWINDOW）：不占任务栏按钮、不参与 Alt+Tab，
            // 悬停任务栏时也不会冒出“缩略图 + 菜单”的预览。
            try
            {
                if (trayMenu == null || !trayMenu.IsHandleCreated) return;
                int ex = Native.GetWindowLong(trayMenu.Handle, Native.GWL_EXSTYLE);
                if ((ex & Native.WS_EX_TOOLWINDOW) == 0)
                    Native.SetWindowLong(trayMenu.Handle, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW);
            }
            catch { }
        }

        private void ShowTrayMenu()
        {
            if (trayMenu == null) return;
            try
            {
                // 托盘图标属于 Shell 进程，弹出菜单前先把本进程的托盘消息窗口设为前台，
                // 否则菜单不是“活动窗口”，会因立刻失去激活而在第一次点击时一闪即消/根本不显示。
                IntPtr notifyHwnd = trayHook != null ? trayHook.Handle : IntPtr.Zero;
                if (notifyHwnd != IntPtr.Zero) Native.SetForegroundWindow(notifyHwnd);
                trayMenu.Show(Cursor.Position);
                if (notifyHwnd != IntPtr.Zero) Native.PostMessage(notifyHwnd, 0x0000, IntPtr.Zero, IntPtr.Zero); // WM_NULL
            }
            catch { }
        }

        /// <summary>从托盘/任务栏唤醒窗口：略作延迟，等这次点击的鼠标消息彻底结束后再显示，
        /// 避免窗口弹出的瞬间被同一次点击“穿透”到菜单栏或列表上。</summary>
        private void ShowFromTray()
        {
            if (InvokeRequired) { try { BeginInvoke(new Action(ShowFromTray)); } catch { } return; }
            if (showTimer == null) { DoShowFromTray(); return; }
            showTimer.Stop();
            showTimer.Start();
        }

        private void DoShowFromTray()
        {
            InputGuard.Arm(500);
            bool wasHidden = !Visible;
            if (wasHidden) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            try { Native.SetForegroundWindow(Handle); } catch { }
            Activate();
            if (wasHidden)
            {
                // TopMost 抖动一下：强制把窗口提到最前（SetForegroundWindow 受前台锁定限制时仍有效）
                try { TopMost = true; TopMost = false; } catch { }
            }
            BringToFront();
            BeginInvoke(new Action(() =>
            {
                try { Activate(); search.Focus(); } catch { }
            }));
        }

        private void HideToTray()
        {
            SaveState();
            Hide();
            if (trayIcon != null && !trayTipShown)
            {
                trayTipShown = true;
                try { trayIcon.ShowBalloonTip(2500, "EveryNothing", "已最小化到系统托盘：左键单击图标恢复窗口，右键可退出。", ToolTipIcon.Info); } catch { }
            }
        }

        private void ExitApplication()
        {
            exiting = true;
            Close();
        }

        private void SaveState()
        {
            try
            {
                CaptureWidths();
                cfg.SortColumn = sortCol;
                cfg.SortDesc = sortDesc;
                cfg.Columns = new List<int>(visibleCols);
                cfg.Maximized = WindowState == FormWindowState.Maximized;
                cfg.Bounds = Dpi.Unscale(WindowState == FormWindowState.Normal ? Bounds : RestoreBounds);
                cfg.Save();
                if (exeIcons != null) exeIcons.Save();
            }
            catch { }
        }

        private static string ClipForLog(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", "\\r").Replace("\n", "\\n");
            return s.Length <= max ? s : s.Substring(0, max) + "…";
        }

        /// <summary>DebugDiag 回调：可在 UI 线程或后台线程安全采集当前界面/搜索/索引状态。</summary>
        private string CaptureDebugState()
        {
            if (IsDisposed) return BasicDebugState() + "\n(窗体已释放)";
            bool needInvoke = false;
            try { needInvoke = InvokeRequired; } catch { }
            if (!needInvoke)
            {
                try { return CaptureDebugStateUi(); }
                catch (Exception ex) { return BasicDebugState() + "\n(采集界面状态失败: " + ex.GetType().Name + ": " + ex.Message + ")"; }
            }
            try
            {
                IAsyncResult ar = BeginInvoke(new Func<string>(CaptureDebugStateUi));
                if (ar.AsyncWaitHandle.WaitOne(600)) return (string)EndInvoke(ar);
            }
            catch { }
            return BasicDebugState() + "\n(UI 线程未在 600ms 内响应，以上仅为后台安全字段)";
        }

        private string BasicDebugState()
        {
            StringBuilder sb = new StringBuilder(1024);
            try
            {
                sb.AppendLine("窗体: HandleCreated=" + SafeBool(() => IsHandleCreated) + "，Disposed=" + SafeBool(() => IsDisposed));
                FileIndex idx = index;
                sb.AppendLine("索引: " + (idx == null ? "null" : idx.Count + " 项，scannedAt=" + (idx.ScannedAt > 0 ? new DateTime(idx.ScannedAt).ToString("yyyy-MM-dd HH:mm:ss") : "?")));
                int[] v = view;
                sb.AppendLine("结果: view=" + (v == null ? "null" : v.Length + " 项") + "，firstResultsShown=" + firstResultsShown + "，loadingIndex=" + loadingIndex);
                sb.AppendLine("搜索: lastQuery=\"" + ClipForLog(lastQuery ?? "", 300) + "\"，sortCol=" + sortCol + "，sortDesc=" + sortDesc + "，lastSearchMs=" + lastSearchMs);
                sb.AppendLine("分类: activeCategory=" + (activeCategory ?? "(无)") + "，categoryKey=" + (lastResultQuery != null ? lastResultQuery.CategoryKey : "") + "，filterKey=" + (lastResultQuery != null ? lastResultQuery.FilterKey : ""));
                sb.AppendLine("配置: roots=" + string.Join(";", cfg.Roots.ToArray()) + "，filter=" + ClipForLog(cfg.Filter ?? "", 200)
                    + "，matchPath=" + cfg.MatchPath + "，scanThreads=" + cfg.ScanThreads + "，searchThreads=" + cfg.SearchThreads + "，refreshMinutes=" + cfg.RefreshMinutes);
                ScanProgress pr = progress;
                Thread st = scanThread;
                sb.AppendLine("扫描: threadAlive=" + (st != null && st.IsAlive) + "，finished=" + (pr == null ? "n/a" : pr.Finished.ToString())
                    + "，nodes=" + (pr == null ? 0 : Interlocked.Read(ref pr.Nodes)) + "，dirs=" + (pr == null ? 0 : Interlocked.Read(ref pr.Dirs))
                    + "，reusedDirs=" + (pr == null ? 0 : Interlocked.Read(ref pr.ReusedDirs)) + "，currentDir=" + ClipForLog(pr == null ? "" : (pr.CurrentDir ?? ""), 260)
                    + "，error=" + (pr == null ? "" : (pr.Error ?? "")));
                int pending = 0;
                lock (pendingLocalLock) pending = pendingLocalPaths.Count;
                sb.AppendLine("实时补丁: indexDirty=" + indexDirty + "，persistSaving=" + persistSaving + "，liveChangeVersion=" + liveChangeVersion
                    + "，pendingLocalPaths=" + pending + "，localWatcher=" + (localWatcher != null));
                int[] no = cachedNameOrder;
                sb.AppendLine("缓存: nameOrder=" + (no == null ? "null" : no.Length.ToString()) + "，baseOrder=" + (cachedBaseOrder == null ? "null" : cachedBaseOrder.Length.ToString())
                    + "，baseOrderDesc=" + (cachedBaseOrderDesc == null ? "null" : cachedBaseOrderDesc.Length.ToString()) + "，baseFilterKey=" + (cachedBaseFilterKey ?? "") + "，baseNodesCount=" + cachedBaseNodesCount + "，baseDeadDirty=" + baseCacheDeadDirty
                    + "，categoryBaseCache=" + SafeBool(() => { lock (categoryBaseLock) return categoryBaseCache.Count > 0; }));
            }
            catch (Exception ex) { sb.AppendLine("(后台状态采集异常: " + ex.Message + ")"); }
            return sb.ToString();
        }

        private static string SafeBool(Func<bool> f)
        {
            try { return f() ? "true" : "false"; } catch { return "?"; }
        }

        private string CaptureDebugStateUi()
        {
            StringBuilder sb = new StringBuilder(2048);
            sb.Append(BasicDebugState());
            try
            {
                sb.AppendLine("窗口: Text=\"" + Text + "\"，State=" + WindowState + "，Bounds=" + Bounds + "，ClientSize=" + ClientSize
                    + "，Visible=" + Visible + "，Focused=" + Focused + "，Active=" + (Form.ActiveForm == this) + "，ContainsFocus=" + ContainsFocus);
                sb.AppendLine("当前控件: " + DescribeControl(ActiveControl) + "，MenuActive=" + (MainMenuStrip != null && MainMenuStrip.Focused) + "，exiting=" + exiting + "，wasMinimized=" + wasMinimized);
                if (search != null)
                {
                    sb.AppendLine("搜索框: Text=\"" + ClipForLog(search.Text ?? "", 500) + "\"，Length=" + search.TextLength + "，SelectionStart=" + search.SelectionStart
                        + "，SelectionLength=" + search.SelectionLength + "，Focused=" + search.Focused + "，HandleCreated=" + SafeBool(() => search.IsHandleCreated));
                }
                if (lv != null)
                {
                    sb.AppendLine("列表: HandleCreated=" + SafeBool(() => lv.IsHandleCreated) + "，VirtualMode=" + lv.VirtualMode + "，VirtualListSize=" + lv.VirtualListSize
                        + "，Items=" + lv.Items.Count + "，Columns=" + lv.Columns.Count + "，ClientSize=" + lv.ClientSize + "，Focused=" + lv.Focused);
                    if (lv.IsHandleCreated)
                    {
                        int top = -1, selected = -1, rowsPerPage = -1;
                        try { top = (int)Native.SendMessage(lv.Handle, Native.LVM_GETTOPINDEX, IntPtr.Zero, IntPtr.Zero); } catch { }
                        try { selected = (int)Native.SendMessage(lv.Handle, Native.LVM_GETSELECTEDCOUNT, IntPtr.Zero, IntPtr.Zero); } catch { }
                        try { rowsPerPage = (int)Native.SendMessage(lv.Handle, Native.LVM_GETCOUNTPERPAGE, IntPtr.Zero, IntPtr.Zero); } catch { }
                        sb.AppendLine("列表滚动: TopIndex=" + top + "，Selected=" + selected + "，RowsPerPage=" + rowsPerPage + "，lastLayoutWidth=" + lastLayoutWidth);
                    }
                    StringBuilder cols = new StringBuilder();
                    for (int i = 0; i < lv.Columns.Count; i++)
                    {
                        if (i > 0) cols.Append(',');
                        try { cols.Append(lv.Columns[i].Text).Append('=').Append(lv.Columns[i].Width); } catch { cols.Append('?'); }
                    }
                    sb.AppendLine("列: visibleCols=[" + string.Join(",", visibleCols.ConvertAll(x => Cols[x].Title).ToArray()) + "]，宽度=[" + cols + "]");
                }
                if (menu != null)
                {
                    List<string> cats = new List<string>();
                    for (int i = 0; i < categoryMenus.Count; i++)
                    {
                        ToolStripMenuItem cm = categoryMenus[i];
                        cats.Add((cm.Checked ? "*" : "") + cm.Text + "(x=" + cm.Bounds.X + ",w=" + cm.Bounds.Width + ",avail=" + cm.Available + ")");
                    }
                    sb.AppendLine("菜单: width=" + menu.Width + "，height=" + menu.Height + "，left=" + menu.Left + "，categories=" + string.Join(" | ", cats.ToArray()));
                }
                if (lastResultQuery != null)
                {
                    sb.AppendLine("上次查询: raw=\"" + ClipForLog(lastResultQuery.Raw, 300) + "\"，filterKey=" + lastResultQuery.FilterKey
                        + "，categoryKey=" + lastResultQuery.CategoryKey + "，filesOnly=" + lastResultQuery.FilesOnly + "，foldersOnly=" + lastResultQuery.FoldersOnly);
                }
            }
            catch (Exception ex) { sb.AppendLine("(界面状态采集异常: " + ex.Message + ")"); }
            return sb.ToString();
        }

        private static string DescribeControl(Control c)
        {
            if (c == null) return "(null)";
            try { return c.GetType().Name + "(" + c.Name + ")"; } catch { return c.GetType().Name; }
        }

        private void OnClosing(object sender, FormClosingEventArgs e)
        {
            // 用户点右上角关闭 / Alt+F4：收进系统托盘，不退出（可从托盘菜单“退出”或“文件→退出”真正退出）
            if (!exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            DebugDiag.Event("app", "窗口关闭 reason=" + e.CloseReason + "，exiting=" + exiting);
            SaveState();
            try { if (localWatcher != null) localWatcher.Dispose(); } catch { }
            localWatcher = null;
            try { if (explorerTracker != null) { explorerTracker.Dispose(); explorerTracker = null; } } catch { }
            try { if (searchCts != null) searchCts.Cancel(); } catch { }
            try { if (scanCts != null) scanCts.Cancel(); } catch { }
            if (trayHook != null) { try { trayHook.ReleaseHandle(); } catch { } trayHook = null; }
            if (trayIcon != null)
            {
                try { trayIcon.Visible = false; } catch { }
                try { trayIcon.Dispose(); } catch { }
                trayIcon = null;
            }
        }
    }

    /// <summary>带列头右键菜单扩展 + 深色自绘列头的 ListView。
    /// 深色列头颜色由本类接管列头窗口的 WM_PAINT / WM_PRINTCLIENT 直接绘制，
    /// 不再使用系统暗色列头主题（部分 Win10/11 版本会画成纯黑导致看不清）。</summary>
    internal sealed class HeaderListView : ListView
    {
        public event EventHandler HeaderContextMenu;
        private HeaderSubclass headerHook;
        public bool OwnerDrawHeader;
        private IntPtr headerHwnd = IntPtr.Zero;

        private static readonly Color HeaderBack = Color.FromArgb(48, 48, 48);
        private static readonly Color HeaderLine = Color.FromArgb(80, 80, 80);
        private static readonly Color HeaderText = Color.FromArgb(232, 232, 232);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern IntPtr SendMessageRect(IntPtr h, int msg, IntPtr w, out Rect4 r);
        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr h, out Rect4 r);
        [DllImport("user32.dll")]
        private static extern bool InvalidateRect(IntPtr h, IntPtr rect, bool erase);
        [DllImport("user32.dll")]
        private static extern IntPtr BeginPaint(IntPtr h, out PAINTSTRUCT ps);
        [DllImport("user32.dll")]
        private static extern bool EndPaint(IntPtr h, ref PAINTSTRUCT ps);
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int w, int h);
        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")]
        private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);

        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect4 { public int L, T, R, B; }

        [StructLayout(LayoutKind.Sequential)]
        private struct PAINTSTRUCT
        {
            public IntPtr hdc; public Rect4 rcPaint; public int fRestore; public int fIncUpdate;
            public long rgb0, rgb1, rgb2, rgb3;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style |= 0x04000000;   // WS_CLIPSIBLINGS：滚动条覆盖层在它上面，原生滚动条绘制被裁剪掉
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                const int LVM_SETEXTENDEDLISTVIEWSTYLE = 0x1000 + 54;
                const int LVS_EX_DOUBLEBUFFER = 0x10000;
                SendMessage(Handle, LVM_SETEXTENDEDLISTVIEWSTYLE, new IntPtr(LVS_EX_DOUBLEBUFFER), new IntPtr(LVS_EX_DOUBLEBUFFER));
            }
            catch { }
            IntPtr hdr = Native.GetHeader(Handle);
            headerHwnd = hdr;
            if (hdr != IntPtr.Zero)
            {
                headerHook = new HeaderSubclass();
                headerHook.Owner = this;
                headerHook.MenuRequested += (s, a) =>
                {
                    EventHandler h = HeaderContextMenu;
                    if (h != null) h(this, EventArgs.Empty);
                };
                headerHook.AssignHandle(hdr);
            }
            RefreshHeaderStyle();
            CreateOverlays();
            StartScrollTimer();
            SyncOverlays(true);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            StopScrollTimer();
            // 句柄重建（切换 VirtualMode 等）：覆盖层挂在窗体上、不随列表句柄销毁，
            // 否则切到小结果集重建句柄填行的这段时间会露出原生滚动条闪一下；真销毁时才清掉
            if (!RecreatingHandle) DestroyOverlays();
            base.OnHandleDestroyed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) DestroyOverlays();
            base.Dispose(disposing);
        }

        /// <summary>主题切换 / 列重建后调用：清掉系统暗色主题并重画列头。</summary>
        public void RefreshHeaderStyle()
        {
            if (!IsHandleCreated) return;
            IntPtr hdr = Native.GetHeader(Handle);
            if (hdr == IntPtr.Zero) return;
            headerHwnd = hdr;
            try { NativeTheme.SetHeaderTheme(hdr, false); } catch { }
            try { InvalidateRect(hdr, IntPtr.Zero, true); } catch { }
            Invalidate();
        }

// ================= 自绘滚动条（右侧竖条 / 底部横条） =================
        // 原生滚动条没法改粗细和配色（Win11 深色主题下拖块只有 2~3px，而且这里还是白底黑线的系统样式）。
        // 更关键的是：win32k 在滚动信息变化时会直接往窗口表面画原生滚动条、并不走 WM_NCPAINT，
        // 所以只在 WM_NCPAINT 里重画会“刚画完自绘、下一次刷新又闪回原生细线”，来回闪。
        // 现在改成在原生滚动条上方盖一层自己的子窗口（ScrollBarOverlay）：
        // 原生滚动条的状态机（滚轮 / 键盘 / LVM_SCROLL / 自动显隐 / 滑块位置）照旧使用，
        // 但像素全由覆盖层画，鼠标按下 / 拖动 / 翻页也由覆盖层接管后转成 WM_VSCROLL / WM_HSCROLL 发给列表。
        // 覆盖层在列表窗口之上，原生的滚动条绘制被裁剪掉，屏幕上永远看不到原生的样子。

        private const int WM_VSCROLL = 0x0115;
        private const int WM_HSCROLL = 0x0114;
        private const int WM_MOUSEWHEEL = 0x020A;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SIZE = 0x0005;
        private const int WM_SETREDRAW = 0x000B;
        private const int LVM_SETITEMCOUNT = 0x1000 + 47;
        private const int LVM_SCROLL = 0x1000 + 20;
        private const int LVM_ENSUREVISIBLE = 0x1000 + 19;
        private const int GWL_STYLE = -16;
        private const int WS_VSCROLL = 0x00200000;
        private const int WS_HSCROLL = 0x00100000;
        private const int SM_CXVSCROLL = 2;
        private const int SM_CYHSCROLL = 3;
        private const int OBJID_VSCROLL = -5;
        private const int OBJID_HSCROLL = -6;

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out Rect4 r);
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")]
        private static extern bool GetScrollBarInfo(IntPtr hWnd, int idObject, ref SCROLLBARINFO psbi);

        [StructLayout(LayoutKind.Sequential)]
        internal struct SCROLLBARINFO
        {
            public uint cbSize;
            public Rect4 rcScrollBar;
            public int dxyLineButton;
            public int xyThumbTop;
            public int xyThumbBottom;
            public int reserved;
            public int st0, st1, st2, st3, st4, st5;   // rgstate[6]，本类不用，只占位保证结构大小正确
        }

        internal struct BarLayout
        {
            public bool visible;
            public Rectangle bar;      // 滚动条整条矩形（列表窗口坐标）
            public Rectangle thumb;    // 原生滑块矩形（列表窗口坐标，宽度=整条宽）
            public int arrow;          // 两端箭头区尺寸
        }

        private ScrollBarOverlay vOverlay, hOverlay;
        private System.Windows.Forms.Timer scrollTimer;
        /// <summary>ApplyResults 换数据期间置 true：滚动条暂时不可见时也不隐藏覆盖层，
        /// 免得重建句柄/填行那几十毫秒把原生白条露出来闪一下。</summary>
        internal bool HoldOverlays;

        private void StartScrollTimer()
        {
            StopScrollTimer();
            scrollTimer = new System.Windows.Forms.Timer();
            scrollTimer.Interval = 60;
            scrollTimer.Tick += (s, e) => SyncOverlays(false);
            scrollTimer.Start();
        }

        private void StopScrollTimer()
        {
            try
            {
                if (scrollTimer != null) { scrollTimer.Stop(); scrollTimer.Dispose(); scrollTimer = null; }
            }
            catch { }
        }

        private void CreateOverlays()
        {
            if (vOverlay != null && !vOverlay.IsDisposed && hOverlay != null && !hOverlay.IsDisposed) return;
            DestroyOverlays();
            try
            {
                Control parent = Parent;
                if (parent == null || !IsHandleCreated) return;
                vOverlay = new ScrollBarOverlay(this, true);
                hOverlay = new ScrollBarOverlay(this, false);
                parent.Controls.Add(vOverlay);
                parent.Controls.Add(hOverlay);
                vOverlay.BringToFront();
                hOverlay.BringToFront();
            }
            catch { }
        }

        private void DestroyOverlays()
        {
            try { if (vOverlay != null) { Control p = vOverlay.Parent; if (p != null) p.Controls.Remove(vOverlay); vOverlay.Dispose(); } } catch { }
            try { if (hOverlay != null) { Control p = hOverlay.Parent; if (p != null) p.Controls.Remove(hOverlay); hOverlay.Dispose(); } } catch { }
            vOverlay = null;
            hOverlay = null;
        }

        /// <summary>主题切换 / 列重建后：让自绘滚动条立即按新配色重画。</summary>
        public void InvalidateScrollBars()
        {
            SyncOverlays(true);
        }

        /// <summary>按列表当前状态摆放并刷新两块滚动条覆盖层；forceRepaint=true 时即使状态没变也重画。</summary>
        internal void SyncOverlays(bool forceRepaint)
        {
            if (!IsHandleCreated || IsDisposed) return;
            try
            {
                BarLayout v = GetBarLayout(true);
                BarLayout h = GetBarLayout(false);
                SyncOneOverlay(vOverlay, v, true, h.visible, forceRepaint);
                SyncOneOverlay(hOverlay, h, false, v.visible, forceRepaint);
            }
            catch { }
        }

        private void SyncOneOverlay(ScrollBarOverlay ov, BarLayout bl, bool vertical, bool hasOtherBar, bool forceRepaint)
        {
            if (ov == null || ov.IsDisposed) return;
            try
            {
                if (!IsHandleCreated || !Visible) { if (ov.Visible) ov.Visible = false; return; }
                if (!bl.visible) { if (!HoldOverlays && ov.Visible) ov.Visible = false; return; }
                Rect4 wr;
                if (!GetWindowRect(Handle, out wr)) { if (ov.Visible) ov.Visible = false; return; }
                Control parent = Parent;
                if (parent == null) return;
                int w = wr.R - wr.L, hh = wr.B - wr.T;
                if (w <= 0 || hh <= 0) { if (ov.Visible) ov.Visible = false; return; }
                int sbw = GetSystemMetrics(SM_CXVSCROLL);
                int sbh = GetSystemMetrics(SM_CYHSCROLL);
                Rectangle rc;
                if (vertical) rc = new Rectangle(w - sbw, 0, sbw, hh);                       // 竖条含底部角落方块
                else rc = new Rectangle(0, hh - sbh, w - (hasOtherBar ? sbw : 0), sbh);
                if (rc.Width <= 0 || rc.Height <= 0) { if (ov.Visible) ov.Visible = false; return; }
                Point pt = parent.PointToClient(new Point(wr.L + rc.X, wr.T + rc.Y));
                Rectangle bounds = new Rectangle(pt.X, pt.Y, rc.Width, rc.Height);
                bool changed = false;
                if (ov.Bounds != bounds) { ov.Bounds = bounds; changed = true; }
                if (!ov.Visible) { ov.Visible = true; changed = true; }
                ov.RefreshState(forceRepaint || changed);
            }
            catch { }
        }

        /// <summary>滚动条/滑块状态签名：定时器每拍比对，变了才让覆盖层重画。</summary>
        internal string BarSignature(bool vertical)
        {
            BarLayout b = GetBarLayout(vertical);
            if (!b.visible) return "-";
            return b.bar.Width + "," + b.bar.Height + ","
                + (vertical ? b.thumb.Y : b.thumb.X) + ","
                + (vertical ? b.thumb.Height : b.thumb.Width) + "," + b.arrow;
        }

        internal BarLayout GetBarLayout(bool vertical)
        {
            BarLayout r = new BarLayout();
            if (!IsHandleCreated) return r;
            int style = Native.GetWindowLong(Handle, GWL_STYLE);
            bool hasV = (style & WS_VSCROLL) != 0;
            bool hasH = (style & WS_HSCROLL) != 0;
            if (vertical ? !hasV : !hasH) return r;

            Rect4 wr;
            if (!GetWindowRect(Handle, out wr)) return r;
            int w = wr.R - wr.L, h = wr.B - wr.T;
            if (w <= 0 || h <= 0) return r;
            int sbw = GetSystemMetrics(SM_CXVSCROLL);
            int sbh = GetSystemMetrics(SM_CYHSCROLL);
            if (vertical) r.bar = new Rectangle(w - sbw, 0, sbw, h - (hasH ? sbh : 0));
            else r.bar = new Rectangle(0, h - sbh, w - (hasV ? sbw : 0), sbh);
            if (r.bar.Width <= 0 || r.bar.Height <= 0) return r;

            SCROLLBARINFO sbi = new SCROLLBARINFO();
            sbi.cbSize = (uint)Marshal.SizeOf(typeof(SCROLLBARINFO));
            if (!GetScrollBarInfo(Handle, vertical ? OBJID_VSCROLL : OBJID_HSCROLL, ref sbi)) return r;
            r.visible = true;
            r.arrow = Math.Max(0, sbi.dxyLineButton);
            if (vertical)
            {
                int y0 = Math.Max(0, sbi.xyThumbTop);
                int y1 = sbi.xyThumbBottom;
                if (y1 <= y0) y1 = y0 + 1;
                r.thumb = new Rectangle(r.bar.X, r.bar.Y + y0, r.bar.Width, y1 - y0);
            }
            else
            {
                int x0 = Math.Max(0, sbi.xyThumbTop);
                int x1 = sbi.xyThumbBottom;
                if (x1 <= x0) x1 = x0 + 1;
                r.thumb = new Rectangle(r.bar.X + x0, r.bar.Y, x1 - x0, r.bar.Height);
            }
            return r;
        }

        [DllImport("user32.dll")]
        private static extern bool GetScrollInfo(IntPtr hWnd, int nBar, ref ScrollBarOverlay.SCROLLINFO si);

        /// <summary>拿到列表单行行高（像素）；优先用 LVM_GETITEMRECT 实测，失败则用滚一页估算。</summary>
        internal int RowHeight()
        {
            try
            {
                Rect4 r = new Rect4();
                IntPtr ok = SendMessageRect(Handle, 0x1000 + 14, IntPtr.Zero, out r);   // LVM_GETITEMRECT, LVIR_BOUNDS
                if (ok != IntPtr.Zero)
                {
                    int h = r.B - r.T;
                    if (h > 4 && h < 500) return h;
                }
            }
            catch { }
            try
            {
                int rows = (int)Native.SendMessage(Handle, Native.LVM_GETCOUNTPERPAGE, IntPtr.Zero, IntPtr.Zero);
                int hh = ClientSize.Height - (GetBarLayout(false).visible ? GetSystemMetrics(SM_CYHSCROLL) : 0);
                IntPtr hhnd = Native.GetHeader(Handle);
                if (hhnd != IntPtr.Zero) { Rect4 hr; if (GetWindowRect(hhnd, out hr)) hh -= (hr.B - hr.T); }
                if (rows > 0 && hh > 0) return Math.Max(1, hh / rows);
            }
            catch { }
            return 0;
        }

        /// <summary>把列表纵向滚动到“目标行成为顶部行”（拖动滑块时用）。原生 WM_VSCROLL THUMBTRACK 对几百万行的虚拟列表不生效，
        /// 这里改成按像素 LVM_SCROLL 并回读 TOPINDEX 修正误差。</summary>
        internal void ScrollVertToRow(int targetRow)
        {
            if (!IsHandleCreated) return;
            try
            {
                int rowH = RowHeight();
                if (rowH <= 0) return;
                int top = (int)Native.SendMessage(Handle, Native.LVM_GETTOPINDEX, IntPtr.Zero, IntPtr.Zero);
                for (int pass = 0; pass < 4; pass++)
                {
                    int delta = targetRow - top;
                    if (delta == 0) break;
                    long dy = (long)delta * rowH;
                    if (dy > 150000000L) dy = 150000000L;
                    else if (dy < -150000000L) dy = -150000000L;
                    Native.SendMessage(Handle, LVM_SCROLL, IntPtr.Zero, new IntPtr((int)dy));
                    int nt = (int)Native.SendMessage(Handle, Native.LVM_GETTOPINDEX, IntPtr.Zero, IntPtr.Zero);
                    if (nt == top) break;
                    top = nt;
                    if (Math.Abs(targetRow - top) <= 1) break;
                }
            }
            catch { }
        }

        /// <summary>横向滚动到指定比例（拖动横条滑块时用；横向位置本身就是像素单位）。</summary>
        internal void ScrollHorzToFraction(float f)
        {
            if (!IsHandleCreated) return;
            try
            {
                ScrollBarOverlay.SCROLLINFO si = new ScrollBarOverlay.SCROLLINFO();
                si.cbSize = (uint)Marshal.SizeOf(typeof(ScrollBarOverlay.SCROLLINFO));
                si.fMask = 0x17;
                if (!GetScrollInfo(Handle, 0, ref si)) return;
                int maxPos = si.nMax - si.nMin - Math.Max(0, si.nPage - 1);
                if (maxPos <= 0) return;
                int target = si.nMin + (int)Math.Round(f * maxPos);
                int dx = target - si.nPos;
                if (dx != 0) Native.SendMessage(Handle, LVM_SCROLL, new IntPtr(dx), IntPtr.Zero);
            }
            catch { }
        }

        protected override void WndProc(ref Message m)
        {
            int msg = m.Msg;
            base.WndProc(ref m);
            if (msg == WM_VSCROLL || msg == WM_HSCROLL || msg == WM_MOUSEWHEEL || msg == WM_KEYDOWN || msg == WM_KEYUP
                || msg == WM_SIZE || msg == LVM_SETITEMCOUNT || msg == LVM_SCROLL || msg == LVM_ENSUREVISIBLE || msg == WM_SETREDRAW)
            {
                SyncOverlays(false);
            }
        }

        private void OnHeaderPaint(ref Message m)
        {
            PAINTSTRUCT ps;
            IntPtr hdc = BeginPaint(m.HWnd, out ps);
            try
            {
                IntPtr hdr = m.HWnd != IntPtr.Zero ? m.HWnd : headerHwnd;
                Rect4 rc;
                int w = 0, h = 0;
                if (hdr != IntPtr.Zero && GetClientRect(hdr, out rc)) { w = rc.R - rc.L; h = rc.B - rc.T; }
                if (hdc != IntPtr.Zero && w > 0 && h > 0)
                {
                    // 离屏位图双缓冲：先把整张列头画到内存位图，再一次性 BitBlt 到屏幕，
                    // 不再直画屏幕（逐列 FillRectangle/DrawText），避免局部撕裂纹/闪烁
                    IntPtr mem = CreateCompatibleDC(hdc);
                    IntPtr bmp = mem != IntPtr.Zero ? CreateCompatibleBitmap(hdc, w, h) : IntPtr.Zero;
                    if (mem != IntPtr.Zero && bmp != IntPtr.Zero)
                    {
                        IntPtr old = SelectObject(mem, bmp);
                        try
                        {
                            PaintHeaderTo(mem);
                            // 整块列头一次性拷回屏幕：不读 PAINTSTRUCT.rcPaint（该结构的托管布局容易读错，
                            // 一旦读到空区域就什么都不画，列头直接空白）。列头只有几十像素高，整块拷贝开销可忽略。
                            BitBlt(hdc, 0, 0, w, h, mem, 0, 0, 0x00CC0020);
                        }
                        finally
                        {
                            SelectObject(mem, old);
                            DeleteObject(bmp);
                            DeleteDC(mem);
                        }
                    }
                    else
                    {
                        if (bmp != IntPtr.Zero) { try { DeleteObject(bmp); } catch { } }
                        if (mem != IntPtr.Zero) { try { DeleteDC(mem); } catch { } }
                        PaintHeaderTo(hdc);
                    }
                }
            }
            catch { }
            EndPaint(m.HWnd, ref ps);
            m.Result = IntPtr.Zero;
        }

        /// <summary>在给定 DC 上画整个列头：背景、每列标题（含 ▲/▼）、列间分隔线。</summary>
        private void PaintHeaderTo(IntPtr hdc)
        {
            IntPtr hdr = headerHwnd;
            if (hdr == IntPtr.Zero) hdr = Native.GetHeader(Handle);
            if (hdr == IntPtr.Zero || hdc == IntPtr.Zero) return;
            Rect4 full;
            if (!GetClientRect(hdr, out full)) return;
            int width = full.R - full.L, height = full.B - full.T;
            if (width <= 0 || height <= 0) return;
            int cols = Columns.Count;
            using (Graphics g = Graphics.FromHdc(hdc))
            using (SolidBrush back = new SolidBrush(HeaderBack))
            using (Pen line = new Pen(HeaderLine))
            {
                g.FillRectangle(back, 0, 0, width, height);
                for (int i = 0; i < cols; i++)
                {
                    Rect4 r = new Rect4();
                    IntPtr ok = IntPtr.Zero;
                    try { ok = SendMessageRect(hdr, 0x1207, new IntPtr(i), out r); } catch { }
                    if (ok == IntPtr.Zero) continue;            // HDM_GETITEMRECT
                    int rw = r.R - r.L, rh = r.B - r.T;
                    if (rw <= 0 || rh <= 0) continue;
                    g.FillRectangle(back, r.L, r.T, rw, rh);
                    if (i > 0) g.DrawLine(line, r.L - 1, r.T + 6, r.L - 1, r.B - 6);
                    string text = Columns[i].Text;
                    HorizontalAlignment align = Columns[i].TextAlign;
                    Rectangle tr = new Rectangle(r.L + 7, r.T, rw - 14, rh);
                    TextFormatFlags tf = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                    if (align == HorizontalAlignment.Right) tf |= TextFormatFlags.Right;
                    else if (align == HorizontalAlignment.Center) tf |= TextFormatFlags.HorizontalCenter;
                    TextRenderer.DrawText(g, text, Font, tr, HeaderText, tf);
                }
                g.DrawLine(line, 0, height - 1, width, height - 1);
            }
        }

        private sealed class HeaderSubclass : NativeWindow
        {
            public event EventHandler MenuRequested;
            public HeaderListView Owner;

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x007B)   // WM_CONTEXTMENU
                {
                    EventHandler h = MenuRequested;
                    if (h != null) h(this, EventArgs.Empty);
                    return;
                }
                HeaderListView o = Owner;
                if (o != null && o.OwnerDrawHeader)
                {
                    if (m.Msg == 0x000F)      // WM_PAINT
                    {
                        o.OnHeaderPaint(ref m);
                        return;
                    }
                    if (m.Msg == 0x0014)      // WM_ERASEBKGND
                    {
                        m.Result = new IntPtr(1);
                        return;
                    }
                    if (m.Msg == 0x0318)      // WM_PRINTCLIENT（PrintWindow 截图等）
                    {
                        try { o.PaintHeaderTo(m.WParam); } catch { }
                        m.Result = IntPtr.Zero;
                        return;
                    }
                }
                base.WndProc(ref m);
            }
        }
    }
}

namespace EveryNothing
{
    /// <summary>托盘恢复窗口后的短暂“防点击穿透”消息过滤器：期间吞掉鼠标按键消息，
    /// 防止恢复窗口的那次点击落到刚显示出来的窗口（菜单栏/列表）上。</summary>
    internal sealed class InputGuard : IMessageFilter
    {
        private static int until;

        public static void Arm(int ms)
        {
            until = unchecked(Environment.TickCount + ms);
        }

        public bool PreFilterMessage(ref Message m)
        {
            int u = until;
            if (u == 0) return false;
            if (unchecked(Environment.TickCount - u) >= 0) { until = 0; return false; }
            int msg = m.Msg;
            // WM_MOUSEMOVE .. WM_MBUTTONDBLCLK，以及非客户区鼠标按下/抬起
            if (msg >= 0x0200 && msg <= 0x0209) return true;
            if (msg == 0x00A1 || msg == 0x00A2 || msg == 0x00A4 || msg == 0x00A5) return true;
            return false;
        }
    }
}

namespace EveryNothing
{
    /// <summary>盖在原生滚动条上方的一层自绘滚动条（竖条 / 横条各一个）。
    /// 自己画轨道、箭头、圆角滑块；鼠标按下 / 拖动 / 点箭头 / 点轨道翻页由它接管，
    /// 滚动请求转成 WM_VSCROLL / WM_HSCROLL 发给列表，所以列表的滚动状态机仍是原生的。</summary>
    internal sealed class ScrollBarOverlay : Control
    {
        private readonly HeaderListView owner;
        private readonly bool vertical;
        private string lastSig;
        private bool hoverThumb;
        private bool pressed;
        private bool dragging;
        private int dragStartCursor;
        private int dragStartThumbTop;
        private int dragCapsuleLen;
        private int dragTrackLo, dragTrackHi;
        private int repeatPart;
        private bool repeatFirst;
        private System.Windows.Forms.Timer repeatTimer;

        private const int WM_VSCROLL = 0x0115;
        private const int WM_HSCROLL = 0x0114;
        private const int WM_MOUSEWHEEL = 0x020A;
        private const int SB_HORZ = 0;
        private const int SB_VERT = 1;
        private const int SB_LINEUP = 0;
        private const int SB_LINEDOWN = 1;
        private const int SB_PAGEUP = 2;
        private const int SB_PAGEDOWN = 3;
        private const int SB_THUMBTRACK = 5;
        private const int SB_ENDSCROLL = 8;

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern bool GetScrollInfo(IntPtr hWnd, int nBar, ref SCROLLINFO si);
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        [StructLayout(LayoutKind.Sequential)]
        internal struct SCROLLINFO
        {
            public uint cbSize;
            public uint fMask;
            public int nMin, nMax, nPage, nPos, nTrackPos;
        }

        private struct Geom
        {
            public bool valid;
            public Rectangle bar;        // 控制内坐标的整条区（竖条不含底部角落方块）
            public Rectangle thumb;      // 自绘胶囊矩形（控制内坐标）
            public int arrow;            // 两端箭头区尺寸
        }

        public ScrollBarOverlay(HeaderListView owner, bool vertical)
        {
            this.owner = owner;
            this.vertical = vertical;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style |= 0x04000000;   // WS_CLIPSIBLINGS
                return cp;
            }
        }

        /// <summary>列表滚动/显隐/换主题后由 HeaderListView 调：布局签名变了（或强制）才重画。</summary>
        internal void RefreshState(bool force)
        {
            if (IsDisposed) return;
            string sig = owner.BarSignature(vertical);
            if (sig == lastSig && !force) return;
            lastSig = sig;
            Invalidate();
        }

        private Geom ComputeGeom()
        {
            Geom g = new Geom();
            if (!owner.IsHandleCreated) return g;
            HeaderListView.BarLayout bl = owner.GetBarLayout(vertical);
            if (!bl.visible) return g;
            int size = vertical ? ClientSize.Width : ClientSize.Height;
            int full = vertical ? ClientSize.Height : ClientSize.Width;
            if (size <= 0 || full <= 0) return g;
            Rectangle bar;
            if (vertical)
            {
                bool hasH = owner.GetBarLayout(false).visible;
                int sbh = hasH ? GetSystemMetrics(3) : 0;   // SM_CYHSCROLL
                bar = new Rectangle(0, 0, size, Math.Max(0, full - sbh));
            }
            else
            {
                bar = new Rectangle(0, 0, full, size);
            }
            if (bar.Width <= 0 || bar.Height <= 0) return g;
            int a = Math.Min(bl.arrow, (vertical ? bar.Height : bar.Width) / 3);
            g.bar = bar;
            g.arrow = a;

            Rectangle nt = new Rectangle(bl.thumb.X - bl.bar.X, bl.thumb.Y - bl.bar.Y, bl.thumb.Width, bl.thumb.Height);
            int pad = Math.Max(2, Dpi.Scale(2));           // 100% 下 17px 轨道里的胶囊宽 13px，更好抓
            int thickness = Math.Max(Dpi.Scale(7), size - 2 * pad);
            int minLen = Dpi.Scale(26);
            if (vertical)
            {
                int len = Math.Max(minLen, nt.Height);
                int y = nt.Top - (len - nt.Height) / 2;
                int lo = bar.Top + a, hi = bar.Bottom - a - len;
                if (hi < lo) hi = lo;
                if (y < lo) y = lo;
                if (y > hi) y = hi;
                int x = bar.Left + (bar.Width - thickness) / 2;
                g.thumb = new Rectangle(x, y, thickness, len);
            }
            else
            {
                int len = Math.Max(minLen, nt.Width);
                int x = nt.Left - (len - nt.Width) / 2;
                int lo = bar.Left + a, hi = bar.Right - a - len;
                if (hi < lo) hi = lo;
                if (x < lo) x = lo;
                if (x > hi) x = hi;
                int y = bar.Top + (bar.Height - thickness) / 2;
                g.thumb = new Rectangle(x, y, len, thickness);
            }
            g.valid = true;
            return g;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            try
            {
                Graphics g = e.Graphics;
                Geom gm = ComputeGeom();
                using (SolidBrush track = new SolidBrush(Theme.ScrollTrack))
                    g.FillRectangle(track, ClientRectangle);     // 竖条多出来的一截正好是两滚动条之间的角落方块
                if (!gm.valid) return;
                g.SmoothingMode = SmoothingMode.AntiAlias;

                using (Pen edge = new Pen(Theme.ScrollBorder))
                {
                    if (vertical) g.DrawLine(edge, 0, 0, 0, gm.bar.Bottom - 1);
                    else g.DrawLine(edge, 0, 0, gm.bar.Right - 1, 0);
                }

                GraphicsState st = g.Save();
                try
                {
                    g.SetClip(gm.bar, CombineMode.Intersect);
                    int a = gm.arrow;
                    if (a > 0)
                    {
                        float pw = Math.Max(1.4f, 1.5f * Dpi.Factor);
                        using (Pen ap = new Pen(Theme.ScrollArrow, pw))
                        {
                            ap.StartCap = LineCap.Round;
                            ap.EndCap = LineCap.Round;
                            ap.LineJoin = LineJoin.Round;
                            if (vertical)
                            {
                                int cx = gm.bar.Left + gm.bar.Width / 2;
                                DrawChevron(g, ap, cx, gm.bar.Top + a / 2, 0, a);
                                DrawChevron(g, ap, cx, gm.bar.Bottom - a / 2, 1, a);
                            }
                            else
                            {
                                int cy = gm.bar.Top + gm.bar.Height / 2;
                                DrawChevron(g, ap, gm.bar.Left + a / 2, cy, 2, a);
                                DrawChevron(g, ap, gm.bar.Right - a / 2, cy, 3, a);
                            }
                        }
                    }

                    Color col = (pressed || dragging) ? Theme.ScrollThumbPressed : (hoverThumb ? Theme.ScrollThumbHover : Theme.ScrollThumb);
                    FillCapsule(g, gm.thumb, col);
                }
                finally { g.Restore(st); }
            }
            catch { }
        }

        private static void DrawChevron(Graphics g, Pen pen, int cx, int cy, int dir, int box)
        {
            float h = Math.Max(2.4f, box * 0.20f);
            float s = h * 0.55f;
            PointF[] pts;
            if (dir == 0)
                pts = new PointF[] { new PointF(cx - h, cy + s), new PointF(cx, cy - s), new PointF(cx + h, cy + s) };
            else if (dir == 1)
                pts = new PointF[] { new PointF(cx - h, cy - s), new PointF(cx, cy + s), new PointF(cx + h, cy - s) };
            else if (dir == 2)
                pts = new PointF[] { new PointF(cx + s, cy - h), new PointF(cx - s, cy), new PointF(cx + s, cy + h) };
            else
                pts = new PointF[] { new PointF(cx - s, cy - h), new PointF(cx + s, cy), new PointF(cx - s, cy + h) };
            g.DrawLines(pen, pts);
        }

        private static void FillCapsule(Graphics g, Rectangle r, Color color)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            float d = Math.Min(r.Width, r.Height);
            using (GraphicsPath path = new GraphicsPath())
            using (SolidBrush br = new SolidBrush(color))
            {
                path.AddArc(r.X, r.Y, d, d, 180f, 90f);
                path.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
                path.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
                path.CloseFigure();
                g.FillPath(br, path);
            }
        }

        // ---- 鼠标交互 ----
        // 命中分区：0 无 / 1 滑块 / 2 滑块之前（上/左）/ 3 滑块之后（下/右）/ 4 减箭头 / 5 加箭头
        private int PartAt(Point p, Geom gm)
        {
            if (!gm.valid) return 0;
            if (gm.thumb.Contains(p)) return 1;
            int c = vertical ? p.Y : p.X;
            int lo = vertical ? gm.bar.Top : gm.bar.Left;
            int hi = vertical ? gm.bar.Bottom : gm.bar.Right;
            if (gm.arrow > 0)
            {
                if (c < lo + gm.arrow) return 4;
                if (c >= hi - gm.arrow) return 5;
            }
            int t0 = vertical ? gm.thumb.Top : gm.thumb.Left;
            int t1 = vertical ? gm.thumb.Bottom : gm.thumb.Right;
            return c < t0 ? 2 : (c > t1 ? 3 : 1);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            try
            {
                Point p = PointToClient(Cursor.Position);
                bool hv = ComputeGeom().thumb.Contains(p);
                if (hv != hoverThumb) { hoverThumb = hv; Invalidate(); }
            }
            catch { }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) { DoDrag(e); return; }
            bool hv = ComputeGeom().thumb.Contains(e.Location);
            if (hv != hoverThumb) { hoverThumb = hv; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverThumb && !dragging && !pressed) { hoverThumb = false; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Geom gm = ComputeGeom();
            if (!gm.valid) return;
            int part = PartAt(e.Location, gm);
            if (part == 1)
            {
                dragging = true;
                pressed = true;
                hoverThumb = true;
                dragStartCursor = vertical ? e.Y : e.X;
                dragStartThumbTop = vertical ? gm.thumb.Top : gm.thumb.Left;
                dragCapsuleLen = vertical ? gm.thumb.Height : gm.thumb.Width;
                dragTrackLo = (vertical ? gm.bar.Top : gm.bar.Left) + gm.arrow;
                dragTrackHi = (vertical ? gm.bar.Bottom : gm.bar.Right) - gm.arrow;
                Capture = true;
                Invalidate();
            }
            else if (part >= 2)
            {
                pressed = true;
                Capture = true;
                Invalidate();
                DoPart(part);
                StartRepeat(part);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            StopRepeat();
            if (dragging || pressed)
            {
                bool wasDragging = dragging;
                dragging = false;
                pressed = false;
                Capture = false;
                if (wasDragging)
                {
                    try { SendMessage(owner.Handle, vertical ? WM_VSCROLL : WM_HSCROLL, (IntPtr)SB_ENDSCROLL, IntPtr.Zero); } catch { }
                }
                hoverThumb = ComputeGeom().thumb.Contains(PointToClient(Cursor.Position));
                owner.SyncOverlays(true);
                Invalidate();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            // 鼠标停在滚动条上滚滚轮：转发给列表，行为和停在列表上一致
            try
            {
                Point sp = PointToScreen(e.Location);
                IntPtr lp = (IntPtr)((sp.Y << 16) | (sp.X & 0xFFFF));
                SendMessage(owner.Handle, WM_MOUSEWHEEL, (IntPtr)(e.Delta << 16), lp);
            }
            catch { }
            owner.SyncOverlays(false);
        }

        private void DoPart(int part)
        {
            int code;
            if (part == 4) code = SB_LINEUP;          // SB_LINELEFT
            else if (part == 5) code = SB_LINEDOWN;   // SB_LINERIGHT
            else if (part == 2) code = SB_PAGEUP;     // SB_PAGELEFT
            else if (part == 3) code = SB_PAGEDOWN;   // SB_PAGERIGHT
            else return;
            try { SendMessage(owner.Handle, vertical ? WM_VSCROLL : WM_HSCROLL, (IntPtr)code, IntPtr.Zero); } catch { }
            owner.SyncOverlays(false);
        }

        private void StartRepeat(int part)
        {
            StopRepeat();
            repeatPart = part;
            repeatFirst = true;
            repeatTimer = new System.Windows.Forms.Timer();
            repeatTimer.Interval = 400;
            repeatTimer.Tick += (s, e) =>
            {
                if (repeatTimer != null && repeatFirst)
                {
                    repeatFirst = false;
                    repeatTimer.Interval = 70;
                }
                DoPart(repeatPart);
            };
            repeatTimer.Start();
        }

        private void StopRepeat()
        {
            try
            {
                if (repeatTimer != null) { repeatTimer.Stop(); repeatTimer.Dispose(); repeatTimer = null; }
            }
            catch { }
        }

        private void DoDrag(MouseEventArgs e)
        {
            int trackLen = dragTrackHi - dragTrackLo;
            int travel = trackLen - dragCapsuleLen;
            if (travel <= 0) return;
            int cur = vertical ? e.Y : e.X;
            float f = (float)(dragStartThumbTop + (cur - dragStartCursor) - dragTrackLo) / travel;
            if (f < 0f) f = 0f;
            if (f > 1f) f = 1f;
            if (vertical)
            {
                SCROLLINFO si = new SCROLLINFO();
                si.cbSize = (uint)Marshal.SizeOf(typeof(SCROLLINFO));
                si.fMask = 0x17;
                if (!GetScrollInfo(owner.Handle, SB_VERT, ref si)) return;
                int maxPos = si.nMax - si.nMin - Math.Max(0, si.nPage - 1);
                if (maxPos <= 0) return;
                int targetRow = si.nMin + (int)Math.Round(f * maxPos);
                owner.ScrollVertToRow(targetRow);
                owner.SyncOverlays(true);
            }
            else
            {
                owner.ScrollHorzToFraction(f);
                owner.SyncOverlays(true);
            }
        }
    }
}
