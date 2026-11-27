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
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Nodus.Editor.Avalonia
{
    /// <summary>One button of the start window.</summary>
    public sealed class HostChoice
    {
        public HostOption Option { get; set; }
        public string Id => Option?.Id;
        public string Title => Option?.Title;
        /// <summary>Description, or why the host cannot be used here.</summary>
        public string Text => Option?.Unavailable ?? Option?.Description;
        public bool IsAvailable => Option?.Unavailable == null;
        /// <summary>The host chosen last time (framed, focused: Enter starts it).</summary>
        public bool IsLast { get; set; }
    }

    /// <summary>Data of the start window (parameterless constructor = sample hosts for the designer).</summary>
    public sealed class HostPickerModel
    {
        public List<HostChoice> Hosts { get; } = new List<HostChoice>();

        public HostPickerModel() : this(DesignData.Hosts, "freecad") { }

        public HostPickerModel(IEnumerable<HostOption> hosts, string last)
        {
            foreach (var h in hosts)
                Hosts.Add(new HostChoice { Option = h, IsLast = h.Unavailable == null && string.Equals(h.Id, last, StringComparison.OrdinalIgnoreCase) });
        }
    }

    /// <summary>Start window of the combined app: choose the host program.</summary>
    public partial class HostPickerWindow : Window
    {
        private readonly Action<HostOption> _chosen;

        public HostPickerWindow() : this(DesignData.Hosts, "freecad", null) { }

        public HostPickerWindow(IEnumerable<HostOption> hosts, string last, Action<HostOption> chosen)
        {
            _chosen = chosen;
            InitializeComponent();
            Icon = AvaloniaEditor.Icon();
            var model = new HostPickerModel(hosts, last);
            DataContext = model;
            Opened += (s, e) =>
            {
                // Enter = last choice
                var last = this.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.DataContext is HostChoice c && c.IsLast);
                last?.Focus();
            };
        }

        private void OnHostClick(object sender, RoutedEventArgs e)
        {
            if (!((sender as Control)?.DataContext is HostChoice c)) return;
            _chosen?.Invoke(c.Option);
            Close();
        }
    }
}
