// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.LogicalTree;
using Nodus.Core.Data;
using Nodus.Core.Graph;
using Nodus.Core.Nodes;

namespace Nodus.Editor.Avalonia
{
    /// <summary>
    /// Ribbon-style node palette (same layout as the WPF editor): one tab per category, groups per subcategory, one button
    /// per node. Click = add node in the middle of the view, drag = drop it at a position on the canvas. Search box on the right.
    /// </summary>
    public sealed class NodeRibbon : Border
    {
        public const string DragFormat = "nodus/node-id";
        private readonly GraphCanvas _canvas;
        private readonly StackPanel _tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 4, 6, 0) };
        private readonly StackPanel _groups = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 4, 4, 2) };
        private readonly TextBox _search = new TextBox { Width = 200, Margin = new Thickness(6, 3, 8, 3), Watermark = "Search nodes…", FontSize = 12, Padding = new Thickness(6, 2) };
        private readonly List<ToggleButton> _tabButtons = new List<ToggleButton>();
        private string _current;
        private Point _dragStart;
        private bool _pressed;

        public string CurrentCategory => _current;
        public IEnumerable<string> TabNames => _tabButtons.Select(b => (string)b.Tag);
        /// <summary>Node buttons currently shown (for tests).</summary>
        public IEnumerable<NodeInfo> ShownNodes => _groups.GetLogicalDescendants().OfType<Border>().Select(b => b.Tag).OfType<NodeInfo>();

        private ScrollViewer _scroller;
        private static double FontSz => UiSettings.RibbonFontSize;
        private static double IconSz => UiSettings.RibbonIconSize;
        private static double ButtonH => Math.Ceiling(Math.Max(IconSz + 6, FontSz * 1.8));
        private static double CaptionSz => Math.Max(8, FontSz * 0.85);
        private static double GroupH => 3 * (ButtonH + 2);
        private static double ScrollerHeight => GroupH + CaptionSz * 1.5 + 10;

        public NodeRibbon(GraphCanvas canvas)
        {
            _canvas = canvas;
            Background = EditorTheme.Panel;
            BorderBrush = EditorTheme.NodeBorder;
            BorderThickness = new Thickness(0, 0, 0, 1);

            ToolTip.SetTip(_search, "Search all nodes (name, category, keywords)");
            var top = new DockPanel();
            DockPanel.SetDock(_search, Dock.Right);
            top.Children.Add(_search);
            top.Children.Add(_tabs);

            var scroller = _scroller = new ScrollViewer
            {
                Content = _groups, Height = ScrollerHeight,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
            scroller.AddHandler(PointerWheelChangedEvent, (s, e) =>
            {
                scroller.Offset = new Vector(Math.Max(0, scroller.Offset.X - e.Delta.Y * 60), 0);
                e.Handled = true;
            }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);

            var root = new DockPanel();
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);
            root.Children.Add(new Border { Background = EditorTheme.RibbonBack, Child = scroller, BorderBrush = EditorTheme.NodeBorder, BorderThickness = new Thickness(0, 1, 0, 0) });
            Child = root;

            _search.TextChanged += (s, e) => ShowGroups();
            _search.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { _search.Text = ""; _canvas.Focus(); }
                else if (e.Key == Key.Enter && ShownNodes.FirstOrDefault() is NodeInfo first) { _canvas.AddNode(first, _canvas.ScreenCenterWorld); _canvas.Focus(); }
            };
            BuildTabs();
            UiSettings.Changed += () => { _scroller.Height = ScrollerHeight; BuildTabs(); };

            // custom nodes can appear/disappear at any time
            EventHandler onChanged = (s, e) => Dispatcher.UIThread.Post(BuildTabs);
            AttachedToVisualTree += (s, e) => { NodeRegistry.Changed -= onChanged; NodeRegistry.Changed += onChanged; };
            DetachedFromVisualTree += (s, e) => NodeRegistry.Changed -= onChanged;
        }

        private static IEnumerable<string> Categories() =>
            NodeRegistry.All.Where(i => !i.Hidden).Select(i => i.Category).Distinct().OrderBy(EditorTheme.CategoryOrder).ThenBy(c => c);

        public void BuildTabs()
        {
            _tabs.Children.Clear();
            _tabButtons.Clear();
            var cats = Categories().ToList();
            foreach (var cat in cats)
            {
                var content = new StackPanel { Orientation = Orientation.Horizontal };
                content.Children.Add(new TextBlock { Text = EditorTheme.Glyph(cat), Foreground = new SolidColorBrush(EditorTheme.Accent(cat)), Margin = new Thickness(0, 0, 5, 0) });
                content.Children.Add(new TextBlock { Text = cat, Foreground = EditorTheme.Text });
                var b = new ToggleButton
                {
                    Content = content, Tag = cat, Padding = new Thickness(10, 3), Margin = new Thickness(0, 0, 2, 0), FontSize = FontSz,
                    Background = Brushes.Transparent, BorderThickness = new Thickness(0, 0, 0, 2), BorderBrush = Brushes.Transparent,
                    CornerRadius = new CornerRadius(4, 4, 0, 0), Cursor = new Cursor(StandardCursorType.Hand),
                };
                b.Click += (s, e) => { _search.Text = ""; Select((string)((ToggleButton)s).Tag); };
                _tabButtons.Add(b);
                _tabs.Children.Add(b);
            }
            Select(_current != null && cats.Contains(_current) ? _current : cats.FirstOrDefault());
        }

        public void Select(string category)
        {
            _current = category;
            foreach (var b in _tabButtons)
            {
                var on = (string)b.Tag == category && string.IsNullOrWhiteSpace(_search.Text);
                b.IsChecked = on;
                b.Background = on ? EditorTheme.RibbonBack : Brushes.Transparent;
                b.BorderBrush = on ? new SolidColorBrush(EditorTheme.Accent((string)b.Tag)) : Brushes.Transparent;
            }
            ShowGroups();
        }

        private void ShowGroups()
        {
            _groups.Children.Clear();
            var filter = _search.Text;
            if (!string.IsNullOrWhiteSpace(filter))
            {
                foreach (var b in _tabButtons) { b.IsChecked = false; b.Background = Brushes.Transparent; b.BorderBrush = Brushes.Transparent; }
                var list = NodeRegistry.Search(filter).Take(80).ToList();
                if (list.Count == 0) { _groups.Children.Add(new TextBlock { Text = "No nodes found.", Foreground = EditorTheme.TextDim, Margin = new Thickness(8) }); return; }
                foreach (var cat in list.GroupBy(i => i.Category).OrderBy(g => EditorTheme.CategoryOrder(g.Key)))
                    _groups.Children.Add(Group(cat.Key, cat));
                return;
            }
            if (_current == null) return;
            var nodes = NodeRegistry.All.Where(i => !i.Hidden && i.Category == _current);
            foreach (var sub in nodes.GroupBy(i => i.Subcategory ?? "").OrderBy(g => g.Key))
                _groups.Children.Add(Group(string.IsNullOrEmpty(sub.Key) ? _current : sub.Key, sub.OrderBy(i => i.Name)));
        }

        private Control Group(string caption, IEnumerable<NodeInfo> nodes)
        {
            var buttons = new WrapPanel { Orientation = Orientation.Vertical, Height = GroupH };
            foreach (var n in nodes) buttons.Children.Add(NodeButton(n));
            var g = new DockPanel { Margin = new Thickness(2, 0) };
            var cap = new TextBlock { Text = caption, Foreground = EditorTheme.TextDim, FontSize = CaptionSz, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 1, 0, 0) };
            DockPanel.SetDock(cap, Dock.Bottom);
            g.Children.Add(cap);
            g.Children.Add(buttons);
            return new Border { Child = g, BorderBrush = EditorTheme.NodeBorder, BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(2, 0, 6, 0) };
        }

        private static IBrush Hover => EditorTheme.Hover;

        private Control NodeButton(NodeInfo n)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = NodeIcons.Create(n, new SolidColorBrush(EditorTheme.Mix(EditorTheme.Accent(n.Category), Colors.White, 0.3)), IconSz);
            icon.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(icon);
            content.Children.Add(new TextBlock { Text = n.Name, Foreground = EditorTheme.Text, FontSize = FontSz, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0) });
            var b = new Border
            {
                Child = content, Height = ButtonH, Padding = new Thickness(4, 0, 8, 0), Margin = new Thickness(1), CornerRadius = new CornerRadius(3),
                Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), Tag = n,
            };
            b.PointerEntered += (s, e) => b.Background = Hover;
            b.PointerExited += (s, e) => b.Background = Brushes.Transparent;
            ToolTip.SetShowDelay(b, 400);
            ToolTip.SetTip(b, new TextBlock { Text = n.Name });
            b.PropertyChanged += (s, e) =>
            {
                // build the help text only when the tooltip opens
                if (e.Property == ToolTip.IsOpenProperty && ToolTip.GetIsOpen(b)) ToolTip.SetTip(b, NodeHelp.Build(n));
            };
            if (ComponentLibrary.Find(n.Id) != null) b.ContextMenu = CustomNodeMenu(n);

            b.PointerPressed += (s, e) =>
            {
                if (!e.GetCurrentPoint(b).Properties.IsLeftButtonPressed) return;
                _dragStart = e.GetPosition(this);
                _pressed = true;
                e.Handled = true;
            };
            b.PointerMoved += async (s, e) =>
            {
                if (!_pressed) return;
                var d = e.GetPosition(this) - _dragStart;
                if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
                _pressed = false;
                var data = new DataObject();
                data.Set(DragFormat, n.Id);
                await DragDrop.DoDragDrop(e, data, DragDropEffects.Copy);
            };
            b.PointerReleased += (s, e) =>
            {
                if (!_pressed) return;
                _pressed = false;
                _canvas.AddNode(n, _canvas.ScreenCenterWorld);
                _canvas.Focus();
            };
            return b;
        }

        private ContextMenu CustomNodeMenu(NodeInfo n)
        {
            var cm = new ContextMenu();
            MenuItem Mi(string h, Action a) { var mi = new MenuItem { Header = h }; mi.Click += (o, e) => a(); return mi; }
            Window Owner() => TopLevel.GetTopLevel(this) as Window;
            cm.Items.Add(Mi("Add to canvas", () => _canvas.AddNode(n, _canvas.ScreenCenterWorld)));
            cm.Items.Add(new Separator());
            cm.Items.Add(Mi("Export…", () => { var d = ComponentLibrary.Find(n.Id); if (d != null && Owner() != null) _ = ComponentEditing.Export(Owner(), d); }));
            cm.Items.Add(Mi("Open containing folder", () =>
            {
                var f = ComponentLibrary.Find(n.Id)?.SourceFile;
                if (f == null || !File.Exists(f)) return;
                try
                {
                    if (HostIsWindows) Process.Start("explorer.exe", "/select,\"" + f + "\"");
                    else Process.Start(new ProcessStartInfo("xdg-open", "\"" + Path.GetDirectoryName(f) + "\"") { UseShellExecute = false });
                }
                catch { }
            }));
            cm.Items.Add(new Separator());
            cm.Items.Add(Mi("Delete from library…", async () =>
            {
                var d = ComponentLibrary.Find(n.Id);
                var owner = Owner();
                if (d == null || owner == null) return;
                var file = d.SourceFile;
                var msg = file != null && File.Exists(file)
                    ? $"Delete the custom node '{d.Name}' from the library?\n\nThe file is moved to the trash:\n{file}\n\nNodes already placed in open files keep working."
                    : $"Remove the custom node '{d.Name}' from the ribbon?\n\nIt is not stored in a library folder (only embedded in a file), so it comes back when such a file is opened.";
                if (!await Dialogs.Ask(owner, "Nodus", msg, "Delete", "Cancel")) return;
                if (file != null && File.Exists(file))
                {
                    var err = ComponentOps.MoveToTrash(file);
                    if (err != null) { await Dialogs.Info(owner, "Nodus", "The file could not be deleted:\n" + err); return; }
                }
                ComponentLibrary.Remove(d.Id);
            }));
            return cm;
        }

        private static bool HostIsWindows => System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows);

        public void FocusSearch() { _search.Focus(); _search.SelectAll(); }
    }

    /// <summary>Help tooltip of a node: what it does, which inputs are required, what it returns.</summary>
    public static class NodeHelp
    {
        public static Control Build(NodeInfo info)
        {
            Node node = null;
            try { node = NodeRegistry.Create(info.Id); } catch { }
            var root = new StackPanel { MaxWidth = 420, Margin = new Thickness(2), Spacing = 1 };
            var title = new StackPanel { Orientation = Orientation.Horizontal };
            title.Children.Add(new Border { Background = EditorTheme.NodeBody, CornerRadius = new CornerRadius(4), Padding = new Thickness(4), Margin = new Thickness(0, 0, 8, 0), Child = NodeIcons.Create(info, new SolidColorBrush(EditorTheme.Mix(EditorTheme.Accent(info?.Category), Colors.White, 0.4)), 22) });
            title.Children.Add(new TextBlock { Text = info?.Name, FontWeight = FontWeight.Bold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            root.Children.Add(title);
            root.Children.Add(new TextBlock { Text = $"{info?.Category} › {info?.Subcategory}", Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 0, 0, 4) });
            if (!string.IsNullOrEmpty(info?.Description)) root.Children.Add(new TextBlock { Text = info.Description, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            if (node != null)
            {
                if (node.Inputs.Count > 0)
                {
                    root.Children.Add(new TextBlock { Text = "Inputs", FontWeight = FontWeight.SemiBold });
                    foreach (var i in node.Inputs)
                    {
                        var kind = i.IsRequired ? "required" : i.Optional ? "optional" : "default " + Short(i.DefaultValue);
                        root.Children.Add(Line(i.IsRequired ? "●" : i.Optional ? "○" : "◐", $"{i.Name}  ({TypeName(i.DataType)}{AccessText(i.Access)}, {kind})", i.Description));
                    }
                    var req = node.Inputs.Where(i => i.IsRequired).Select(i => i.Name).ToList();
                    root.Children.Add(new TextBlock { Text = req.Count == 0 ? "No required inputs – works with its default values." : "Minimum to run: " + string.Join(", ", req), FontStyle = FontStyle.Italic, Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 2, 0, 6), TextWrapping = TextWrapping.Wrap });
                }
                if (node.Outputs.Count > 0)
                {
                    root.Children.Add(new TextBlock { Text = "Outputs", FontWeight = FontWeight.SemiBold });
                    foreach (var o in node.Outputs) root.Children.Add(Line("→", $"{o.Name}  ({TypeName(o.DataType)}{AccessText(o.Access)})", o.Description));
                }
                try { node.OnRemoved(null); } catch { }
            }
            return root;
        }

        private static Control Line(string mark, string head, string description) => new TextBlock
        {
            Text = mark + " " + head + (string.IsNullOrEmpty(description) ? "" : " – " + description), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 0, 0, 1), FontSize = 11.5,
        };

        private static string Short(object v)
        {
            if (v == null) return "–";
            var s = DisplayFormatter.Format(v);
            return s.Length > 30 ? s.Substring(0, 30) + "…" : s;
        }

        private static string AccessText(Access a) => a == Access.List ? ", list" : a == Access.Tree ? ", tree" : "";

        public static string TypeName(Type t)
        {
            if (t == null || t == typeof(object)) return "any";
            if (t == typeof(double)) return "number";
            if (t == typeof(int)) return "integer";
            if (t == typeof(bool)) return "boolean";
            if (t == typeof(string)) return "text";
            return t.Name;
        }
    }
}
