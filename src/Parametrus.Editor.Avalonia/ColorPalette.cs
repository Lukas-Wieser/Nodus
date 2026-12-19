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

namespace Parametrus.Editor.Avalonia
{
    /// <summary>"▾" button next to a #RRGGBB text box: opens the colour palette (<see cref="ColorPaletteView"/>) for <see cref="Target"/>.</summary>
    public class ColorPaletteButton : Button
    {
        public static readonly StyledProperty<TextBox> TargetProperty = AvaloniaProperty.Register<ColorPaletteButton, TextBox>(nameof(Target));

        /// <summary>Text box that gets the colour (XAML: <c>Target="{Binding #CanvasBox}"</c>).</summary>
        public TextBox Target { get => GetValue(TargetProperty); set => SetValue(TargetProperty, value); }

        protected override Type StyleKeyOverride => typeof(Button);

        public ColorPaletteButton()
        {
            Content = "▾";
            Width = 28;
            Padding = new Thickness(0);
            HorizontalContentAlignment = HorizontalAlignment.Center;
            ToolTip.SetTip(this, "Colour palette");
        }

        protected override void OnClick()
        {
            base.OnClick();
            var target = Target;
            if (target == null) return;
            var fly = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            // starts at the colour in the box; the fine tuning writes into the box while dragging
            var start = EditorTheme.TryColor(target.Text, out var cur) ? cur : ColorPalette.FromHsl(210, 0.3, 0.25);
            var view = new ColorPaletteView(start);
            view.Picked += c => target.Text = ColorPalette.Hex(c);
            view.CloseRequested += () => fly.Hide();
            fly.Content = view;
            fly.ShowAt(this);
        }
    }

    /// <summary>Colour helpers of the palette (HSL, hex).</summary>
    public static class ColorPalette
    {
        public static Button Button(TextBox target) => new ColorPaletteButton { Target = target };

        public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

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
