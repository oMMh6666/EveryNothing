using System;
using System.Drawing;

namespace EveryNothing
{
    /// <summary>DPI 缩放换算：界面以 96 DPI（100%）为设计基准，运行时按系统 DPI 放大。
    /// 界面全部使用相对布局（Dock/TableLayoutPanel/AutoSize）+ 这里的换算，保证 150%/200% 下不挤压。</summary>
    internal static class Dpi
    {
        private static float factor;

        /// <summary>当前缩放系数（1.0 = 100%，1.5 = 150%，2.0 = 200%）。</summary>
        public static float Factor
        {
            get
            {
                float f = factor;
                if (f > 0f) return f;
                try
                {
                    using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) f = g.DpiX / 96f;
                }
                catch { f = 1f; }
                if (f < 0.5f || f > 4f) f = 1f;
                factor = f;
                return f;
            }
        }

        public static int Scale(int v) { return (int)Math.Round(v * Factor); }
        public static int Unscale(int v) { return (int)Math.Round(v / Factor); }
        public static Size Scale(Size s) { return new Size(Scale(s.Width), Scale(s.Height)); }

        public static Rectangle Scale(Rectangle r)
        {
            return new Rectangle(Scale(r.X), Scale(r.Y), Scale(r.Width), Scale(r.Height));
        }

        /// <summary>把窗口矩形换算回 96 DPI 基准值，便于写进配置文件（换显示器/换缩放比例后仍合适）。</summary>
        public static Rectangle Unscale(Rectangle r)
        {
            if (Factor == 1f) return r;
            return new Rectangle(Unscale(r.X), Unscale(r.Y), Unscale(r.Width), Unscale(r.Height));
        }
    }
}