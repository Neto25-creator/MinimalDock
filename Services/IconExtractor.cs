using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MinimalDock.Services;

public static class IconExtractor
{
    private const uint SHGFI_SYSICONINDEX = 0x000004000;
    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;
    private const int SHIL_EXTRALARGE = 0x2; // 48x48 nítido
    private const int ILD_TRANSPARENT = 0x00000001; // Sem overlay de flecha de atalho

    public static ImageSource? GetIcon(string path, string? explicitIconPath = null, int explicitIconIndex = 0)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        // 1. Se for atalho (.lnk), resolve para o executável ou ícone real (elimina a flecha de atalho)
        string targetPath = path;
        string? customIcon = explicitIconPath;
        int iconIndex = explicitIconIndex;

        if (string.Equals(Path.GetExtension(path), ".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
        {
            var resolved = ShortcutResolver.Resolve(path);
            targetPath = resolved.TargetPath;
            if (string.IsNullOrWhiteSpace(customIcon))
            {
                customIcon = resolved.IconPath;
                iconIndex = resolved.IconIndex;
            }
        }

        // 2. Tenta extrair ícone HD (64x64) direto do arquivo de ícone ou executável (100% sem flecha)
        if (!string.IsNullOrWhiteSpace(customIcon) && File.Exists(customIcon))
        {
            var directCustom = ExtractDirectIcon(customIcon, iconIndex, 64);
            if (directCustom is not null)
                return directCustom;
        }

        if (File.Exists(targetPath))
        {
            var ext = Path.GetExtension(targetPath);
            if (string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ext, ".ico", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ext, ".dll", StringComparison.OrdinalIgnoreCase))
            {
                var directExe = ExtractDirectIcon(targetPath, 0, 64);
                if (directExe is not null)
                    return directExe;
            }
        }

        // 3. Fallback via ImageList do Shell em 48x48 SEM overlay de atalho (ILD_TRANSPARENT)
        var shell48 = ExtractFromSystemImageList(targetPath);
        if (shell48 is not null)
            return shell48;

        // 4. Último fallback padrão
        return ExtractFallbackIcon(targetPath);
    }

    private static ImageSource? ExtractDirectIcon(string filePath, int iconIndex, int size)
    {
        var icons = new IntPtr[1];
        var ids = new uint[1];

        uint count = PrivateExtractIcons(filePath, iconIndex, size, size, icons, ids, 1, 0);
        if (count == 0 || icons[0] == IntPtr.Zero)
            return null;

        try
        {
            return ConvertHIconToImageSource(icons[0]);
        }
        finally
        {
            DestroyIcon(icons[0]);
        }
    }

    private static ImageSource? ExtractFromSystemImageList(string path)
    {
        uint flags = SHGFI_SYSICONINDEX;
        if (!File.Exists(path) && !Directory.Exists(path))
            flags |= SHGFI_USEFILEATTRIBUTES;

        var res = SHGetFileInfo(path, FILE_ATTRIBUTE_NORMAL, out var shinfo, (uint)Marshal.SizeOf<SHFILEINFO>(), flags);
        if (res == IntPtr.Zero)
            return null;

        var iid = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
        if (SHGetImageList(SHIL_EXTRALARGE, ref iid, out var imageList) != 0 || imageList is null)
            return null;

        try
        {
            IntPtr hIcon = IntPtr.Zero;
            if (imageList.GetIcon(shinfo.iIcon, ILD_TRANSPARENT, ref hIcon) != 0 || hIcon == IntPtr.Zero)
                return null;

            try
            {
                return ConvertHIconToImageSource(hIcon);
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            try { Marshal.ReleaseComObject(imageList); } catch { }
        }
    }

    private static ImageSource? ExtractFallbackIcon(string path)
    {
        uint flags = SHGFI_ICON | SHGFI_LARGEICON;
        if (!File.Exists(path) && !Directory.Exists(path))
            flags |= SHGFI_USEFILEATTRIBUTES;

        var result = SHGetFileInfo(path, FILE_ATTRIBUTE_NORMAL, out var shinfo, (uint)Marshal.SizeOf<SHFILEINFO>(), flags);
        if (result == IntPtr.Zero || shinfo.hIcon == IntPtr.Zero)
            return null;

        try
        {
            return ConvertHIconToImageSource(shinfo.hIcon);
        }
        finally
        {
            DestroyIcon(shinfo.hIcon);
        }
    }

    private static ImageSource ConvertHIconToImageSource(IntPtr hIcon)
    {
        var bitmapSource = Imaging.CreateBitmapSourceFromHIcon(
            hIcon,
            Int32Rect.Empty,
            BitmapSizeOptions.FromEmptyOptions());
        bitmapSource.Freeze();
        return bitmapSource;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [ComImport]
    [Guid("46EB5926-582E-4017-9FDF-E8998DAA0950")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISystemImageList
    {
        int Add(IntPtr hbmImage, IntPtr hbmMask, ref int pi);
        int ReplaceIcon(int i, IntPtr hicon, ref int pi);
        int SetOverlayImage(int iImage, int iOverlay);
        int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);
        int AddMasked(IntPtr hbmImage, int crMask, ref int pi);
        int Draw(IntPtr pimldp);
        int Remove(int i);
        int GetIcon(int i, int flags, ref IntPtr picon);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(
        string szFileName,
        int nIconIndex,
        int cxIcon,
        int cyIcon,
        [Out] IntPtr[] phicon,
        [Out] uint[] piconid,
        uint nIcons,
        uint flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        out SHFILEINFO psfi,
        uint cbFileInfo,
        uint uFlags);

    [DllImport("shell32.dll", EntryPoint = "#727")]
    private static extern int SHGetImageList(int iImageList, ref Guid riid, out ISystemImageList ppv);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
