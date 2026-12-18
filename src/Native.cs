using System;
using System.Runtime.InteropServices;
using System.Text;

namespace EveryNothing
{
    [StructLayout(LayoutKind.Sequential, Pack = 4, CharSet = CharSet.Unicode)]
    internal struct WIN32_FIND_DATA
    {
        public uint dwFileAttributes;
        public uint ftCreationTimeLow;
        public uint ftCreationTimeHigh;
        public uint ftLastAccessTimeLow;
        public uint ftLastAccessTimeHigh;
        public uint ftLastWriteTimeLow;
        public uint ftLastWriteTimeHigh;
        public uint nFileSizeHigh;
        public uint nFileSizeLow;
        public uint dwReserved0;
        public uint dwReserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string cFileName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
        public string cAlternateFileName;
    }

    // 注意：必须带 CharSet.Unicode —— SHGetFileInfo 的 Unicode 版本会按 wchar 写 szDisplayName/szTypeName（共 700 字节），
    // 少了它 Marshal 按 ANSI 只分配 360 字节，系统会写越界破坏托管栈/堆（表现为莫名其妙的 NullReferenceException）
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct SHFILEINFO
    {
        public IntPtr hIcon;
        public IntPtr iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    internal static class Native
    {
        public const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
        public const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x400;

        public const int FindExInfoBasic = 1;
        public const int FIND_FIRST_EX_LARGE_FETCH = 2;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr FindFirstFileExW(string lpFileName, int fInfoLevelId,
            out WIN32_FIND_DATA lpFindFileData, int fSearchOp, IntPtr lpSearchFilter, int dwAdditionalFlags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool FindNextFileW(IntPtr hFindFile, out WIN32_FIND_DATA lpFindFileData);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool FindClose(IntPtr hFindFile);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int RegisterWindowMessage(string name);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int index);

        [DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr hWnd, int index, int value);

        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TOOLWINDOW = 0x00000080;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes,
            ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        public static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        public const uint SHGFI_ICON = 0x100;
        public const uint SHGFI_SMALLICON = 0x1;
        public const uint SHGFI_USEFILEATTRIBUTES = 0x10;
        public const uint SHGFI_TYPENAME = 0x400;
        public const uint FILE_ATTRIBUTE_NORMAL = 0x80;

        /// <summary>用扩展名取系统“类型”描述（如“PDF 文件”），不访问磁盘。</summary>
        public static string GetTypeName(string ext)
        {
            try
            {
                SHFILEINFO sfi = new SHFILEINFO();
                string path = "file." + (string.IsNullOrEmpty(ext) ? "txt" : ext.ToLowerInvariant());
                IntPtr r = SHGetFileInfo(path, FILE_ATTRIBUTE_NORMAL, ref sfi, (uint)Marshal.SizeOf(typeof(SHFILEINFO)),
                    SHGFI_TYPENAME | SHGFI_USEFILEATTRIBUTES);
                if (r == IntPtr.Zero) return "";
                return sfi.szTypeName ?? "";
            }
            catch { return ""; }
        }

        public const int LVM_FIRST = 0x1000;
        public const int LVM_ENSUREVISIBLE = LVM_FIRST + 19;
        public const int LVM_REDRAWITEMS = LVM_FIRST + 21;
        public const int LVM_GETHEADER = LVM_FIRST + 31;
        public const int LVM_GETTOPINDEX = LVM_FIRST + 39;
        public const int LVM_GETCOUNTPERPAGE = LVM_FIRST + 40;
        public const int LVM_SETITEMSTATE = LVM_FIRST + 43;
        public const int LVM_GETSELECTEDCOUNT = LVM_FIRST + 50;
        public const int LVIS_SELECTED = 0x2;
        public const int LVIS_FOCUSED = 0x1;

        public static IntPtr GetHeader(IntPtr lvHandle)
        {
            return SendMessage(lvHandle, LVM_GETHEADER, IntPtr.Zero, IntPtr.Zero);
        }

        public static void RedrawItems(IntPtr lvHandle, int first, int last)
        {
            SendMessage(lvHandle, LVM_REDRAWITEMS, new IntPtr(first), new IntPtr(last));
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct LVITEM
        {
            public int mask;
            public int iItem;
            public int iSubItem;
            public int state;
            public int stateMask;
            public IntPtr pszText;
            public int cchTextMax;
            public int iImage;
            public IntPtr lParam;
            public int iIndent;
            public int iGroupId;
            public int cColumns;
            public IntPtr puColumns;
            public IntPtr piColFmt;
            public int iGroup;
        }


        public static void SelectAll(IntPtr lvHandle)
        {
            LVITEM lvi = new LVITEM();
            lvi.stateMask = LVIS_SELECTED;
            lvi.state = LVIS_SELECTED;
            SendMessage(lvHandle, LVM_SETITEMSTATE, new IntPtr(-1), ref lvi);
        }

        public static void ClearSelection(IntPtr lvHandle)
        {
            LVITEM lvi = new LVITEM();
            lvi.stateMask = LVIS_SELECTED;
            lvi.state = 0;
            SendMessage(lvHandle, LVM_SETITEMSTATE, new IntPtr(-1), ref lvi);
        }

        public static void SelectItem(IntPtr lvHandle, int i)
        {
            LVITEM lvi = new LVITEM();
            lvi.stateMask = LVIS_SELECTED | LVIS_FOCUSED;
            lvi.state = LVIS_SELECTED | LVIS_FOCUSED;
            SendMessage(lvHandle, LVM_SETITEMSTATE, new IntPtr(i), ref lvi);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO lpExecInfo);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHELLEXECUTEINFO
        {
            public int cbSize;
            public uint fMask;
            public IntPtr hwnd;
            public string lpVerb;
            public string lpFile;
            public string lpParameters;
            public string lpDirectory;
            public int nShow;
            public IntPtr hInstApp;
            public IntPtr lpIDList;
            public string lpClass;
            public IntPtr hkeyClass;
            public uint dwHotKey;
            public IntPtr hIcon;
            public IntPtr hProcess;
        }

        public static void ShowFileProperties(IntPtr owner, string path)
        {
            SHELLEXECUTEINFO sei = new SHELLEXECUTEINFO();
            sei.cbSize = Marshal.SizeOf(typeof(SHELLEXECUTEINFO));
            sei.fMask = 0x0000000C; // SEE_MASK_INVOKEIDLIST
            sei.hwnd = owner;
            sei.lpVerb = "properties";
            sei.lpFile = path;
            sei.nShow = 1;
            ShellExecuteEx(ref sei);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref LVITEM lParam);

        public static int GetSelectedCount(IntPtr lvHandle)
        {
            return (int)SendMessage(lvHandle, LVM_GETSELECTEDCOUNT, IntPtr.Zero, IntPtr.Zero);
        }

        /// <summary>把绝对路径转成 \\?\ 形式，绕开 260 字符限制。</summary>
        public static string LongPath(string path)
        {
            if (path == null) return null;
            if (path.StartsWith(@"\\?\")) return path;
            if (path.Length < 200) return path;
            if (path.StartsWith(@"\\")) return @"\\?\UNC\" + path.Substring(2);
            return @"\\?\" + path;
        }

        }
}