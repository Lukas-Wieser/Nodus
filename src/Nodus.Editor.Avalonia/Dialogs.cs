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
using Nodus.Core.Graph;

namespace Nodus.Editor.Avalonia
{
    /// <summary>Small modal dialogs and the node search, shared by the main window and the custom node editor.</summary>
    public static class Dialogs
    {
        
        public static void AddNode(Window owner, GraphCanvas canvas, Point world, Action<string> status = null)
        {
            var box = new TextBox { Watermark = "Search node…", Width = 380 };
            var list = new ListBox { Height = 360, Width = 380 };
            var win = new Window
            {
                Title = "Add node", SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel { Margin = new Thickness(8), Spacing = 6, Children = { box, list } },
            };
            List<NodeInfo> items = new List<NodeInfo>();
            void Fill()
            {
                var q = box.Text ?? "";
                // "//" = text box (the rest is its text)
                items = (q.TrimStart().StartsWith("//") ? NodeRegistry.All.Where(i => i.Id == "core.input.textbox")
                       : q.Trim().Length == 0 ? NodeRegistry.All.Where(i => !i.Hidden).OrderBy(i => i.Category).ThenBy(i => i.Subcategory).ThenBy(i => i.Name)
                       : NodeRegistry.Search(q)).Take(200).ToList();
                list.ItemsSource = items.Select(i => $"{i.Name}    ·  {i.Category} › {i.Subcategory}").ToList();
                if (items.Count > 0) list.SelectedIndex = 0;
            }
            void Accept()
            {
                var i = list.SelectedIndex;
                if (i < 0 || i >= items.Count) return;
                win.Close();
                var n = canvas.AddNode(items[i], world);
                if (n == null) status?.Invoke($"'{items[i].Name}' could not be created");
                var q = (box.Text ?? "").TrimStart();
                if (n is Nodus.Core.Nodes.PanelNode pn && q.StartsWith("//") && q.Length > 2) { pn.Text = q.Substring(2).Trim(); canvas.MarkChanged(); }
            }
            box.TextChanged += (s, e) => Fill();
            box.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { Accept(); e.Handled = true; }
                else if (e.Key == Key.Escape) win.Close();
                else if (e.Key == Key.Down && list.SelectedIndex < items.Count - 1) { list.SelectedIndex++; list.ScrollIntoView(list.SelectedIndex); e.Handled = true; }
                else if (e.Key == Key.Up && list.SelectedIndex > 0) { list.SelectedIndex--; list.ScrollIntoView(list.SelectedIndex); e.Handled = true; }
            };
            list.DoubleTapped += (s, e) => Accept();
            win.Opened += (s, e) => box.Focus();
            Fill();
            win.ShowDialog(owner);
        }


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
            int result = -1;
            var win = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 6 };
            for (int i = 0; i < buttons.Length; i++)
            {
                var idx = i;
                var b = new Button { Content = buttons[i], MinWidth = 80, IsDefault = i == 0 && !(content is TextBox tb && tb.AcceptsReturn), IsCancel = i == buttons.Length - 1 && buttons.Length > 1 };
                b.Click += (s, e) => { result = idx; win.Close(); };
                bar.Children.Add(b);
            }
            win.Content = new StackPanel { Margin = new Thickness(12), Spacing = 10, Children = { content, bar } };
            if (opened != null) win.Opened += (s, e) => opened();
            var shown = win.ShowDialog(owner);
            if (autoCloseMs > 0) global::Avalonia.Threading.DispatcherTimer.RunOnce(win.Close, TimeSpan.FromMilliseconds(autoCloseMs));
            await shown;
            return result;
        }

    }
}
