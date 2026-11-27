using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Cubby
{
    public partial class SettingsWindow : Window
    {
        static Settings S => Store.Settings;
        bool _loading = true;
        bool _recording;

        static readonly string[] Accents =
        {
            "#4F9DFF", "#6E6AF0", "#A35BE0", "#E2589B", "#E5484D",
            "#F2994A", "#F5C451", "#46A758", "#2BB5A0", "#8A94A6"
        };

        public SettingsWindow()
        {
            InitializeComponent();
            Scroller.MaxHeight = SystemParameters.WorkArea.Height * 0.82;
            LoadValues();
            _loading = false;
        }

        void LoadValues()
        {
            PlaceDesktop.IsChecked = S.Placement == "Desktop";
            PlaceEdge.IsChecked = S.Placement == "Edge";
            PlacePopup.IsChecked = S.Placement == "Popup";
            SideLeft.IsChecked = S.Side != "Right";
            SideRight.IsChecked = S.Side == "Right";
            OpenPanel.IsChecked = S.OpenStyle != "Accordion";
            OpenAccordion.IsChecked = S.OpenStyle == "Accordion";
            HotkeyBox.Text = S.HotkeyVk == 0 ? "None" : S.HotkeyText;

            TidyBox.IsChecked = S.Tidy;
            HideAfterBox.IsChecked = S.HideAfterLaunch;
            StartupBox.IsChecked = S.StartWithWindows;

            BrightSlider.Value = S.Brightness;
            OpacitySlider.Value = S.Opacity;
            IconSlider.Value = S.IconSize;
            ColsSlider.Value = S.Columns;
            UpdateLookLabels();
            BuildAccents();
            UpdatePlacementHint();

            DataPath.Text = "Cubby keeps its data in: " + Store.DataDir;
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            VersionText.Text = $"Cubby {v?.Major}.{v?.Minor}.{v?.Build}";
        }

        void UpdatePlacementHint()
        {
            PlacementHint.Text = S.Placement switch
            {
                "Edge" => "Hidden at the side of the screen. Push the mouse against that edge (or drag a file there) to slide it out.",
                "Popup" => "Hidden until you click the tray icon or press the shortcut. Type to search, Enter to open.",
                _ => "Always on the desktop, under your windows. Drag the Cubby title to move it. The shortcut brings it to the front."
            };
        }

        void BuildAccents()
        {
            AccentPanel.Children.Clear();
            foreach (var hex in Accents)
            {
                var h = hex;
                var b = new Border
                {
                    Width = 24, Height = 24, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 4, 8, 4),
                    Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(h)),
                    BorderThickness = new Thickness(2),
                    BorderBrush = string.Equals(S.AccentHex, h, StringComparison.OrdinalIgnoreCase) ? Brushes.White : Brushes.Transparent,
                    Cursor = Cursors.Hand
                };
                b.MouseLeftButtonUp += (s, e) =>
                {
                    S.AccentHex = h;
                    BuildAccents();
                    App.Current.ApplySettings(false);
                };
                AccentPanel.Children.Add(b);
            }
        }

        void UpdateLookLabels()
        {
            BrightVal.Text = Math.Round(BrightSlider.Value * 100) + "%";
            OpacityVal.Text = Math.Round(OpacitySlider.Value * 100) + "%";
            IconVal.Text = Math.Round(IconSlider.Value) + "px";
            ColsVal.Text = Math.Round(ColsSlider.Value).ToString();
        }

        void Placement_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            S.Placement = PlaceEdge.IsChecked == true ? "Edge" : PlacePopup.IsChecked == true ? "Popup" : "Desktop";
            S.Side = SideRight.IsChecked == true ? "Right" : "Left";
            S.OpenStyle = OpenAccordion.IsChecked == true ? "Accordion" : "Panel";
            if (sender == SideLeft || sender == SideRight) { S.DesktopLeft = null; S.DesktopTop = null; }
            UpdatePlacementHint();
            App.Current.ApplySettings(true);
            Activate();
        }

        void Toggle_Click(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            S.Tidy = TidyBox.IsChecked == true;
            S.HideAfterLaunch = HideAfterBox.IsChecked == true;
            S.StartWithWindows = StartupBox.IsChecked == true;
            App.Current.ApplySettings(false);
        }

        void Look_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_loading) return;
            S.Brightness = BrightSlider.Value;
            S.Opacity = OpacitySlider.Value;
            S.IconSize = Math.Round(IconSlider.Value);
            S.Columns = (int)Math.Round(ColsSlider.Value);
            UpdateLookLabels();
            ThemeManager.Apply(S);
            Store.SaveSoon();
        }

        // ---------- hotkey recorder ----------

        void Hotkey_Focus(object sender, KeyboardFocusChangedEventArgs e)
        {
            _recording = true;
            App.Panel?.UnregisterHotkey(); // so pressing the current combo doesn't toggle the panel
            HotkeyBox.Text = "Press keys…";
        }

        void Hotkey_Blur(object sender, KeyboardFocusChangedEventArgs e)
        {
            _recording = false;
            HotkeyBox.Text = S.HotkeyVk == 0 ? "None" : S.HotkeyText;
            App.Panel?.RegisterHotkey();
        }

        void Hotkey_KeyDown(object sender, KeyEventArgs e)
        {
            if (!_recording) return;
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;

            if (key == Key.Escape) { Keyboard.ClearFocus(); FocusManager.SetFocusedElement(this, this); return; }
            if (key == Key.Back || key == Key.Delete)
            {
                S.HotkeyVk = 0; S.HotkeyMods = 0; S.HotkeyText = "None";
                Store.SaveSoon();
                Keyboard.ClearFocus();
                return;
            }
            if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftAlt || key == Key.RightAlt
                || key == Key.LeftShift || key == Key.RightShift || key == Key.LWin || key == Key.RWin)
                return;

            var mods = Keyboard.Modifiers;
            if (mods == ModifierKeys.None)
            {
                HotkeyBox.Text = "Add Ctrl, Alt, Shift or Win";
                return;
            }

            uint m = 0;
            string text = "";
            if (mods.HasFlag(ModifierKeys.Control)) { m |= Native.MOD_CONTROL; text += "Ctrl + "; }
            if (mods.HasFlag(ModifierKeys.Alt)) { m |= Native.MOD_ALT; text += "Alt + "; }
            if (mods.HasFlag(ModifierKeys.Shift)) { m |= Native.MOD_SHIFT; text += "Shift + "; }
            if (mods.HasFlag(ModifierKeys.Windows)) { m |= Native.MOD_WIN; text += "Win + "; }
            text += KeyName(key);

            S.HotkeyMods = m;
            S.HotkeyVk = (uint)KeyInterop.VirtualKeyFromKey(key);
            S.HotkeyText = text;
            Store.SaveSoon();
            Keyboard.ClearFocus(); // triggers Blur -> re-registers
        }

        static string KeyName(Key k)
        {
            if (k >= Key.D0 && k <= Key.D9) return ((int)(k - Key.D0)).ToString();
            if (k >= Key.NumPad0 && k <= Key.NumPad9) return "Num " + (int)(k - Key.NumPad0);
            return k switch
            {
                Key.Oem3 => "`",
                Key.OemMinus => "-",
                Key.OemPlus => "=",
                Key.OemComma => ",",
                Key.OemPeriod => ".",
                Key.Oem2 => "/",
                Key.Oem1 => ";",
                Key.Oem7 => "'",
                Key.Oem4 => "[",
                Key.Oem6 => "]",
                Key.Oem5 => "\\",
                _ => k.ToString()
            };
        }

        // ---------- your stuff ----------

        void Export_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export Cubby layout",
                FileName = "Cubby layout.json",
                Filter = "Cubby layout (*.json)|*.json"
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                File.WriteAllText(dlg.FileName, JsonSerializer.Serialize(MainWindow.BuildExport(), Store.Json));
                App.Panel?.ShowToast("Layout exported.");
            }
            catch (Exception ex) { Dialogs.Info(this, "Export failed", ex.Message); }
        }

        void Import_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Import Cubby layout", Filter = "Cubby layout (*.json)|*.json" };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                var file = JsonSerializer.Deserialize<ExportFile>(File.ReadAllText(dlg.FileName), Store.Json);
                if (file == null) throw new InvalidDataException("That file isn't a Cubby layout.");
                var msg = App.Panel?.Import(file) ?? "";
                Dialogs.Info(this, "Import done", msg + " Categories with the same name were merged.");
            }
            catch (Exception ex) { Dialogs.Info(this, "Import failed", ex.Message); }
        }

        void OpenStorage_Click(object sender, RoutedEventArgs e) => FileOps.OpenFolder(Store.StorageDir);

        void PutBack_Click(object sender, RoutedEventArgs e)
        {
            if (!Dialogs.Confirm(this, "Put everything back?",
                    "Every item Cubby moved off your desktop goes back to the desktop and is removed from Cubby. Links and shortcuts to other places stay.",
                    "Put back"))
                return;
            int n = App.Panel?.PutEverythingBack() ?? 0;
            Dialogs.Info(this, "Done", $"{n} item(s) are back on your desktop.");
        }

        void Exit_Click(object sender, RoutedEventArgs e) => App.Current.ExitApp();

        void Title_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left) { try { DragMove(); } catch { } }
        }

        void Close_Click(object sender, RoutedEventArgs e) => Close();

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Escape && !_recording) Close();
            base.OnKeyDown(e);
        }
    }
}
