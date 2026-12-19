// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Parametrus.Core.Graph;

namespace Parametrus.Editor
{
    /// <summary>
    /// Ribbon-style node palette: one tab per category, groups per subcategory, one button per node.
    /// Click = add node in the middle of the view, drag = drop it at a position.
    /// </summary>
    internal sealed class NodeRibbon : Border
    {
        private readonly GraphCanvas _canvas;
        private readonly StackPanel _tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 4, 6, 0) };
        private readonly StackPanel _groups = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 4, 4, 2) };
        private readonly TextBox _search = new TextBox { Width = 180, Margin = new Thickness(6, 3, 8, 3), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Search all nodes (name, category, keywords)" };
        private readonly List<ToggleButton> _tabButtons = new List<ToggleButton>();
        private string _current;
        private Point _dragStart;

        public NodeRibbon(GraphCanvas canvas)
        {
            _canvas = canvas;
            Background = Theme.ChromeBackground;
            BorderBrush = Theme.NodeBorder;
            BorderThickness = new Thickness(0, 0, 0, 1);

            var top = new DockPanel();
            var searchPanel = new StackPanel { Orientation = Orientation.Horizontal };
            searchPanel.Children.Add(new TextBlock { Text = "⌕", Foreground = Theme.TextDim, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
            searchPanel.Children.Add(_search);
            DockPanel.SetDock(searchPanel, Dock.Right);
            top.Children.Add(searchPanel);
            top.Children.Add(_tabs);

            var scroller = new ScrollViewer
            {
                Content = _groups,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Height = 96,
            };
            scroller.PreviewMouseWheel += (s, e) => { scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - e.Delta / 2.0); e.Handled = true; };

            var root = new DockPanel();
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);
            root.Children.Add(new Border { Background = Theme.CanvasBackground, Child = scroller, BorderBrush = Theme.NodeBorder, BorderThickness = new Thickness(0, 1, 0, 0) });
            Child = root;

            _search.TextChanged += (s, e) => ShowGroups();
            BuildTabs();

            // custom components can appear/disappear at any time
            EventHandler onChanged = (s, e) => Dispatcher.BeginInvoke(new Action(BuildTabs));
            Loaded += (s, e) => { NodeRegistry.Changed -= onChanged; NodeRegistry.Changed += onChanged; };
            Unloaded += (s, e) => NodeRegistry.Changed -= onChanged;
        }

        private static IEnumerable<string> Categories() =>
            NodeRegistry.All.Where(i => !i.Hidden).Select(i => i.Category).Distinct().OrderBy(MainWindow.CategoryOrder).ThenBy(c => c);

        public void BuildTabs()
        {
            _tabs.Children.Clear();
            _tabButtons.Clear();
            foreach (var cat in Categories())
            {
                var accent = new SolidColorBrush(Theme.Accent(cat));
                var content = new StackPanel { Orientation = Orientation.Horizontal };
                content.Children.Add(new TextBlock { Text = Theme.Glyph(cat), Foreground = accent, Margin = new Thickness(0, 0, 5, 0) });
                content.Children.Add(new TextBlock { Text = cat });
                var b = new ToggleButton
                {
                    Content = content, Tag = cat, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 2, 0),
                    Foreground = Theme.Text, Background = Theme.ChromeBackground, BorderThickness = new Thickness(0, 0, 0, 2), BorderBrush = Brushes.Transparent,
                    Cursor = Cursors.Hand, FocusVisualStyle = null,
                };
                b.Template = TabTemplate();
                b.Click += (s, e) => { _search.Text = ""; Select((string)((ToggleButton)s).Tag); };
                _tabButtons.Add(b);
                _tabs.Children.Add(b);
            }
            Select(_current ?? Categories().FirstOrDefault());
        }

        private static ControlTemplate TabTemplate()
        {
            var t = new ControlTemplate(typeof(ToggleButton));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(4, 4, 0, 0));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            bd.AppendChild(cp);
            t.VisualTree = bd;
            return t;
        }

        private void Select(string category)
        {
            _current = category;
            foreach (var b in _tabButtons)
            {
                var on = (string)b.Tag == category && string.IsNullOrWhiteSpace(_search.Text);
                b.IsChecked = on;
                b.Background = on ? Theme.CanvasBackground : Theme.ChromeBackground;
                b.BorderBrush = on ? new SolidColorBrush(Theme.Accent((string)b.Tag)) : Brushes.Transparent;
            }
            ShowGroups();
        }

        private void ShowGroups()
        {
            _groups.Children.Clear();
            var filter = _search.Text;
            IEnumerable<NodeInfo> nodes;
            if (!string.IsNullOrWhiteSpace(filter))
            {
                foreach (var b in _tabButtons) { b.IsChecked = false; b.Background = Theme.ChromeBackground; b.BorderBrush = Brushes.Transparent; }
                nodes = NodeRegistry.Search(filter).Take(80);
                var list = nodes.ToList();
                if (list.Count == 0) { _groups.Children.Add(new TextBlock { Text = "No nodes found.", Foreground = Theme.TextDim, Margin = new Thickness(8) }); return; }
                foreach (var cat in list.GroupBy(i => i.Category).OrderBy(g => MainWindow.CategoryOrder(g.Key)))
                    _groups.Children.Add(Group(cat.Key, cat.Key, cat));
                return;
            }
            if (_current == null) return;
            nodes = NodeRegistry.All.Where(i => !i.Hidden && i.Category == _current);
            foreach (var sub in nodes.GroupBy(i => i.Subcategory ?? "").OrderBy(g => g.Key))
                _groups.Children.Add(Group(_current, string.IsNullOrEmpty(sub.Key) ? _current : sub.Key, sub.OrderBy(i => i.Name)));
        }

        private FrameworkElement Group(string category, string caption, IEnumerable<NodeInfo> nodes)
        {
            var buttons = new WrapPanel { Orientation = Orientation.Vertical, Height = 66 };
            foreach (var n in nodes) buttons.Children.Add(NodeButton(n));
            var g = new DockPanel { Margin = new Thickness(2, 0, 2, 0) };
            var cap = new TextBlock { Text = caption, Foreground = Theme.TextDim, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 1, 0, 0) };
            DockPanel.SetDock(cap, Dock.Bottom);
            g.Children.Add(cap);
            g.Children.Add(buttons);
            return new Border { Child = g, BorderBrush = Theme.NodeBorder, BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(2, 0, 6, 0) };
        }

        private FrameworkElement NodeButton(NodeInfo n)
        {
            var accent = new SolidColorBrush(Theme.Accent(n.Category));
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = NodeIcons.Create(n, new SolidColorBrush(Theme.Mix(Theme.Accent(n.Category), Colors.White, 0.3)), 16);
            icon.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(icon);
            content.Children.Add(new TextBlock { Text = n.Name, Foreground = Theme.Text, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0) });
            var b = new Border
            {
                Child = content, Height = 22, Padding = new Thickness(4, 0, 8, 0), Margin = new Thickness(1), CornerRadius = new CornerRadius(3),
                Background = Brushes.Transparent, Cursor = Cursors.Hand, Tag = n,
            };
            b.MouseEnter += (s, e) => b.Background = Theme.HeaderOk;
            b.MouseLeave += (s, e) => b.Background = Brushes.Transparent;
            var tip = new ToolTip();
            b.ToolTip = tip;
            ToolTipService.SetShowDuration(b, 60000);
            ToolTipService.SetInitialShowDelay(b, 400);
            b.ToolTipOpening += (s, e) => { Node sample = null; try { sample = NodeRegistry.Create(n.Id); } catch { } tip.Content = NodeHelp.Build(n, sample, false); };
            if (Parametrus.Core.Nodes.ComponentLibrary.Find(n.Id) != null)
            {
                var cm = new ContextMenu();
                MenuItem Mi(string h, Action a) { var mi = new MenuItem { Header = h }; mi.Click += (o, e) => a(); return mi; }
                cm.Items.Add(Mi("Add to canvas", () => _canvas.AddNode(n, _canvas.ViewCenterWorld())));
                cm.Items.Add(new Separator());
                cm.Items.Add(Mi("Export…", () => { var d = Parametrus.Core.Nodes.ComponentLibrary.Find(n.Id); if (d != null) ComponentEditing.Export(Window.GetWindow(this), d); }));
                cm.Items.Add(Mi("Open containing folder", () =>
                {
                    var f = Parametrus.Core.Nodes.ComponentLibrary.Find(n.Id)?.SourceFile;
                    if (f != null && System.IO.File.Exists(f)) System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + f + "\"");
                }));
                cm.Items.Add(new Separator());
                cm.Items.Add(Mi("Delete from library…", () => { var d = Parametrus.Core.Nodes.ComponentLibrary.Find(n.Id); if (d != null) ComponentEditing.Delete(Window.GetWindow(this), d); }));
                b.ContextMenu = cm;
            }
            b.MouseLeftButtonDown += (s, e) => { _dragStart = e.GetPosition(null); b.CaptureMouse(); e.Handled = true; };
            b.MouseMove += (s, e) =>
            {
                if (!b.IsMouseCaptured) return;
                var d = e.GetPosition(null) - _dragStart;
                if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
                b.ReleaseMouseCapture();
                DragDrop.DoDragDrop(b, new DataObject(typeof(NodeInfo), n), DragDropEffects.Copy);
            };
            b.MouseLeftButtonUp += (s, e) =>
            {
                if (!b.IsMouseCaptured) return;
                b.ReleaseMouseCapture();
                _canvas.AddNode(n, _canvas.ViewCenterWorld());
                _canvas.Focus();
            };
            return b;
        }

        public void FocusSearch() { _search.Focus(); _search.SelectAll(); }
    }
}
