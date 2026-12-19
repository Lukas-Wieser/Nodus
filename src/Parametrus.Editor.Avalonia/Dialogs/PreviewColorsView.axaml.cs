// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Media;

namespace Parametrus.Editor.Avalonia
{
    /// <summary>3D preview colours per category and for the selection. <see cref="ColorsChanged"/> fires for every valid input (live preview).</summary>
    public partial class PreviewColorsView : UserControl
    {
        private readonly List<(string Key, TextBox Box)> _boxes = new List<(string, TextBox)>();

        public event Action ColorsChanged;

        /// <summary>Entered colours (empty boxes are left out = built-in).</summary>
        public Dictionary<string, string> Colors =>
            _boxes.Where(b => !string.IsNullOrWhiteSpace(b.Box.Text)).ToDictionary(b => b.Key, b => b.Box.Text.Trim(), StringComparer.OrdinalIgnoreCase);

        /// <summary>Every box is empty or a colour.</summary>
        public bool IsValid => _boxes.All(b => string.IsNullOrWhiteSpace(b.Box.Text) || EditorTheme.TryColor(b.Box.Text, out _));

        public PreviewColorsView()
        {
            InitializeComponent();
            Setup();
        }

        private void Setup()
        {
            Rows.Children.Clear();
            _boxes.Clear();
            foreach (var (key, label, _) in PreviewColors.Keys) AddRow(key, label);
            AddRow(PreviewColors.SelectionKey, "Selected nodes");
            ResetButton.Click += (s, e) => { foreach (var b in _boxes) b.Box.Text = ""; };
        }

        private void AddRow(string key, string label)
        {
            var def = PreviewColors.DefaultHex(key);
            var box = new TextBox { Text = PreviewColors.Get(key) ?? "", Watermark = def };
            var swatch = new Border { Classes = { "swatch" } };
            void Upd() => swatch.Background = new SolidColorBrush(EditorTheme.TryColor(box.Text, out var c) ? c : Color.Parse(def));
            box.TextChanged += (s, e) => { Upd(); if (IsValid) ColorsChanged?.Invoke(); };
            Upd();
            var row = new StackPanel { Classes = { "colorRow" } };
            row.Children.Add(new TextBlock { Text = label });
            row.Children.Add(box);
            row.Children.Add(swatch);
            row.Children.Add(new ColorPaletteButton { Target = box });
            Rows.Children.Add(row);
            _boxes.Add((key, box));
        }

#if HOTAVALONIA_ENABLE
        [HotAvalonia.AvaloniaHotReload]
        private void OnHotReload()
        {
            var keep = _boxes.ToDictionary(b => b.Key, b => b.Box.Text);
            InitializeComponent(false);
            Setup();
            foreach (var b in _boxes) if (keep.TryGetValue(b.Key, out var t)) b.Box.Text = t;
        }
#endif
    }
}
