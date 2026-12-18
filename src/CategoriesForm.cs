using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace EveryNothing
{
    /// <summary>编辑分类筛选：左侧单选分类（可上下移动排序），右侧多行编辑该分类的文件类型；保存时去重并排序后写入 config.json。</summary>
    internal sealed class CategoriesForm : Form
    {
        private readonly Config cfg;
        private readonly List<FileCategory> cats = new List<FileCategory>();
        private readonly ListBox list;
        private readonly TextBox memo;
        private readonly Button up, down;
        private bool loading;

        public CategoriesForm(Config config)
        {
            cfg = config;
            foreach (FileCategory c in cfg.Categories) cats.Add(new FileCategory(c.Name, c.Patterns));

            Text = "编辑分类筛选";
            Font = SystemFonts.MessageBoxFont;
            // 96 DPI 设计，高 DPI 下由 Dpi.Scale 换算 + 相对布局适配
            AutoScaleMode = AutoScaleMode.None;
            AutoScroll = true;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = Dpi.Scale(new Size(700, 470));

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(12, 10, 12, 10);
            root.ColumnCount = 2;
            root.RowCount = 2;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26F));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 74F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // ---- 左：分类列表 + 排序按钮 ----
            TableLayoutPanel left = new TableLayoutPanel();
            left.Dock = DockStyle.Fill;
            left.ColumnCount = 1;
            left.RowCount = 3;
            left.Margin = new Padding(0, 0, 8, 0);
            left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label l1 = new Label();
            l1.Text = "分类（顺序即菜单栏顺序）：";
            l1.AutoSize = true;
            l1.Margin = new Padding(0, 0, 0, 4);
            left.Controls.Add(l1, 0, 0);

            list = new ListBox();
            list.Dock = DockStyle.Fill;
            list.IntegralHeight = false;
            list.SelectionMode = SelectionMode.One;
            foreach (FileCategory c in cats) list.Items.Add(c.Name);
            list.SelectedIndexChanged += (s, e) => OnCategoryChanged();
            list.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Up && e.Control) { MoveItem(-1); e.Handled = true; }
                else if (e.KeyCode == Keys.Down && e.Control) { MoveItem(1); e.Handled = true; }
            };
            left.Controls.Add(list, 0, 1);

            FlowLayoutPanel sortButtons = new FlowLayoutPanel();
            sortButtons.Dock = DockStyle.Fill;
            sortButtons.AutoSize = true;
            sortButtons.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            sortButtons.WrapContents = false;
            sortButtons.Margin = new Padding(0, 6, 0, 0);
            up = new Button();
            up.Text = "▲ 上移";
            up.AutoSize = false;
            up.Size = new Size(Dpi.Scale(78), Dpi.Scale(28));
            up.Margin = new Padding(0, 0, 6, 0);
            up.Click += (s, e) => MoveItem(-1);
            sortButtons.Controls.Add(up);
            down = new Button();
            down.Text = "▼ 下移";
            down.AutoSize = false;
            down.Size = new Size(Dpi.Scale(78), Dpi.Scale(28));
            down.Margin = new Padding(0);
            down.Click += (s, e) => MoveItem(1);
            sortButtons.Controls.Add(down);
            left.Controls.Add(sortButtons, 0, 2);
            root.Controls.Add(left, 0, 0);

            // ---- 右：类型编辑 ----
            TableLayoutPanel right = new TableLayoutPanel();
            right.Dock = DockStyle.Fill;
            right.ColumnCount = 1;
            right.RowCount = 2;
            right.Margin = new Padding(0);
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            Label l2 = new Label();
            l2.Text = "文件类型（每行一个或多个用分号 ; 分隔，如 *.cs  *.java）：";
            l2.AutoSize = true;
            l2.Margin = new Padding(0, 0, 0, 4);
            right.Controls.Add(l2, 0, 0);

            memo = new TextBox();
            memo.Dock = DockStyle.Fill;
            memo.Multiline = true;
            memo.AcceptsReturn = true;
            memo.ScrollBars = ScrollBars.Vertical;
            memo.Font = new Font("Consolas", 10f);
            memo.MaxLength = 0;
            right.Controls.Add(memo, 0, 1);
            root.Controls.Add(right, 1, 0);

            // ---- 底部：提示 + 保存/取消 ----
            TableLayoutPanel bottom = new TableLayoutPanel();
            bottom.Dock = DockStyle.Fill;
            bottom.ColumnCount = 2;
            bottom.RowCount = 1;
            bottom.Margin = new Padding(0, 8, 0, 0);
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label tip = new Label();
            tip.AutoSize = true;
            tip.MaximumSize = new Size(Dpi.Scale(440), 0);
            tip.Anchor = AnchorStyles.Left;
            tip.ForeColor = Color.Gray;
            tip.Text = "「其他」留空 = 其余分类之外的全部文件。保存时自动去重、排序并写入 config.json。列表内按 Ctrl+↑/↓ 也可移动排序。";
            bottom.Controls.Add(tip, 0, 0);

            FlowLayoutPanel okCancel = new FlowLayoutPanel();
            okCancel.AutoSize = true;
            okCancel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            okCancel.WrapContents = false;
            okCancel.Anchor = AnchorStyles.Right;
            okCancel.Margin = new Padding(0);
            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.AutoSize = false;
            cancel.Size = new Size(Dpi.Scale(84), Dpi.Scale(28));
            cancel.Margin = new Padding(Dpi.Scale(6), 0, 0, 0);
            cancel.DialogResult = DialogResult.Cancel;
            okCancel.Controls.Add(cancel);
            Button ok = new Button();
            ok.Text = "保存";
            ok.AutoSize = false;
            ok.Size = new Size(Dpi.Scale(84), Dpi.Scale(28));
            ok.Margin = new Padding(0);
            ok.Click += (s, e) => SaveAndClose();
            okCancel.Controls.Add(ok);
            bottom.Controls.Add(okCancel, 1, 0);

            root.Controls.Add(bottom, 0, 1);
            root.SetColumnSpan(bottom, 2);

            Controls.Add(root);

            AcceptButton = ok;
            CancelButton = cancel;

            if (Theme.Dark) Theme.StyleDialog(this);

            loading = true;
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            loading = false;
            lastIndex = list.SelectedIndex;
            LoadMemo(lastIndex);
            UpdateButtons();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeTheme.SetTitleBarDark(Handle, Theme.Dark);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            OptionsForm.ClampToScreen(this);
        }

        private void SaveCurrentMemo()
        {
            int i = list.SelectedIndex;
            if (i < 0 || i >= cats.Count) return;
            cats[i].Patterns = memo.Text ?? "";
        }

        private void LoadMemo(int i)
        {
            if (i < 0 || i >= cats.Count) { memo.Text = ""; return; }
            bool wasLoading = loading;
            loading = true;
            memo.Text = Config.PatternsToLines(cats[i].Patterns);
            loading = wasLoading;
        }

        private void OnCategoryChanged()
        {
            if (loading) return;
            // 切换前把当前编辑框内容存回刚离开的分类
            if (lastIndex >= 0 && lastIndex < cats.Count)
                cats[lastIndex].Patterns = memo.Text ?? "";
            lastIndex = list.SelectedIndex;
            LoadMemo(lastIndex);
            UpdateButtons();
        }

        private int lastIndex = -1;

        private void UpdateButtons()
        {
            int i = list.SelectedIndex;
            up.Enabled = i > 0;
            down.Enabled = i >= 0 && i < list.Items.Count - 1;
        }

        private void MoveItem(int delta)
        {
            int i = list.SelectedIndex;
            int j = i + delta;
            if (i < 0 || j < 0 || j >= cats.Count) return;
            SaveCurrentMemo();
            FileCategory a = cats[i];
            cats[i] = cats[j];
            cats[j] = a;
            // 更新列表项、选中项期间屏蔽 SelectedIndexChanged，避免把当前编辑框内容误存到刚换位的分类上
            loading = true;
            try
            {
                list.Items[i] = cats[i].Name;
                list.Items[j] = cats[j].Name;
                list.SelectedIndex = j;
                lastIndex = j;
            }
            finally { loading = false; }
            LoadMemo(j);
            UpdateButtons();
        }

        private void SaveAndClose()
        {
            SaveCurrentMemo();
            for (int i = 0; i < cats.Count; i++)
                cats[i].Patterns = Config.NormalizePatterns(cats[i].Patterns);
            cfg.Categories = cats;
            Config.SaveCategoriesJson(cfg.Categories);
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}