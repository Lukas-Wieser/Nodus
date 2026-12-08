// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.


using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nodus.Core.Graph;
using Nodus.Core.Nodes;

namespace Nodus.Editor.Avalonia
{
    /// <summary>One category tab of the ribbon.</summary>
    public sealed class RibbonTab : INotifyPropertyChanged
    {
        private bool _selected;

        public RibbonTab(string name) { Name = name; }

        public string Name { get; }
        public string Glyph => EditorTheme.Glyph(Name);
        public IBrush Accent => new SolidColorBrush(EditorTheme.Accent(Name));

        /// <summary>Selected tab. Always notifies, so that a click on the selected tab cannot uncheck it.</summary>
        public bool IsSelected
        {
            get => _selected;
            set
            {
                _selected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Back)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Underline)));
            }
        }

        public IBrush Back => _selected ? EditorTheme.RibbonBack : Brushes.Transparent;
        public IBrush Underline => _selected ? Accent : Brushes.Transparent;

        public event PropertyChangedEventHandler PropertyChanged;
    }

    /// <summary>One group (subcategory) of node buttons.</summary>
    public sealed class RibbonGroup
    {
        public string Caption { get; set; }
        public List<NodeInfo> Nodes { get; set; }
    }

    /// <summary>
    /// Ribbon-style node palette (same layout as the WPF editor): one tab per category, groups per subcategory, one button
    /// per node. Click = add node in the middle of the view, drag = drop it at a position on the canvas. Search box on the right.
    /// Layout and look: NodeRibbon.axaml.
    /// </summary>
    public partial class NodeRibbon : UserControl
    {
        public static readonly DataFormat<string> DragFormat = DataFormat.CreateStringApplicationFormat("nodus.node-id");
        private readonly List<RibbonTab> _tabs = new List<RibbonTab>();
        private List<NodeInfo> _shown = new List<NodeInfo>();
        private string _current;
        private Point _dragStart;
        private bool _pressed;

        /// <summary>Canvas that gets the nodes (set by the window; null in the designer).</summary>
        public GraphCanvas Canvas { get; set; }

        public string CurrentCategory => _current;
        public IEnumerable<string> TabNames => _tabs.Select(t => t.Name);
        /// <summary>Node buttons currently shown (for tests).</summary>
        public IEnumerable<NodeInfo> ShownNodes => _shown;

        public NodeRibbon(GraphCanvas canvas) : this() { Canvas = canvas; }

        public NodeRibbon()
        {
            DesignData.EnsureLibraries();
            InitializeComponent();
            Setup();

            // custom nodes can appear/disappear at any time
            EventHandler onChanged = (s, e) => Dispatcher.UIThread.Post(BuildTabs);
            AttachedToVisualTree += (s, e) => { NodeRegistry.Changed -= onChanged; NodeRegistry.Changed += onChanged; };
            DetachedFromVisualTree += (s, e) => NodeRegistry.Changed -= onChanged;
        }

        /// <summary>Wires the controls of NodeRibbon.axaml and fills tabs and node groups.</summary>
        private void Setup()
        {
            Scroller.AddHandler(PointerWheelChangedEvent, (s, e) =>
            {
                Scroller.Offset = new Vector(Math.Max(0, Scroller.Offset.X - e.Delta.Y * 60), 0);
                e.Handled = true;
            }, RoutingStrategies.Tunnel);

            SearchBox.TextChanged += (s, e) => ShowGroups();
            SearchBox.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { SearchBox.Text = ""; Canvas?.Focus(); }
                else if (e.Key == Key.Enter && ShownNodes.FirstOrDefault() is NodeInfo first && Canvas != null) { Canvas.AddNode(first, Canvas.ScreenCenterWorld); Canvas.Focus(); }
            };

            // node buttons: click, drag and context menu (buttons come from the template in NodeRibbon.axaml)
            GroupList.AddHandler(PointerPressedEvent, OnNodePressed);
            GroupList.AddHandler(PointerMovedEvent, OnNodeMoved);
            GroupList.AddHandler(PointerReleasedEvent, OnNodeReleased);
            GroupList.AddHandler(ContextRequestedEvent, OnNodeContext);

            BuildTabs();
        }

#if HOTAVALONIA_ENABLE
        /// <summary>Hot reload (Debug): the XAML was loaded again – look up the named controls and fill them again.</summary>
        [HotAvalonia.AvaloniaHotReload]
        private void OnHotReload() { InitializeComponent(false); Setup(); }
