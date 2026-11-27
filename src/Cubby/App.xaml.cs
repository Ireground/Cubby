using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace Cubby
{
    public partial class App : Application
    {
        const string MutexName = "Cubby.SingleInstance.Ireground";
        const string ShowEventName = "Cubby.ShowPanel.Ireground";

        Mutex _mutex;
        EventWaitHandle _showEvent;
        WinForms.NotifyIcon _tray;
        SettingsWindow _settings;

        public static MainWindow Panel { get; private set; }
        public new static App Current => (App)Application.Current;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Only one Cubby at a time: a second launch just pops the panel open.
            _mutex = new Mutex(true, MutexName, out bool first);
            if (!first)
            {
                try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
                Shutdown();
                return;
            }
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            var listener = new Thread(() =>
            {
                while (true)
                {
                    try { _showEvent.WaitOne(); } catch { return; }
                    Dispatcher.BeginInvoke(new Action(() => Panel?.ShowFromOutside()));
                }
            }) { IsBackground = true };
            listener.Start();

            DispatcherUnhandledException += OnUnhandled;

            Store.Init();
            ThemeManager.Apply(Store.Settings);
            SyncStartWithWindows();

            Panel = new MainWindow();
            Panel.ApplyPlacement();
            CreateTray();
        }

        void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            // Never crash on a hiccup: log it, tell the user, keep running.
            Log(e.Exception.ToString());
            e.Handled = true;
            try { Panel?.ShowToast("Something went wrong, but Cubby kept running. (Details in Data\\error.log)"); } catch { }
        }

        public static void Log(string text)
        {
            try
            {
                var dir = Store.DataDir ?? AppContext.BaseDirectory;
                File.AppendAllText(Path.Combine(dir, "error.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}\r\n");
            }
            catch { }
        }

        // ---------- tray icon ----------

        void CreateTray()
        {
            _tray = new WinForms.NotifyIcon
            {
                Text = "Cubby",
                Icon = LoadTrayIcon(),
                Visible = true
            };
            _tray.MouseClick += (s, e) =>
            {
                if (e.Button == WinForms.MouseButtons.Left) Panel?.ToggleFromOutside();
            };

            var menu = new WinForms.ContextMenuStrip
            {
                Renderer = new WinForms.ToolStripProfessionalRenderer(new DarkMenuColors()),
                ShowImageMargin = false,
                BackColor = Drawing.Color.FromArgb(23, 32, 48),
                ForeColor = Drawing.Color.FromArgb(234, 240, 250),
                Font = new Drawing.Font("Segoe UI", 9.5f)
            };
            menu.Items.Add("Show Cubby", null, (s, e) => Panel?.ShowFromOutside());
            menu.Items.Add("Settings…", null, (s, e) => OpenSettings());
            menu.Items.Add("Open storage folder", null, (s, e) => FileOps.OpenFolder(Store.StorageDir));
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("Exit Cubby", null, (s, e) => ExitApp());
            foreach (WinForms.ToolStripItem item in menu.Items)
            {
                item.ForeColor = Drawing.Color.FromArgb(234, 240, 250);
                item.Padding = new WinForms.Padding(6, 4, 6, 4);
            }
            _tray.ContextMenuStrip = menu;
        }

        static Drawing.Icon LoadTrayIcon()
        {
            try
            {
                var info = GetResourceStream(new Uri("pack://application:,,,/Assets/cubby.ico"));
                if (info != null) return new Drawing.Icon(info.Stream, WinForms.SystemInformation.SmallIconSize);
            }
            catch { }
            return Drawing.SystemIcons.Application;
        }

        class DarkMenuColors : WinForms.ProfessionalColorTable
        {
            static readonly Drawing.Color Bg = Drawing.Color.FromArgb(23, 32, 48);
            static readonly Drawing.Color Hover = Drawing.Color.FromArgb(38, 50, 71);
            static readonly Drawing.Color Line = Drawing.Color.FromArgb(46, 58, 80);
            public override Drawing.Color ToolStripDropDownBackground => Bg;
            public override Drawing.Color MenuBorder => Line;
            public override Drawing.Color MenuItemBorder => Hover;
            public override Drawing.Color MenuItemSelected => Hover;
            public override Drawing.Color MenuItemSelectedGradientBegin => Hover;
            public override Drawing.Color MenuItemSelectedGradientEnd => Hover;
            public override Drawing.Color ImageMarginGradientBegin => Bg;
            public override Drawing.Color ImageMarginGradientMiddle => Bg;
            public override Drawing.Color ImageMarginGradientEnd => Bg;
            public override Drawing.Color SeparatorDark => Line;
            public override Drawing.Color SeparatorLight => Bg;
        }

        // ---------- settings ----------

        public void OpenSettings()
        {
            if (_settings == null || !_settings.IsLoaded)
            {
                _settings = new SettingsWindow();
                _settings.Closed += (s, e) => _settings = null;
                _settings.Show();
            }
            _settings.Activate();
        }

        /// <summary>Called by the settings window after any change.</summary>
        public void ApplySettings(bool placementChanged)
        {
            ThemeManager.Apply(Store.Settings);
            if (placementChanged) Panel?.ApplyPlacement();
            else Panel?.RegisterHotkey();
            SyncStartWithWindows();
            Store.SaveSoon();
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        /// <summary>Keeps the "start with Windows" entry pointing at wherever Cubby.exe currently lives.</summary>
        public static void SyncStartWithWindows()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
                if (key == null) return;
                if (Store.Settings.StartWithWindows)
                    key.SetValue("Cubby", "\"" + Environment.ProcessPath + "\"");
                else
                    key.DeleteValue("Cubby", false);
            }
            catch (Exception ex) { Log("Startup setting failed: " + ex.Message); }
        }

        public void ExitApp()
        {
            Store.SaveNow();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
            Panel?.UnregisterHotkey();
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { Store.SaveNow(); } catch { }
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            base.OnExit(e);
        }
    }
}
