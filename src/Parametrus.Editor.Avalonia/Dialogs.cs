// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Parametrus.Core.Graph;

namespace Parametrus.Editor.Avalonia
{
    /// <summary>Small modal dialogs and the node search, shared by the main window and the custom node editor.</summary>
    public static class Dialogs
    {
        /// <summary>Node search (AddNodeWindow); the chosen node is added at <paramref name="world"/>.</summary>
        public static void AddNode(Window owner, GraphCanvas canvas, Point world, Action<string> status = null) =>
            new AddNodeWindow(canvas, world, status).ShowDialog(owner);

        public static async Task EditText(Window owner, string title, string text, Action<string> apply)
        {
            var multi = title.Contains("per line") || title == "Text";
            var box = new TextBox { Text = text, Width = 420, AcceptsReturn = multi, Height = multi ? 200 : double.NaN, TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap };
            var res = await Dialog(owner, title, box, new[] { "OK", "Cancel" }, () => box.Focus());
            if (res == 0) apply(box.Text ?? "");
        }

        /// <summary>Message with OK; <paramref name="autoCloseMs"/> &gt; 0 closes it by itself after that time.</summary>
        public static Task<int> Info(Window owner, string title, string text, int autoCloseMs = 0) =>
            Dialog(owner, title, new ScrollViewer { MaxHeight = 500, Width = 560, Content = new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap } }, new[] { "OK" }, null, autoCloseMs);

        public static async Task<bool> Ask(Window owner, string title, string text, string yes = "Yes", string no = "No") =>
            await Dialog(owner, title, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Width = 460 }, new[] { yes, no }, null) == 0;

        /// <summary>Modal dialog; returns the index of the pressed button (-1 when closed).</summary>
        public static async Task<int> Dialog(Window owner, string title, Control content, string[] buttons, Action opened = null, int autoCloseMs = 0)
        {
            var win = new DialogWindow(title, content, buttons);
            if (opened != null) win.Opened += (s, e) => opened();
            var shown = win.ShowDialog(owner);
            if (autoCloseMs > 0) global::Avalonia.Threading.DispatcherTimer.RunOnce(win.Close, TimeSpan.FromMilliseconds(autoCloseMs));
            await shown;
            return win.Result;
        }
    }
}
