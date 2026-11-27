using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Cubby
{
    /// <summary>Gets the real Windows icon (or thumbnail) for any file, folder or shortcut.</summary>
    public static class ShellIcons
    {
        public static ImageSource Get(string path, int size)
        {
            if (string.IsNullOrEmpty(path) || !(File.Exists(path) || Directory.Exists(path)))
                return Generic(path);
            return FromImageFactory(path, size) ?? FromFileInfo(path, 0) ?? Generic(path);
        }

        static ImageSource FromImageFactory(string path, int size)
        {
            Native.IShellItemImageFactory factory = null;
            IntPtr hbm = IntPtr.Zero;
            try
            {
                int hr = Native.SHCreateItemFromParsingName(path, IntPtr.Zero,
                    typeof(Native.IShellItemImageFactory).GUID, out factory);
                if (hr != 0 || factory == null) return null;

                // 0x1 = SIIGBF_BIGGERSIZEOK
                hr = factory.GetImage(new Native.SIZE { cx = size, cy = size }, 0x1, out hbm);
                if (hr != 0 || hbm == IntPtr.Zero) return null;
                return FromHBitmap(hbm);
            }
            catch { return null; }
            finally
            {
                if (hbm != IntPtr.Zero) Native.DeleteObject(hbm);
                if (factory != null) Marshal.ReleaseComObject(factory);
            }
        }

        static ImageSource FromHBitmap(IntPtr hbm)
        {
            Native.DIBSECTION ds;
            if (Native.GetObject(hbm, Marshal.SizeOf<Native.DIBSECTION>(), out ds) == 0) return null;
            var bm = ds.dsBm;
            if (bm.bmBits == IntPtr.Zero || bm.bmBitsPixel != 32 || bm.bmWidth <= 0 || bm.bmHeight <= 0)
            {
                var fallback = Imaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero, Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                fallback.Freeze();
                return fallback;
            }

            int w = bm.bmWidth, h = bm.bmHeight, stride = bm.bmWidthBytes;
            var bytes = new byte[stride * h];
            Marshal.Copy(bm.bmBits, bytes, 0, bytes.Length);

            // Some icons come without an alpha channel: make them opaque instead of invisible.
            bool anyAlpha = false;
            for (int i = 3; i < bytes.Length; i += 4) if (bytes[i] != 0) { anyAlpha = true; break; }
            if (!anyAlpha) for (int i = 3; i < bytes.Length; i += 4) bytes[i] = 255;

            // Bottom-up DIB (positive height) -> flip rows.
            if (ds.dsBmih.biHeight > 0)
            {
                var flipped = new byte[bytes.Length];
                for (int y = 0; y < h; y++)
                    Buffer.BlockCopy(bytes, y * stride, flipped, (h - 1 - y) * stride, stride);
                bytes = flipped;
            }

            var src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, bytes, stride);
            src.Freeze();
            return src;
        }

        static ImageSource FromFileInfo(string path, uint extraFlags)
        {
            try
            {
                var info = new Native.SHFILEINFO();
                uint attrs = Directory.Exists(path) || string.IsNullOrEmpty(Path.GetExtension(path ?? ""))
                    ? Native.FILE_ATTRIBUTE_DIRECTORY : Native.FILE_ATTRIBUTE_NORMAL;
                Native.SHGetFileInfo(path ?? "x", attrs, ref info, (uint)Marshal.SizeOf(info),
                    Native.SHGFI_ICON | Native.SHGFI_LARGEICON | extraFlags);
                if (info.hIcon == IntPtr.Zero) return null;
                try
                {
                    var src = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    return src;
                }
                finally { Native.DestroyIcon(info.hIcon); }
            }
            catch { return null; }
        }

        /// <summary>Generic icon for the file type, used when the file can't be found.</summary>
        public static ImageSource Generic(string path)
            => FromFileInfo(string.IsNullOrEmpty(path) ? "file.txt" : path, Native.SHGFI_USEFILEATTRIBUTES);
    }

    /// <summary>Loads icons in the background so the panel never stutters.</summary>
    public static class IconLoader
    {
        static readonly Dictionary<string, ImageSource> Cache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        public static void Queue(CubbyItem item)
        {
            var app = Application.Current;
            if (app == null) return;
            app.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                string p = item.FullPath;
                if (!Cache.TryGetValue(p, out var img))
                {
                    img = ShellIcons.Get(p, 96);
                    if (img != null && !item.Missing) Cache[p] = img;
                }
                item.SetIcon(img);
            }));
        }

        public static void Forget(string path)
        {
            if (!string.IsNullOrEmpty(path)) Cache.Remove(path);
        }
    }
}
