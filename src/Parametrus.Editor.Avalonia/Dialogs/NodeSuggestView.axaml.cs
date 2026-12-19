// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Input;
using Parametrus.Core.Graph;

namespace Parametrus.Editor.Avalonia
{
    /// <summary>List of nodes that fit a dragged wire (<see cref="NodeSuggestions"/>); <see cref="Chosen"/> fires on Enter / click.</summary>
    public partial class NodeSuggestView : UserControl
    {
        private readonly Port _from;
        private List<NodeSuggestion> _items = new List<NodeSuggestion>();
        public event Action<NodeSuggestion> Chosen;
        public event Action Cancelled;

        /// <summary>Designer preview: suggestions for a number output.</summary>
        public NodeSuggestView() : this(DesignData.SampleOutput()) { }

        public NodeSuggestView(Port from)
        {
            _from = from;
            InitializeComponent();
            Search.TextChanged += (s, e) => Fill();
            Search.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { Accept(); e.Handled = true; }
                else if (e.Key == Key.Escape) { Cancelled?.Invoke(); e.Handled = true; }
                else if (e.Key == Key.Down && Results.SelectedIndex < _items.Count - 1) { Results.SelectedIndex++; Results.ScrollIntoView(Results.SelectedIndex); e.Handled = true; }
                else if (e.Key == Key.Up && Results.SelectedIndex > 0) { Results.SelectedIndex--; Results.ScrollIntoView(Results.SelectedIndex); e.Handled = true; }
            };
            Results.Tapped += (s, e) => Accept();
            AttachedToVisualTree += (s, e) => Search.Focus();
            Fill();
        }

        public IReadOnlyList<NodeSuggestion> Items => _items;

        private void Fill()
        {
            _items = NodeSuggestions.For(_from, Search.Text);
            Results.ItemsSource = _items;
            Results.IsVisible = _items.Count > 0;
            Empty.IsVisible = _items.Count == 0;
            if (_items.Count > 0) Results.SelectedIndex = 0;
        }

        private void Accept()
        {
            var i = Results.SelectedIndex;
            if (i >= 0 && i < _items.Count) Chosen?.Invoke(_items[i]);
        }
    }
}