#endif

        private static IEnumerable<string> Categories() =>
            NodeRegistry.All.Where(i => !i.Hidden).Select(i => i.Category).Distinct().OrderBy(EditorTheme.CategoryOrder).ThenBy(c => c);

        public void BuildTabs()
        {
            _tabs.Clear();
            var cats = Categories().ToList();
            _tabs.AddRange(cats.Select(c => new RibbonTab(c)));
            TabList.ItemsSource = _tabs.ToList();
            Select(_current != null && cats.Contains(_current) ? _current : cats.FirstOrDefault());
        }

        private void OnTabClick(object sender, RoutedEventArgs e)
        {
            if (!((sender as Control)?.DataContext is RibbonTab t)) return;
            SearchBox.Text = "";
            Select(t.Name);
        }

        public void Select(string category)
        {
            _current = category;
            bool searching = !string.IsNullOrWhiteSpace(SearchBox.Text);
            foreach (var t in _tabs) t.IsSelected = t.Name == category && !searching;
            ShowGroups();
        }

        private void ShowGroups()
        {
            var groups = new List<RibbonGroup>();
            var filter = SearchBox.Text;
            if (!string.IsNullOrWhiteSpace(filter))
            {
                foreach (var t in _tabs) t.IsSelected = false;
                var list = NodeRegistry.Search(filter).Take(80).ToList();
                foreach (var cat in list.GroupBy(i => i.Category).OrderBy(g => EditorTheme.CategoryOrder(g.Key)))
                    groups.Add(new RibbonGroup { Caption = cat.Key, Nodes = cat.ToList() });
            }
            else if (_current != null)
            {
                var nodes = NodeRegistry.All.Where(i => !i.Hidden && i.Category == _current);
                foreach (var sub in nodes.GroupBy(i => i.Subcategory ?? "").OrderBy(g => g.Key))
                    groups.Add(new RibbonGroup { Caption = string.IsNullOrEmpty(sub.Key) ? _current : sub.Key, Nodes = sub.OrderBy(i => i.Name).ToList() });
            }
            _shown = groups.SelectMany(g => g.Nodes).ToList();
            NoResults.IsVisible = !string.IsNullOrWhiteSpace(filter) && groups.Count == 0;
            GroupList.ItemsSource = groups;
        }

        /// <summary>The node of the button under the pointer (Border.ribbonNode with Tag = NodeInfo).</summary>
        private static (Control Button, NodeInfo Info) NodeAt(object source)
        {
            for (var v = source as Visual; v != null; v = v.GetVisualParent())
                if (v is Border b && b.Classes.Contains("ribbonNode") && b.Tag is NodeInfo n) return (b, n);
            return (null, null);
        }

        private void OnNodePressed(object sender, PointerPressedEventArgs e)
        {
            var (button, n) = NodeAt(e.Source);
            if (n == null || !e.GetCurrentPoint(button).Properties.IsLeftButtonPressed) return;
            _dragStart = e.GetPosition(this);
            _pressed = true;
            e.Handled = true;
        }

        private async void OnNodeMoved(object sender, PointerEventArgs e)
        {
            if (!_pressed) return;
            var (_, n) = NodeAt(e.Source);
            if (n == null) return;
            var d = e.GetPosition(this) - _dragStart;
            if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
            _pressed = false;
            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(DragFormat, n.Id));
            await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Copy);
        }

        private void OnNodeReleased(object sender, PointerReleasedEventArgs e)
        {
            if (!_pressed) return;
            _pressed = false;
            var (_, n) = NodeAt(e.Source);
            if (n == null || Canvas == null) return;
            Canvas.AddNode(n, Canvas.ScreenCenterWorld);
            Canvas.Focus();
        }

        private void OnNodeContext(object sender, ContextRequestedEventArgs e)
        {
            var (button, n) = NodeAt(e.Source);
            if (n == null || ComponentLibrary.Find(n.Id) == null) return;
            CustomNodeMenu(n).Open(button);
            e.Handled = true;
        }

        private ContextMenu CustomNodeMenu(NodeInfo n)
        {
            var cm = new ContextMenu();
            MenuItem Mi(string h, Action a) { var mi = new MenuItem { Header = h }; mi.Click += (o, e) => a(); return mi; }
            Window Owner() => TopLevel.GetTopLevel(this) as Window;
            cm.Items.Add(Mi("Add to canvas", () => Canvas?.AddNode(n, Canvas.ScreenCenterWorld)));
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

        public void FocusSearch() { SearchBox.Focus(); SearchBox.SelectAll(); }
    }

    /// <summary>Node icon for XAML templates (<see cref="NodeIcons.Create"/> in the category colour).</summary>
    public sealed class NodeIconView : Decorator
    {
        public static readonly StyledProperty<NodeInfo> InfoProperty = AvaloniaProperty.Register<NodeIconView, NodeInfo>(nameof(Info));
        public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<NodeIconView, double>(nameof(Size), 16);

        public NodeInfo Info { get => GetValue(InfoProperty); set => SetValue(InfoProperty, value); }
        public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == InfoProperty || change.Property == SizeProperty)
                Child = Info == null ? null : NodeIcons.Create(Info, new SolidColorBrush(EditorTheme.Mix(EditorTheme.Accent(Info.Category), Colors.White, 0.3)), Size);
        }
    }
}
