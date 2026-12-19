// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Parametrus.Editor
{
    /// <summary>Colour picker: palette (grey ramp + hues in several shades), hue/saturation/brightness sliders, hex input, live preview.</summary>
    internal sealed class ColorPickerDialog : Window
    {
        private readonly Slider _h = new Slider { Minimum = 0, Maximum = 360 }, _s = new Slider { Minimum = 0, Maximum = 100 }, _v = new Slider { Minimum = 0, Maximum = 100 };
        private readonly TextBox _hex = new TextBox { Width = 90, FontFamily = new FontFamily("Consolas"), VerticalContentAlignment = VerticalAlignment.Center };
        private readonly Border _preview = new Border { Width = 70, Height = 44, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3) };
        private readonly Action<Color> _live;
        private bool _updating;

        public Color Color { get; private set; }

        /// <param name="live">Called on every change (e.g. to preview the colour on the canvas).</param>
        /// <param name="defaultColor">Shown as a "Default" button when given.</param>
        public ColorPickerDialog(Color initial, string title = "Color", Action<Color> live = null, Color? defaultColor = null)
        {
            Title = title;
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            _live = live;

            var root = new StackPanel { Margin = new Thickness(12) };

            // palette: one grey ramp, then 12 hues in 6 shades (dark to light)
            var palette = new UniformGrid { Columns = 12, Margin = new Thickness(0, 0, 0, 10) };
            for (int i = 0; i < 12; i++) { var g = (byte)Math.Round(i * 255.0 / 11); palette.Children.Add(Swatch(Color.FromRgb(g, g, g))); }
            for (int i = 0; i < 12; i++)
            {
                // extra greys with a slight blue tint (typical for dark canvases)
                double v = 0.08 + i * 0.075;
                palette.Children.Add(Swatch(FromHsv(212, 0.18, v)));
            }
            double[] sat = { 0.85, 0.75, 0.6, 0.45, 0.3, 0.15 }, val = { 0.35, 0.55, 0.75, 0.9, 0.95, 1.0 };
            for (int r = 0; r < sat.Length; r++)
                for (int i = 0; i < 12; i++) palette.Children.Add(Swatch(FromHsv(i * 30, sat[r], val[r])));
            root.Children.Add(new TextBlock { Text = "Palette", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            root.Children.Add(palette);
            var recentColors = UserSettings.Current.RecentColors;
            if (recentColors.Count > 0)
            {
                root.Children.Add(new TextBlock { Text = "Recent", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
                var rp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
                foreach (var h in recentColors) if (TryParse(h, out var rc)) rp.Children.Add(Swatch(rc));
                root.Children.Add(rp);
            }

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
            void Row(string label, Slider sl, int row)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var t = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 8, 2) };
                Grid.SetRow(t, row); grid.Children.Add(t);
                sl.Margin = new Thickness(0, 3, 0, 3);
                sl.ValueChanged += (s, e) => FromSliders();
                Grid.SetRow(sl, row); Grid.SetColumn(sl, 1); grid.Children.Add(sl);
            }
            Row("Hue", _h, 0);
            Row("Saturation", _s, 1);
            Row("Brightness", _v, 2);
            root.Children.Add(grid);

            var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
            bottom.Children.Add(_preview);
            var hexPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            hexPanel.Children.Add(new TextBlock { Text = "Hex ", VerticalAlignment = VerticalAlignment.Center });
            hexPanel.Children.Add(_hex);
            _hex.TextChanged += (s, e) =>
            {
                if (_updating) return;
                if (TryParse(_hex.Text, out var c)) Set(c, updateHex: false);
            };
            bottom.Children.Add(hexPanel);
            if (defaultColor != null)
            {
                var def = new Button { Content = "Default", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                def.Click += (s, e) => Set(defaultColor.Value);
                bottom.Children.Add(def);
            }
            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
            ok.Click += (s, e) => DialogResult = true;
            Closed += (s, e) => { if (DialogResult == true) UserSettings.Current.AddRecentColor(Hex(Color)); };
            var cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true };
            DockPanel.SetDock(cancel, Dock.Right); DockPanel.SetDock(ok, Dock.Right);
            bottom.Children.Add(cancel);
            bottom.Children.Add(ok);
            root.Children.Add(bottom);
            Content = root;

            Set(initial);
        }

        private Border Swatch(Color c)
        {
            var b = new Border
            {
                Width = 22, Height = 18, Margin = new Thickness(1), Background = new SolidColorBrush(c),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x80)), BorderThickness = new Thickness(1),
                ToolTip = Hex(c), Cursor = System.Windows.Input.Cursors.Hand,
            };
            b.MouseLeftButtonDown += (s, e) => { Set(c); if (e.ClickCount == 2) DialogResult = true; };
            return b;
        }

        private void FromSliders()
        {
            if (_updating) return;
            Set(FromHsv(_h.Value, _s.Value / 100, _v.Value / 100), updateSliders: false);
        }

        private void Set(Color c, bool updateSliders = true, bool updateHex = true)
        {
            _updating = true;
            try
            {
                Color = c;
                _preview.Background = new SolidColorBrush(c);
                if (updateHex) _hex.Text = Hex(c);
                if (updateSliders)
                {
                    ToHsv(c, out var h, out var s, out var v);
                    _h.Value = h; _s.Value = s * 100; _v.Value = v * 100;
                }
            }
            finally { _updating = false; }
            _live?.Invoke(c);
        }

        public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        public static bool TryParse(string text, out Color c)
        {
            c = Colors.Black;
            var t = (text ?? "").Trim().TrimStart('#');
            if (t.Length != 6 || !int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
            c = Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
            return true;
        }

        public static Color FromHsv(double h, double s, double v)
        {
            h = ((h % 360) + 360) % 360;
            double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
            double r, g, b;
            if (h < 60) (r, g, b) = (c, x, 0);
            else if (h < 120) (r, g, b) = (x, c, 0);
            else if (h < 180) (r, g, b) = (0, c, x);
            else if (h < 240) (r, g, b) = (0, x, c);
            else if (h < 300) (r, g, b) = (x, 0, c);
            else (r, g, b) = (c, 0, x);
            byte B(double d) => (byte)Math.Round(Math.Max(0, Math.Min(1, d + m)) * 255);
            return Color.FromRgb(B(r), B(g), B(b));
        }

        public static void ToHsv(Color col, out double h, out double s, out double v)
        {
            double r = col.R / 255.0, g = col.G / 255.0, b = col.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            v = max;
            s = max <= 0 ? 0 : d / max;
            if (d <= 0) h = 0;
            else if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
        }
    }
}
