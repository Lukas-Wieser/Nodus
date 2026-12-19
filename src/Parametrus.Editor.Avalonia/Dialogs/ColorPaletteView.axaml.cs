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
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Parametrus.Editor.Avalonia
{
    /// <summary>Colour palette: click a swatch, or tune hue / saturation / lightness (live) and press "Use this colour".</summary>
    public partial class ColorPaletteView : UserControl
    {
        private static readonly double[] Shades = { 0.92, 0.80, 0.66, 0.52, 0.40, 0.28, 0.17 };
        private bool _ready;

        /// <summary>A colour was picked (also while dragging the sliders: the editor shows it right away).</summary>
        public event Action<Color> Picked;
        public event Action CloseRequested;

        public ColorPaletteView() : this(ColorPalette.FromHsl(210, 0.3, 0.25)) { }

        public ColorPaletteView(Color start)
        {
            InitializeComponent();
            Setup(start);
        }

        private void Setup(Color start)
        {
            _ready = false;
            foreach (var l in Shades)
                for (int h = 0; h < 12; h++)
                    Swatches.Children.Add(Swatch(ColorPalette.FromHsl(h * 30, l > 0.85 ? 0.45 : 0.55, l)));
            for (int i = 0; i < 12; i++)
                Swatches.Children.Add(Swatch(ColorPalette.FromHsl(0, 0, 0.97 - i * 0.085)));

            var (h0, s0, l0) = ColorPalette.ToHsl(start);
            HueSlider.Value = h0;
            SaturationSlider.Value = s0;
            LightnessSlider.Value = l0;
            foreach (var sl in new[] { HueSlider, SaturationSlider, LightnessSlider })
                sl.PropertyChanged += (s, e) => { if (e.Property == RangeBase.ValueProperty) Update(); };
            Update();
            _ready = true;
        }

#if HOTAVALONIA_ENABLE
        [HotAvalonia.AvaloniaHotReload]
        private void OnHotReload()
        {
            var c = Current;
            InitializeComponent(false);
            Setup(c);
        }
#endif

        private Color Current => ColorPalette.FromHsl(HueSlider.Value, SaturationSlider.Value, LightnessSlider.Value);

        private void Update()
        {
            var c = Current;
            PreviewSwatch.Background = new SolidColorBrush(c);
            if (_ready) Picked?.Invoke(c);      // live: the editor shows the colour right away
        }

        private Control Swatch(Color c)
        {
            var b = new Border { Classes = { "paletteSwatch" }, Background = new SolidColorBrush(c) };
            ToolTip.SetTip(b, ColorPalette.Hex(c));
            b.PointerPressed += (s, e) => { Picked?.Invoke(c); CloseRequested?.Invoke(); e.Handled = true; };
            return b;
        }

        private void OnUse(object sender, RoutedEventArgs e) { Picked?.Invoke(Current); CloseRequested?.Invoke(); }
    }
}
