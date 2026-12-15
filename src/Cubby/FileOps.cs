using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Cubby
{
    /// <summary>Moving things off the desktop and back again. The only thing that deletes is Recycle, and only when you ask for it.</summary>
    public static class FileOps
    {
        public static string UserDesktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        public static string PublicDesktop => Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);

        static string Norm(string p)
        {
            try { return Path.GetFullPath(p).TrimEnd('\\', '/'); }
            catch { return p ?? ""; }
        }

        static string ParentOf(string p)
        {
            try { return Path.GetDirectoryName(Norm(p)) ?? ""; }
            catch { return ""; }
        }

        public static bool IsOnDesktop(string p)
        {
            var parent = ParentOf(p);
            return parent.Equals(Norm(UserDesktop), StringComparison.OrdinalIgnoreCase)
                || parent.Equals(Norm(PublicDesktop), StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsOnPublicDesktop(string p)
            => ParentOf(p).Equals(Norm(PublicDesktop), StringComparison.OrdinalIgnoreCase);

        public static bool Exists(string p) => File.Exists(p) || Directory.Exists(p);

        public static string UniquePath(string dir, string fileName)
        {
            var dest = Path.Combine(dir, fileName);
            if (!Exists(dest)) return dest;
            var stem = Path.GetFileNameWithoutExtension(fileName);
            var ext = Path.GetExtension(fileName);
            if (Directory.Exists(dest)) { stem = fileName; ext = ""; }
            for (int i = 2; i < 1000; i++)
            {
                dest = Path.Combine(dir, $"{stem} ({i}){ext}");
                if (!Exists(dest)) return dest;
            }
            return Path.Combine(dir, $"{stem} ({Guid.NewGuid():N}){ext}");
        }

        /// <summary>Moves a desktop file or folder into Cubby's storage. Returns the new full path.</summary>
        public static string MoveToStorage(string src)
        {
            var name = Path.GetFileName(Norm(src));
            var dest = UniquePath(Store.StorageDir, name);
            MoveAny(src, dest);
            return dest;
        }

        /// <summary>Moves a stored item back to where it came from (or the desktop). Returns the new full path.</summary>
        public static string PutBack(CubbyItem item)
        {
            var src = item.FullPath;
            var original = string.IsNullOrEmpty(item.OriginalPath) ? Path.Combine(UserDesktop, Path.GetFileName(src)) : item.OriginalPath;
            var destDir = Path.GetDirectoryName(original);
            if (string.IsNullOrEmpty(destDir) || !Directory.Exists(destDir)) destDir = UserDesktop;
            var dest = UniquePath(destDir, Path.GetFileName(original));
            try { MoveAny(src, dest); }
            catch (Exception ex) when ((ex is UnauthorizedAccessException || ex is IOException)
                                       && Exists(src) && !Exists(dest)
                                       && !Norm(destDir).Equals(Norm(UserDesktop), StringComparison.OrdinalIgnoreCase))
            {
                // Windows won't let us write there (the all-users desktop needs admin rights): use your own desktop.
                dest = UniquePath(UserDesktop, Path.GetFileName(original));
                MoveAny(src, dest);
            }
            return dest;
        }

        /// <summary>True for things that only point at something else, so losing one never loses any work.</summary>
        public static bool IsShortcut(string p)
        {
            if (Directory.Exists(p)) return false;
            var ext = (Path.GetExtension(p) ?? "").ToLowerInvariant();
            return ext == ".lnk" || ext == ".url" || ext == ".appref-ms";
        }

        /// <summary>Sends a file or folder to the Recycle Bin.</summary>
        public static void Recycle(string p)
        {
            if (Directory.Exists(p))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(p, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin, Microsoft.VisualBasic.FileIO.UICancelOption.ThrowException);
            else if (File.Exists(p))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(p, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin, Microsoft.VisualBasic.FileIO.UICancelOption.ThrowException);
        }

        static void MoveAny(string src, string dest)
        {
            if (Directory.Exists(src))
            {
                bool sameDrive = string.Equals(Path.GetPathRoot(Norm(src)), Path.GetPathRoot(Norm(dest)), StringComparison.OrdinalIgnoreCase);
                if (sameDrive) Directory.Move(src, dest);
                else
                {
                    CopyDir(src, dest);
                    Directory.Delete(src, true);
                }
            }
            else File.Move(src, dest);
        }

        static void CopyDir(string src, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dest, Path.GetFileName(f)));
            foreach (var d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dest, Path.GetFileName(d)));
        }

        public static string DisplayName(string p)
        {
            try
            {
                var n = Norm(p);
                if (Directory.Exists(n))
                {
                    var name = new DirectoryInfo(n).Name;
                    return string.IsNullOrEmpty(name) ? n : name;
                }
                var ext = Path.GetExtension(n).ToLowerInvariant();
                if (ext == ".lnk" || ext == ".url" || ext == ".exe" || ext == ".appref-ms")
                    return Path.GetFileNameWithoutExtension(n);
                return Path.GetFileName(n);
            }
            catch { return p; }
        }

        public static string SafeFileName(string name)
        {
            var bad = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder();
            foreach (var c in name ?? "") sb.Append(bad.Contains(c) ? ' ' : c);
            var s = sb.ToString().Trim();
            if (s.Length > 60) s = s.Substring(0, 60).Trim();
            return string.IsNullOrEmpty(s) ? "Link" : s;
        }

        /// <summary>Creates a Windows internet shortcut (.url) in storage.</summary>
        public static string CreateUrlFile(string name, string url)
        {
            var dest = UniquePath(Store.StorageDir, SafeFileName(name) + ".url");
            File.WriteAllText(dest, "[InternetShortcut]\r\nURL=" + url + "\r\n");
            return dest;
        }

        public static string ReadUrl(string urlFile)
        {
            try
            {
                if (!string.Equals(Path.GetExtension(urlFile), ".url", StringComparison.OrdinalIgnoreCase)) return null;
                foreach (var line in File.ReadLines(urlFile))
                    if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase)) return line.Substring(4).Trim();
            }
            catch { }
            return null;
        }

        public static void Open(string path)
            => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

        public static void ShowInExplorer(string path)
        {
            if (Exists(path)) Process.Start("explorer.exe", "/select,\"" + path + "\"");
            else Process.Start("explorer.exe", "\"" + (Path.GetDirectoryName(path) ?? Store.StorageDir) + "\"");
        }

        public static void OpenFolder(string dir)
            => Process.Start("explorer.exe", "\"" + dir + "\"");
    }
}
