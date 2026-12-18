using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace EveryNothing
{
    /// <summary>EXE 真实图标缓存。
    /// 图标数据不塞进主索引（会让几百 MB 的索引膨胀且破坏旧索引兼容），而是单独落在 exe 旁的
    /// EveryNothing.icons 小文件里：键 = 完整路径，值 = (修改时间, 16x16 PNG)。
    /// EXE 被替换后修改时间变化 → 下次取图标时自动重新提取并覆盖旧缓存。</summary>
    internal sealed class ExeIconCache
    {
        private sealed class Entry
        {
            public long MTime;
            public byte[] Png;
            public int ImageIndex = -1;   // 本次进程内 ImageList 的索引（首次用到时才添加）
        }

        private const int MaxEntries = 4000;
        private readonly Dictionary<string, Entry> map = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private readonly ImageList images;
        private readonly string file;
        private int unsaved;

        public ExeIconCache(ImageList images, string file)
        {
            this.images = images;
            this.file = file;
            Load();
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(file)) return;
                using (FileStream fs = File.OpenRead(file))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    byte[] magic = br.ReadBytes(8);
                    if (magic.Length < 8 || System.Text.Encoding.ASCII.GetString(magic) != "EVICON01") return;
                    int count = br.ReadInt32();
                    if (count < 0 || count > MaxEntries * 2) return;
                    for (int i = 0; i < count; i++)
                    {
                        string path = br.ReadString();
                        long mt = br.ReadInt64();
                        int len = br.ReadInt32();
                        if (len <= 0 || len > 256 * 1024) break;
                        byte[] png = br.ReadBytes(len);
                        if (png.Length != len) break;
                        if (string.IsNullOrEmpty(path)) continue;
                        Entry e = new Entry();
                        e.MTime = mt;
                        e.Png = png;
                        map[path] = e;
                        if (map.Count >= MaxEntries) break;
                    }
                }
            }
            catch { }
        }

        public void Save()
        {
            try
            {
                string tmp = file + ".tmp";
                using (FileStream fs = File.Create(tmp))
                using (BinaryWriter bw = new BinaryWriter(fs))
                {
                    bw.Write(System.Text.Encoding.ASCII.GetBytes("EVICON01"));
                    bw.Write(map.Count);
                    foreach (KeyValuePair<string, Entry> kv in map)
                    {
                        if (kv.Value == null || kv.Value.Png == null) continue;
                        bw.Write(kv.Key);
                        bw.Write(kv.Value.MTime);
                        bw.Write(kv.Value.Png.Length);
                        bw.Write(kv.Value.Png);
                    }
                }
                try
                {
                    if (File.Exists(file)) File.Delete(file);
                    File.Move(tmp, file);
                }
                catch
                {
                    try { File.Copy(tmp, file, true); } catch { }
                    try { File.Delete(tmp); } catch { }
                }
                unsaved = 0;
            }
            catch { }
        }

        /// <summary>取 path 对应的图标在 ImageList 中的索引；修改时间变了或没缓存则重新提取。
        /// 提取失败返回 fallback（通用 exe 图标）。</summary>
        public int Get(string path, long mtime, int fallback)
        {
            if (string.IsNullOrEmpty(path)) return fallback;
            Entry e;
            if (map.TryGetValue(path, out e) && e.MTime == mtime)
            {
                if (e.ImageIndex >= 0) return e.ImageIndex;
                int idx;
                if (TryAddToImageList(e.Png, out idx))
                {
                    e.ImageIndex = idx;
                    return idx;
                }
            }
            byte[] png = Extract(path);
            if (png == null) return fallback;
            int imageIndex;
            if (!TryAddToImageList(png, out imageIndex)) return fallback;
            if (e == null && map.Count >= MaxEntries) return imageIndex;   // 缓存满了：新图标本次仍正常显示，不落盘
            map[path] = new Entry { MTime = mtime, Png = png, ImageIndex = imageIndex };
            unsaved++;
            if (unsaved >= 8) Save();
            return imageIndex;
        }

        private bool TryAddToImageList(byte[] png, out int index)
        {
            index = -1;
            try
            {
                using (MemoryStream ms = new MemoryStream(png))
                using (Image img = Image.FromStream(ms))
                {
                    images.Images.Add(new Bitmap(img));
                    index = images.Images.Count - 1;
                    return true;
                }
            }
            catch { return false; }
        }

        /// <summary>从 EXE 资源里取真实图标，缩成 16x16 的 PNG。</summary>
        private static byte[] Extract(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using (Icon ic = Icon.ExtractAssociatedIcon(path))
                {
                    if (ic == null) return null;
                    using (Bitmap src = ic.ToBitmap())
                    using (Bitmap dst = new Bitmap(16, 16, PixelFormat.Format32bppArgb))
                    {
                        using (Graphics g = Graphics.FromImage(dst))
                        {
                            g.Clear(Color.Transparent);
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.DrawImage(src, 0, 0, 16, 16);
                        }
                        using (MemoryStream ms = new MemoryStream())
                        {
                            dst.Save(ms, ImageFormat.Png);
                            return ms.ToArray();
                        }
                    }
                }
            }
            catch { return null; }
        }
    }
}