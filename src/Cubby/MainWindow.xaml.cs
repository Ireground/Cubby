using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Cubby
{
    public partial class MainWindow : Window
    {
        const double Pad = 10;          // matches Root margin (room for the shadow)
        const int HotkeyId = 0xC0B;
        const string ItemFormat = "Cubby.Item";
        const string CategoryFormat = "Cubby.Category";

        static Settings S => Store.Settings;
        static IList<Category> Cats => Store.Layout.Categories;

        IntPtr _hwnd;
        Category _selected;
        bool _searching;
        List<CubbyItem> _results = new List<CubbyItem>();

        bool _edgeOpen = true;
        DateTime _lastInside = DateTime.Now;
        bool _peek;
        int _modal;
        int _menus;
        bool _dragging;
        DateTime _hiddenAt = DateTime.MinValue;

        readonly DispatcherTimer _edgeTimer, _toastTimer, _animTimer;
        double _animFrom, _animTo;
        DateTime _animStart;

        Point _downPos;
        object _downTag;

        bool Right => S.Side == "Right";

        public MainWindow()
        {
            InitializeComponent();
            CategoryList.ItemsSource = Store.Layout.Categories;

            _edgeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            _edgeTimer.Tick += EdgeTick;
            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _toastTimer.Tick += (s, e) => { _toastTimer.Stop(); Toast.Visibility = Visibility.Collapsed; };
            _animTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(12) };
            _animTimer.Tick += AnimTick;

            SourceInitialized += OnSourceInitialized;
            Deactivated += OnDeactivated;
            SizeChanged += OnSizeChanged;
            PreviewKeyDown += OnKey;
            DragEnter += Window_DragEnter;

            new WindowInteropHelper(this).EnsureHandle();
        }

        // =====================================================================
        //  Window plumbing
        // =====================================================================

        void OnSourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
            // Tool window: no taskbar button, not in Alt+Tab.
            long ex = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
            Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(ex | Native.WS_EX_TOOLWINDOW));
        }

        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Native.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
            {
                ToggleFromOutside();
                handled = true;
            }
            else if (msg == Native.WM_WINDOWPOSCHANGING && S.Placement == "Desktop" && !_peek && _ownedByDesktop)
            {
                // "On desktop" mode: always sit right above the wallpaper, under every other window.
                var wp = Marshal.PtrToStructure<Native.WINDOWPOS>(lParam);
                wp.hwndInsertAfter = Native.HWND_BOTTOM;
                wp.flags &= ~Native.SWP_NOZORDER;
                Marshal.StructureToPtr(wp, lParam, false);
            }
            return IntPtr.Zero;
        }

        bool _ownedByDesktop;

        void SetDesktopOwner(bool on)
        {
            IntPtr owner = IntPtr.Zero;
            if (on) owner = Native.FindWindow("Progman", null);
            _ownedByDesktop = owner != IntPtr.Zero;
            // Owned by the desktop = survives "Show desktop" (Win+D).
            Native.SetWindowLongPtr(_hwnd, Native.GWLP_HWNDPARENT, owner);
        }

        public void RegisterHotkey()
        {
            UnregisterHotkey();
            if (S.HotkeyVk == 0) return;
            if (!Native.RegisterHotKey(_hwnd, HotkeyId, S.HotkeyMods | Native.MOD_NOREPEAT, S.HotkeyVk))
                ShowToast($"The shortcut {S.HotkeyText} is already used by another app. Pick another one in Settings.");
        }

        public void UnregisterHotkey()
        {
            if (_hwnd != IntPtr.Zero) Native.UnregisterHotKey(_hwnd, HotkeyId);
        }

        // =====================================================================
        //  Placement: on desktop / screen edge / pop-up
        // =====================================================================

        public void ApplyPlacement()
        {
            ThemeManager.Apply(S);
            _edgeTimer.Stop();
            _animTimer.Stop();
            _peek = false;

            Grid.SetColumn(Rail, Right ? 1 : 0);
            Grid.SetColumn(Drawer, Right ? 0 : 1);
            Drawer.Margin = Right ? new Thickness(0, 0, 8, 0) : new Thickness(8, 0, 0, 0);

            CloseDrawer();
            ClearSearch();
            foreach (var c in Cats) c.InlineOpen = false;

            switch (S.Placement)
            {
                case "Edge":
                    Topmost = true;
                    SetDesktopOwner(true);
                    Show();
                    UpdateLayout();
                    _edgeOpen = true;
                    CollapseEdge(false);
                    _edgeTimer.Start();
                    break;

                case "Popup":
                    Topmost = true;
                    SetDesktopOwner(false);
                    Hide();
                    break;

                default:
                    Topmost = false;
                    SetDesktopOwner(true);
                    Show();
                    UpdateLayout();
                    PositionDesktop();
                    Native.SetWindowPos(_hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                    break;
            }

            Header.Cursor = S.Placement == "Desktop" ? Cursors.SizeAll : Cursors.Arrow;
            RegisterHotkey();
        }

        static Rect WorkArea => SystemParameters.WorkArea;

        void PositionDesktop()
        {
            var wa = WorkArea;
            double left, top;
            if (S.DesktopLeft.HasValue && S.DesktopTop.HasValue)
            {
                left = S.DesktopLeft.Value;
                top = S.DesktopTop.Value;
            }
            else
            {
                top = wa.Top + 40 - Pad;
                left = Right ? wa.Right - 24 - ActualWidth + Pad : wa.Left + 24 - Pad;
            }
            double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
            double vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
            left = Math.Max(vl - Pad, Math.Min(left, vl + vw - 100));
            top = Math.Max(vt - Pad, Math.Min(top, vt + vh - 100));
            Left = left;
            Top = top;
        }

        void SaveDesktopPosition()
        {
            S.DesktopLeft = Left + (Right && Drawer.IsVisible ? Drawer.ActualWidth + 8 : 0);
            S.DesktopTop = Top;
            Store.SaveSoon();
        }

        void Header_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (S.Placement != "Desktop" || e.ChangedButton != MouseButton.Left) return;
            try { DragMove(); } catch { }
            SaveDesktopPosition();
        }

        void OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            // When the panel sits on the right, it grows to the left so the rail stays put.
            if (!e.WidthChanged || e.PreviousSize.Width <= 0 || !Right) return;
            double delta = e.NewSize.Width - e.PreviousSize.Width;
            Left -= delta;
            _animFrom -= delta;
            _animTo -= delta;
        }

        double EdgeTop => WorkArea.Top + WorkArea.Height * 0.12 - Pad;
        double EdgeOpenLeft => Right ? WorkArea.Right - ActualWidth + Pad : WorkArea.Left - Pad;
        double EdgeClosedLeft => Right ? WorkArea.Right - 4 - Pad : WorkArea.Left + 4 - ActualWidth + Pad;

        void OpenEdge()
        {
            if (_edgeOpen) return;
            _edgeOpen = true;
            _lastInside = DateTime.Now;
            Top = EdgeTop;
            AnimateLeft(EdgeOpenLeft);
        }

        void CollapseEdge(bool animate = true)
        {
            CloseDrawer();
            ClearSearch();
            foreach (var c in Cats) c.InlineOpen = false;
            _edgeOpen = false;
            UpdateLayout();
            Top = EdgeTop;
            if (animate) AnimateLeft(EdgeClosedLeft);
            else { _animTimer.Stop(); Left = EdgeClosedLeft; }
        }

        void AnimateLeft(double target)
        {
            _animFrom = Left;
            _animTo = target;
            _animStart = DateTime.Now;
            _animTimer.Start();
        }

        void AnimTick(object sender, EventArgs e)
        {
            double t = Math.Min(1, (DateTime.Now - _animStart).TotalMilliseconds / 150.0);
            double eased = 1 - Math.Pow(1 - t, 3);
            Left = _animFrom + (_animTo - _animFrom) * eased;
            if (t >= 1) _animTimer.Stop();
        }

        Point CursorDip()
        {
            Native.GetCursorPos(out var p);
            var src = PresentationSource.FromVisual(this);
            if (src?.CompositionTarget != null)
                return src.CompositionTarget.TransformFromDevice.Transform(new Point(p.X, p.Y));
            return new Point(p.X, p.Y);
        }

        void EdgeTick(object sender, EventArgs e)
        {
            if (S.Placement != "Edge") { _edgeTimer.Stop(); return; }
            var p = CursorDip();
            var wa = WorkArea;

            if (!_edgeOpen)
            {
                bool atEdge = Right ? (p.X >= wa.Right - 2 && p.X <= wa.Right + 2)
                                    : (p.X <= wa.Left + 1 && p.X >= wa.Left - 2);
                bool inBand = p.Y >= Top + Pad && p.Y <= Top + ActualHeight - Pad;
                if (atEdge && inBand) OpenEdge();
                return;
            }

            bool inside = p.X >= Left + Pad - 30 && p.X <= Left + ActualWidth - Pad + 30
                       && p.Y >= Top + Pad - 30 && p.Y <= Top + ActualHeight - Pad + 30;
            bool busy = _dragging || _modal > 0 || _menus > 0 || _animTimer.IsEnabled
                        || (SearchBox.IsKeyboardFocused && SearchBox.Text.Length > 0);
            if (inside || busy) _lastInside = DateTime.Now;
            else if ((DateTime.Now - _lastInside).TotalMilliseconds > 650) CollapseEdge();
        }

        void ShowPopup()
        {
            Topmost = true;
            Show();
            UpdateLayout();
            var wa = WorkArea;
            Top = EdgeTop;
            Left = Right ? wa.Right - 12 - ActualWidth + Pad : wa.Left + 12 - Pad;
            Activate();
            FocusSearch();
        }

        void HidePopup()
        {
            CloseDrawer();
            ClearSearch();
            foreach (var c in Cats) c.InlineOpen = false;
            Hide();
            _hiddenAt = DateTime.Now;
        }

        void BeginPeek()
        {
            _peek = true;
            Topmost = true;
            Show();
            Activate();
            FocusSearch();
        }

        void EndPeek()
        {
            _peek = false;
            Topmost = false;
            Native.SetWindowPos(_hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        /// <summary>Hotkey or tray click.</summary>
        public void ToggleFromOutside()
        {
            switch (S.Placement)
            {
                case "Popup":
                    if (IsVisible) HidePopup();
                    else if ((DateTime.Now - _hiddenAt).TotalMilliseconds > 350) ShowPopup();
                    break;
                case "Edge":
                    if (_edgeOpen && IsActive) CollapseEdge();
                    else { OpenEdge(); Activate(); FocusSearch(); }
                    break;
                default:
                    if (_peek) EndPeek(); else BeginPeek();
                    break;
            }
        }

        /// <summary>Tray "Show Cubby" or a second launch of Cubby.exe.</summary>
        public void ShowFromOutside()
        {
            switch (S.Placement)
            {
                case "Popup": if (!IsVisible) ShowPopup(); else Activate(); break;
                case "Edge": OpenEdge(); Activate(); FocusSearch(); break;
                default: BeginPeek(); break;
            }
        }

        void OnDeactivated(object sender, EventArgs e)
        {
            if (_modal > 0 || _dragging) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_modal > 0 || _dragging || IsActive) return;
                if (S.Placement == "Popup" && IsVisible) HidePopup();
                else if (S.Placement == "Desktop" && _peek) EndPeek();
            }), DispatcherPriority.Background);
        }

        void AfterLaunch()
        {
            ClearSearch();
            if (!S.HideAfterLaunch) return;
            if (S.Placement == "Popup") HidePopup();
            else if (S.Placement == "Edge") CollapseEdge();
            else if (_peek) EndPeek();
        }

        void FocusSearch()
        {
            Dispatcher.BeginInvoke(new Action(() => { SearchBox.Focus(); Keyboard.Focus(SearchBox); }), DispatcherPriority.Input);
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (SearchBox.Text.Length > 0) ClearSearch();
            else if (Drawer.IsVisible) CloseDrawer();
            else if (S.Placement == "Popup") HidePopup();
            else if (S.Placement == "Edge") CollapseEdge();
            else if (_peek) EndPeek();
        }

        void Window_DragEnter(object sender, DragEventArgs e)
        {
            if (S.Placement == "Edge" && !_edgeOpen) OpenEdge();
        }

        // =====================================================================
        //  Toast
        // =====================================================================

        public void ShowToast(string text)
        {
            ToastText.Text = text;
            Toast.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        // =====================================================================
        //  Drawer, accordion, search
        // =====================================================================

        void SelectCategory(Category cat)
        {
            if (S.OpenStyle == "Accordion")
            {
                cat.InlineOpen = !cat.InlineOpen;
                return;
            }
            if (_selected == cat && Drawer.IsVisible && !_searching) CloseDrawer();
            else
            {
                if (_searching) ClearSearch();
                OpenDrawer(cat);
            }
        }

        void OpenDrawer(Category cat)
        {
            if (_selected != null) _selected.IsSelected = false;
            _selected = cat;
            cat.IsSelected = true;
            DrawerList.ItemsSource = cat.Items;
            DrawerAdd.Visibility = Visibility.Visible;
            Drawer.Visibility = Visibility.Visible;
            RefreshDrawer();
        }

        void CloseDrawer()
        {
            Drawer.Visibility = Visibility.Collapsed;
            if (_selected != null) _selected.IsSelected = false;
            _selected = null;
            DrawerList.ItemsSource = null;
        }

        void RefreshDrawer()
        {
            if (!Drawer.IsVisible && Drawer.Visibility != Visibility.Visible) return;
            if (_searching)
            {
                DrawerTitle.Text = "Results";
                DrawerDot.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
                DrawerEmptyText.Text = "Nothing matches “" + SearchBox.Text.Trim() + "”";
            }
            else if (_selected != null)
            {
                DrawerTitle.Text = _selected.Name;
                DrawerDot.Background = _selected.ColorBrush;
                DrawerList.Tag = _selected.ColorBrush;   // separator lines use the category's colour
                DrawerEmptyText.Text = "Drag programs, files, folders or website links here";
            }
            DrawerEmpty.Visibility = DrawerList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void Search_TextChanged(object sender, TextChangedEventArgs e)
        {
            var q = SearchBox.Text.Trim();
            if (q.Length == 0)
            {
                if (!_searching) return;
                _searching = false;
                _results.Clear();
                if (_selected != null) OpenDrawer(_selected);
                else CloseDrawer();
                return;
            }
            _searching = true;
            _results = Cats.SelectMany(c => c.Items)
                .Where(i => !i.IsSeparator && i.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(i => i.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(i => i.Name)
                .ToList();
            DrawerList.ItemsSource = _results;
            DrawerAdd.Visibility = Visibility.Collapsed;
            Drawer.Visibility = Visibility.Visible;
            if (S.Placement == "Edge") OpenEdge();
            RefreshDrawer();
        }

        void Search_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && _searching && _results.Count > 0)
            {
                Launch(_results[0]);
                e.Handled = true;
            }
        }

        void ClearSearch()
        {
            if (SearchBox.Text.Length > 0) SearchBox.Text = "";
            _searching = false;
        }

        void CloseDrawer_Click(object sender, RoutedEventArgs e)
        {
            ClearSearch();
            CloseDrawer();
        }

        void Settings_Click(object sender, RoutedEventArgs e) => App.Current.OpenSettings();

        // =====================================================================
        //  Launching
        // =====================================================================

        void Launch(CubbyItem item)
        {
            if (item.Missing)
            {
                ShowToast($"Can't find “{item.Name}”. It may have been moved or deleted.");
                return;
            }
            try
            {
                FileOps.Open(item.FullPath);
                AfterLaunch();
            }
            catch (Exception ex)
            {
                ShowToast($"Couldn't open “{item.Name}”: {ex.Message}");
            }
        }

        // =====================================================================
        //  Mouse: tiles
        // =====================================================================

        void Tile_MouseDown(object sender, MouseButtonEventArgs e)
        {
            _downPos = e.GetPosition(this);
            _downTag = (sender as FrameworkElement)?.Tag;
        }

        void Tile_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || !(_downTag is CubbyItem item)) return;
            if (((sender as FrameworkElement)?.Tag) != item) return;
            var d = e.GetPosition(this) - _downPos;
            if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
            _downTag = null;
            StartItemDrag((DependencyObject)sender, item);
        }

        void Tile_MouseUp(object sender, MouseButtonEventArgs e)
        {
            var item = (sender as FrameworkElement)?.Tag as CubbyItem;
            if (item != null && ReferenceEquals(_downTag, item)) Launch(item);
            _downTag = null;
        }

        void Separator_MouseDown(object sender, MouseButtonEventArgs e)
        {
            _downPos = e.GetPosition(this);
            _downTag = (sender as FrameworkElement)?.Tag;
            if (e.ClickCount == 2 && _downTag is CubbyItem sep)
            {
                _downTag = null;
                e.Handled = true;
                RenameItem(sep);
            }
        }

        void StartItemDrag(DependencyObject source, CubbyItem item)
        {
            var data = new DataObject();
            data.SetData(ItemFormat, item.Id);
            // Lets you drag straight from Cubby into other apps too (e.g. a sample into REAPER).
            if (!item.IsSeparator && !item.Missing) data.SetData(DataFormats.FileDrop, new[] { item.FullPath });
            _dragging = true;
            try { DragDrop.DoDragDrop(source, data, DragDropEffects.Copy | DragDropEffects.Link); }
            catch { }
            finally { _dragging = false; ClearDropHover(); }
        }

        // =====================================================================
        //  Mouse: category buttons
        // =====================================================================

        void Cat_MouseDown(object sender, MouseButtonEventArgs e)
        {
            _downPos = e.GetPosition(this);
            _downTag = (sender as FrameworkElement)?.Tag;
        }

        void Cat_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || !(_downTag is Category cat)) return;
            if (((sender as FrameworkElement)?.Tag) != cat) return;
            var d = e.GetPosition(this) - _downPos;
            if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
            _downTag = null;
            var data = new DataObject();
            data.SetData(CategoryFormat, cat.Id);
            _dragging = true;
            try { DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Move); }
            catch { }
            finally { _dragging = false; ClearDropHover(); }
        }

        void Cat_MouseUp(object sender, MouseButtonEventArgs e)
        {
            var cat = (sender as FrameworkElement)?.Tag as Category;
            if (cat != null && ReferenceEquals(_downTag, cat)) SelectCategory(cat);
            _downTag = null;
        }

        // =====================================================================
        //  Drag & drop in
        // =====================================================================

        static bool IsInternalItem(IDataObject d) => d.GetDataPresent(ItemFormat);
        static bool IsInternalCategory(IDataObject d) => d.GetDataPresent(CategoryFormat);

        static bool HasExternal(IDataObject d)
            => d.GetDataPresent(DataFormats.FileDrop) || ReadDroppedUrl(d) != null;

        void Any_DragOver(object sender, DragEventArgs e)
        {
            if (IsInternalItem(e.Data)) e.Effects = DragDropEffects.Copy;
            else if (IsInternalCategory(e.Data)) e.Effects = DragDropEffects.None;
            else if (HasExternal(e.Data)) e.Effects = DragDropEffects.Copy;
            else e.Effects = DragDropEffects.None;
            e.Handled = true;
        }

        void Tile_DragOver(object sender, DragEventArgs e)
        {
            if (_searching) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
            Any_DragOver(sender, e);
        }

        void Cat_DragEnter(object sender, DragEventArgs e)
        {
            ClearDropHover();
            if ((sender as FrameworkElement)?.Tag is Category cat) cat.DropHover = true;
        }

        void Cat_DragOver(object sender, DragEventArgs e)
        {
            if (IsInternalCategory(e.Data)) { e.Effects = DragDropEffects.Move; e.Handled = true; }
            else Any_DragOver(sender, e);
        }

        void Cat_DragLeave(object sender, DragEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is Category cat) cat.DropHover = false;
        }

        void ClearDropHover()
        {
            foreach (var c in Cats) c.DropHover = false;
        }

        void Cat_Drop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            ClearDropHover();
            if (!((sender as FrameworkElement)?.Tag is Category cat)) return;

            if (IsInternalCategory(e.Data))
            {
                var moving = FindCategory(e.Data.GetData(CategoryFormat) as string);
                if (moving == null || moving == cat) return;
                int from = Cats.IndexOf(moving), to = Cats.IndexOf(cat);
                Store.Layout.Categories.Move(from, to);
                Store.SaveSoon();
                return;
            }
            HandleDrop(e.Data, cat, -1);
            if (S.OpenStyle == "Accordion") cat.InlineOpen = true;
            else if (_selected != cat || !Drawer.IsVisible) { ClearSearch(); OpenDrawer(cat); }
        }

        void Inline_Drop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.Tag is Category cat)
                HandleDrop(e.Data, cat, DropIndex(FindChild<ItemsControl>((DependencyObject)sender), e));
        }

        static T FindChild<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; root != null && i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T hit) return hit;
                var deeper = FindChild<T>(child);
                if (deeper != null) return deeper;
            }
            return null;
        }

        /// <summary>Dropped on empty space: put it after the nearest icon before that spot, so it stays in that section.</summary>
        static int DropIndex(ItemsControl list, DragEventArgs e)
        {
            if (list == null) return -1;
            int index = 0;
            for (int i = 0; i < list.Items.Count; i++)
            {
                if (!(list.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement el)) continue;
                var p = e.GetPosition(el);
                bool rowAbove = p.Y >= el.ActualHeight;
                bool sameRowBefore = p.Y >= 0 && p.X >= 0;
                if (rowAbove || sameRowBefore) index = i + 1;
            }
            return index;
        }

        void Drawer_Drop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (_searching) { ShowToast("Clear the search first, then drop into a category."); return; }
            var cat = _selected;
            if (cat == null) return;
            HandleDrop(e.Data, cat, DropIndex(DrawerList, e));
        }

        void Tile_Drop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (_searching) return;
            if (!((sender as FrameworkElement)?.Tag is CubbyItem target)) return;
            var cat = CategoryOf(target);
            if (cat == null) return;
            int at = cat.Items.IndexOf(target);
            if (target.IsSeparator) at++;          // dropped on a separator: first in that section
            else if (IsInternalItem(e.Data))
            {
                // Icon onto a later icon in the same section: take its place (the others close up),
                // which means landing after it. A separator always lands right above the icon.
                var dragged = FindItem(e.Data.GetData(ItemFormat) as string, out var from);
                if (dragged != null && !dragged.IsSeparator && from == cat && cat.Items.IndexOf(dragged) < at) at++;
            }
            HandleDrop(e.Data, cat, at);
        }

        void NewCategoryDrop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (IsInternalCategory(e.Data)) return;
            var cat = CreateCategory();
            if (cat == null) return;
            HandleDrop(e.Data, cat, -1);
        }

        void HandleDrop(IDataObject data, Category cat, int index)
        {
            if (IsInternalItem(data))
            {
                var id = data.GetData(ItemFormat) as string;
                var item = FindItem(id, out var from);
                if (item == null) return;
                MoveItem(item, from, cat, index);
                return;
            }

            if (data.GetDataPresent(DataFormats.FileDrop))
            {
                var paths = data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null && paths.Length > 0) { AddPaths(cat, paths, index); return; }
            }

            var url = ReadDroppedUrl(data);
            if (url != null) AddUrl(cat, url, ReadDroppedTitle(data), index);
        }

        static string ReadDroppedUrl(IDataObject d)
        {
            try
            {
                if (d.GetDataPresent("UniformResourceLocatorW") && d.GetData("UniformResourceLocatorW") is MemoryStream ms)
                {
                    var s = Encoding.Unicode.GetString(ms.ToArray()).TrimEnd('\0').Trim();
                    if (IsWebUrl(s)) return s;
                }
                if (d.GetDataPresent(DataFormats.UnicodeText) && d.GetData(DataFormats.UnicodeText) is string t)
                {
                    t = t.Trim();
                    if (IsWebUrl(t)) return t;
                }
            }
            catch { }
            return null;
        }

        static bool IsWebUrl(string s)
            => !string.IsNullOrEmpty(s) && !s.Contains('\n')
               && Uri.TryCreate(s, UriKind.Absolute, out var u)
               && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);

        /// <summary>Browsers include the page title as a .url file name in FileGroupDescriptorW.</summary>
        static string ReadDroppedTitle(IDataObject d)
        {
            try
            {
                if (d.GetDataPresent("FileGroupDescriptorW") && d.GetData("FileGroupDescriptorW") is MemoryStream ms)
                {
                    var bytes = ms.ToArray();
                    if (bytes.Length >= 76 + 2)
                    {
                        var name = Encoding.Unicode.GetString(bytes, 76, Math.Min(520, bytes.Length - 76));
                        int z = name.IndexOf('\0');
                        if (z >= 0) name = name.Substring(0, z);
                        if (name.EndsWith(".url", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
                        name = name.Trim();
                        if (name.Length > 0) return name;
                    }
                }
            }
            catch { }
            return null;
        }

        // =====================================================================
        //  Adding, moving, removing items
        // =====================================================================

        Category CategoryOf(CubbyItem item) => Cats.FirstOrDefault(c => c.Items.Contains(item));

        CubbyItem FindItem(string id, out Category cat)
        {
            foreach (var c in Cats)
                foreach (var i in c.Items)
                    if (i.Id == id) { cat = c; return i; }
            cat = null;
            return null;
        }

        Category FindCategory(string id) => Cats.FirstOrDefault(c => c.Id == id);

        /// <summary>index = the gap to drop into, counted before the item is taken out (-1 = at the end).</summary>
        void MoveItem(CubbyItem item, Category from, Category to, int index)
        {
            int old = from.Items.IndexOf(item);
            if (from == to)
            {
                if (index < 0) index = to.Items.Count;
                if (index > old) index--;
                if (index == old) return;
                to.Items.Move(old, Math.Max(0, Math.Min(index, to.Items.Count - 1)));
            }
            else
            {
                from.Items.RemoveAt(old);
                if (index < 0 || index > to.Items.Count) to.Items.Add(item);
                else to.Items.Insert(index, item);
            }
            Store.SaveSoon();
            RefreshDrawer();
        }

        void Insert(Category cat, CubbyItem item, ref int index)
        {
            if (index < 0 || index > cat.Items.Count) cat.Items.Add(item);
            else cat.Items.Insert(index++, item);
        }

        void AddPaths(Category cat, IEnumerable<string> paths, int index)
        {
            int moved = 0, linked = 0, skipped = 0;
            var problems = new List<string>();

            foreach (var raw in paths)
            {
                string p = raw;
                if (!FileOps.Exists(p)) continue;

                if (p.StartsWith(Store.StorageDir, StringComparison.OrdinalIgnoreCase)
                    || Cats.SelectMany(c => c.Items).Any(i => string.Equals(i.FullPath, p, StringComparison.OrdinalIgnoreCase)))
                {
                    skipped++;
                    continue;
                }

                var item = new CubbyItem { Name = FileOps.DisplayName(p), Target = p };

                if (S.Tidy && FileOps.IsOnDesktop(p))
                {
                    try
                    {
                        var dest = FileOps.MoveToStorage(p);
                        item.Target = Store.ToStorageTarget(dest);
                        item.OriginalPath = p;
                        item.Moved = true;
                        moved++;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        linked++;
                        problems.Add(FileOps.IsOnPublicDesktop(p)
                            ? $"“{item.Name}” is a shortcut for all users, so Windows needs admin rights to move it. I added it, but it's still on your desktop; you can delete that copy yourself."
                            : $"Windows wouldn't let me move “{item.Name}”, so I added it without moving it.");
                    }
                    catch (IOException)
                    {
                        linked++;
                        problems.Add($"“{item.Name}” is open or in use, so I added it without moving it.");
                    }
                }
                else linked++;

                Insert(cat, item, ref index);
            }

            Store.SaveSoon();
            RefreshDrawer();

            if (problems.Count > 0) ShowToast(problems[0] + (problems.Count > 1 ? $" (+{problems.Count - 1} more)" : ""));
            else if (moved > 0) ShowToast($"Added {moved + linked} to {cat.Name}, {moved} moved off the desktop.");
            else if (skipped > 0 && linked == 0) ShowToast("That's already in Cubby.");
        }

        void AddUrl(Category cat, string url, string title, int index)
        {
            try
            {
                string name = title;
                if (string.IsNullOrWhiteSpace(name))
                {
                    var host = new Uri(url).Host;
                    name = host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host.Substring(4) : host;
                }
                var file = FileOps.CreateUrlFile(name, url);
                var item = new CubbyItem { Name = name, Target = Store.ToStorageTarget(file), OwnedFile = true };
                Insert(cat, item, ref index);
                Store.SaveSoon();
                RefreshDrawer();
            }
            catch (Exception ex) { ShowToast("Couldn't add that link: " + ex.Message); }
        }

        void AddSeparator(Category cat, int index)
        {
            _modal++;
            string name;
            try { name = Dialogs.Prompt(this, "New separator", "", "Add"); }
            finally { _modal--; }
            if (name == null) return;
            Insert(cat, new CubbyItem { Name = name, IsSeparator = true }, ref index);
            Store.SaveSoon();
            RefreshDrawer();
        }

        void RenameItem(CubbyItem item)
        {
            _modal++;
            try
            {
                var n = Dialogs.Prompt(this, item.IsSeparator ? "Rename separator" : "Rename", item.Name);
                if (n != null) { item.Name = n; Store.SaveSoon(); }
            }
            finally { _modal--; }
        }

        /// <summary>Takes an item out of Cubby without putting it back: the stored file goes to the Recycle Bin.</summary>
        void DeleteItem(CubbyItem item, Category cat)
        {
            var path = item.FullPath;
            bool exists = FileOps.Exists(path);
            if (exists && !FileOps.IsShortcut(path))
            {
                // Not a shortcut but the real thing: make sure.
                _modal++;
                bool ok;
                try
                {
                    ok = Dialogs.Confirm(this, $"Delete “{item.Name}”?",
                        Directory.Exists(path)
                            ? "This is a real folder, not a shortcut. The folder and everything in it will go to the Recycle Bin."
                            : "This is the real file, not a shortcut. It will go to the Recycle Bin.",
                        "Delete", true);
                }
                finally { _modal--; }
                if (!ok) return;
            }

            string note = $"“{item.Name}” is in the Recycle Bin.";
            _modal++;
            try { if (exists) FileOps.Recycle(path); else note = $"“{item.Name}” is gone from Cubby."; }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                App.Log("Recycle failed: " + ex.Message);
                if (!FileOps.IsShortcut(path)) { ShowToast($"Couldn't delete “{item.Name}”: {ex.Message}"); return; }
                // A shortcut Windows won't let go of shouldn't stay stuck in Cubby.
                note = $"“{item.Name}” is gone from Cubby. Windows wouldn't delete the shortcut file, so it's still in the storage folder.";
            }
            finally { _modal--; }

            IconLoader.Forget(path);
            cat.Items.Remove(item);
            Store.SaveSoon();
            RefreshDrawer();
            ShowToast(note);
        }

        /// <summary>Removes an item from Cubby. Moved things go back to the desktop; nothing of yours is deleted.</summary>
        bool RemoveItem(CubbyItem item, Category cat, bool quiet = false)
        {
            try
            {
                if (item.Moved && FileOps.Exists(item.FullPath))
                {
                    FileOps.PutBack(item);
                    if (!quiet) ShowToast($"“{item.Name}” is back on your desktop.");
                    IconLoader.Forget(item.FullPath);
                }
                else if (item.OwnedFile && File.Exists(item.FullPath))
                {
                    File.Delete(item.FullPath); // a link Cubby made itself
                }
                cat.Items.Remove(item);
                Store.SaveSoon();
                RefreshDrawer();
                return true;
            }
            catch (Exception ex)
            {
                ShowToast($"Couldn't put “{item.Name}” back: {ex.Message} You can still right-click it and delete it.");
                return false;
            }
        }

        public int PutEverythingBack()
        {
            int count = 0;
            foreach (var cat in Cats.ToList())
                foreach (var item in cat.Items.Where(i => i.Moved).ToList())
                    if (RemoveItem(item, cat, true)) count++;
            return count;
        }

        // =====================================================================
        //  Categories
        // =====================================================================

        Category CreateCategory()
        {
            _modal++;
            string name;
            try { name = Dialogs.Prompt(this, "New category", "New category", "Create"); }
            finally { _modal--; }
            if (name == null) return null;
            var cat = new Category { Name = name, ColorHex = Store.Palette[Cats.Count % Store.Palette.Length] };
            Store.Layout.Categories.Add(cat);
            Store.SaveSoon();
            return cat;
        }

        void AddCategory_Click(object sender, RoutedEventArgs e)
        {
            var cat = CreateCategory();
            if (cat == null) return;
            if (S.OpenStyle == "Accordion") cat.InlineOpen = true;
            else { ClearSearch(); OpenDrawer(cat); }
        }

        void DeleteCategory(Category cat)
        {
            int moved = cat.Items.Count(i => i.Moved);
            string msg = moved > 0
                ? $"The {moved} item(s) Cubby moved off your desktop will go back to the desktop. Nothing gets deleted."
                : "Only the category and its icons are removed from Cubby. Your files aren't touched.";
            _modal++;
            bool ok;
            try { ok = Dialogs.Confirm(this, $"Delete “{cat.Name}”?", msg, "Delete", true); }
            finally { _modal--; }
            if (!ok) return;

            foreach (var item in cat.Items.ToList())
                if (!RemoveItem(item, cat, true)) { ShowToast("Some items couldn't be put back, so the category was kept."); return; }
            if (_selected == cat) CloseDrawer();
            Store.Layout.Categories.Remove(cat);
            Store.SaveSoon();
        }

        // =====================================================================
        //  Right-click menus
        // =====================================================================

        ContextMenu NewMenu(FrameworkElement target)
        {
            var menu = new ContextMenu { PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
            menu.Opened += (s, e) => _menus++;
            menu.Closed += (s, e) => _menus = Math.Max(0, _menus - 1);
            return menu;
        }

        static MenuItem Entry(string text, Action action, bool enabled = true)
        {
            var mi = new MenuItem { Header = text, IsEnabled = enabled };
            if (action != null) mi.Click += (s, e) => action();
            return mi;
        }

        void Tile_RightClick(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (!((sender as FrameworkElement)?.Tag is CubbyItem item)) return;
            var cat = CategoryOf(item);
            if (cat == null) return;
            var menu = NewMenu((FrameworkElement)sender);

            menu.Items.Add(Entry("Open", () => Launch(item)));
            menu.Items.Add(Entry("Show in folder", () => FileOps.ShowInExplorer(item.FullPath)));
            menu.Items.Add(Entry("Rename…", () => RenameItem(item)));
            if (!_searching) menu.Items.Add(Entry("Add separator above…", () => AddSeparator(cat, cat.Items.IndexOf(item))));

            var others = Cats.Where(c => c != cat).ToList();
            if (others.Count > 0)
            {
                menu.Items.Add(new Separator());
                menu.Items.Add(Entry("Move to", null, false));
                foreach (var other in others)
                {
                    var target = other;
                    var header = new StackPanel { Orientation = Orientation.Horizontal };
                    header.Children.Add(new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(3), Background = target.ColorBrush, Margin = new Thickness(4, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center });
                    header.Children.Add(new TextBlock { Text = target.Name });
                    var mi = new MenuItem { Header = header };
                    mi.Click += (s, a) => MoveItem(item, cat, target, -1);
                    menu.Items.Add(mi);
                }
            }

            menu.Items.Add(new Separator());
            if (item.Moved)
            {
                menu.Items.Add(Entry("Put back on desktop", () => RemoveItem(item, cat)));
                menu.Items.Add(Entry(FileOps.IsShortcut(item.FullPath) || item.Missing ? "Delete shortcut" : "Delete…", () => DeleteItem(item, cat)));
            }
            else menu.Items.Add(Entry("Remove from Cubby", () => RemoveItem(item, cat)));
            menu.IsOpen = true;
        }

        void Separator_RightClick(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (!((sender as FrameworkElement)?.Tag is CubbyItem sep)) return;
            var cat = CategoryOf(sep);
            if (cat == null) return;
            var menu = NewMenu((FrameworkElement)sender);
            menu.Items.Add(Entry("Rename…", () => RenameItem(sep)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Entry("Remove separator", () =>
            {
                cat.Items.Remove(sep);   // the icons stay
                Store.SaveSoon();
                RefreshDrawer();
            }));
            menu.IsOpen = true;
        }

        void Cat_RightClick(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (!((sender as FrameworkElement)?.Tag is Category cat)) return;
            var menu = NewMenu((FrameworkElement)sender);

            menu.Items.Add(Entry("Rename…", () =>
            {
                _modal++;
                try
                {
                    var n = Dialogs.Prompt(this, "Rename category", cat.Name);
                    if (n != null) { cat.Name = n; Store.SaveSoon(); RefreshDrawer(); }
                }
                finally { _modal--; }
            }));

            menu.Items.Add(Entry("Add a separator…", () => AddSeparator(cat, -1)));

            // Colour swatches right inside the menu
            var swatches = new WrapPanel { Width = 170, Margin = new Thickness(0, 2, 0, 2) };
            foreach (var hex in Store.Palette)
            {
                var color = hex;
                var sw = new Border
                {
                    Width = 22, Height = 22, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 8, 8),
                    Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)),
                    BorderThickness = new Thickness(2),
                    BorderBrush = string.Equals(cat.ColorHex, color, StringComparison.OrdinalIgnoreCase) ? Brushes.White : Brushes.Transparent,
                    Cursor = Cursors.Hand
                };
                sw.MouseLeftButtonUp += (s, a) =>
                {
                    cat.ColorHex = color;
                    Store.SaveSoon();
                    RefreshDrawer();
                    menu.IsOpen = false;
                };
                swatches.Children.Add(sw);
            }
            var colourBlock = new StackPanel();
            colourBlock.Children.Add(new TextBlock { Text = "Colour", Margin = new Thickness(0, 0, 0, 8) });
            colourBlock.Children.Add(swatches);
            menu.Items.Add(new MenuItem { Header = colourBlock, StaysOpenOnClick = true });

            int idx = Cats.IndexOf(cat);
            menu.Items.Add(new Separator());
            menu.Items.Add(Entry("Move up", () => { Store.Layout.Categories.Move(idx, idx - 1); Store.SaveSoon(); }, idx > 0));
            menu.Items.Add(Entry("Move down", () => { Store.Layout.Categories.Move(idx, idx + 1); Store.SaveSoon(); }, idx < Cats.Count - 1));
            menu.Items.Add(new Separator());
            menu.Items.Add(Entry("Delete category…", () => DeleteCategory(cat)));
            menu.IsOpen = true;
        }

        void DrawerAdd_Click(object sender, RoutedEventArgs e)
        {
            var cat = _selected;
            if (cat == null) return;
            var menu = NewMenu((FrameworkElement)sender);
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.Items.Add(Entry("Add a website…", () =>
            {
                _modal++;
                string url;
                try { url = Dialogs.Prompt(this, "Add a website", "https://", "Add"); }
                finally { _modal--; }
                if (url == null) return;
                if (!url.Contains("://")) url = "https://" + url;
                if (!IsWebUrl(url)) { ShowToast("That doesn't look like a web address."); return; }
                AddUrl(cat, url, null, -1);
            }));
            menu.Items.Add(Entry("Add files…", () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Add to " + cat.Name, DereferenceLinks = false };
                _modal++;
                try { if (dlg.ShowDialog(this) == true) AddPaths(cat, dlg.FileNames, -1); }
                finally { _modal--; }
            }));
            menu.Items.Add(Entry("Add a folder…", () =>
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Add a folder to " + cat.Name };
                _modal++;
                try { if (dlg.ShowDialog(this) == true) AddPaths(cat, new[] { dlg.FolderName }, -1); }
                finally { _modal--; }
            }));
            menu.Items.Add(new Separator());
            menu.Items.Add(Entry("Add a separator…", () => AddSeparator(cat, -1)));
            menu.IsOpen = true;
        }

        // =====================================================================
        //  Export / import (used by Settings)
        // =====================================================================

        public static ExportFile BuildExport()
        {
            var ex = new ExportFile();
            foreach (var c in Cats)
            {
                var ec = new ExportCategory { Name = c.Name, Color = c.ColorHex };
                foreach (var i in c.Items)
                {
                    if (i.IsSeparator) { ec.Items.Add(new ExportItem { Name = i.Name, Separator = true }); continue; }
                    var url = i.OwnedFile ? FileOps.ReadUrl(i.FullPath) : null;
                    ec.Items.Add(new ExportItem { Name = i.Name, Path = url == null ? i.FullPath : null, Url = url });
                }
                ex.Categories.Add(ec);
            }
            return ex;
        }

        public string Import(ExportFile file)
        {
            int added = 0, missing = 0;
            foreach (var ec in file.Categories ?? new List<ExportCategory>())
            {
                var cat = Cats.FirstOrDefault(c => string.Equals(c.Name, ec.Name, StringComparison.OrdinalIgnoreCase));
                if (cat == null)
                {
                    cat = new Category { Name = ec.Name ?? "Imported", ColorHex = ec.Color ?? Store.Palette[Cats.Count % Store.Palette.Length] };
                    Store.Layout.Categories.Add(cat);
                }
                foreach (var ei in ec.Items ?? new List<ExportItem>())
                {
                    if (ei.Separator)
                    {
                        if (!cat.Items.Any(i => i.IsSeparator && i.Name == ei.Name))
                            cat.Items.Add(new CubbyItem { Name = ei.Name ?? "", IsSeparator = true });
                    }
                    else if (!string.IsNullOrEmpty(ei.Url))
                    {
                        if (cat.Items.Any(i => i.OwnedFile && FileOps.ReadUrl(i.FullPath) == ei.Url)) continue;
                        var f = FileOps.CreateUrlFile(ei.Name ?? "Link", ei.Url);
                        cat.Items.Add(new CubbyItem { Name = ei.Name, Target = Store.ToStorageTarget(f), OwnedFile = true });
                        added++;
                    }
                    else if (!string.IsNullOrEmpty(ei.Path))
                    {
                        if (cat.Items.Any(i => string.Equals(i.FullPath, ei.Path, StringComparison.OrdinalIgnoreCase))) continue;
                        cat.Items.Add(new CubbyItem { Name = ei.Name ?? FileOps.DisplayName(ei.Path), Target = ei.Path });
                        added++;
                        if (!FileOps.Exists(ei.Path)) missing++;
                    }
                }
            }
            Store.SaveSoon();
            RefreshDrawer();
            return missing > 0
                ? $"Imported {added} icons. {missing} point to files that aren't on this computer (they're faded)."
                : $"Imported {added} icons.";
        }
    }
}
