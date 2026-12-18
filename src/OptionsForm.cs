using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace EveryNothing
{
    internal sealed class OptionsForm : Form
    {
        private readonly Config cfg;
        private readonly FileIndex index;
        private readonly ListBox list;
        private readonly NumericUpDown minutes;
        private readonly NumericUpDown scanThreads;
        private readonly NumericUpDown searchThreads;
        private readonly CheckBox scanOnStart;
        private readonly CheckBox matchPath;
        private readonly CheckBox showStatus;
        private readonly TextBox filterBox;
        private readonly List<string> roots;

        public bool NeedsRebuild;

        public OptionsForm(Config config, FileIndex idx)
        {
            cfg = config;
            index = idx;
            roots = new List<string>(cfg.Roots);

            Text = "选项";
            Font = SystemFonts.MessageBoxFont;
            // 96 DPI 设计，高 DPI 下由 Dpi.Scale 换算 + 相对布局适配
            AutoScaleMode = AutoScaleMode.None;
            AutoScroll = true;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = Dpi.Scale(new Size(660, 560));

            // 全部使用 TableLayoutPanel 相对布局：标签按文字自适应，输入框单独一列，任何 DPI 下都不会互相压住
            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(12, 10, 12, 10);
            root.ColumnCount = 2;
            root.RowCount = 9;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            for (int i = 1; i < 9; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // ---- 索引目录 ----
            GroupBox gb = new GroupBox();
            gb.Text = "索引目录（支持网络盘符如 W:\\ 和 UNC 路径 \\\\server\\share）";
            gb.Dock = DockStyle.Fill;
            gb.Padding = new Padding(10, 4, 10, 8);
            gb.MinimumSize = new Size(0, Dpi.Scale(220));

            TableLayoutPanel gl = new TableLayoutPanel();
            gl.Dock = DockStyle.Fill;
            gl.ColumnCount = 2;
            gl.RowCount = 2;
            gl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            gl.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            gl.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            gl.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            list = new ListBox();
            list.Dock = DockStyle.Fill;
            list.IntegralHeight = false;
            list.SelectionMode = SelectionMode.One;
            list.Margin = new Padding(0, 0, 8, 0);
            foreach (string r in roots) list.Items.Add(r);
            gl.Controls.Add(list, 0, 0);

            FlowLayoutPanel rootButtons = new FlowLayoutPanel();
            rootButtons.FlowDirection = FlowDirection.TopDown;
            rootButtons.WrapContents = false;
            rootButtons.AutoSize = true;
            rootButtons.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            rootButtons.Margin = new Padding(0);
            rootButtons.Controls.Add(MakeButton("添加…", (s, e) => AddRoot()));
            rootButtons.Controls.Add(MakeButton("移除", (s, e) =>
            {
                if (list.SelectedIndex >= 0)
                {
                    roots.RemoveAt(list.SelectedIndex);
                    list.Items.RemoveAt(list.SelectedIndex);
                    NeedsRebuild = true;
                }
            }));
            rootButtons.Controls.Add(MakeButton("上移", (s, e) => MoveRoot(-1)));
            rootButtons.Controls.Add(MakeButton("下移", (s, e) => MoveRoot(1)));
            gl.Controls.Add(rootButtons, 1, 0);

            Label tip = new Label();
            tip.AutoSize = true;
            tip.MaximumSize = new Size(Dpi.Scale(580), 0);
            tip.ForeColor = Color.Gray;
            tip.Margin = new Padding(0, 6, 0, 0);
            tip.Text = "提示：只索引这些目录；网络盘越深越慢，建议只加真正需要的顶层目录。";
            gl.Controls.Add(tip, 0, 1);
            gl.SetColumnSpan(tip, 2);

            gb.Controls.Add(gl);
            root.Controls.Add(gb, 0, 0);
            root.SetColumnSpan(gb, 2);

            // ---- 刷新间隔 / 线程 ----
            root.Controls.Add(RowLabel("自动增量刷新间隔（分钟，0 = 关闭）："), 0, 1);
            minutes = MakeNumeric(0, 1440, cfg.RefreshMinutes);
            root.Controls.Add(minutes, 1, 1);

            root.Controls.Add(RowLabel("扫描并发线程（0 = 自动；网络盘建议 8~16）："), 0, 2);
            scanThreads = MakeNumeric(0, 64, cfg.ScanThreads);
            root.Controls.Add(scanThreads, 1, 2);

            root.Controls.Add(RowLabel("搜索线程（0 = 自动 = CPU 核心数）："), 0, 3);
            searchThreads = MakeNumeric(0, 64, cfg.SearchThreads);
            root.Controls.Add(searchThreads, 1, 3);

            scanOnStart = new CheckBox();
            scanOnStart.Text = "启动时自动刷新索引";
            scanOnStart.AutoSize = true;
            scanOnStart.Checked = cfg.ScanOnStart;
            scanOnStart.Margin = new Padding(3, 6, 3, 2);
            root.Controls.Add(scanOnStart, 0, 4);
            root.SetColumnSpan(scanOnStart, 2);

            matchPath = new CheckBox();
            matchPath.Text = "搜索时默认匹配完整路径";
            matchPath.AutoSize = true;
            matchPath.Checked = cfg.MatchPath;
            matchPath.Margin = new Padding(3, 4, 3, 2);
            root.Controls.Add(matchPath, 0, 5);

            showStatus = new CheckBox();
            showStatus.Text = "显示状态栏";
            showStatus.AutoSize = true;
            showStatus.Checked = cfg.ShowStatusBar;
            showStatus.Margin = new Padding(3, 4, 3, 2);
            root.Controls.Add(showStatus, 1, 5);

            root.Controls.Add(RowLabel("过滤（不显示的名称，分号 ; 分隔，支持 * ?）："), 0, 6);
            filterBox = new TextBox();
            filterBox.Dock = DockStyle.Fill;
            filterBox.Margin = new Padding(3, 4, 3, 2);
            filterBox.Text = cfg.Filter ?? "";
            root.Controls.Add(filterBox, 1, 6);

            string info = "当前索引：" + (idx != null ? idx.Count.ToString("N0") + " 项" : "（空）")
                + "    索引文件：" + (File.Exists(Config.IndexPath) ? (new FileInfo(Config.IndexPath).Length / 1048576) + " MB" : "无");
            Label l3 = new Label();
            l3.Text = info;
            l3.AutoSize = false;
            l3.Dock = DockStyle.Fill;
            l3.Height = Dpi.Scale(20);
            l3.ForeColor = Color.Gray;
            l3.Margin = new Padding(3, 8, 3, 2);
            root.Controls.Add(l3, 0, 7);
            root.SetColumnSpan(l3, 2);

            FlowLayoutPanel okCancel = new FlowLayoutPanel();
            okCancel.Dock = DockStyle.Fill;
            okCancel.FlowDirection = FlowDirection.RightToLeft;
            okCancel.WrapContents = false;
            okCancel.AutoSize = true;
            okCancel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            okCancel.Margin = new Padding(0, 6, 0, 0);
            Button cancel = MakeButton("取消", null);
            cancel.DialogResult = DialogResult.Cancel;
            okCancel.Controls.Add(cancel);
            Button ok = MakeButton("确定", (s, e) => Apply());
            ok.DialogResult = DialogResult.OK;
            okCancel.Controls.Add(ok);
            root.Controls.Add(okCancel, 0, 8);
            root.SetColumnSpan(okCancel, 2);

            Controls.Add(root);

            AcceptButton = ok;
            CancelButton = cancel;

            if (Theme.Dark) Theme.StyleDialog(this);
        }

        private static Label RowLabel(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Anchor = AnchorStyles.Left;
            l.Margin = new Padding(3, 6, 10, 2);
            return l;
        }

        private static NumericUpDown MakeNumeric(int min, int max, int value)
        {
            NumericUpDown n = new NumericUpDown();
            n.Width = Dpi.Scale(84);
            n.Anchor = AnchorStyles.Left;
            n.Margin = new Padding(3, 4, 3, 2);
            n.Minimum = min;
            n.Maximum = max;
            n.Value = Math.Max(min, Math.Min(max, value));
            return n;
        }

        private static Button MakeButton(string text, EventHandler onClick)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = false;
            b.Size = new Size(Dpi.Scale(92), Dpi.Scale(28));
            b.Margin = new Padding(0, 0, 0, Dpi.Scale(6));
            if (onClick != null) b.Click += onClick;
            return b;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeTheme.SetTitleBarDark(Handle, Theme.Dark);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            ClampToScreen(this);
        }

        /// <summary>高 DPI 下对话框会按比例变大，若超出屏幕工作区就收敛到工作区内（配合 AutoScroll 仍可操作）。</summary>
        internal static void ClampToScreen(Form f)
        {
            try
            {
                Rectangle wa = Screen.FromControl(f).WorkingArea;
                int chromeW = f.Width - f.ClientSize.Width;
                int chromeH = f.Height - f.ClientSize.Height;
                int maxW = Math.Max(Dpi.Scale(320), wa.Width - Dpi.Scale(16) - chromeW);
                int maxH = Math.Max(Dpi.Scale(240), wa.Height - Dpi.Scale(16) - chromeH);
                int w = Math.Min(f.ClientSize.Width, maxW);
                int h = Math.Min(f.ClientSize.Height, maxH);
                if (w != f.ClientSize.Width || h != f.ClientSize.Height)
                {
                    f.ClientSize = new Size(w, h);
                    f.Location = new Point(wa.Left + (wa.Width - f.Width) / 2, wa.Top + (wa.Height - f.Height) / 2);
                }
            }
            catch { }
        }

        private void MoveRoot(int delta)
        {
            int i = list.SelectedIndex;
            int j = i + delta;
            if (i < 0 || j < 0 || j >= roots.Count) return;
            string a = roots[i];
            roots[i] = roots[j];
            roots[j] = a;
            list.Items[i] = roots[i];
            list.Items[j] = roots[j];
            list.SelectedIndex = j;
        }

        private void AddRoot()
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择要建立索引的目录（网络盘请先映射好盘符）";
                dlg.ShowNewFolderButton = false;
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    string p = dlg.SelectedPath;
                    if (!p.EndsWith("\\")) p += "\\";
                    bool dup = false;
                    foreach (string r in roots)
                        if (string.Equals(r, p, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                    if (!dup)
                    {
                        roots.Add(p);
                        list.Items.Add(p);
                        NeedsRebuild = true;
                    }
                }
            }
        }

        private void Apply()
        {
            List<string> before = new List<string>(cfg.Roots);
            cfg.Roots = new List<string>(roots);
            cfg.RefreshMinutes = (int)minutes.Value;
            cfg.ScanThreads = (int)scanThreads.Value;
            cfg.SearchThreads = (int)searchThreads.Value;
            cfg.ScanOnStart = scanOnStart.Checked;
            cfg.MatchPath = matchPath.Checked;
            cfg.ShowStatusBar = showStatus.Checked;
            cfg.Filter = (filterBox.Text ?? "").Trim();

            if (before.Count != cfg.Roots.Count) NeedsRebuild = true;
            else
            {
                for (int i = 0; i < before.Count; i++)
                    if (!string.Equals(before[i], cfg.Roots[i], StringComparison.OrdinalIgnoreCase)) { NeedsRebuild = true; break; }
            }
            cfg.Save();
        }
    }
}