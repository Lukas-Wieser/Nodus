// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.


using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Nodus.Core.Graph;

namespace Nodus.Editor.Avalonia
{
    /// <summary>Node search: adds the chosen node to <see cref="GraphCanvas"/> at a world position.</summary>
    public partial class AddNodeWindow : Window
    {
        private readonly GraphCanvas _canvas;
        private readonly Point _world;
        private readonly Action<string> _status;
        private List<NodeInfo> _items = new List<NodeInfo>();

        /// <summary>Designer preview with the standard nodes.</summary>
        public AddNodeWindow() : this(null, default, null) { DesignData.EnsureLibraries(); Fill(); }

        public AddNodeWindow(GraphCanvas canvas, Point world, Action<string> status)
        {
            _canvas = canvas;
            _world = world;
            _status = status;
            InitializeComponent();
            Search.TextChanged += (s, e) => Fill();
            Search.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { Accept(); e.Handled = true; }
                else if (e.Key == Key.Escape) Close();
                else if (e.Key == Key.Down && Results.SelectedIndex < _items.Count - 1) { Results.SelectedIndex++; Results.ScrollIntoView(Results.SelectedIndex); e.Handled = true; }
                else if (e.Key == Key.Up && Results.SelectedIndex > 0) { Results.SelectedIndex--; Results.ScrollIntoView(Results.SelectedIndex); e.Handled = true; }
            };
            Results.DoubleTapped += (s, e) => Accept();
            Opened += (s, e) => Search.Focus();
            if (canvas != null) Fill();
        }

        private void Fill()
        {
            var q = Search.Text ?? "";
            // "//" = text box (the rest is its text)
            _items = (q.TrimStart().StartsWith("//") ? NodeRegistry.All.Where(i => i.Id == "core.input.textbox")
                    : q.Trim().Length == 0 ? NodeRegistry.All.Where(i => !i.Hidden).OrderBy(i => i.Category).ThenBy(i => i.Subcategory).ThenBy(i => i.Name)
                    : NodeRegistry.Search(q)).Take(200).ToList();
            Results.ItemsSource = _items.Select(i => $"{i.Name}    ·  {i.Category} › {i.Subcategory}").ToList();
            if (_items.Count > 0) Results.SelectedIndex = 0;
        }

        private void Accept()
        {
            var i = Results.SelectedIndex;
            if (i < 0 || i >= _items.Count || _canvas == null) return;
            Close();
            var n = _canvas.AddNode(_items[i], _world);
            if (n == null) _status?.Invoke($"'{_items[i].Name}' could not be created");
            var q = (Search.Text ?? "").TrimStart();
            if (n is Nodus.Core.Nodes.PanelNode pn && q.StartsWith("//") && q.Length > 2) { pn.Text = q.Substring(2).Trim(); _canvas.MarkChanged(); }
        }
    }
}
