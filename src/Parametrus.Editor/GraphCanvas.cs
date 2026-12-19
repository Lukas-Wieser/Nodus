// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Parametrus.Core.Data;
using Parametrus.Core.Geometry;
using Parametrus.Core.Graph;
using Parametrus.Core.Nodes;
using Parametrus.Core.Serialization;

namespace Parametrus.Editor
{
    /// <summary>Zoomable, pannable node graph editor surface.</summary>
    internal sealed class GraphCanvas : Border
    {
        private readonly Canvas _world = new Canvas();
        private readonly Canvas _groupLayer = new Canvas();
        private readonly Canvas _wireLayer = new Canvas { IsHitTestVisible = true };
        private readonly LayerCanvas _nodeLayer = new LayerCanvas();
        private readonly Canvas _shadowLayer = new Canvas { IsHitTestVisible = false };

        internal void AttachShadow(UIElement s) { if (!_shadowLayer.Children.Contains(s)) _shadowLayer.Children.Add(s); }
        internal void DetachShadow(UIElement s) => _shadowLayer.Children.Remove(s);
        private readonly ScaleTransform _scale = new ScaleTransform(1, 1);
        private readonly TranslateTransform _pan = new TranslateTransform(0, 0);
        private readonly Dictionary<Node, NodeView> _views = new Dictionary<Node, NodeView>();
        private readonly Dictionary<(OutputPort, InputPort), Path> _wires = new Dictionary<(OutputPort, InputPort), Path>();
        private readonly Rectangle _selectionRect = new Rectangle { Fill = Theme.Selection, Stroke = Theme.NodeSelected, StrokeThickness = 1, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        private readonly Path _tempWire = new Path { Stroke = Theme.WireSelected, StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 4, 3 }, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        private readonly Stack<string> _undo = new Stack<string>();
        private readonly Stack<string> _redo = new Stack<string>();
        private readonly DispatcherTimer _solveTimer;

        private enum DragMode { None, Pan, Node, Wire, Select }

        // ---- snapping while dragging nodes
        private Dictionary<NodeView, Point> _dragOrigins;
        private NodeView _dragPrimary;
        private readonly Line _guideX = new Line { Stroke = new SolidColorBrush(Color.FromArgb(0xC0, 0x4F, 0xC3, 0xF7)), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 3 }, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        private readonly Line _guideY = new Line { Stroke = new SolidColorBrush(Color.FromArgb(0xC0, 0x4F, 0xC3, 0xF7)), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 3 }, IsHitTestVisible = false, Visibility = Visibility.Collapsed };

        private void BeginDragOrigins()
        {
            _dragOrigins = SelectedViews.ToDictionary(v => v, v => new Point(v.Node.X, v.Node.Y));
            if (_dragPrimary == null || !_dragOrigins.ContainsKey(_dragPrimary)) _dragPrimary = _dragOrigins.Keys.FirstOrDefault();
        }

        /// <summary>Offset of the dragged nodes after snapping the primary node to edges/centres of the other nodes (Alt = off).</summary>
        private Vector Snap(Vector total, bool off)
        {
            _guideX.Visibility = _guideY.Visibility = Visibility.Collapsed;
            var res = new Vector(Math.Round(total.X), Math.Round(total.Y));
            if (off || _dragPrimary == null) return res;
            var o = _dragOrigins[_dragPrimary];
            double w = _dragPrimary.ActualWidth, h = _dragPrimary.ActualHeight;
            double px = o.X + total.X, py = o.Y + total.Y;
            double tol = 8 / Math.Max(0.15, _scale.ScaleX);
            double bestX = tol + 1, bestY = tol + 1, snapX = 0, snapY = 0; NodeView hitX = null, hitY = null; double lineX = 0, lineY = 0;
            foreach (var v in _views.Values)
            {
                if (_dragOrigins.ContainsKey(v)) continue;
                double vx = v.Node.X, vy = v.Node.Y, vw = v.ActualWidth, vh = v.ActualHeight;
                // x: left-left, right-right, left-right, right-left, centre-centre
                foreach (var (mine, other) in new[] { (px, vx), (px + w, vx + vw), (px, vx + vw), (px + w, vx), (px + w / 2, vx + vw / 2) })
                {
                    var d = Math.Abs(mine - other);
                    if (d < bestX) { bestX = d; snapX = other - mine; hitX = v; lineX = other; }
                }
                foreach (var (mine, other) in new[] { (py, vy), (py + h, vy + vh), (py, vy + vh), (py + h, vy), (py + h / 2, vy + vh / 2) })
                {
                    var d = Math.Abs(mine - other);
                    if (d < bestY) { bestY = d; snapY = other - mine; hitY = v; lineY = other; }
                }
            }
            if (hitX != null)
            {
                res.X = total.X + snapX;
                double y0 = Math.Min(py, hitX.Node.Y) - 20, y1 = Math.Max(py + h, hitX.Node.Y + hitX.ActualHeight) + 20;
                _guideX.X1 = _guideX.X2 = lineX; _guideX.Y1 = y0; _guideX.Y2 = y1; _guideX.Visibility = Visibility.Visible;
            }
            if (hitY != null)
            {
                res.Y = total.Y + snapY;
                double x0 = Math.Min(px, hitY.Node.X) - 20, x1 = Math.Max(px + w, hitY.Node.X + hitY.ActualWidth) + 20;
                _guideY.Y1 = _guideY.Y2 = lineY; _guideY.X1 = x0; _guideY.X2 = x1; _guideY.Visibility = Visibility.Visible;
            }
            return res;
        }

        public const double MinZoom = 0.03, MaxZoom = 3.0;
        private DispatcherTimer _zoomTimer;

        private void ApplyZoomToViews()
        {
            _zoomTimer?.Stop();
            var z = _scale.ScaleX;
            foreach (var v in _views.Values) v.SetZoom(z);
            _shadowLayer.Visibility = z < 0.5 ? Visibility.Hidden : Visibility.Visible;   // shadows are expensive when many nodes are visible
            _guideX.StrokeThickness = _guideY.StrokeThickness = 1 / Math.Max(0.15, z);
        }

        /// <summary>While the wheel turns only the transform changes; the nodes follow when it stops.</summary>
        private void ApplyZoomToViewsLater()
        {
            if (_zoomTimer == null)
            {
                _zoomTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(140) };
                _zoomTimer.Tick += (s, e) => ApplyZoomToViews();
            }
            _zoomTimer.Stop();
            _zoomTimer.Start();
        }
        private DragMode _drag;
        private Point _dragStart;
        private Point _dragLast;
        private Port _wireFrom;
        private bool _movedSinceSnapshot;
        private (OutputPort, InputPort)? _selectedWire;

        public NodeGraph Graph { get; private set; } = new NodeGraph();
        public bool AutoSolve { get; set; } = true;
        /// <summary>When true nothing is solved (used for the component editor without live preview).</summary>
        public bool SolveDisabled { get; set; }
        public bool IsDirty { get; set; }

        public event EventHandler<SolveReport> Solved;
        public event EventHandler DirtyChanged;
        /// <summary>Raised (deferred, once per burst) when the node selection changed.</summary>
        public event EventHandler SelectionChanged;
        /// <summary>Preview visibility of nodes changed (no solve needed).</summary>
        public event EventHandler PreviewChanged;
        private bool _selectionPending;

        internal void NotifySelection()
        {
            if (_selectionPending) return;
            _selectionPending = true;
            Dispatcher.BeginInvoke(new Action(() => { _selectionPending = false; UpdateRemoteLinks(); SelectionChanged?.Invoke(this, EventArgs.Empty); }), DispatcherPriority.Background);
        }

        public GraphCanvas()
        {
            Background = Theme.CanvasBackground;
            try { Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(UserSettings.Current.CanvasColor)); } catch { }
            ClipToBounds = true;
            // crisp text at every zoom: re-render glyphs for the current scale instead of scaling cached bitmaps
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            TextOptions.SetTextHintingMode(this, TextHintingMode.Fixed);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
            RenderOptions.SetClearTypeHint(this, ClearTypeHint.Auto);
            Focusable = true;
            FocusVisualStyle = null;

            var group = new TransformGroup();
            group.Children.Add(_scale);
            group.Children.Add(_pan);
            _world.RenderTransform = group;
            _world.Children.Add(_groupLayer);
            _world.Children.Add(_wireLayer);
            _world.Children.Add(_shadowLayer);
            _world.Children.Add(_nodeLayer);
            _world.Children.Add(_tempWire);
            _world.Children.Add(_guideX);
            _world.Children.Add(_guideY);
            _world.Children.Add(_selectionRect);
            Child = _world;

