// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.


using System;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Interactivity;

namespace Parametrus.Editor.Avalonia
{
    /// <summary>Title bar of a <see cref="SideDock"/> pane; the dock handles the events.</summary>
    public partial class PaneHeader : UserControl
    {
        private string _title;
        private bool _floating;

        /// <summary>Dock position menu; the argument is the button (menu anchor).</summary>
        public event Action<Control> MenuRequested;
        /// <summary>Left button pressed on the bar of a floating pane (no title bar of its own): the dock moves the window. Arguments: press, position in the bar.</summary>
        public event Action<global::Avalonia.Input.PointerPressedEventArgs, global::Avalonia.Point> DragRequested;
        /// <summary>A docked pane was dragged by its bar beyond the threshold: it becomes a floating window that follows the pointer.</summary>
        public event Action<global::Avalonia.Input.PointerPressedEventArgs, global::Avalonia.Point> UndockRequested;
        public event Action FloatRequested, CloseRequested, LeftRequested, RightRequested;

        public PaneHeader() : this("3D preview") { }

        public PaneHeader(string title)
        {
            _title = title;
            InitializeComponent();
            Setup();
            global::Avalonia.Input.PointerPressedEventArgs press = null;
            global::Avalonia.Point start = default;
            PointerPressed += (s, e) =>
            {
                if (e.Source is global::Avalonia.Visual v && v.FindAncestorOfType<Button>() != null) return;
                if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
                if (_floating)
                {
                    if (e.ClickCount == 2) FloatRequested?.Invoke(); else DragRequested?.Invoke(e, e.GetPosition(this));
                }
                else if (e.ClickCount == 1) { press = e; start = e.GetPosition(this); e.Pointer.Capture(this); }
                e.Handled = true;
            };
            PointerMoved += (s, e) =>
            {
                if (press == null || _floating) return;
                var d = e.GetPosition(this) - start;
                if (d.X * d.X + d.Y * d.Y < 36) return;
                var pr = press; press = null;
                e.Pointer.Capture(null);
                UndockRequested?.Invoke(pr, start);
            };
            PointerReleased += (s, e) => { if (press != null) { press = null; e.Pointer.Capture(null); } };
            PointerCaptureLost += (s, e) => press = null;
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
