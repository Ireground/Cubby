using System;
using System.Windows;
using System.Windows.Media;

namespace Cubby
{
    /// <summary>Turns the theme settings (brightness, opacity, accent, icon size) into app-wide brushes and sizes.</summary>
    public static class ThemeManager
    {
        const double Hue = 222;

        public static void Apply(Settings s)
        {
            var r = Application.Current.Resources;
            double L = 0.065 + Math.Clamp(s.Brightness, 0, 1) * 0.19;
            double op = Math.Clamp(s.Opacity, 0.5, 1);

            r["PanelBrush"] = B(Hsl(Hue, 0.30, L, op));
            r["MenuBrush"] = B(Hsl(Hue, 0.30, L + 0.015, 1));
            r["PanelBorderBrush"] = B(Hsl(Hue, 0.26, L + 0.10, 0.9));
            r["CardBrush"] = B(Hsl(Hue, 0.28, L + 0.045, 1));
            r["CardHoverBrush"] = B(Hsl(Hue, 0.28, L + 0.095, 1));
            r["InputBrush"] = B(Hsl(Hue, 0.32, Math.Max(0.03, L - 0.025), 1));
            r["DividerBrush"] = B(Hsl(Hue, 0.22, L + 0.13, 1));
            r["TrackBrush"] = B(Hsl(Hue, 0.22, L + 0.14, 1));
            r["ScrollThumbBrush"] = B(Hsl(Hue, 0.20, L + 0.20, 0.8));
            r["TextBrush"] = B(Color.FromRgb(0xEA, 0xF0, 0xFA));
            r["SubTextBrush"] = B(Color.FromRgb(0x8E, 0x9B, 0xB3));

            Color accent;
            try { accent = (Color)ColorConverter.ConvertFromString(s.AccentHex); }
            catch { accent = Color.FromRgb(0x4F, 0x9D, 0xFF); }
            r["AccentBrush"] = B(accent);
            var soft = accent; soft.A = 0x40;
            r["AccentSoftBrush"] = B(soft);
            r["AccentColor"] = accent;

            double icon = Math.Clamp(s.IconSize, 24, 96);
            double tile = Math.Max(72, icon + 34);
            int cols = Math.Clamp(s.Columns, 2, 10);
            double drawer = cols * (tile + 6) + 38;
            r["IconSize"] = icon;
            r["TileWidth"] = tile;
            r["DrawerWidth"] = drawer;
            r["RailWidth"] = s.OpenStyle == "Accordion" ? Math.Max(236, drawer) : 236.0;
            r["ListMaxHeight"] = Math.Max(240, SystemParameters.WorkArea.Height * 0.70);
        }

        static SolidColorBrush B(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        public static Color Hsl(double h, double s, double l, double alpha)
        {
            l = Math.Clamp(l, 0, 1);
            double c = (1 - Math.Abs(2 * l - 1)) * s;
            double hp = (h % 360) / 60.0;
            double x = c * (1 - Math.Abs(hp % 2 - 1));
            double r1 = 0, g1 = 0, b1 = 0;
            if (hp < 1) { r1 = c; g1 = x; }
            else if (hp < 2) { r1 = x; g1 = c; }
            else if (hp < 3) { g1 = c; b1 = x; }
            else if (hp < 4) { g1 = x; b1 = c; }
            else if (hp < 5) { r1 = x; b1 = c; }
            else { r1 = c; b1 = x; }
            double m = l - c / 2;
            return Color.FromArgb((byte)Math.Round(alpha * 255),
                (byte)Math.Round((r1 + m) * 255), (byte)Math.Round((g1 + m) * 255), (byte)Math.Round((b1 + m) * 255));
        }
    }
}