            _solveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(15) };
            _solveTimer.Tick += (s, e) => { _solveTimer.Stop(); SolveNow(); };

            // LayoutUpdated fires for every layout pass in the window (also for the 3D preview, status bar ...):
            // recompute wire ends only after the node layer itself was arranged (node moved, resized, added, removed)
            _nodeLayer.Arranged += () => _wiresDirty = true;
            _nodeLayer.LayoutUpdated += (s, e) => { if (_wiresDirty) { _wiresDirty = false; UpdateWires(); } };
            AllowDrop = true;
            Drop += OnDrop;
            DragOver += (s, e) => { e.Effects = e.Data.GetDataPresent(typeof(NodeInfo)) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };

            AttachGraph(Graph);
        }

        // ------------------------------------------------------------------ graph management

        private void AttachGraph(NodeGraph g)
        {
            Graph = g;
            g.SolveRequested += (s, e) => RequestSolve(force: true);
        }

        public void LoadGraph(NodeGraph g, bool resetView = true)
        {
            Graph.Clear();
            _nodeLayer.Children.Clear();
            _wireLayer.Children.Clear(); _remoteLinks.Clear();
            ClearGroupViews();
            _views.Clear();
            _wires.Clear();
            AttachGraph(g);
            foreach (var n in g.Nodes) AddView(n);
            SyncWires();
            if (resetView) { _scale.ScaleX = _scale.ScaleY = 1; _pan.X = 40; _pan.Y = 40; }
            ApplyZoomToViews();
            g.ExpireAll();
            RequestSolve(force: true);
        }

        public void NewGraph()
        {
            _undo.Clear(); _redo.Clear();
            LoadGraph(new NodeGraph());
            SetDirty(false);
        }

        private NodeView AddView(Node n)
        {
            var v = new NodeView(n, this);
            v.SetZoom(_scale.ScaleX);
            Canvas.SetLeft(v, n.X);
            Canvas.SetTop(v, n.Y);
            _nodeLayer.Children.Add(v);
            _views[n] = v;
            return v;
        }

        public Node AddNode(NodeInfo info, Point world)
        {
            Node n;
            try { n = NodeRegistry.Create(info.Id); }
            catch (Exception ex)
            {
                var inner = ex is System.Reflection.TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                MessageBox.Show(Window.GetWindow(this),
                    $"'{info.Name}' could not be created:\n{inner.Message}\n\n{Parametrus.Core.Hosting.Host.Current.Diagnostics()}",
                    "Parametrus", MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            Snapshot();
            Graph.Add(n, Math.Round(world.X), Math.Round(world.Y));
            var v = AddView(n);
            ClearSelection();
            v.IsSelected = true;
            SetDirty(true);
            RequestSolve();
            return n;
        }

        public IEnumerable<NodeView> SelectedViews => _views.Values.Where(v => v.IsSelected);

        public void ClearSelection()
        {
            foreach (var v in _views.Values) v.IsSelected = false;
            _selectedWire = null;
            UpdateWireStyles();
        }

        public void SelectAll()
        {
            foreach (var v in _views.Values) v.IsSelected = true;
        }

        public void DeleteSelection()
        {
            if (_selectedWire.HasValue)
            {
                Snapshot();
                var (o, i) = _selectedWire.Value;
                Graph.Disconnect(o, i);
                _selectedWire = null;
                SyncWires();
                SetDirty(true);
                RequestSolve();
                return;
            }
            var sel = SelectedViews.ToList();
            if (sel.Count == 0) return;
            Snapshot();
            foreach (var v in sel)
            {
                Graph.Remove(v.Node, true);
                _nodeLayer.Children.Remove(v);
                _views.Remove(v.Node);
            }
            SyncWires();
            SetDirty(true);
            RequestSolve();
        }

        public void CopySelection()
        {
            var sel = SelectedViews.Select(v => v.Node).ToList();
            if (sel.Count == 0) return;
            Clipboard.SetText(GraphSerializer.Serialize(Graph, sel));
        }

        public void Paste(Point? at = null)
        {
            string text;
            try { text = Clipboard.GetText(); } catch { return; }
            if (string.IsNullOrWhiteSpace(text) || !(text.Contains(GraphSerializer.Format) || text.Contains(Parametrus.Core.Compat.LegacyNames.GraphFormat))) return;
            Snapshot();
            var before = new HashSet<Node>(Graph.Nodes);
            var temp = GraphSerializer.Deserialize(text, new NodeGraph());
            double minX = temp.Graph.Nodes.Count > 0 ? temp.Graph.Nodes.Min(n => n.X) : 0;
            double minY = temp.Graph.Nodes.Count > 0 ? temp.Graph.Nodes.Min(n => n.Y) : 0;
            var target = at ?? new Point(minX + 30, minY + 30);
            GraphSerializer.Deserialize(text, Graph, newIds: true, offsetX: target.X - minX, offsetY: target.Y - minY);
            ClearSelection();
            foreach (var n in Graph.Nodes.Where(n => !before.Contains(n))) AddView(n).IsSelected = true;
            SyncWires();
            SetDirty(true);
            RequestSolve();
        }

        public void Duplicate()
        {
            CopySelection();
            Paste();
        }

        /// <summary>Rebuilds all node views of the current graph (after nodes were replaced from outside).</summary>
        public void ApplyBodyColor()
        {
            foreach (var v in _views.Values) v.ApplyBodyColor();
        }

        public void ReloadViews(IEnumerable<Node> select = null)
        {
            _nodeLayer.Children.Clear();
            _wireLayer.Children.Clear(); _remoteLinks.Clear();
            ClearGroupViews();
            _views.Clear();
            _wires.Clear();
            foreach (var n in Graph.Nodes) AddView(n);
            if (select != null) foreach (var n in select) if (_views.TryGetValue(n, out var v)) v.IsSelected = true;
            SyncWires();
        }

        public void SetDirty(bool d)
        {
            IsDirty = d;
            DirtyChanged?.Invoke(this, EventArgs.Empty);
        }

        // ------------------------------------------------------------------ undo

        public void Snapshot()
        {
            _undo.Push(GraphSerializer.Serialize(Graph));
            if (_undo.Count > 100)
            {
                var keep = _undo.Take(100).Reverse().ToList();
                _undo.Clear();
                foreach (var k in keep) _undo.Push(k);
            }
            _redo.Clear();
        }

        public void Undo() => Restore(_undo, _redo);
        public void Redo() => Restore(_redo, _undo);

        private void Restore(Stack<string> from, Stack<string> to)
        {
            if (from.Count == 0) return;
            to.Push(GraphSerializer.Serialize(Graph));
            var res = GraphSerializer.Deserialize(from.Pop());
            LoadGraph(res.Graph, resetView: false);
            SetDirty(true);
        }

        // ------------------------------------------------------------------ solving

        public void RequestSolve(bool force = false)
        {
            if (!AutoSolve && !force) { RefreshViews(); return; }
            if (!_solveTimer.IsEnabled) _solveTimer.Start();
        }

        public void SolveNow()
        {
            if (SolveDisabled) { RefreshViews(); return; }
            SolveReport rep;
            Mouse.OverrideCursor = Cursors.Wait;
            try { rep = Graph.Solve(); }
            finally { Mouse.OverrideCursor = null; }
            RefreshViews();
            Solved?.Invoke(this, rep);
        }

        public void Recompute()
        {
            Graph.ExpireAll();
            SolveNow();
        }

        public void RefreshViews()
        {
            foreach (var v in _views.Values) v.Refresh();
            UpdateWireStyles();
        }

        // ------------------------------------------------------------------ wires

        private void SyncWires()
        {
            var wires = Graph.Wires.Select(w => (w.Source, w.Target)).ToList();
            foreach (var k in _wires.Keys.Where(k => !wires.Contains(k)).ToList())
            {
                _wireLayer.Children.Remove(_wires[k]);
                _wires.Remove(k);
            }
            foreach (var w in wires.Where(w => !_wires.ContainsKey(w)))
            {
                var path = new Path { StrokeThickness = 2, Stroke = Theme.Wire, Cursor = Cursors.Hand, Tag = w };
                path.MouseLeftButtonDown += (s, e) =>
                {
                    ClearSelection();
                    _selectedWire = ((OutputPort, InputPort))((Path)s).Tag;
                    UpdateWireStyles();
                    Focus();
                    e.Handled = true;
                };
                _wireLayer.Children.Add(path);
                _wires[w] = path;
            }
            UpdateWireStyles();
            UpdateWires();
        }

        private void UpdateWireStyles()
        {
            foreach (var kv in _wires)
            {
                var data = kv.Key.Item1.Data;
                Brush b = data.BranchCount > 1 ? Theme.WireTree : data.DataCount > 1 ? Theme.WireList : Theme.Wire;
                if (_selectedWire.HasValue && _selectedWire.Value.Equals(kv.Key)) b = Theme.WireSelected;
                kv.Value.Stroke = b;
                kv.Value.StrokeThickness = data.BranchCount > 1 ? 2.5 : 2;
                kv.Value.StrokeDashArray = data.BranchCount > 1 ? new DoubleCollection { 5, 2 } : null;
            }
        }

        private Point? PortCenter(Port p)
        {
            if (!_views.TryGetValue(p.Owner, out var v)) return null;
            var el = v.EllipseOf(p);
            if (el == null || !el.IsVisible) return null;
            try { return el.TranslatePoint(new Point(el.ActualWidth / 2, el.ActualHeight / 2), _world); }
            catch (InvalidOperationException) { return null; }
        }

        private readonly List<Path> _remoteLinks = new List<Path>();
        private static readonly Brush RemoteLinkBrush = new SolidColorBrush(Color.FromArgb(0xE0, 0x4E, 0xC9, 0xB0));

        /// <summary>Selected Remote Sender/Receiver: dashed lines to the partners with the same name.</summary>
        private void UpdateRemoteLinks()
        {
            var sel = _views.Values.Where(v => v.IsSelected && v.Node is RemoteNodeBase).Select(v => (RemoteNodeBase)v.Node).ToList();
            var pairs = new List<(NodeView s, NodeView r)>();
            if (sel.Count > 0)
            {
                var senders = _views.Values.Where(v => v.Node is RemoteSenderNode).ToList();
                var receivers = _views.Values.Where(v => v.Node is RemoteReceiverNode).ToList();
                foreach (var sv in senders)
                    foreach (var rv in receivers)
                    {
                        if (!RemoteNodeBase.Same(((RemoteNodeBase)sv.Node).Key, ((RemoteNodeBase)rv.Node).Key)) continue;
                        if (sel.Contains(sv.Node) || sel.Contains(rv.Node)) pairs.Add((sv, rv));
                    }
            }
            while (_remoteLinks.Count < pairs.Count)
            {
                var p = new Path { Stroke = RemoteLinkBrush, StrokeThickness = 1.6, StrokeDashArray = new DoubleCollection { 5, 4 }, IsHitTestVisible = false };
                _remoteLinks.Add(p);
                _wireLayer.Children.Add(p);
            }
            for (int i = 0; i < _remoteLinks.Count; i++)
            {
                var path = _remoteLinks[i];
                if (i >= pairs.Count) { path.Visibility = Visibility.Collapsed; continue; }
                var (sv, rv) = pairs[i];
                var a = PortCenter(sv.Node.Outputs[0]) ?? new Point(sv.Node.X + sv.ActualWidth, sv.Node.Y + sv.ActualHeight / 2);
                var b = new Point(rv.Node.X, rv.Node.Y + rv.ActualHeight / 2);
                path.Data = Bezier(a, b);
                path.Visibility = Visibility.Visible;
            }
        }

        private static Geometry Bezier(Point a, Point b)
        {
            var dx = Math.Max(40, Math.Abs(b.X - a.X) * 0.5);
            var fig = new PathFigure { StartPoint = a };
            fig.Segments.Add(new BezierSegment(new Point(a.X + dx, a.Y), new Point(b.X - dx, b.Y), b, true));
            var g = new PathGeometry();
            g.Figures.Add(fig);
            return g;
        }

        // last drawn end points per wire: geometry is only replaced when a port actually moved.
        // (Setting Path.Data unconditionally invalidates layout -> LayoutUpdated -> endless loop = CPU load at idle.)
        private readonly Dictionary<Path, (Point, Point)> _wireEnds = new Dictionary<Path, (Point, Point)>();

        private bool _wiresDirty = true;
        internal void MarkWiresDirty() => _wiresDirty = true;

        /// <summary>Canvas that reports when it was arranged.</summary>
        private sealed class LayerCanvas : Canvas
        {
            public event Action Arranged;
            protected override Size ArrangeOverride(Size arrangeSize)
            {
                var r = base.ArrangeOverride(arrangeSize);
                Arranged?.Invoke();
                return r;
            }
        }

        private void UpdateWires()
        {
            foreach (var kv in _wires)
            {
                var a = PortCenter(kv.Key.Item1);
                var b = PortCenter(kv.Key.Item2);
                if (a == null || b == null) continue;
                var ends = (a.Value, b.Value);
                if (_wireEnds.TryGetValue(kv.Value, out var last) && last == ends) continue;
                _wireEnds[kv.Value] = ends;
                kv.Value.Data = Bezier(a.Value, b.Value);
            }
            UpdateRemoteLinks();
            if (_wireEnds.Count > _wires.Count * 2 + 16)
                foreach (var dead in _wireEnds.Keys.Where(p => !_wires.ContainsValue(p)).ToList()) _wireEnds.Remove(dead);
            UpdateGroups();
        }

        // ------------------------------------------------------------------ groups

        private sealed class GroupVisual
        {
            public Rectangle Frame;
            public Border Title;
            public TextBlock Text;
            public Rect Last = Rect.Empty;
            public string LastName, LastColor;
        }

        private readonly Dictionary<NodeGroup, GroupVisual> _groupViews = new Dictionary<NodeGroup, GroupVisual>();

        private void ClearGroupViews()
        {
            _groupLayer.Children.Clear();
            _groupViews.Clear();
        }

        private static Color ParseColor(string hex, Color fallback)
        {
            try { return (Color)ColorConverter.ConvertFromString(hex); } catch { return fallback; }
        }

        private void UpdateGroups()
        {
            foreach (var dead in _groupViews.Keys.Where(g => !Graph.Groups.Contains(g)).ToList())
            {
                _groupLayer.Children.Remove(_groupViews[dead].Frame);
                _groupLayer.Children.Remove(_groupViews[dead].Title);
                _groupViews.Remove(dead);
            }
            var byId = new Dictionary<Guid, NodeView>();
            foreach (var kv in _views) byId[kv.Key.Id] = kv.Value;
            foreach (var g in Graph.Groups)
            {
                var members = g.Members.Select(id => byId.TryGetValue(id, out var mv) ? mv : null).Where(mv => mv != null).ToList();
                if (!_groupViews.TryGetValue(g, out var gv))
                {
                    gv = new GroupVisual
                    {
                        Frame = new Rectangle { RadiusX = 10, RadiusY = 10, StrokeThickness = 1.5, IsHitTestVisible = false },
                        Text = new TextBlock { FontWeight = FontWeights.SemiBold, FontSize = 12, Foreground = Brushes.White, Margin = new Thickness(8, 2, 8, 2) },
                    };
                    gv.Title = new Border { CornerRadius = new CornerRadius(6, 6, 0, 0), Child = gv.Text, Cursor = Cursors.SizeAll, Tag = g, ToolTip = "Drag to move the group, right-click for options" };
                    var gg = g;
                    gv.Title.MouseLeftButtonDown += (o, e) =>
                    {
                        if (e.ClickCount == 2) { RenameGroup(gg); e.Handled = true; return; }
                        BeginGroupDrag(gg, e);
                    };
                    gv.Title.ContextMenu = new ContextMenu();
                    gv.Title.ContextMenuOpening += (o, e) => FillGroupMenu(gg, gv.Title.ContextMenu);
                    _groupLayer.Children.Add(gv.Frame);
                    _groupLayer.Children.Add(gv.Title);
                    _groupViews[g] = gv;
                }
                if (members.Count == 0) continue;
                double x0 = members.Min(v => v.Node.X), y0 = members.Min(v => v.Node.Y);
                double x1 = members.Max(v => v.Node.X + v.ActualWidth), y1 = members.Max(v => v.Node.Y + v.ActualHeight);
                var r = new Rect(x0 - 14, y0 - 36, x1 - x0 + 28, y1 - y0 + 50);
                if (r != gv.Last)
                {
                    gv.Last = r;
                    Canvas.SetLeft(gv.Frame, r.X); Canvas.SetTop(gv.Frame, r.Y);
                    gv.Frame.Width = r.Width; gv.Frame.Height = r.Height;
                    Canvas.SetLeft(gv.Title, r.X); Canvas.SetTop(gv.Title, r.Y);
                    gv.Title.MaxWidth = r.Width;
                }
                if (gv.LastName != g.Name) { gv.LastName = g.Name; gv.Text.Text = g.Name; }
                if (gv.LastColor != g.Color)
                {
                    gv.LastColor = g.Color;
                    var c = ParseColor(g.Color, Color.FromRgb(0x5B, 0x8D, 0xEF));
                    gv.Frame.Fill = new SolidColorBrush(Color.FromArgb(0x26, c.R, c.G, c.B));
                    gv.Frame.Stroke = new SolidColorBrush(Color.FromArgb(0xB0, c.R, c.G, c.B));
                    gv.Title.Background = new SolidColorBrush(Color.FromArgb(0xD0, c.R, c.G, c.B));
                }
            }
        }

        public static readonly (string Name, string Hex)[] GroupColors =
        {
            ("Blue", "#5B8DEF"), ("Green", "#3FB68B"), ("Orange", "#E5793B"), ("Yellow", "#D9B23A"),
            ("Purple", "#B07CE8"), ("Red", "#D9534F"), ("Teal", "#33B5C9"), ("Gray", "#8C99A6"),
        };

        public enum AlignMode { Left, CenterX, Right, Top, CenterY, Bottom, DistributeV, DistributeH }

        /// <summary>Aligns or evenly distributes the selected nodes (at least 2; distributing needs 3).</summary>
        public void AlignSelection(AlignMode mode)
        {
            var sel = SelectedViews.ToList();
            if (sel.Count < 2) return;
            if ((mode == AlignMode.DistributeV || mode == AlignMode.DistributeH) && sel.Count < 3) return;
            Snapshot();
            double W(NodeView v) => v.ActualWidth;
            double H(NodeView v) => v.ActualHeight;
            switch (mode)
            {
                case AlignMode.Left: { var x = sel.Min(v => v.Node.X); foreach (var v in sel) v.Node.X = x; break; }
                case AlignMode.Right: { var x = sel.Max(v => v.Node.X + W(v)); foreach (var v in sel) v.Node.X = Math.Round(x - W(v)); break; }
                case AlignMode.CenterX: { var x = (sel.Min(v => v.Node.X) + sel.Max(v => v.Node.X + W(v))) / 2; foreach (var v in sel) v.Node.X = Math.Round(x - W(v) / 2); break; }
                case AlignMode.Top: { var y = sel.Min(v => v.Node.Y); foreach (var v in sel) v.Node.Y = y; break; }
                case AlignMode.Bottom: { var y = sel.Max(v => v.Node.Y + H(v)); foreach (var v in sel) v.Node.Y = Math.Round(y - H(v)); break; }
                case AlignMode.CenterY: { var y = (sel.Min(v => v.Node.Y) + sel.Max(v => v.Node.Y + H(v))) / 2; foreach (var v in sel) v.Node.Y = Math.Round(y - H(v) / 2); break; }
                case AlignMode.DistributeV:
                {
                    var o = sel.OrderBy(v => v.Node.Y).ToList();
                    double top = o.First().Node.Y, bottom = o.Max(v => v.Node.Y + H(v));
                    double gap = (bottom - top - o.Sum(H)) / (o.Count - 1);
                    if (gap < 10) gap = 10;   // overlapping nodes: spread them out instead of stacking
                    double y = top;
                    foreach (var v in o) { v.Node.Y = Math.Round(y); y += H(v) + gap; }
                    break;
                }
                case AlignMode.DistributeH:
                {
                    var o = sel.OrderBy(v => v.Node.X).ToList();
                    double left = o.First().Node.X, right = o.Max(v => v.Node.X + W(v));
                    double gap = (right - left - o.Sum(W)) / (o.Count - 1);
                    if (gap < 10) gap = 10;
                    double x = left;
                    foreach (var v in o) { v.Node.X = Math.Round(x); x += W(v) + gap; }
                    break;
                }
            }
            foreach (var v in sel) { Canvas.SetLeft(v, v.Node.X); Canvas.SetTop(v, v.Node.Y); }
            SetDirty(true);
            UpdateWires();
        }

        /// <summary>"Align" submenu for the node context menu and the Edit menu.</summary>
        public MenuItem AlignMenu(Brush foreground = null)
        {
            int n = SelectedViews.Count();
            var m = new MenuItem { Header = "Align", IsEnabled = n >= 2 };
            if (foreground != null) m.Foreground = foreground;
            void A(string h, AlignMode mode, string gesture, bool needs3 = false)
            {
                var mi = Item(h, () => AlignSelection(mode), false, needs3 ? n >= 3 : n >= 2);
                if (gesture != null) mi.InputGestureText = gesture;
                m.Items.Add(mi);
            }
            A("Align left", AlignMode.Left, "Alt+Left");
            A("Align centre (horizontal)", AlignMode.CenterX, "Alt+H");
            A("Align right", AlignMode.Right, "Alt+Right");
            m.Items.Add(new Separator());
            A("Align top", AlignMode.Top, "Alt+Up");
            A("Align middle (vertical)", AlignMode.CenterY, "Alt+V");
            A("Align bottom", AlignMode.Bottom, "Alt+Down");
            m.Items.Add(new Separator());
            A("Distribute vertically (equal gaps)", AlignMode.DistributeV, "Alt+Shift+V", true);
            A("Distribute horizontally (equal gaps)", AlignMode.DistributeH, "Alt+Shift+H", true);
            return m;
        }

        public void GroupSelection()
        {
            var sel = SelectedViews.Select(v => v.Node).ToList();
            if (sel.Count == 0) return;
            var name = InputDialog.Show(Window.GetWindow(this), "Group", "Name of the group:", "Group");
            if (name == null) return;
            Snapshot();
            foreach (var g in Graph.Groups) foreach (var n in sel) g.Members.Remove(n.Id);   // a node belongs to one group
            Graph.Groups.RemoveAll(g => g.Members.Count == 0);
            var grp = new NodeGroup { Name = string.IsNullOrWhiteSpace(name) ? "Group" : name.Trim(), Color = GroupColors[Graph.Groups.Count % GroupColors.Length].Hex };
            foreach (var n in sel) grp.Members.Add(n.Id);
            Graph.Groups.Add(grp);
            SetDirty(true);
            UpdateGroups();
        }

        private void RenameGroup(NodeGroup g)
        {
            var name = InputDialog.Show(Window.GetWindow(this), "Group", "Name of the group:", g.Name);
            if (string.IsNullOrWhiteSpace(name)) return;
            Snapshot(); g.Name = name.Trim(); SetDirty(true); UpdateGroups();
        }

        private void FillGroupMenu(NodeGroup g, ContextMenu m)
        {
            m.Items.Clear();
            m.Items.Add(new MenuItem { Header = g.Name, IsEnabled = false });
            m.Items.Add(new Separator());
            m.Items.Add(Item("Rename…", () => RenameGroup(g)));
            var colors = new MenuItem { Header = "Color" };
            foreach (var c in GroupColors)
            {
                var cc = c;
                var mi = Item(c.Name, () => { Snapshot(); g.Color = cc.Hex; SetDirty(true); UpdateGroups(); }, string.Equals(g.Color, c.Hex, StringComparison.OrdinalIgnoreCase));
                mi.Icon = new Rectangle { Width = 12, Height = 12, Fill = new SolidColorBrush(ParseColor(c.Hex, Colors.Gray)) };
                colors.Items.Add(mi);
            }
            // recently picked colours (max. 5) and the picker
            var recent = UserSettings.Current.RecentColors.Where(h => !GroupColors.Any(c => string.Equals(c.Hex, h, StringComparison.OrdinalIgnoreCase))).ToList();
            if (recent.Count > 0) colors.Items.Add(new Separator());
            foreach (var h in recent)
            {
                var hh = h;
                var mi = Item(h, () => { Snapshot(); g.Color = hh; SetDirty(true); UpdateGroups(); }, string.Equals(g.Color, h, StringComparison.OrdinalIgnoreCase));
                mi.Icon = new Rectangle { Width = 12, Height = 12, Fill = new SolidColorBrush(ParseColor(h, Colors.Gray)) };
                colors.Items.Add(mi);
            }
            colors.Items.Add(new Separator());
            colors.Items.Add(Item("Choose color…", () =>
            {
                var old = g.Color;
                var dlg = new ColorPickerDialog(ParseColor(old, Color.FromRgb(0x5B, 0x8D, 0xEF)), "Group color",
                                                c => { g.Color = ColorPickerDialog.Hex(c); UpdateGroups(); }) { Owner = Window.GetWindow(this) };
                bool ok = dlg.ShowDialog() == true;
                g.Color = old;
                if (ok) { Snapshot(); g.Color = ColorPickerDialog.Hex(dlg.Color); SetDirty(true); }
                UpdateGroups();
            }));
            m.Items.Add(colors);
            m.Items.Add(Item("Select nodes", () => SelectGroup(g)));
            m.Items.Add(Item("Add selected nodes", () =>
            {
                Snapshot();
                foreach (var v in SelectedViews) { foreach (var o in Graph.Groups) o.Members.Remove(v.Node.Id); g.Members.Add(v.Node.Id); }
                Graph.Groups.RemoveAll(x => x.Members.Count == 0);
                SetDirty(true); UpdateGroups();
            }, false, SelectedViews.Any()));
            m.Items.Add(new Separator());
            m.Items.Add(Item("Ungroup", () => { Snapshot(); Graph.Groups.Remove(g); SetDirty(true); UpdateGroups(); }));
        }

        private void SelectGroup(NodeGroup g)
        {
            ClearSelection();
            foreach (var kv in _views) if (g.Members.Contains(kv.Key.Id)) kv.Value.IsSelected = true;
        }

        private void BeginGroupDrag(NodeGroup g, MouseButtonEventArgs e)
        {
            Focus();
            SelectGroup(g);
            _dragPrimary = null; _dragOrigins = null;
            _drag = DragMode.Node;
            _dragStart = _dragLast = WorldPos(e);
            _movedSinceSnapshot = false;
            CaptureMouse();
            e.Handled = true;
        }

        // ------------------------------------------------------------------ mouse interaction

        private Point WorldPos(MouseEventArgs e) => e.GetPosition(_world);

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            if (e.Handled) return;
            if (e.OriginalSource is DependencyObject d && FindParent<ScrollViewer>(d) != null && FindParent<TextBox>(d) != null) return;
            var factor = e.Delta > 0 ? 1.12 : 1 / 1.12;
            var newScale = Math.Max(MinZoom, Math.Min(MaxZoom, _scale.ScaleX * factor));
            var mouse = e.GetPosition(this);
            var world = WorldPos(e);
            _scale.ScaleX = _scale.ScaleY = newScale;
            ApplyZoomToViewsLater();
            _pan.X = mouse.X - world.X * newScale;
            _pan.Y = mouse.Y - world.Y * newScale;
            e.Handled = true;
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            if (_stickyWire && _drag == DragMode.Wire)
            {
                // wire picked from a collapsed node follows the mouse: left click = connect, other button = cancel
                e.Handled = true;
                if (e.ChangedButton != MouseButton.Left) CancelWire();
                return;
            }
            base.OnMouseDown(e);
            Focus();
            if (e.Handled) return;
            if (e.ChangedButton == MouseButton.Right && e.OriginalSource is DependencyObject src &&
                (FindParent<NodeView>(src) != null || src is Path || (src is FrameworkElement fe0 && (fe0.Tag is NodeGroup || (fe0.Parent as FrameworkElement)?.Tag is NodeGroup)))) return;
            if (e.ChangedButton == MouseButton.Middle || e.ChangedButton == MouseButton.Right ||
                (e.ChangedButton == MouseButton.Left && Keyboard.IsKeyDown(Key.Space)))
            {
                _drag = DragMode.Pan;
                _dragStart = _dragLast = e.GetPosition(this);
                CaptureMouse();
                e.Handled = e.ChangedButton != MouseButton.Right; // allow right-click context menus
                return;
            }
            if (e.ChangedButton == MouseButton.Left)
            {
                if (e.ClickCount == 2)
                {
                    ShowQuickAdd(e.GetPosition(this), WorldPos(e));
                    e.Handled = true;
                    return;
                }
                if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) ClearSelection();
                _drag = DragMode.Select;
                _dragStart = WorldPos(e);
                Canvas.SetLeft(_selectionRect, _dragStart.X);
                Canvas.SetTop(_selectionRect, _dragStart.Y);
                _selectionRect.Width = _selectionRect.Height = 0;
                _selectionRect.Visibility = Visibility.Visible;
                CaptureMouse();
                e.Handled = true;
            }
        }

        public void BeginNodeDrag(NodeView v, MouseButtonEventArgs e)
        {
            Focus();
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) v.IsSelected = !v.IsSelected;
            else if (!v.IsSelected)
            {
                if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) ClearSelection();
                v.IsSelected = true;
            }
            _selectedWire = null;
            UpdateWireStyles();
            _drag = DragMode.Node;
            _dragStart = _dragLast = WorldPos(e);
            _movedSinceSnapshot = false;
            _dragPrimary = v; _dragOrigins = null;
            CaptureMouse();
            e.Handled = true;
        }

        public void BeginWireDrag(Port p, MouseButtonEventArgs e)
        {
            Focus();
            // dragging from a connected input without modifiers picks up its wire
            _wireFrom = p;
            _drag = DragMode.Wire;
            _tempWire.Visibility = Visibility.Visible;
            var c = PortCenter(p) ?? WorldPos(e);
            _tempWire.Data = Bezier(c, c);
            CaptureMouse();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            switch (_drag)
            {
                case DragMode.Pan:
                {
                    var p = e.GetPosition(this);
                    _pan.X += p.X - _dragLast.X;
                    _pan.Y += p.Y - _dragLast.Y;
                    _dragLast = p;
                    break;
                }
                case DragMode.Node:
                {
                    var p = WorldPos(e);
                    var dx = p.X - _dragLast.X;
                    var dy = p.Y - _dragLast.Y;
                    if (!_movedSinceSnapshot && (Math.Abs(p.X - _dragStart.X) > 2 || Math.Abs(p.Y - _dragStart.Y) > 2))
                    {
                        Snapshot();
                        _movedSinceSnapshot = true;
                    }
                    if (_movedSinceSnapshot)
                    {
                        if (_dragOrigins == null) BeginDragOrigins();
                        var total = p - _dragStart;
                        var off = Snap(total, Keyboard.IsKeyDown(Key.LeftAlt) || Keyboard.IsKeyDown(Key.RightAlt));
                        foreach (var kv in _dragOrigins)
                        {
                            kv.Key.Node.X = kv.Value.X + off.X;
                            kv.Key.Node.Y = kv.Value.Y + off.Y;
                            Canvas.SetLeft(kv.Key, kv.Key.Node.X);
                            Canvas.SetTop(kv.Key, kv.Key.Node.Y);
                        }
                        _dragLast = p;
                    }
                    break;
                }
                case DragMode.Wire:
                {
                    var c = PortCenter(_wireFrom) ?? _dragStart;
                    var p = WorldPos(e);
                    _tempWire.Data = _wireFrom is OutputPort ? Bezier(c, p) : Bezier(p, c);
                    UpdateWireHover(e.GetPosition(_nodeLayer));
                    break;
                }
                case DragMode.Select:
                {
                    var p = WorldPos(e);
                    Canvas.SetLeft(_selectionRect, Math.Min(p.X, _dragStart.X));
                    Canvas.SetTop(_selectionRect, Math.Min(p.Y, _dragStart.Y));
                    _selectionRect.Width = Math.Abs(p.X - _dragStart.X);
                    _selectionRect.Height = Math.Abs(p.Y - _dragStart.Y);
                    break;
                }
            }
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
            var mode = _drag;
            _drag = DragMode.None;
            if (IsMouseCaptured) ReleaseMouseCapture();
            switch (mode)
            {
                case DragMode.Node:
                    _dragOrigins = null;
                    _guideX.Visibility = _guideY.Visibility = Visibility.Collapsed;
                    if (_movedSinceSnapshot)
                    {
                        foreach (var v in SelectedViews)
                        {
                            v.Node.X = Math.Round(v.Node.X);
                            v.Node.Y = Math.Round(v.Node.Y);
                        }
                        SetDirty(true);
                    }
                    break;
                case DragMode.Wire:
                {
                    _stickyWire = false;
                    _tempWire.Visibility = Visibility.Collapsed;
                    _hoverView?.ClearPortHighlight(); _hoverView = null;
                    var pos = e.GetPosition(_nodeLayer);
                    var target = PortAt(pos);
                    var from = _wireFrom;
                    _wireFrom = null;
                    if (target != null && target != from) FinishWire(from, target);
                    else if (target == null) DropOnCollapsed(from, pos);
                    break;
                }
                case DragMode.Select:
                    _selectionRect.Visibility = Visibility.Collapsed;
                    var r = new Rect(Canvas.GetLeft(_selectionRect), Canvas.GetTop(_selectionRect), _selectionRect.Width, _selectionRect.Height);
                    if (r.Width > 3 || r.Height > 3)
                        foreach (var v in _views.Values)
                        {
                            var vr = new Rect(v.Node.X, v.Node.Y, v.ActualWidth, v.ActualHeight);
                            if (r.IntersectsWith(vr)) v.IsSelected = true;
                        }
                    break;
                case DragMode.Pan:
                    if (e.ChangedButton == MouseButton.Right && (e.GetPosition(this) - _dragStart).Length < 4)
                    {
                        // plain right click on empty canvas: quick add
                        if (!(e.OriginalSource is DependencyObject d && FindParent<NodeView>(d) != null))
                        {
                            ShowQuickAdd(e.GetPosition(this), WorldPos(e));
                            e.Handled = true;
                        }
                    }
                    break;
            }
        }

        private NodeView _hoverView;
        private bool _stickyWire;

        private void CancelWire()
        {
            _drag = DragMode.None;
            _stickyWire = false;
            _wireFrom = null;
            _tempWire.Visibility = Visibility.Collapsed;
            _hoverView?.ClearPortHighlight(); _hoverView = null;
            if (IsMouseCaptured) ReleaseMouseCapture();
        }

        /// <summary>Merged dot (collapsed node) under the point, or the collapsed node itself.</summary>
        private (MergedPorts merged, NodeView view, Ellipse dot) CollapsedAt(Point p)
        {
            MergedPorts m = null; Ellipse dot = null;
            VisualTreeHelper.HitTest(_nodeLayer, null, r =>
            {
                if (r.VisualHit is Ellipse el && el.Tag is MergedPorts mp) { m = mp; dot = el; return HitTestResultBehavior.Stop; }
                return HitTestResultBehavior.Continue;
            }, new PointHitTestParameters(p));
            NodeView v = null;
            if (_nodeLayer.InputHitTest(p) is DependencyObject d) v = FindParent<NodeView>(d);
            if (m != null && _views.TryGetValue(m.Node, out var mv)) v = mv;
            return (m, v, dot);
        }

        private static Compatibility Compat(Port from, Port to) =>
            from is OutputPort ? PortCompatibility.Check(from.DataType, to.DataType) : PortCompatibility.Check(to.DataType, from.DataType);

        /// <summary>Wire dropped on a collapsed node: connects directly if only one port fits, otherwise asks which port.</summary>
        private void DropOnCollapsed(Port from, Point p)
        {
            if (from == null) return;
            var (_, v, _) = CollapsedAt(p);
            if (v == null || !v.IsCollapsed || v.Node == from.Owner) return;
            var cands = (from is OutputPort ? v.Node.Inputs.Cast<Port>() : v.Node.Outputs.Cast<Port>()).ToList();
            if (cands.Count == 0) return;
            if (cands.Count == 1) { FinishWire(from, cands[0]); return; }
            var m = new ContextMenu();
            m.Items.Add(new MenuItem { Header = from is OutputPort ? "Connect to input:" : "Connect from output:", IsEnabled = false });
            foreach (var c in cands.OrderBy(c => (int)Compat(from, c)))
            {
                var cc = c;
                var comp = Compat(from, c);
                var mi = new MenuItem
                {
                    Header = $"{c.Name}  ({NodeHelp.TypeName(c.DataType)})" + (c is InputPort ip && ip.IsConnected ? "  – connected" : ""),
                    Icon = new Ellipse { Width = 9, Height = 9, Fill = new SolidColorBrush(comp == Compatibility.Yes ? Color.FromRgb(0x5C, 0xD6, 0x7A) : comp == Compatibility.Maybe ? Color.FromRgb(0xF2, 0xC1, 0x4E) : Color.FromRgb(0xE0, 0x55, 0x55)) },
                };
                mi.Click += (s, e) => FinishWire(from, cc);
                m.Items.Add(mi);
            }
            m.PlacementTarget = this;
            m.IsOpen = true;
        }

        /// <summary>Click on a merged dot of a collapsed node: choose the port, then the wire follows the mouse until the next click.</summary>
        public void PickPortToDrag(FrameworkElement dot, List<Port> ports)
        {
            var m = new ContextMenu { PlacementTarget = dot };
            m.Items.Add(new MenuItem { Header = ports[0] is InputPort ? "Drag from input:" : "Drag from output:", IsEnabled = false });
            foreach (var p in ports)
            {
                var pp = p;
                var mi = new MenuItem { Header = $"{p.Name}  ({NodeHelp.TypeName(p.DataType)})" };
                mi.Click += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    Focus();
                    _wireFrom = pp;
                    _drag = DragMode.Wire;
                    _stickyWire = true;
                    _tempWire.Visibility = Visibility.Visible;
                    var c = PortCenter(pp) ?? new Point();
                    _tempWire.Data = Bezier(c, Mouse.GetPosition(_world));
                    CaptureMouse();
                }), System.Windows.Threading.DispatcherPriority.Input);
                m.Items.Add(mi);
            }
            m.IsOpen = true;
        }

        /// <summary>Highlights the ports of the node under the mouse while a wire is dragged.</summary>
        private void UpdateWireHover(Point p)
        {
            NodeView v = null;
            if (_nodeLayer.InputHitTest(p) is DependencyObject d) v = FindParent<NodeView>(d);
            if (v != null && _wireFrom != null && v.Node == _wireFrom.Owner) v = null;
            if (v != _hoverView) { _hoverView?.ClearPortHighlight(); _hoverView = v; }
            if (v == null || _wireFrom == null) { _tempWire.Stroke = Theme.WireSelected; return; }
            var under = PortAt(p);
            if (under != null && under.Owner != v.Node) under = null;
            var (merged, _, dot) = CollapsedAt(p);
            if (merged != null && merged.Node != v.Node) dot = null;
            if (under == null && merged != null && dot != null)
                under = merged.Ports.Where(x => (x is InputPort) == (_wireFrom is OutputPort)).OrderBy(x => (int)Compat(_wireFrom, x)).FirstOrDefault();
            v.HighlightPorts(_wireFrom, under, dot);
            // the dragged wire shows the result for the port under the mouse
            Brush stroke = Theme.WireSelected;
            if (under != null && (under is InputPort) == (_wireFrom is OutputPort))
            {
                var c = _wireFrom is OutputPort ? PortCompatibility.Check(_wireFrom.DataType, under.DataType) : PortCompatibility.Check(under.DataType, _wireFrom.DataType);
                stroke = new SolidColorBrush(c == Compatibility.Yes ? Color.FromRgb(0x5C, 0xD6, 0x7A) : c == Compatibility.Maybe ? Color.FromRgb(0xF2, 0xC1, 0x4E) : Color.FromRgb(0xE0, 0x55, 0x55));
            }
            _tempWire.Stroke = stroke;
        }

        private Port PortAt(Point p)
        {
            Port found = null;
            VisualTreeHelper.HitTest(_nodeLayer, null, r =>
            {
                if (r.VisualHit is FrameworkElement fe)
                {
                    if (fe.Tag is Port port) { found = port; return HitTestResultBehavior.Stop; }
                    var row = FindParent<StackPanel>(fe);
                    foreach (var child in row?.Children.OfType<FrameworkElement>() ?? Enumerable.Empty<FrameworkElement>())
                        if (child is Ellipse el && el.Tag is Port pp) { found = pp; return HitTestResultBehavior.Stop; }
                }
                return HitTestResultBehavior.Continue;
            }, new PointHitTestParameters(p));
            return found;
        }

        private void FinishWire(Port a, Port b)
        {
            OutputPort o; InputPort i;
            if (a is OutputPort ao && b is InputPort bi) { o = ao; i = bi; }
            else if (a is InputPort ai && b is OutputPort bo) { o = bo; i = ai; }
            else return;

            Snapshot();
            var mods = Keyboard.Modifiers;
            bool wasConnected = i.IsConnected;
            bool ok;
            if (mods.HasFlag(ModifierKeys.Control)) ok = Graph.Disconnect(o, i);
            else if (mods.HasFlag(ModifierKeys.Shift)) ok = Graph.Connect(o, i);
            else ok = Graph.ConnectExclusive(o, i);
            if (!ok && !mods.HasFlag(ModifierKeys.Control) && i.Owner != o.Owner && Graph.IsDownstream(i.Owner, o.Owner))
                MessageBox.Show(Window.GetWindow(this), "This connection would create a cycle.", "Parametrus", MessageBoxButton.OK, MessageBoxImage.Information);
            if (ok && i.Owner is RemoteSenderNode rs)
            {
                RenameSender(rs);
                if (!wasConnected && !mods.HasFlag(ModifierKeys.Control) && !rs.Collapsed && _views.TryGetValue(rs, out var rsv)) { rs.Collapsed = true; rsv.ApplyCollapsed(); }
            }
            SyncWires();
            SetDirty(true);
            RequestSolve();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.OriginalSource is TextBox) return;
            if (e.Key == Key.Escape && _drag == DragMode.Wire) { CancelWire(); e.Handled = true; return; }
            if (e.Key == Key.Delete || e.Key == Key.Back) { DeleteSelection(); e.Handled = true; return; }
            if (e.Key == Key.E && Keyboard.Modifiers == ModifierKeys.Control) { ToggleEnabledSelection(); e.Handled = true; return; }
            if (e.Key == Key.H && Keyboard.Modifiers == ModifierKeys.Control) { TogglePreviewSelection(); e.Handled = true; return; }
            if (e.Key == Key.F2 && SelectedViews.Count() == 1) { RenameNode(SelectedViews.First()); e.Handled = true; return; }
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
            {
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
                AlignMode? mode = null;
                switch (key)
                {
                    case Key.Left: mode = AlignMode.Left; break;
                    case Key.Right: mode = AlignMode.Right; break;
                    case Key.Up: mode = AlignMode.Top; break;
                    case Key.Down: mode = AlignMode.Bottom; break;
                    case Key.H: mode = shift ? AlignMode.DistributeH : AlignMode.CenterX; break;
                    case Key.V: mode = shift ? AlignMode.DistributeV : AlignMode.CenterY; break;
                }
                if (mode.HasValue && SelectedViews.Count() >= 2) { AlignSelection(mode.Value); e.Handled = true; }
            }
        }

        private static T FindParent<T>(DependencyObject d) where T : DependencyObject
        {
            while (d != null)
            {
                if (d is T t) return t;
                d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return null;
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(typeof(NodeInfo)) is NodeInfo info)
            {
                AddNode(info, e.GetPosition(_world));
                Focus();
            }
        }

        public Point ViewCenterWorld()
        {
            var c = new Point(ActualWidth / 2, ActualHeight / 2);
            return TranslatePoint(c, _world);
        }

        public void ZoomToFit()
        {
            if (_views.Count == 0) return;
            double minX = _views.Values.Min(v => v.Node.X), minY = _views.Values.Min(v => v.Node.Y);
            double maxX = _views.Values.Max(v => v.Node.X + v.ActualWidth), maxY = _views.Values.Max(v => v.Node.Y + v.ActualHeight);
            var w = Math.Max(1, maxX - minX + 80); var h = Math.Max(1, maxY - minY + 80);
            var s = Math.Max(MinZoom, Math.Min(1.5, Math.Min(ActualWidth / w, ActualHeight / h)));
            _scale.ScaleX = _scale.ScaleY = s;
            ApplyZoomToViews();
            _pan.X = -minX * s + 40 * s + (ActualWidth - w * s) / 2;
            _pan.Y = -minY * s + 40 * s + (ActualHeight - h * s) / 2;
        }

        // ------------------------------------------------------------------ quick add

        private Popup _quick;

        public void ShowQuickAdd(Point screen, Point world)
        {
            _quick?.SetValue(Popup.IsOpenProperty, false);
            var box = new TextBox { Width = 280, FontSize = 13 };
            var list = new ListBox { Height = 260, Width = 280 };
            var stack = new StackPanel { Background = Theme.ChromeBackground };
            stack.Children.Add(box);
            stack.Children.Add(list);
            var popup = new Popup
            {
                Child = new Border { BorderBrush = Theme.NodeSelected, BorderThickness = new Thickness(1), Child = stack },
                PlacementTarget = this,
                Placement = PlacementMode.Relative,
                HorizontalOffset = screen.X,
                VerticalOffset = screen.Y,
                StaysOpen = false,
                AllowsTransparency = false,
            };
            _quick = popup;

            void Fill()
            {
                list.Items.Clear();
                foreach (var i in NodeRegistry.Search(box.Text).Take(60))
                {
                    var li = new ListBoxItem { Content = $"{Theme.Glyph(i.Category)}  {i.Name}   ·  {i.Category}/{i.Subcategory}", Tag = i, ToolTip = new ToolTip() };
                    var ii = i;
                    li.ToolTipOpening += (o, e) => { Node sample = null; try { sample = NodeRegistry.Create(ii.Id); } catch { } ((ToolTip)li.ToolTip).Content = NodeHelp.Build(ii, sample, false); };
                    list.Items.Add(li);
                }
                if (list.Items.Count > 0) list.SelectedIndex = 0;
            }

            void Commit()
            {
                if (list.SelectedItem is ListBoxItem li && li.Tag is NodeInfo info)
                {
                    popup.IsOpen = false;
                    AddNode(info, world);
                    Focus();
                }
            }

            box.TextChanged += (s, e) => Fill();
            box.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Down && list.SelectedIndex < list.Items.Count - 1) { list.SelectedIndex++; list.ScrollIntoView(list.SelectedItem); e.Handled = true; }
                else if (e.Key == Key.Up && list.SelectedIndex > 0) { list.SelectedIndex--; list.ScrollIntoView(list.SelectedItem); e.Handled = true; }
                else if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
                else if (e.Key == Key.Escape) { popup.IsOpen = false; e.Handled = true; }
            };
            list.MouseDoubleClick += (s, e) => Commit();
            Fill();
            popup.IsOpen = true;
            popup.Opened += (s, e) => box.Focus();
            box.Dispatcher.BeginInvoke(new Action(() => Keyboard.Focus(box)), DispatcherPriority.Input);
        }

        // ------------------------------------------------------------------ context menus

        private static MenuItem Item(string header, Action a, bool isChecked = false, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, IsCheckable = isChecked, IsChecked = isChecked, IsEnabled = enabled };
            mi.Click += (s, e) => a();
            return mi;
        }

        /// <summary>Enables/disables several nodes in one undo step.</summary>
        public void SetEnabled(IEnumerable<NodeView> views, bool enabled)
        {
            var list = views.ToList();
            if (list.Count == 0) return;
            Snapshot();
            foreach (var x in list) { x.Node.Enabled = enabled; x.Node.Expire(); x.Refresh(); }
            SetDirty(true);
            RequestSolve();
        }

        /// <summary>
        /// Sets the stored "Run" value of all Tekla nodes of this graph (Delete Objects excluded). Wired Run inputs are left alone.
        /// Returns (changed, skipped because wired).
        /// </summary>
        public (int changed, int wired) SetTeklaRun(bool run)
        {
            var nodes = Graph.Nodes.Where(n => Parametrus.Core.Hosting.Host.Current.IncludeInRunAll(n))
                .Select(n => (n, ip: n.Inputs.FirstOrDefault(i => i.Name == "Run"))).Where(x => x.ip != null).ToList();
            int changed = 0, wired = 0;
            if (nodes.Count == 0) return (0, 0);
            Snapshot();
            foreach (var (n, ip) in nodes)
            {
                if (ip.Sources.Count > 0) { wired++; continue; }
                ip.PersistentData = DataTree.FromItem(run);
                n.Expire();
                changed++;
            }
            if (changed > 0) { RefreshViews(); SetDirty(true); RequestSolve(); }
            return (changed, wired);
        }

        /// <summary>Colour picker for the header of the nodes (text colour follows automatically).</summary>
        public void PickNodeColor(IList<NodeView> views)
        {
            if (views.Count == 0) return;
            var start = Theme.TryColor(views[0].Node.Color, out var c) ? c : Theme.Accent(views[0].Node.Info?.Category);
            var dlg = new ColorPickerDialog(start, "Node color") { Owner = Window.GetWindow(this) };
            if (dlg.ShowDialog() == true) SetNodeColor(views, ColorPickerDialog.Hex(dlg.Color));
        }

        public void SetNodeColor(IEnumerable<NodeView> views, string hex)
        {
            var list = views.ToList();
            if (list.Count == 0) return;
            Snapshot();
            foreach (var x in list) { x.Node.Color = hex; x.Refresh(); }
            SetDirty(true);
        }

        /// <summary>Shows/hides the geometry of several nodes in the 3D preview.</summary>
        public void SetPreview(IEnumerable<NodeView> views, bool preview)
        {
            var list = views.ToList();
            if (list.Count == 0) return;
            Snapshot();
            foreach (var x in list) { x.Node.Preview = preview; x.Refresh(); }
            SetDirty(true);
            PreviewChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Toggles the selection; the new state follows the first selected node.</summary>
        public void ToggleEnabledSelection()
        {
            var sel = SelectedViews.ToList();
            if (sel.Count > 0) SetEnabled(sel, !sel[0].Node.Enabled);
        }

        public void TogglePreviewSelection()
        {
            var sel = SelectedViews.ToList();
            if (sel.Count > 0) SetPreview(sel, !sel[0].Node.Preview);
        }

        public void RenameNode(NodeView v)
        {
            var name = InputDialog.Show(Window.GetWindow(this), "Rename", "Label (empty = default name):", v.Node.Label ?? v.Node.DisplayName);
            if (name == null) return;
            Snapshot();
            v.Node.Label = string.IsNullOrWhiteSpace(name) || name == v.Node.Info.Name ? null : name;
            foreach (var o in v.Node.Outputs)
                foreach (var t in o.Targets.ToList())
                    if (t.Owner is RemoteSenderNode rs) RenameSender(rs);
            v.Refresh();
            SetDirty(true);
        }

        public void FillNodeMenu(NodeView v, ContextMenu m)
        {
            var n = v.Node;
            m.Items.Clear();
            m.Items.Add(new MenuItem { Header = $"{n.Info.Name}  ({n.Info.Id})", IsEnabled = false });
            m.Items.Add(new Separator());
            { var rn = Item("Rename…", () => RenameNode(v)); rn.InputGestureText = "F2"; m.Items.Add(rn); }
            var targets = v.IsSelected ? SelectedViews.ToList() : new List<NodeView> { v };
            var many = targets.Count > 1 ? $" ({targets.Count} nodes)" : "";
            { var en = Item("Enabled" + many, () => SetEnabled(targets, !n.Enabled), n.Enabled); en.InputGestureText = "Ctrl+E"; m.Items.Add(en); }
            { var pv = Item("Preview" + many, () => SetPreview(targets, !n.Preview), n.Preview); pv.InputGestureText = "Ctrl+H"; m.Items.Add(pv); }
            m.Items.Add(Item("Color…" + many, () => PickNodeColor(targets)));
            if (targets.Any(t => !string.IsNullOrEmpty(t.Node.Color))) m.Items.Add(Item("Reset color" + many, () => SetNodeColor(targets, null)));

            var lacing = new MenuItem { Header = "Matching" };
            foreach (Lacing l in Enum.GetValues(typeof(Lacing)))
            {
                var ll = l;
                var label = l == Lacing.RepeatLast ? "Repeat last item (default)" : l == Lacing.Truncate ? "Stop at shortest input" : "All combinations";
                lacing.Items.Add(Item(label, () => { Snapshot(); n.Lacing = ll; SetDirty(true); RequestSolve(); }, n.Lacing == l));
            }
            m.Items.Add(lacing);

            if (n is IVariableInputs vi)
            {
                m.Items.Add(Item("Add input", () => { Snapshot(); n.AddVariableInput(); v.RebuildPorts(); SyncWires(); SetDirty(true); RequestSolve(); }, false, n.Inputs.Count < vi.MaxInputs));
                m.Items.Add(Item("Remove last input", () => { Snapshot(); n.RemoveVariableInput(n.Inputs.Count - 1); v.RebuildPorts(); SyncWires(); SetDirty(true); RequestSolve(); }, false, n.Inputs.Count > vi.MinInputs));
            }

            switch (n)
            {
                case SliderNode s:
                    m.Items.Add(Item("Slider settings…", () =>
                    {
                        var txt = InputDialog.Show(Window.GetWindow(this), "Slider", "Min; Max; Decimals; Value",
                            string.Format(CultureInfo.InvariantCulture, "{0}; {1}; {2}; {3}", s.Min, s.Max, s.Decimals, s.Value));
                        if (txt == null) return;
                        var p = txt.Split(';').Select(x => x.Trim()).ToArray();
                        try
                        {
                            Snapshot();
                            s.Min = double.Parse(p[0], CultureInfo.InvariantCulture);
                            s.Max = double.Parse(p[1], CultureInfo.InvariantCulture);
                            if (p.Length > 2) s.Decimals = int.Parse(p[2], CultureInfo.InvariantCulture);
                            s.Value = p.Length > 3 ? double.Parse(p[3], CultureInfo.InvariantCulture) : s.Value;
                            s.Expire();
                            SetDirty(true);
                            RequestSolve();
                        }
                        catch (Exception ex) { MessageBox.Show(ex.Message, "Parametrus"); }
                    }));
                    break;
                case ValuePickerNode vp when !vp.FixedItems:
                    m.Items.Add(Item("Edit items…", () =>
                    {
                        var txt = InputDialog.Show(Window.GetWindow(this), "Value Picker", "One item per line: Name=Value", vp.ItemsText, true);
                        if (txt == null) return;
                        Snapshot();
                        vp.ItemsText = txt;
                        SetDirty(true);
                        RequestSolve();
                    }));
                    break;
                case PanelNode pn:
                    m.Items.Add(Item("Whole text as one item", () => { Snapshot(); pn.Multiline = !pn.Multiline; pn.Expire(); SetDirty(true); RequestSolve(); }, pn.Multiline));
                    break;
            }

            if (n is INodeCommands nc)
            {
                var cmds = nc.GetCommands().ToList();
                if (cmds.Count > 0)
                {
                    m.Items.Add(new Separator());
                    foreach (var c in cmds)
                    {
                        var cc = c;
                        m.Items.Add(Item(c.Name, () =>
                        {
                            try { cc.Execute(); SetDirty(true); RefreshViews(); }
                            catch (Exception ex) { MessageBox.Show(Window.GetWindow(this), ex.Message, "Parametrus", MessageBoxButton.OK, MessageBoxImage.Warning); }
                        }));
                    }
                }
            }

            m.Items.Add(new Separator());
            if (n is Parametrus.Scripting.ScriptNode sn)
            {
                m.Items.Add(Item("Edit code…", () => ScriptEditing.Edit(this, sn)));
                if (sn.Blocked) m.Items.Add(Item("Allow this script to run", () => { sn.Blocked = false; sn.Expire(); RequestSolve(); }));
            }
            if (n is Parametrus.Nodes.Standard.StairTowerLayoutNode)
                m.Items.Add(Item("Open as editable C# script…", () => ScriptEditing.StairTowerToScript(this, n)));
            if (n is ComponentNode cn)
            {
                m.Items.Add(Item("Edit custom node…", () => ComponentEditing.Edit(this, cn)));
                m.Items.Add(Item("Unpack (replace by its content)", () => ComponentEditing.Unpack(this, cn)));
            }
            if (!(n is RemoteNodeBase) && n.Outputs.Count > 0)
            {
                if (n.Outputs.Count == 1) m.Items.Add(Item("Make remote connection", () => MakeRemoteConnection(n.Outputs[0])));
                else
                {
                    var rc = new MenuItem { Header = "Make remote connection" };
                    foreach (var o in n.Outputs) { var oo = o; rc.Items.Add(Item(o.Name, () => MakeRemoteConnection(oo))); }
                    m.Items.Add(rc);
                }
            }
            var size = new MenuItem { Header = "Size (double click)" };
            foreach (var (lvl, name) in new[] { (0, "Full"), (1, "Compact – symbol and name"), (2, "Symbol only") })
            {
                var l = lvl;
                size.Items.Add(Item(name, () =>
                {
                    Snapshot();
                    var targets = v.IsSelected ? SelectedViews.ToList() : new List<NodeView> { v };
                    foreach (var t in targets) { t.Node.Collapse = l; t.ApplyCollapsed(); }
                    SetDirty(true);
                }, v.CollapseLevel == l));
            }
            m.Items.Add(size);
            if (SelectedViews.Count() > 1 && v.IsSelected) m.Items.Add(AlignMenu());
            m.Items.Add(Item("Group selection…", () => { if (!v.IsSelected) { ClearSelection(); v.IsSelected = true; } GroupSelection(); }));
            var grpOf = Graph.GroupOf(n);
            if (grpOf != null) m.Items.Add(Item($"Remove from group '{grpOf.Name}'", () => { Snapshot(); grpOf.Members.Remove(n.Id); Graph.Groups.RemoveAll(x => x.Members.Count == 0); SetDirty(true); UpdateGroups(); }));
            if (n is ComponentNode cn2) m.Items.Add(Item("Export custom node…", () => ComponentEditing.Export(Window.GetWindow(this), ComponentLibrary.Find(cn2.Definition.Id) ?? cn2.Definition)));
            m.Items.Add(Item(SelectedViews.Count() > 1 || !v.IsSelected ? "Create custom node from selection…" : "Create custom node from this node…", () =>
            {
                if (!v.IsSelected) { ClearSelection(); v.IsSelected = true; }
                ComponentEditing.CreateFromSelection(this);
            }));
            m.Items.Add(new Separator());
            m.Items.Add(Item("Recompute this node", () => { n.Expire(); SolveNow(); }));
            m.Items.Add(Item("Delete", () => { if (!v.IsSelected) { ClearSelection(); v.IsSelected = true; } DeleteSelection(); }));
        }

        /// <summary>Auto name of a sender; receivers that used the old auto name follow.</summary>
        private void RenameSender(RemoteSenderNode rs)
        {
            var old = rs.Key;
            if (!rs.ApplyAutoKey()) return;
            foreach (var r in Graph.Nodes.OfType<RemoteReceiverNode>().Where(r => RemoteNodeBase.Same(r.Key, old) && r.AutoKey)) r.Key = rs.Key;
            RefreshViews();
        }

        /// <summary>Replaces the wires of an output by a Remote Sender next to it and one Remote Receiver in front of each target node.</summary>
        public void MakeRemoteConnection(OutputPort o)
        {
            if (o == null || o.Owner is RemoteSenderNode || o.Owner is RemoteReceiverNode) return;
            Snapshot();
            var src = o.Owner;
            var srcView = _views.TryGetValue(src, out var sv) ? sv : null;
            double sx = src.X + (srcView?.ActualWidth ?? 200) + 50, sy = src.Y + o.Index * 26;

            var sender = Graph.Nodes.OfType<RemoteSenderNode>().FirstOrDefault(n => n.Inputs[0].Sources.Contains(o));
            if (sender == null)
            {
                sender = Graph.Add(new RemoteSenderNode { Collapsed = true }, Math.Round(sx), Math.Round(sy));
                Graph.Connect(o, sender.Inputs[0]);
                sender.ApplyAutoKey();
            }
            var created = new List<Node> { sender };
            foreach (var grp in o.Targets.Where(t => t.Owner != sender).ToList().GroupBy(t => t.Owner))
            {
                var tgt = grp.Key;
                var first = grp.Min(t => t.Index);
                var rec = Graph.Add(new RemoteReceiverNode(), Math.Round(tgt.X - 230), Math.Round(tgt.Y + first * 22));
                rec.Key = sender.Key;
                foreach (var t in grp) { Graph.Disconnect(o, t); Graph.Connect(rec.Outputs[0], t); }
                created.Add(rec);
            }
            if (created.Count == 1)   // nothing connected yet: offer one receiver further right
            {
                var rec = Graph.Add(new RemoteReceiverNode(), Math.Round(sx + 260), Math.Round(sy));
                rec.Key = sender.Key;
                created.Add(rec);
            }
            foreach (var n in created) AddView(n);
            ClearSelection();
            foreach (var n in created) _views[n].IsSelected = true;
            SyncWires();
            SetDirty(true);
            RequestSolve();
        }

        public void FillPortMenu(Port p, ContextMenu m)
        {
            m.Items.Clear();
            m.Items.Add(new MenuItem { Header = $"{p.Name}  ({p.DataType.Name}, {p.Access})", IsEnabled = false });
            m.Items.Add(new Separator());
            if (p is OutputPort outp && !(outp.Owner is RemoteNodeBase))
            {
                m.Items.Add(Item("Make remote connection", () => MakeRemoteConnection(outp)));
                m.Items.Add(new Separator());
            }
            if (p is InputPort ip)
            {
                foreach (var mod in new[] { PortModifier.Collapse, PortModifier.Separate, PortModifier.Compact, PortModifier.Reverse })
                {
                    var mm = mod;
                    m.Items.Add(Item(mod.ToString(), () =>
                    {
                        Snapshot();
                        var cur = ip.Modifier;
                        var next = cur.HasFlag(mm) ? cur & ~mm : cur | mm;
                        if (mm == PortModifier.Collapse && next.HasFlag(PortModifier.Collapse)) next &= ~PortModifier.Separate;
                        if (mm == PortModifier.Separate && next.HasFlag(PortModifier.Separate)) next &= ~PortModifier.Collapse;
                        ip.SetModifier(next);
                        SetDirty(true);
                        RequestSolve();
                    }, ip.Modifier.HasFlag(mod)));
                }
                m.Items.Add(new Separator());
                m.Items.Add(Item("Set value(s)…", () => EditPersistent(ip)));
                m.Items.Add(Item("Reset to default", () =>
                {
                    Snapshot();
                    ip.PersistentData = ip.DefaultValue != null ? DataTree.FromItem(ip.DefaultValue) : new DataTree();
                    ip.Owner.Expire();
                    SetDirty(true);
                    RequestSolve();
                }));
                m.Items.Add(Item("Disconnect all", () => { Snapshot(); Graph.DisconnectAll(ip); SyncWires(); SetDirty(true); RequestSolve(); }, false, ip.IsConnected));
            }
            else if (p is OutputPort op)
            {
                m.Items.Add(Item("Copy data as text", () => { try { Clipboard.SetText(op.Data.ToDisplayString(10000, 10000)); } catch { } }));
                m.Items.Add(Item("Disconnect all", () => { Snapshot(); Graph.DisconnectAll(op); SyncWires(); SetDirty(true); RequestSolve(); }, false, op.Targets.Count > 0));
            }
        }

        private void EditPersistent(InputPort ip)
        {
            var current = string.Join(Environment.NewLine, ip.PersistentData.AllData().Select(o => o == null ? "" : Core.Data.DisplayFormatter.Format(o)));
            var txt = InputDialog.Show(Window.GetWindow(this), $"Values for '{ip.Name}'",
                $"One value per line ({ip.DataType.Name}). Points as x,y,z. Use '.' as decimal separator.", current, true);
            if (txt == null) return;
            SetPersistentFromText(ip, txt);
        }

        /// <summary>Stores the values typed for an input (one per line) – used by the dialog and the inline boxes of the Params nodes.</summary>
        public void SetPersistentFromText(InputPort ip, string txt)
        {
            Snapshot();
            var values = new List<object>();
            foreach (var raw in (txt ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;
                values.Add(ParseLiteral(line, ip.DataType));
            }
            ip.PersistentData = values.Count == 0 ? new DataTree() : DataTree.FromList(values);
            ip.Owner.Expire();
            SetDirty(true);
            RequestSolve();
        }

        public static string PersistentText(InputPort ip) =>
            string.Join(Environment.NewLine, ip.PersistentData.AllData().Select(o => o == null ? "" : Core.Data.DisplayFormatter.Format(o)));

        private static object ParseLiteral(string s, Type target)
        {
            if (target != typeof(object) && target != typeof(string) && ValueConverter.TryConvert(s, target, out var conv) && conv != null && IsStorable(conv))
                return conv;
            if (target == typeof(string)) return s;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
            if (bool.TryParse(s, out var b)) return b;
            if (Point3.TryParse(s, out var p) && s.IndexOfAny(new[] { ',', ';' }) > 0) return p;
            return s;
        }

        private static bool IsStorable(object o) =>
            o is double || o is int || o is bool || o is string || o is Point3 || o is Vector3 || o is Interval || o is Plane3 || o is Line3 || o is DataPath || o.GetType().IsEnum;
    }
}
