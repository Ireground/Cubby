using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace Cubby
{
    /// <summary>Small dark dialogs (rename, confirm) so nothing looks like a grey Windows box.</summary>
    public static class Dialogs
    {
        static (Window win, StackPanel body, StackPanel buttons) Shell(Window owner, string title)
        {
            var win = new Window
            {
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize,
                SizeToContent = SizeToContent.WidthAndHeight,
                ShowInTaskbar = false,
                Topmost = true,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                FontFamily = (FontFamily)Application.Current.Resources["UiFont"],
                FontSize = 13,
                Title = title
            };
            win.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            if (owner != null && owner.IsVisible)
            {
                win.Owner = owner;
                win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }

            var border = new Border
            {
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(20, 18, 20, 18),
                Margin = new Thickness(12),
                BorderThickness = new Thickness(1),
                MinWidth = 340,
                Effect = (System.Windows.Media.Effects.Effect)Application.Current.Resources["PanelShadow"]
            };
            border.SetResourceReference(Border.BackgroundProperty, "MenuBrush");
            border.SetResourceReference(Border.BorderBrushProperty, "PanelBorderBrush");
            border.MouseLeftButtonDown += (s, e) => { try { win.DragMove(); } catch { } };

            var root = new StackPanel();
            root.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
            var body = new StackPanel();
            root.Children.Add(body);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            root.Children.Add(buttons);
            border.Child = root;
            win.Content = border;
            return (win, body, buttons);
        }

        static Button MakeButton(string text, string style, bool isDefault, bool isCancel)
        {
            var b = new Button { Content = text, IsDefault = isDefault, IsCancel = isCancel, Margin = new Thickness(8, 0, 0, 0), MinWidth = 84 };
            b.Style = (Style)Application.Current.Resources[style];
            return b;
        }

        public static string Prompt(Window owner, string title, string initial, string okText = "Save")
        {
            var (win, body, buttons) = Shell(owner, title);
            var box = new TextBox { Text = initial ?? "", MinWidth = 300 };
            body.Children.Add(box);
            var cancel = MakeButton("Cancel", "GhostButton", false, true);
            var ok = MakeButton(okText, "PrimaryButton", true, false);
            ok.Click += (s, e) => win.DialogResult = true;
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            win.Loaded += (s, e) => { box.Focus(); Keyboard.Focus(box); box.SelectAll(); };
            bool? result = win.ShowDialog();
            if (result != true) return null;
            var text = box.Text.Trim();
            return string.IsNullOrEmpty(text) ? null : text;
        }

        public static void Info(Window owner, string title, string message)
        {
            var (win, body, buttons) = Shell(owner, title);
            body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 340, LineHeight = 19 });
            var ok = MakeButton("OK", "PrimaryButton", true, true);
            ok.Click += (s, e) => win.DialogResult = true;
            buttons.Children.Add(ok);
            win.ShowDialog();
        }

        public static bool Confirm(Window owner, string title, string message, string okText, bool danger = false)
        {
            var (win, body, buttons) = Shell(owner, title);
            body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 340, LineHeight = 19 });
            var cancel = MakeButton("Cancel", "GhostButton", false, true);
            var ok = MakeButton(okText, danger ? "DangerButton" : "PrimaryButton", true, false);
            ok.Click += (s, e) => win.DialogResult = true;
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            return win.ShowDialog() == true;
        }
    }

    /// <summary>Picks the icon tile or the separator line for each entry in a category.</summary>
    public class TileSelector : DataTemplateSelector
    {
        public DataTemplate Tile { get; set; }
        public DataTemplate Separator { get; set; }
        public override DataTemplate SelectTemplate(object item, DependencyObject container)
            => item is CubbyItem i && i.IsSeparator ? Separator : Tile;
    }

    /// <summary>Visible when the bound number is 0.</summary>
    public class ZeroToVisibleConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => value is int i && i == 0 ? Visibility.Visible : Visibility.Collapsed;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}
