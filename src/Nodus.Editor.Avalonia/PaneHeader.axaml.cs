// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.


using System;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Nodus.Editor.Avalonia
{
    /// <summary>Title bar of a <see cref="SideDock"/> pane; the dock handles the events.</summary>
    public partial class PaneHeader : UserControl
    {
        private string _title;
        private bool _floating;

        /// <summary>Dock position menu; the argument is the button (menu anchor).</summary>
        public event Action<Control> MenuRequested;
        public event Action FloatRequested, CloseRequested, LeftRequested, RightRequested;

        public PaneHeader() : this("3D preview") { }

        public PaneHeader(string title)
        {
            _title = title;
            InitializeComponent();
            Setup();
        }

        /// <summary>Float button shows "⇥" (dock again) while the pane floats.</summary>
        public bool Floating { set { _floating = value; Setup(); } }

        private void Setup()
        {
            TitleText.Text = _title;
            FloatButton.Content = _floating ? "⇥" : "⧉";
        }

#if HOTAVALONIA_ENABLE
        /// <summary>Hot reload (Debug): the XAML was loaded again – look up the named controls and fill them again.</summary>
        [HotAvalonia.AvaloniaHotReload]
        private void OnHotReload() { InitializeComponent(false); Setup(); }
#endif

        /// <summary>Close button visible (not in windows without a menu to bring the pane back).</summary>
        public bool Closable { set => CloseButton.IsVisible = value; }

        private void OnClose(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
        private void OnMenu(object sender, RoutedEventArgs e) => MenuRequested?.Invoke(sender as Control ?? this);
        private void OnFloat(object sender, RoutedEventArgs e) => FloatRequested?.Invoke();
        private void OnLeft(object sender, RoutedEventArgs e) => LeftRequested?.Invoke();
        private void OnRight(object sender, RoutedEventArgs e) => RightRequested?.Invoke();
    }
}
