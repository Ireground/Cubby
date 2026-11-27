using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace Cubby
{
    /// <summary>Where Cubby keeps its settings, layout and moved files.</summary>
    public static class Store
    {
        public static string DataDir { get; private set; }
        public static string StorageDir { get; private set; }
        public static Settings Settings { get; private set; } = new Settings();
        public static Layout Layout { get; private set; } = new Layout();

        static string SettingsPath => Path.Combine(DataDir, "settings.json");
        static string LayoutPath => Path.Combine(DataDir, "layout.json");

        public static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        static DispatcherTimer _saveTimer;

        public static readonly string[] Palette =
        {
            "#E5484D", "#3E8BFF", "#46A758", "#F2994A", "#A35BE0",
            "#2BB5A0", "#F5C451", "#E2589B", "#6E6AF0", "#8A94A6"
        };

        public static void Init()
        {
            // Portable: keep everything next to Cubby.exe. Fall back to AppData if that folder is read-only.
            var portable = Path.Combine(AppContext.BaseDirectory, "Data");
            DataDir = CanWrite(portable)
                ? portable
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cubby");
            StorageDir = Path.Combine(DataDir, "Storage");
            Directory.CreateDirectory(DataDir);
            Directory.CreateDirectory(StorageDir);

            Settings = ReadJson<Settings>(SettingsPath) ?? new Settings();
            Layout = ReadJson<Layout>(LayoutPath)
                     ?? ReadJson<Layout>(LayoutPath + ".bak")
                     ?? DefaultLayout();
            if (Layout.Categories == null) Layout.Categories = new ObservableCollection<Category>();

            Settings.Columns = Math.Clamp(Settings.Columns, 2, 10);
            Settings.IconSize = Math.Clamp(Settings.IconSize, 24, 96);
        }

        static Layout DefaultLayout()
        {
            var l = new Layout();
            l.Categories.Add(new Category { Name = "Apps", ColorHex = "#3E8BFF" });
            l.Categories.Add(new Category { Name = "Work", ColorHex = "#46A758" });
            l.Categories.Add(new Category { Name = "Links", ColorHex = "#E5484D" });
            return l;
        }

        static bool CanWrite(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                var probe = Path.Combine(dir, ".write-test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        static T ReadJson<T>(string path) where T : class
        {
            try
            {
                if (!File.Exists(path)) return null;
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json);
            }
            catch { return null; }
        }

        public static string Resolve(string target)
        {
            if (string.IsNullOrEmpty(target)) return "";
            if (target.StartsWith("storage:", StringComparison.OrdinalIgnoreCase))
                return Path.Combine(StorageDir, target.Substring(8));
            return target;
        }

        public static string ToStorageTarget(string fullPath)
            => "storage:" + Path.GetRelativePath(StorageDir, fullPath);

        public static void SaveSoon()
        {
            if (_saveTimer == null)
            {
                _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); SaveNow(); };
            }
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        public static void SaveNow()
        {
            _saveTimer?.Stop();
            if (DataDir == null) return;
            WriteJson(SettingsPath, Settings);
            WriteJson(LayoutPath, Layout, keepBackup: true);
        }

        static void WriteJson(string path, object value, bool keepBackup = false)
        {
            try
            {
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(value, value.GetType(), Json));
                if (keepBackup && File.Exists(path)) File.Copy(path, path + ".bak", true);
                File.Move(tmp, path, true);
            }
            catch (Exception ex) { App.Log("Save failed: " + ex.Message); }
        }
    }
}
