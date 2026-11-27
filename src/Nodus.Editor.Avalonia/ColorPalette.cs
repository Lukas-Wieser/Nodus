// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace Nodus.Editor.Avalonia
{
    /// <summary>Colour palette flyout for a #RRGGBB text box: 12 hues × 7 shades plus greys, and a hue/lightness fine tuning.</summary>
    public static class ColorPalette
    {
        public static Button Button(TextBox target)
        {
            var b = new Button { Content = "▾", Width = 28, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center };
            ToolTip.SetTip(b, "Colour palette");
            b.Click += (s, e) =>
            {
                var fly = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
                // starts at the colour in the box; the fine tuning writes into the box while dragging
                var start = EditorTheme.TryColor(target.Text, out var cur) ? cur : FromHsl(210, 0.3, 0.25);
                fly.Content = Palette(start, c => { target.Text = Hex(c); }, () => fly.Hide());
                fly.ShowAt(b);
            };
            return b;
        }

        public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        private static Control Palette(Color start, Action<Color> pick, Action close)
        {
            var root = new StackPanel { Spacing = 6, Margin = new Thickness(4) };
            var grid = new UniformGrid { Columns = 12 };
            double[] light = { 0.92, 0.80, 0.66, 0.52, 0.40, 0.28, 0.17 };
            foreach (var l in light)
                for (int h = 0; h < 12; h++)
                    grid.Children.Add(Swatch(FromHsl(h * 30, l > 0.85 ? 0.45 : 0.55, l), pick, close));
            for (int i = 0; i < 12; i++)
                grid.Children.Add(Swatch(FromHsl(0, 0, 0.97 - i * 0.085), pick, close));
            root.Children.Add(grid);

            // fine tuning: hue, saturation, lightness
            var (h0, s0, l0) = ToHsl(start);
            var hue = new Slider { Minimum = 0, Maximum = 360, Value = h0, Width = 300 };
            var sat = new Slider { Minimum = 0, Maximum = 1, Value = s0, Width = 300 };
            var lig = new Slider { Minimum = 0, Maximum = 1, Value = l0, Width = 300 };
            var preview = new Border { Height = 22, CornerRadius = new CornerRadius(3) };
            bool ready = false;
            void Upd()
            {
                var c = FromHsl(hue.Value, sat.Value, lig.Value);
                preview.Background = new SolidColorBrush(c);
                if (ready) pick(c);      // live: the editor shows the colour right away
            }
            hue.PropertyChanged += (s, e) => { if (e.Property == RangeBase.ValueProperty) Upd(); };
            sat.PropertyChanged += (s, e) => { if (e.Property == RangeBase.ValueProperty) Upd(); };
            lig.PropertyChanged += (s, e) => { if (e.Property == RangeBase.ValueProperty) Upd(); };
            Upd();
            ready = true;
            var use = new Button { Content = "Use this colour" };
            use.Click += (s, e) => { pick(FromHsl(hue.Value, sat.Value, lig.Value)); close(); };
            StackPanel Row(string t, Slider sl) => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = t, Width = 70, VerticalAlignment = VerticalAlignment.Center }, sl } };
            root.Children.Add(Row("Hue", hue));
            root.Children.Add(Row("Saturation", sat));
            root.Children.Add(Row("Lightness", lig));
            root.Children.Add(preview);
            root.Children.Add(use);
            return root;
        }

        private static Control Swatch(Color c, Action<Color> pick, Action close)
        {
            var b = new Border { Width = 24, Height = 20, Margin = new Thickness(1), CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(c),
                BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5), Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand) };
            ToolTip.SetTip(b, Hex(c));
            b.PointerPressed += (s, e) => { pick(c); close(); e.Handled = true; };
            return b;
        }

        public static (double H, double S, double L) ToHsl(Color c)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, d = max - min;
            if (d < 1e-9) return (0, 0, l);
            double s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            double h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
            return (h * 60, s, l);
        }

        public static Color FromHsl(double h, double s, double l)
        {
            h = ((h % 360) + 360) % 360 / 360.0;
            double r, g, bl;
            if (s <= 0) r = g = bl = l;
            else
            {
                double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
                double F(double t)
                {
                    if (t < 0) t += 1; if (t > 1) t -= 1;
                    return t < 1.0 / 6 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6 : p;
                }
                r = F(h + 1.0 / 3); g = F(h); bl = F(h - 1.0 / 3);
            }
            byte B(double v) => (byte)Math.Round(Math.Max(0, Math.Min(1, v)) * 255);
            return Color.FromRgb(B(r), B(g), B(bl));
        }
    }
}
