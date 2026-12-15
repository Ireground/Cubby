using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace Cubby
{
    public abstract class Observable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected void Raise([CallerMemberName] string name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (Equals(field, value)) return false;
            field = value;
            Raise(name);
            return true;
        }
    }

    /// <summary>One icon inside a category.</summary>
    public class CubbyItem : Observable
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        string _name = "";
        public string Name { get => _name; set => Set(ref _name, value ?? ""); }

        /// <summary>Absolute path, or "storage:relative\path" for things living in Cubby's storage folder.</summary>
        public string Target { get; set; } = "";

        /// <summary>Where the thing was before Cubby moved it (used by "Put back on desktop").</summary>
        public string OriginalPath { get; set; }

        /// <summary>True when Cubby moved it off the desktop into storage.</summary>
        public bool Moved { get; set; }

        /// <summary>A named line between groups of icons, not a real item. Only Name is used.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool IsSeparator { get; set; }

        /// <summary>True for files Cubby created itself (website links).</summary>
        public bool OwnedFile { get; set; }

        [JsonIgnore] public string FullPath => Store.Resolve(Target);

        [JsonIgnore]
        public bool Missing
        {
            get
            {
                try { var p = FullPath; return !(File.Exists(p) || Directory.Exists(p)); }
                catch { return true; }
            }
        }

        [JsonIgnore]
        public string ToolTipText => Missing ? "Can't find this on this computer:\n" + FullPath : FullPath;

        ImageSource _icon;
        bool _iconRequested;

        [JsonIgnore]
        public ImageSource Icon
        {
            get
            {
                if (_icon == null && !_iconRequested)
                {
                    _iconRequested = true;
                    IconLoader.Queue(this);
                }
                return _icon;
            }
        }

        public void SetIcon(ImageSource src) { _icon = src; Raise(nameof(Icon)); }

        public void Refresh()
        {
            _icon = null;
            _iconRequested = false;
            Raise(nameof(Icon));
            Raise(nameof(Missing));
            Raise(nameof(ToolTipText));
        }
    }

    public class Category : Observable
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        string _name = "";
        public string Name { get => _name; set => Set(ref _name, value ?? ""); }

        string _color = "#3E8BFF";
        public string ColorHex
        {
            get => _color;
            set
            {
                if (Set(ref _color, value ?? "#3E8BFF"))
                {
                    _brush = null; _tint = null;
                    Raise(nameof(ColorBrush));
                    Raise(nameof(TintBrush));
                }
            }
        }

        ObservableCollection<CubbyItem> _items;
        public ObservableCollection<CubbyItem> Items
        {
            get => _items;
            set
            {
                if (_items != null) _items.CollectionChanged -= OnItemsChanged;
                _items = value ?? new ObservableCollection<CubbyItem>();
                _items.CollectionChanged += OnItemsChanged;
                Raise(); Raise(nameof(Count));
            }
        }

        public Category() { Items = new ObservableCollection<CubbyItem>(); }

        void OnItemsChanged(object s, NotifyCollectionChangedEventArgs e) => Raise(nameof(Count));

        [JsonIgnore] public int Count => _items?.Count(i => !i.IsSeparator) ?? 0;

        bool _selected;
        [JsonIgnore] public bool IsSelected { get => _selected; set => Set(ref _selected, value); }

        bool _inline;
        [JsonIgnore] public bool InlineOpen { get => _inline; set => Set(ref _inline, value); }

        bool _dropHover;
        [JsonIgnore] public bool DropHover { get => _dropHover; set => Set(ref _dropHover, value); }

        [JsonIgnore]
        public Color Color
        {
            get
            {
                try { return (Color)ColorConverter.ConvertFromString(_color); }
                catch { return Color.FromRgb(0x3E, 0x8B, 0xFF); }
            }
        }

        Brush _brush, _tint;

        [JsonIgnore]
        public Brush ColorBrush
        {
            get
            {
                if (_brush == null) { var b = new SolidColorBrush(Color); b.Freeze(); _brush = b; }
                return _brush;
            }
        }

        [JsonIgnore]
        public Brush TintBrush
        {
            get
            {
                if (_tint == null)
                {
                    var c = Color; c.A = 0x40;
                    var b = new SolidColorBrush(c); b.Freeze(); _tint = b;
                }
                return _tint;
            }
        }
    }

    public class Layout
    {
        public ObservableCollection<Category> Categories { get; set; } = new ObservableCollection<Category>();
    }

    public class Settings
    {
        /// <summary>Desktop, Edge or Popup.</summary>
        public string Placement { get; set; } = "Desktop";
        /// <summary>Left or Right.</summary>
        public string Side { get; set; } = "Left";
        /// <summary>Panel or Accordion.</summary>
        public string OpenStyle { get; set; } = "Panel";

        public bool Tidy { get; set; } = true;
        public bool HideAfterLaunch { get; set; } = true;
        public bool StartWithWindows { get; set; } = false;

        public uint HotkeyMods { get; set; } = 0x0001 | 0x0002; // Alt + Ctrl
        public uint HotkeyVk { get; set; } = 0x20;              // Space
        public string HotkeyText { get; set; } = "Ctrl + Alt + Space";

        public double Brightness { get; set; } = 0.30;
        public double Opacity { get; set; } = 0.95;
        public double IconSize { get; set; } = 40;
        public int Columns { get; set; } = 4;
        public string AccentHex { get; set; } = "#4F9DFF";

        public double? DesktopLeft { get; set; }
        public double? DesktopTop { get; set; }
    }

    // ---------- export / import ----------

    public class ExportFile
    {
        public int Version { get; set; } = 1;
        public System.Collections.Generic.List<ExportCategory> Categories { get; set; } = new System.Collections.Generic.List<ExportCategory>();
    }

    public class ExportCategory
    {
        public string Name { get; set; }
        public string Color { get; set; }
        public System.Collections.Generic.List<ExportItem> Items { get; set; } = new System.Collections.Generic.List<ExportItem>();
    }

    public class ExportItem
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public string Url { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Separator { get; set; }
    }
}
