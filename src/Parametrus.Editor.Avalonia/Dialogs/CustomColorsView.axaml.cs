// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.


using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Parametrus.Editor.Avalonia
{
    /// <summary>Custom colours (canvas, node body, ribbon). <see cref="ColorsChanged"/> fires for every valid input (live preview).</summary>
    public partial class CustomColorsView : UserControl
    {
        /// <summary>Canvas / node colour pairs of the preset buttons.</summary>
        public static readonly (string Canvas, string Node)[] PresetColors =
        {
            ("#2A3B4C", "#34495E"), ("#1E2A1E", "#2E3B2E"), ("#3B2A2A", "#4A3535"), ("#F2EFE6", "#FFFFFF"), ("#DCE6F0", "#F5F8FB"), ("#303030", "#E0E0E0"),
        };

        public event Action ColorsChanged;

        public string CanvasColor => (CanvasBox.Text ?? "").Trim();
        public string NodeColor => (NodeBox.Text ?? "").Trim();
        /// <summary>Empty = same as the canvas.</summary>
        public string RibbonColor => (RibbonBox.Text ?? "").Trim();

        /// <summary>All three inputs are colours (the ribbon may be empty).</summary>
        public bool IsValid => EditorTheme.TryColor(CanvasColor, out _) && EditorTheme.TryColor(NodeColor, out _) && (RibbonColor.Length == 0 || EditorTheme.TryColor(RibbonColor, out _));

        public CustomColorsView() : this(ColorSettings.UserCanvas, ColorSettings.UserNode, ColorSettings.UserRibbon) { }

        public CustomColorsView(string canvas, string node, string ribbon)
        {
            InitializeComponent();
            Setup(canvas, node, ribbon);
        }

        private void Setup(string canvas, string node, string ribbon)
        {
            CanvasBox.Text = canvas;
            NodeBox.Text = node;
            RibbonBox.Text = ribbon;
            foreach (var (c, n) in PresetColors)
            {
                var b = new Button { Classes = { "preset" }, Content = new Border { Background = EditorTheme.B(c), Child = new Border { Background = EditorTheme.B(n), Width = 20, Height = 12, CornerRadius = new CornerRadius(2) } } };
                b.Click += (s, e) => { CanvasBox.Text = c; NodeBox.Text = n; };
                Presets.Children.Add(b);
            }
            Hook(CanvasBox, CanvasSwatch);
            Hook(NodeBox, NodeSwatch);
            Hook(RibbonBox, RibbonSwatch);
        }

#if HOTAVALONIA_ENABLE
        [HotAvalonia.AvaloniaHotReload]
        private void OnHotReload()
        {
            var (c, n, r) = (CanvasBox.Text, NodeBox.Text, RibbonBox.Text);
            InitializeComponent(false);
            Setup(c, n, r);
        }
#endif

        private void Hook(TextBox box, Border swatch)
        {
            void Upd() => swatch.Background = EditorTheme.TryColor(box.Text, out var c) ? new SolidColorBrush(c) : null;
            box.TextChanged += (s, e) => { Upd(); if (IsValid) ColorsChanged?.Invoke(); };
            Upd();
        }
    }
}
