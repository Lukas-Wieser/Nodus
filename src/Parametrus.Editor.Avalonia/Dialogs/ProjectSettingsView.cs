// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Parametrus.Core.Graph;

namespace Parametrus.Editor.Avalonia
{
    /// <summary>Generic project settings dialog for an <see cref="IProjectSettingsProvider"/>; rebuilds itself after each change.</summary>
    public sealed class ProjectSettingsView : UserControl
    {
        private readonly IProjectSettingsProvider _provider;
        private readonly Dictionary<string, string> _values;
        private readonly StackPanel _panel = new StackPanel { Spacing = 8, MinWidth = 440 };
        private bool _building;

        public ProjectSettingsView(IProjectSettingsProvider provider, IDictionary<string, string> current)
        {
            _provider = provider;
            _values = new Dictionary<string, string>(current);
            Content = _panel;
            Rebuild();
        }

        /// <summary>The values after editing (all keys of the provider).</summary>
        public IReadOnlyDictionary<string, string> Values => _values;

        private void Rebuild()
        {
            _building = true;
            _panel.Children.Clear();
            var settings = _provider.Describe(_values);
            foreach (var s in settings) _values[s.Key] = s.Value ?? "";
            foreach (var s in settings)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(new TextBlock { Text = s.Label, Width = 170, VerticalAlignment = VerticalAlignment.Center });
                var key = s.Key;
                Control editor;
                if (s.Choices != null && s.Choices.Count > 0)
                {
                    var labels = s.ChoiceLabels ?? s.Choices;
                    var cb = new ComboBox { Width = 250, ItemsSource = labels.ToList(), SelectedIndex = System.Math.Max(0, s.Choices.ToList().IndexOf(s.Value ?? "")), IsEnabled = !s.ReadOnly };
                    cb.SelectionChanged += (o, e) =>
                    {
                        if (_building || cb.SelectedIndex < 0) return;
                        _values[key] = s.Choices[cb.SelectedIndex];
                        Rebuild();
                    };
                    editor = cb;
                }
                else
                {
                    var tb = new TextBox { Width = 250, Text = s.Value ?? "", IsEnabled = !s.ReadOnly };
                    tb.LostFocus += (o, e) => { if (_values[key] != tb.Text) { _values[key] = tb.Text ?? ""; Rebuild(); } };
                    editor = tb;
                }
                if (!string.IsNullOrEmpty(s.Description)) ToolTip.SetTip(editor, s.Description);
                row.Children.Add(editor);
                _panel.Children.Add(row);
            }
            _building = false;
        }
    }
}
