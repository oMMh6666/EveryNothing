using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace EveryNothing
{
    /// <summary>浅色/深色主题：自动跟随 Windows 的“应用模式”设置。</summary>
    internal static class Theme
    {
        public static bool Dark;

        public static bool SystemPrefersDark()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("AppsUseLightTheme");
                        if (v is int) return (int)v == 0;
                    }
                }
            }
            catch { }
            return false;
        }

        
        // ---- 颜色 ----
        public static Color WindowBack { get { return Dark ? Color.FromArgb(32, 32, 32) : Color.White; } }
        public static Color PanelBack { get { return Dark ? Color.FromArgb(43, 43, 43) : SystemColors.Control; } }
        public static Color PanelText { get { return Dark ? Color.FromArgb(230, 230, 230) : SystemColors.ControlText; } }
        public static Color InputBack { get { return Dark ? Color.FromArgb(51, 51, 51) : Colors.LightInput; } }
        public static Color InputText { get { return Dark ? Color.FromArgb(235, 235, 235) : SystemColors.WindowText; } }
        public static Color SearchBorder { get { return Dark ? Color.FromArgb(85, 85, 85) : Color.FromArgb(190, 190, 190); } }
        public static Color MagnifierColor { get { return Dark ? Color.FromArgb(160, 160, 160) : Color.FromArgb(110, 110, 110); } }
        public static Color MenuBack { get { return Dark ? Color.FromArgb(43, 43, 43) : SystemColors.Menu; } }
        public static Color MenuHover { get { return Dark ? Color.FromArgb(62, 62, 62) : Color.FromArgb(204, 232, 255); } }
        public static Color MenuBorder { get { return Dark ? Color.FromArgb(85, 85, 85) : Color.FromArgb(200, 200, 200); } }
        public static Color Separator { get { return Dark ? Color.FromArgb(74, 74, 74) : Color.FromArgb(190, 190, 190); } }
        public static Color ButtonBack { get { return Dark ? Color.FromArgb(60, 60, 60) : SystemColors.Control; } }
        public static Color ButtonBorder { get { return Dark ? Color.FromArgb(90, 90, 90) : Color.FromArgb(160, 160, 160); } }

        // ---- 列表自绘滚动条（HeaderListView 在非客户区绘制） ----
        public static Color ScrollTrack { get { return Dark ? Color.FromArgb(38, 38, 38) : Color.FromArgb(243, 243, 243); } }
        public static Color ScrollBorder { get { return Dark ? Color.FromArgb(58, 58, 58) : Color.FromArgb(214, 214, 214); } }
        public static Color ScrollThumb { get { return Dark ? Color.FromArgb(98, 98, 98) : Color.FromArgb(186, 186, 186); } }
        public static Color ScrollThumbHover { get { return Dark ? Color.FromArgb(130, 130, 130) : Color.FromArgb(158, 158, 158); } }
        public static Color ScrollThumbPressed { get { return Dark ? Color.FromArgb(164, 164, 164) : Color.FromArgb(126, 126, 126); } }
        public static Color ScrollArrow { get { return Dark ? Color.FromArgb(126, 126, 126) : Color.FromArgb(132, 132, 132); } }

        public static class Colors
        {
            public static readonly Color LightInput = SystemColors.Window;
        }

        public static ToolStripRenderer CreateRenderer()
        {
            if (Dark) return new DarkRenderer();
            return new ToolStripProfessionalRenderer();
        }

        public static void StyleMenus(Control root, ToolStripRenderer renderer)
        {
            MenuStrip ms = root as MenuStrip;
            if (ms != null)
            {
                ms.Renderer = renderer;
                ms.BackColor = MenuBack;
                ms.ForeColor = PanelText;
                StyleItems(ms.Items);
            }
            StatusStrip ss = root as StatusStrip;
            if (ss != null)
            {
                ss.Renderer = renderer;
                ss.BackColor = PanelBack;
                ss.ForeColor = PanelText;
                foreach (ToolStripItem it in ss.Items) it.ForeColor = PanelText;
            }
        }

        public static void StyleItems(ToolStripItemCollection items)
        {
            foreach (ToolStripItem it in items)
            {
                it.ForeColor = PanelText;
                it.BackColor = MenuBack;
                ToolStripMenuItem mi = it as ToolStripMenuItem;
                if (mi != null && mi.HasDropDownItems)
                {
                    mi.DropDown.BackColor = MenuBack;
                    mi.DropDown.ForeColor = PanelText;
                    StyleItems(mi.DropDownItems);
                }
            }
        }

        public static void StyleDialog(Control root)
        {
            if (!Dark) return;
            root.BackColor = WindowBack;
            root.ForeColor = PanelText;
            foreach (Control c in root.Controls) StyleDialogControl(c);
        }

        private static void StyleDialogControl(Control c)
        {
            Color parentBack = c.Parent != null ? c.Parent.BackColor : WindowBack;
            if (c is GroupBox)
            {
                c.BackColor = PanelBack;
                c.ForeColor = PanelText;
            }
            else if (c is Label || c is CheckBox || c is RadioButton)
            {
                c.BackColor = parentBack;
                c.ForeColor = PanelText;
            }
            else if (c is ComboBox)
            {
                ComboBox cb = (ComboBox)c;
                cb.FlatStyle = FlatStyle.Flat;
                cb.BackColor = InputBack;
                cb.ForeColor = InputText;
            }
            else if (c is TextBoxBase || c is ListBox || c is NumericUpDown)
            {
                c.BackColor = InputBack;
                c.ForeColor = InputText;
            }
            else if (c is Button)
            {
                Button b = (Button)c;
                b.FlatStyle = FlatStyle.Flat;
                b.BackColor = ButtonBack;
                b.ForeColor = PanelText;
                b.FlatAppearance.BorderColor = ButtonBorder;
                b.UseVisualStyleBackColor = false;
            }
            foreach (Control ch in c.Controls) StyleDialogControl(ch);
        }
    }

    internal sealed class DarkColorTable : ProfessionalColorTable
    {
        private static Color C(int r, int g, int b) { return Color.FromArgb(r, g, b); }
        public override Color MenuItemSelected { get { return C(62, 62, 62); } }
        public override Color MenuItemSelectedGradientBegin { get { return C(62, 62, 62); } }
        public override Color MenuItemSelectedGradientEnd { get { return C(62, 62, 62); } }
        public override Color MenuItemBorder { get { return C(62, 62, 62); } }
        public override Color MenuBorder { get { return C(85, 85, 85); } }
        public override Color MenuStripGradientBegin { get { return C(43, 43, 43); } }
        public override Color MenuStripGradientEnd { get { return C(43, 43, 43); } }
        public override Color ToolStripDropDownBackground { get { return C(43, 43, 43); } }
        public override Color ImageMarginGradientBegin { get { return C(43, 43, 43); } }
        public override Color ImageMarginGradientMiddle { get { return C(43, 43, 43); } }
        public override Color ImageMarginGradientEnd { get { return C(43, 43, 43); } }
        public override Color SeparatorDark { get { return C(74, 74, 74); } }
        public override Color SeparatorLight { get { return C(74, 74, 74); } }
        public override Color CheckBackground { get { return C(62, 62, 62); } }
        public override Color CheckSelectedBackground { get { return C(80, 80, 80); } }
        public override Color CheckPressedBackground { get { return C(80, 80, 80); } }
        public override Color StatusStripGradientBegin { get { return C(43, 43, 43); } }
        public override Color StatusStripGradientEnd { get { return C(43, 43, 43); } }
        public override Color ToolStripBorder { get { return C(60, 60, 60); } }
        public override Color ToolStripGradientBegin { get { return C(43, 43, 43); } }
        public override Color ToolStripGradientMiddle { get { return C(43, 43, 43); } }
        public override Color ToolStripGradientEnd { get { return C(43, 43, 43); } }
        public override Color MenuItemPressedGradientBegin { get { return C(62, 62, 62); } }
        public override Color MenuItemPressedGradientEnd { get { return C(62, 62, 62); } }
        public override Color ButtonSelectedHighlight { get { return C(62, 62, 62); } }
        public override Color ButtonSelectedGradientBegin { get { return C(62, 62, 62); } }
        public override Color ButtonSelectedGradientEnd { get { return C(62, 62, 62); } }
    }

    internal sealed class DarkRenderer : ToolStripProfessionalRenderer
    {
        public DarkRenderer() : base(new DarkColorTable())
        {
            RoundedEdges = false;
        }

        // 状态栏顶边沿用主题的描边色（默认渲染器会画一条纯白细线，在深色模式下很扎眼）
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            base.OnRenderToolStripBorder(e);
            StatusStrip ss = e.ToolStrip as StatusStrip;
            if (ss != null)
            {
                using (Pen p = new Pen(Theme.ScrollBorder))
                    e.Graphics.DrawLine(p, 0, 0, e.AffectedBounds.Width, 0);
            }
        }
    }

    internal static class NativeTheme
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int index);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int index, int value);

        public static void SetTitleBarDark(IntPtr hwnd, bool dark)
        {
            try
            {
                int v = dark ? 1 : 0;
                if (DwmSetWindowAttribute(hwnd, 20, ref v, 4) != 0)
                    DwmSetWindowAttribute(hwnd, 19, ref v, 4);
            }
            catch { }
        }

        public static void SetControlTheme(IntPtr hwnd, bool dark)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                if (dark) SetWindowTheme(hwnd, "DarkMode_Explorer", null);
                else SetWindowTheme(hwnd, null, null);
            }
            catch { }
        }

        public static void SetHeaderTheme(IntPtr headerHwnd, bool dark)
        {
            if (headerHwnd == IntPtr.Zero) return;
            try
            {
                if (dark) SetWindowTheme(headerHwnd, "DarkMode_ItemsView", null);
                else SetWindowTheme(headerHwnd, null, null);
            }
            catch { }
        }

        }
}