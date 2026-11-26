using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Nodus.Core.Data;
using Nodus.Core.Graph;
using Nodus.Core.Nodes;
using Nodus.Core.Serialization;
using Nodus.Scripting;

namespace Nodus.Editor.Avalonia
{
    /// <summary>
    /// Node graph canvas, drawn in one pass (no control per node): pan (middle/right drag), zoom (wheel), select (click,
    /// rubber band), move, connect (drag from port to port), widgets of input nodes (slider, toggle, button, text box, picker).
    /// </summary>
    public sealed class GraphCanvas : Control
    {
        private const double HeaderH = 22, RowH = 18, PortR = 4.5, MinW = 130, WidgetH = 22;

        public NodeGraph Graph { get; private set; } = new NodeGraph();
        public HashSet<Node> Selection { get; } = new HashSet<Node>();
        public bool AutoSolve { get; set; } = true;
        /// <summary>When true nothing is solved (component editor without live preview).</summary>
        public bool SolveDisabled { get; set; }
        public SolveReport LastReport { get; private set; }

        public event EventHandler SelectionChanged;
        public event EventHandler Solved;
        public event EventHandler DirtyChanged;
        /// <summary>Request to show the add-node search at a world position.</summary>
        public event Action<Point> AddNodeRequested;
        /// <summary>Request to edit something with a text dialog: (title, current text, apply).</summary>
        public event Action<string, string, Action<string>> EditTextRequested;

        private Matrix _view = Matrix.Identity;
        private readonly DispatcherTimer _solveTimer;
        private bool _dirty;

        // interaction
        private enum Drag { None, Pan, Move, Wire, Box, Slider }
        private Drag _drag;
        private Point _dragStartScreen, _lastScreen, _boxStart;
        private Port _wireFrom;
        private Point _wireEnd;
        private SliderNode _sliderNode;
        private Dictionary<Node, Point> _moveStart;

        public GraphCanvas()
        {
            Focusable = true;
            ClipToBounds = true;
            _solveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            _solveTimer.Tick += (s, e) => { _solveTimer.Stop(); SolveNow(); };
            Attach(Graph);
            // nodes dragged from the ribbon
            DragDrop.SetAllowDrop(this, true);
            AddHandler(DragDrop.DragOverEvent, (s, e) =>
            {
                e.DragEffects = e.Data.Contains(NodeRibbon.DragFormat) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            });
            AddHandler(DragDrop.DropEvent, (s, e) =>
            {
                if (!(e.Data.Get(NodeRibbon.DragFormat) is string id)) return;
                var info = NodeRegistry.All.FirstOrDefault(i => i.Id == id);
                if (info == null) return;
                AddNode(info, ToWorld(e.GetPosition(this)));
                Focus();
                e.Handled = true;
            });
        }

        public bool IsDirty
        {
            get => _dirty;
            set { if (_dirty != value) { _dirty = value; DirtyChanged?.Invoke(this, EventArgs.Empty); } }
        }

        private void Attach(NodeGraph g)
        {
            g.SolveRequested += (s, e) => RequestSolve();
        }

        public void LoadGraph(NodeGraph g) => LoadGraph(g, true);

        private void LoadGraph(NodeGraph g, bool resetView)
        {
            var selected = new HashSet<Guid>(Selection.Select(n => n.Id));
            Graph = g ?? new NodeGraph();
            Attach(Graph);
            Selection.Clear();
            if (resetView)
            {
                _undo.Clear(); _redo.Clear();
                IsDirty = false;
                if (Bounds.Width > 0) ZoomToFit(); else LayoutUpdated += FitOnce;
            }
            else foreach (var n in Graph.Nodes.Where(n => selected.Contains(n.Id))) Selection.Add(n);
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            UndoChanged?.Invoke(this, EventArgs.Empty);
            RequestSolve();
            InvalidateVisual();
        }

        // ------------------------------------------------------------------ undo (snapshots of the serialized graph)

        private readonly Stack<string> _undo = new Stack<string>();
        private readonly Stack<string> _redo = new Stack<string>();
        private bool _movedSinceSnapshot;
        public event EventHandler UndoChanged;
        public bool CanUndo => _undo.Count > 0;
        public bool CanRedo => _redo.Count > 0;

        /// <summary>Remembers the current graph; call before every change.</summary>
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
            UndoChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Undo() => Restore(_undo, _redo);
        public void Redo() => Restore(_redo, _undo);

        private void Restore(Stack<string> from, Stack<string> to)
        {
            if (from.Count == 0) return;
            to.Push(GraphSerializer.Serialize(Graph));
            var before = new HashSet<Guid>(Graph.Nodes.Select(n => n.Id));
            var res = GraphSerializer.Deserialize(from.Pop());
            LoadGraph(res.Graph, false);
            if (Selection.Count == 0)   // e.g. undo of a delete: select what came back
                SetSelection(Graph.Nodes.Where(n => !before.Contains(n.Id)).ToArray());
            IsDirty = true;
        }

        private void FitOnce(object s, EventArgs e)
        {
            if (Bounds.Width <= 0) return;
            LayoutUpdated -= FitOnce;
            ZoomToFit();
        }

        public void NewGraph() => LoadGraph(new NodeGraph());

        public void RequestSolve()
        {
            if (!AutoSolve) { InvalidateVisual(); return; }
            _solveTimer.Stop();
            _solveTimer.Start();
        }

        public SolveReport SolveNow()
        {
            if (SolveDisabled) { InvalidateVisual(); return LastReport; }
            try { LastReport = Graph.Solve(); }
            catch (Exception ex) { LastReport = null; Console.Error.WriteLine("Solve failed: " + ex); }
            InvalidateVisual();
            Solved?.Invoke(this, EventArgs.Empty);
            return LastReport;
        }

        public SolveReport Recompute()
        {
            Graph.ExpireAll();
            return SolveNow();
        }

        /// <summary>Marks the graph as changed (dirty, solve, redraw). Call <see cref="Snapshot"/> before the change.</summary>
        public void MarkChanged(bool solve = true) => Changed(solve);

        private void Changed(bool solve = true)
        {
            IsDirty = true;
            if (solve) RequestSolve();
            InvalidateVisual();
        }

        // ------------------------------------------------------------------ coordinates

        private double Zoom => _view.M11;
        private Point ToWorld(Point screen) => _view.Invert().Transform(screen);
        private Point ToScreen(Point world) => _view.Transform(world);

        public Point ScreenCenterWorld => ToWorld(new Point(Bounds.Width / 2, Bounds.Height / 2));

        public void ZoomToFit()
        {
            if (Graph.Nodes.Count == 0 || Bounds.Width <= 0) { _view = Matrix.CreateTranslation(40, 40); InvalidateVisual(); return; }
            var r = Graph.Nodes.Select(LayoutOf).Select(l => l.Bounds).Aggregate((a, b) => a.Union(b)).Inflate(40);
            var z = Math.Max(0.2, Math.Min(1.5, Math.Min(Bounds.Width / r.Width, Bounds.Height / r.Height)));
            _view = Matrix.CreateTranslation(-r.X, -r.Y) * Matrix.CreateScale(z, z) *
                    Matrix.CreateTranslation((Bounds.Width - r.Width * z) / 2, (Bounds.Height - r.Height * z) / 2);
            InvalidateVisual();
        }

        // ------------------------------------------------------------------ layout

        private sealed class NodeLayout
        {
            public Node Node;
            public Rect Bounds, Header, Widget;
            public readonly List<(InputPort Port, Point Pos)> Ins = new List<(InputPort, Point)>();
            public readonly List<(OutputPort Port, Point Pos)> Outs = new List<(OutputPort, Point)>();
        }

        private static readonly Typeface Face = new Typeface("Inter");
        private static FormattedText Txt(string s, double size, IBrush b, FontWeight w = FontWeight.Normal) =>
            new FormattedText(s ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Face.FontFamily, FontStyle.Normal, w), size, b);

        private static double WidgetHeight(Node n)
        {
            switch (n)
            {
                case SliderNode _: case ToggleNode _: case ButtonNode _: case ValuePickerNode _: return WidgetH + 4;
                case PanelNode p: return Math.Max(40, p.BoxHeight);
            }
            return 0;
        }

        private NodeLayout LayoutOf(Node n)
        {
            var l = new NodeLayout { Node = n };
            double w = Math.Max(MinW, Txt(n.DisplayName, 12, null, FontWeight.SemiBold).Width + 24);
            double inW = n.Inputs.Count == 0 ? 0 : n.Inputs.Max(p => Txt(p.Name, 11, null).Width);
            double outW = n.Outputs.Count == 0 ? 0 : n.Outputs.Max(p => Txt(p.Name, 11, null).Width);
            w = Math.Max(w, inW + outW + 40);
            if (n is PanelNode pn) w = Math.Max(w, pn.BoxWidth + 16);
            int rows = Math.Max(n.Inputs.Count, n.Outputs.Count);
            double wh = WidgetHeight(n);
            double h = HeaderH + Math.Max(1, rows) * RowH + 6 + wh;
            l.Bounds = new Rect(n.X, n.Y, w, h);
            l.Header = new Rect(n.X, n.Y, w, HeaderH);
            for (int i = 0; i < n.Inputs.Count; i++) l.Ins.Add((n.Inputs[i], new Point(n.X, n.Y + HeaderH + 3 + RowH * (i + 0.5))));
            for (int i = 0; i < n.Outputs.Count; i++) l.Outs.Add((n.Outputs[i], new Point(n.X + w, n.Y + HeaderH + 3 + RowH * (i + 0.5))));
            if (wh > 0) l.Widget = new Rect(n.X + 8, n.Y + HeaderH + Math.Max(1, rows) * RowH + 4, w - 16, wh - 4);
            return l;
        }

        // ------------------------------------------------------------------ rendering

        public override void Render(DrawingContext ctx)
        {
            ctx.FillRectangle(EditorTheme.Background, new Rect(Bounds.Size));
            DrawGrid(ctx);
            var layouts = Graph.Nodes.ToDictionary(n => n, LayoutOf);
            using (ctx.PushTransform(_view))
            {
                foreach (var g in Graph.Groups.ToList()) DrawGroup(ctx, g, layouts);
                foreach (var w in Graph.Wires.ToList()) DrawWire(ctx, layouts, w.Source, w.Target);
                foreach (var l in layouts.Values) DrawNode(ctx, l);
                if (_drag == Drag.Wire && _wireFrom != null)
                {
                    var from = PortPos(layouts, _wireFrom);
                    var pen = new Pen(EditorTheme.WireActive, 2, DashStyle.Dash);
                    if (_wireFrom is OutputPort) Bezier(ctx, pen, from, _wireEnd); else Bezier(ctx, pen, _wireEnd, from);
                }
                if (_drag == Drag.Box)
                {
                    var r = new Rect(_boxStart, _wireEnd).Normalize();
                    ctx.DrawRectangle(EditorTheme.SelectionBox, new Pen(EditorTheme.WidgetFill, 1 / Zoom), r);
                }
            }
            if (Graph.Nodes.Count == 0)
                ctx.DrawText(Txt("Double click to add a node", 14, EditorTheme.TextDim), new Point(20, 20));
        }

        private void DrawGrid(DrawingContext ctx)
        {
            double step = 20 * Zoom;
            if (step < 6) return;
            var origin = ToScreen(new Point(0, 0));
            var minor = new Pen(EditorTheme.GridMinor, 1);
            var major = new Pen(EditorTheme.GridMajor, 1);
            double x0 = origin.X % step, y0 = origin.Y % step;
            int ix = (int)Math.Floor((0 - origin.X) / step), iy = (int)Math.Floor((0 - origin.Y) / step);
            for (double x = x0; x < Bounds.Width; x += step, ix++) ctx.DrawLine(ix % 5 == 0 ? major : minor, new Point(x, 0), new Point(x, Bounds.Height));
            for (double y = y0; y < Bounds.Height; y += step, iy++) ctx.DrawLine(iy % 5 == 0 ? major : minor, new Point(0, y), new Point(Bounds.Width, y));
        }

        private static Point PortPos(Dictionary<Node, NodeLayout> layouts, Port p)
        {
            var l = layouts.TryGetValue(p.Owner, out var x) ? x : null;
            if (l == null) return default;
            if (p is InputPort ip) return l.Ins.First(i => i.Port == ip).Pos;
            return l.Outs.First(o => o.Port == p).Pos;
        }

        private static void Bezier(DrawingContext ctx, Pen pen, Point a, Point b)
        {
            var dx = Math.Max(40, Math.Abs(b.X - a.X) * 0.5);
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(a, false);
                c.CubicBezierTo(new Point(a.X + dx, a.Y), new Point(b.X - dx, b.Y), b);
                c.EndFigure(false);
            }
            ctx.DrawGeometry(null, pen, g);
        }

        private void DrawWire(DrawingContext ctx, Dictionary<Node, NodeLayout> layouts, OutputPort src, InputPort dst)
        {
            if (!layouts.ContainsKey(src.Owner) || !layouts.ContainsKey(dst.Owner)) return;
            var sel = Selection.Contains(src.Owner) || Selection.Contains(dst.Owner);
            var many = src.Data != null && src.Data.BranchCount > 1;
            var pen = new Pen(sel ? EditorTheme.WireActive : EditorTheme.Wire, many ? 3 : 1.6, many ? new DashStyle(new double[] { 4, 2 }, 0) : null);
            Bezier(ctx, pen, PortPos(layouts, src), PortPos(layouts, dst));
        }

        private void DrawNode(DrawingContext ctx, NodeLayout l)
        {
            var n = l.Node;
            var state = n.State;
            IBrush border = Selection.Contains(n) ? EditorTheme.Selected
                : state == NodeState.Error ? EditorTheme.Error : state == NodeState.Warning ? EditorTheme.Warning : EditorTheme.NodeBorder;
            ctx.DrawRectangle(n.Enabled ? EditorTheme.NodeBody : EditorTheme.Disabled, new Pen(border, Selection.Contains(n) ? 2 : 1.2), l.Bounds, 5, 5);
            var head = string.IsNullOrEmpty(n.Color) ? EditorTheme.Header(n.Info?.Category) : EditorTheme.B(n.Color);
            using (ctx.PushClip(new RoundedRect(l.Bounds, 5)))
                ctx.FillRectangle(head, l.Header);
            ctx.DrawText(Txt(n.DisplayName, 12, EditorTheme.TextOn(head), FontWeight.SemiBold), new Point(l.Header.X + 8, l.Header.Y + 3));

            foreach (var (p, pos) in l.Ins)
            {
                var fill = p.IsMissing ? EditorTheme.PortMissing : EditorTheme.PortIn;
                ctx.DrawEllipse(fill, new Pen(EditorTheme.Background, 1), pos, PortR, PortR);
                var label = p.Name + (p.IsConnected || p.PersistentData == null || p.PersistentData.IsEmpty ? "" : " •");
                ctx.DrawText(Txt(label, 11, p.Optional && !p.IsConnected ? EditorTheme.BodyTextDim : EditorTheme.BodyText), new Point(pos.X + 8, pos.Y - 7.5));
            }
            foreach (var (p, pos) in l.Outs)
            {
                ctx.DrawEllipse(EditorTheme.PortOut, new Pen(EditorTheme.Background, 1), pos, PortR, PortR);
                var t = Txt(p.Name, 11, EditorTheme.BodyText);
                ctx.DrawText(t, new Point(pos.X - 8 - t.Width, pos.Y - 7.5));
            }
            if (l.Widget.Width > 0) DrawWidget(ctx, n, l.Widget);

            var msg = n.Messages.FirstOrDefault(m => m.Level == MessageLevel.Error) ?? n.Messages.FirstOrDefault(m => m.Level == MessageLevel.Warning);
            if (msg != null)
            {
                var t = Txt(msg.Text.Length > 80 ? msg.Text.Substring(0, 77) + "…" : msg.Text, 10, msg.Level == MessageLevel.Error ? EditorTheme.Error : EditorTheme.Warning);
                ctx.DrawText(t, new Point(l.Bounds.X, l.Bounds.Bottom + 3));
            }
        }

        private static void DrawWidget(DrawingContext ctx, Node n, Rect r)
        {
            ctx.DrawRectangle(EditorTheme.WidgetBack, null, r, 3, 3);
            switch (n)
            {
                case SliderNode s:
                {
                    var t = s.Max > s.Min ? (s.Value - s.Min) / (s.Max - s.Min) : 0;
                    ctx.DrawRectangle(EditorTheme.WidgetFill, null, new Rect(r.X, r.Y, r.Width * Math.Max(0, Math.Min(1, t)), r.Height), 3, 3);
                    var txt = Txt(s.Value.ToString("F" + Math.Max(0, s.Decimals), CultureInfo.InvariantCulture), 11, EditorTheme.Text);
                    ctx.DrawText(txt, new Point(r.Center.X - txt.Width / 2, r.Y + 3));
                    break;
                }
                case ToggleNode tg:
                    ctx.DrawRectangle(tg.Value ? EditorTheme.PortOut : EditorTheme.Disabled, null, new Rect(r.X, r.Y, r.Width, r.Height), 3, 3);
                    var tt = Txt(tg.Value ? "True" : "False", 11, EditorTheme.Text);
                    ctx.DrawText(tt, new Point(r.Center.X - tt.Width / 2, r.Y + 3));
                    break;
                case ButtonNode _:
                    ctx.DrawRectangle(EditorTheme.NodeBorder, null, r, 3, 3);
                    var bt = Txt("Press", 11, EditorTheme.Text);
                    ctx.DrawText(bt, new Point(r.Center.X - bt.Width / 2, r.Y + 3));
                    break;
                case ValuePickerNode vp:
                {
                    var i = vp.SelectedIndex;
                    var name = i >= 0 && i < vp.Items.Count ? vp.Items[i].Key : "(none)";
                    ctx.DrawText(Txt(name + "  ▾", 11, EditorTheme.Text), new Point(r.X + 6, r.Y + 3));
                    break;
                }
                case PanelNode p:
                {
                    var text = p.Inputs.Count > 0 && p.Inputs[0].IsConnected ? p.DisplayText : p.Text;
                    using (ctx.PushClip(r))
                        ctx.DrawText(new FormattedText(text ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 11, EditorTheme.Text)
                        { MaxTextWidth = r.Width - 8, MaxTextHeight = r.Height - 4 }, new Point(r.X + 4, r.Y + 2));
                    break;
                }
            }
        }

        // ------------------------------------------------------------------ hit testing

        private NodeLayout HitNode(Point world) =>
            Graph.Nodes.Reverse().Select(LayoutOf).FirstOrDefault(l => l.Bounds.Inflate(1).Contains(world));

        private Port HitPort(Point world)
        {
            var tol = Math.Max(7, 9 / Zoom);
            foreach (var l in Graph.Nodes.Reverse().Select(LayoutOf))
            {
                foreach (var (p, pos) in l.Ins) if (Dist(pos, world) < tol) return p;
                foreach (var (p, pos) in l.Outs) if (Dist(pos, world) < tol) return p;
            }
            return null;
        }

        private static double Dist(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        // ------------------------------------------------------------------ input

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            Focus();
            var pt = e.GetCurrentPoint(this);
            var screen = pt.Position;
            var world = ToWorld(screen);
            _dragStartScreen = _lastScreen = screen;

            if (pt.Properties.IsMiddleButtonPressed) { _drag = Drag.Pan; e.Pointer.Capture(this); return; }

            if (pt.Properties.IsRightButtonPressed)
            {
                _drag = Drag.Pan;     // right drag pans; a right click without moving opens the context menu (on release)
                e.Pointer.Capture(this);
                return;
            }

            if (!pt.Properties.IsLeftButtonPressed) return;

            var port = HitPort(world);
            if (port != null)
            {
                _drag = Drag.Wire; _wireFrom = port; _wireEnd = world;
                e.Pointer.Capture(this);
                return;
            }

            var hit = HitNode(world);
            var grpHit = hit == null ? HitGroupTitle(world) : null;
            if (grpHit != null)
            {
                if (e.ClickCount == 2) { RenameGroup(grpHit); return; }
                // drag the title = move the whole group
                SetSelection(MembersOf(grpHit).ToArray());
                _drag = Drag.Move;
                _moveStart = Selection.ToDictionary(x => x, x => new Point(x.X, x.Y));
                _movedSinceSnapshot = false;
                e.Pointer.Capture(this);
                return;
            }
            if (hit == null)
            {
                if (e.ClickCount == 2) { AddNodeRequested?.Invoke(world); return; }
                if ((e.KeyModifiers & KeyModifiers.Control) == 0) SetSelection();
                _drag = Drag.Box; _boxStart = _wireEnd = world;
                e.Pointer.Capture(this);
                return;
            }

            var n = hit.Node;
            if (hit.Widget.Width > 0 && hit.Widget.Contains(world) && WidgetPress(n, hit.Widget, world, e.ClickCount)) { e.Pointer.Capture(this); return; }

            if (e.ClickCount == 2 && !hit.Header.Contains(world))
            {
                if (n is ScriptNode sn) { EditScript(sn); return; }
                if (n is ComponentNode cn) { ComponentEditRequested?.Invoke(cn); return; }
            }

            if (e.ClickCount == 2 && hit.Header.Contains(world))
            {
                EditTextRequested?.Invoke("Name of the node", n.Label ?? "", s => { Snapshot(); n.Label = string.IsNullOrWhiteSpace(s) ? null : s.Trim(); Changed(false); });
                return;
            }

            if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift)) != 0)
            {
                if (!Selection.Remove(n)) Selection.Add(n);
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
            else if (!Selection.Contains(n)) SetSelection(n);
            _drag = Drag.Move;
            _moveStart = Selection.ToDictionary(s => s, s => new Point(s.X, s.Y));
            _movedSinceSnapshot = false;
            e.Pointer.Capture(this);
            InvalidateVisual();
        }

        private bool WidgetPress(Node n, Rect r, Point world, int clicks)
        {
            switch (n)
            {
                case SliderNode s when clicks == 2:
                    EditTextRequested?.Invoke("Slider: value; min; max; decimals",
                        string.Format(CultureInfo.InvariantCulture, "{0}; {1}; {2}; {3}", s.Value, s.Min, s.Max, s.Decimals), txt => ApplySlider(s, txt));
                    return true;
                case SliderNode s:
                    Snapshot();
                    _drag = Drag.Slider; _sliderNode = s;
                    SetSlider(s, r, world);
                    return true;
                case ToggleNode t: Snapshot(); t.Value = !t.Value; Changed(); return true;
                case ButtonNode b: b.Press(); RequestSolve(); InvalidateVisual(); return true;
                case ValuePickerNode vp:
                {
                    var menu = new ContextMenu();
                    for (int i = 0; i < vp.Items.Count; i++)
                    {
                        var idx = i;
                        var mi = new MenuItem { Header = vp.Items[i].Key };
                        mi.Click += (s, e) => { Snapshot(); vp.SelectedIndex = idx; Changed(); };
                        menu.Items.Add(mi);
                    }
                    menu.Open(this);
                    return true;
                }
                case PanelNode p when clicks == 2 && !(p.Inputs.Count > 0 && p.Inputs[0].IsConnected):
                    EditTextRequested?.Invoke("Text", p.Text, txt => { Snapshot(); p.Text = txt; Changed(); });
                    return true;
            }
            return false;
        }

        private void ApplySlider(SliderNode s, string txt)
        {
            Snapshot();
            var v = txt.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => double.TryParse(x.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN).ToArray();
            if (v.Length >= 4 && !double.IsNaN(v[3])) s.Decimals = (int)v[3];
            if (v.Length >= 3 && !double.IsNaN(v[1]) && !double.IsNaN(v[2]) && v[2] > v[1]) { s.Min = v[1]; s.Max = v[2]; }
            if (v.Length >= 1 && !double.IsNaN(v[0])) s.Value = v[0];
            s.Expire();
            Changed();
        }

        private void SetSlider(SliderNode s, Rect r, Point world)
        {
            var t = Math.Max(0, Math.Min(1, (world.X - r.X) / r.Width));
            s.Value = s.Min + t * (s.Max - s.Min);
            Changed();
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var screen = e.GetPosition(this);
            var world = ToWorld(screen);
            switch (_drag)
            {
                case Drag.Pan:
                    _view = _view * Matrix.CreateTranslation(screen.X - _lastScreen.X, screen.Y - _lastScreen.Y);
                    InvalidateVisual();
                    break;
                case Drag.Move:
                {
                    var d = (screen - _dragStartScreen) / Zoom;
                    if (!_movedSinceSnapshot && (Math.Abs(d.X) >= 1 || Math.Abs(d.Y) >= 1))
                    {
                        // snapshot of the positions before the move
                        var now = _moveStart.ToDictionary(kv => kv.Key, kv => new Point(kv.Key.X, kv.Key.Y));
                        foreach (var kv in _moveStart) { kv.Key.X = kv.Value.X; kv.Key.Y = kv.Value.Y; }
                        Snapshot();
                        foreach (var kv in now) { kv.Key.X = kv.Value.X; kv.Key.Y = kv.Value.Y; }
                        _movedSinceSnapshot = true;
                    }
                    foreach (var kv in _moveStart) { kv.Key.X = Math.Round(kv.Value.X + d.X); kv.Key.Y = Math.Round(kv.Value.Y + d.Y); }
                    if (d.X != 0 || d.Y != 0) IsDirty = true;
                    InvalidateVisual();
                    break;
                }
                case Drag.Wire:
                case Drag.Box:
                    _wireEnd = world;
                    InvalidateVisual();
                    break;
                case Drag.Slider:
                    var l = LayoutOf(_sliderNode);
                    SetSlider(_sliderNode, l.Widget, world);
                    break;
            }
            _lastScreen = screen;
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            var screen = e.GetPosition(this);
            var world = ToWorld(screen);
            var moved = Dist(screen, _dragStartScreen) > 3;
            var drag = _drag;
            _drag = Drag.None;
            e.Pointer.Capture(null);

            if (e.InitialPressMouseButton == MouseButton.Right && !moved) { ShowContextMenu(world); return; }

            switch (drag)
            {
                case Drag.Wire:
                {
                    var target = HitPort(world);
                    if (target != null && target.Owner != _wireFrom.Owner)
                    {
                        var (src, dst) = _wireFrom is OutputPort o && target is InputPort i ? (o, i)
                                       : _wireFrom is InputPort i2 && target is OutputPort o2 ? (o2, i2) : (null, null);
                        if (src != null)
                        {
                            bool add = (e.KeyModifiers & KeyModifiers.Shift) != 0;
                            Snapshot();
                            if ((e.KeyModifiers & KeyModifiers.Control) != 0) Graph.Disconnect(src, dst);
                            else if (add) Graph.Connect(src, dst);
                            else Graph.ConnectExclusive(src, dst);
                            Changed();
                        }
                    }
                    _wireFrom = null;
                    InvalidateVisual();
                    break;
                }
                case Drag.Box:
                {
                    var r = new Rect(_boxStart, world).Normalize();
                    if (r.Width > 2 || r.Height > 2)
                    {
                        foreach (var l in Graph.Nodes.Select(LayoutOf).Where(l => r.Intersects(l.Bounds))) Selection.Add(l.Node);
                        SelectionChanged?.Invoke(this, EventArgs.Empty);
                    }
                    InvalidateVisual();
                    break;
                }
            }
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            var p = e.GetPosition(this);
            var f = e.Delta.Y > 0 ? 1.15 : 1 / 1.15;
            var z = Zoom * f;
            if (z < 0.1 || z > 4) return;
            _view = _view * Matrix.CreateTranslation(-p.X, -p.Y) * Matrix.CreateScale(f, f) * Matrix.CreateTranslation(p.X, p.Y);
            InvalidateVisual();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            bool ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0;
            if (e.Key == Key.Delete || e.Key == Key.Back) { DeleteSelection(); e.Handled = true; }
            else if (ctrl && e.Key == Key.A) { SetSelection(Graph.Nodes.ToArray()); e.Handled = true; }
            else if (ctrl && e.Key == Key.D) { Duplicate(); e.Handled = true; }
            else if (ctrl && e.Key == Key.Z && (e.KeyModifiers & KeyModifiers.Shift) != 0) { Redo(); e.Handled = true; }
            else if (ctrl && e.Key == Key.Z) { Undo(); e.Handled = true; }
            else if (ctrl && e.Key == Key.Y) { Redo(); e.Handled = true; }
            else if (ctrl && e.Key == Key.C) { Copy(); e.Handled = true; }
            else if (ctrl && e.Key == Key.V) { Paste(); e.Handled = true; }
            else if (e.Key == Key.F && !ctrl) { ZoomToFit(); e.Handled = true; }
        }

        // ------------------------------------------------------------------ commands

        public void SetSelection(params Node[] nodes)
        {
            Selection.Clear();
            foreach (var n in nodes) Selection.Add(n);
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
        }

        public Node AddNode(NodeInfo info, Point world)
        {
            Node n;
            try { n = NodeRegistry.Create(info.Id); }
            catch (Exception ex) { Console.Error.WriteLine($"'{info.Name}' could not be created: {ex.InnerException?.Message ?? ex.Message}"); return null; }
            Snapshot();
            Graph.Add(n, Math.Round(world.X), Math.Round(world.Y));
            SetSelection(n);
            Changed();
            return n;
        }

        public void DeleteSelection()
        {
            if (Selection.Count == 0) return;
            Snapshot();
            foreach (var n in Selection.ToList()) Graph.Remove(n);
            SetSelection();
            Changed();
        }

        private string _clip;

        public void Copy()
        {
            if (Selection.Count == 0) return;
            _clip = GraphSerializer.Serialize(Graph, Selection);
            TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(_clip);
        }

        public void Paste()
        {
            if (_clip == null) return;
            Snapshot();
            var before = new HashSet<Node>(Graph.Nodes);
            GraphSerializer.Deserialize(_clip, Graph, newIds: true, offsetX: 30, offsetY: 30);
            SetSelection(Graph.Nodes.Where(n => !before.Contains(n)).ToArray());
            Changed();
        }

        public void Duplicate() { Copy(); Paste(); }

        // ------------------------------------------------------------------ scripts and custom nodes

        /// <summary>Request to open the editor of a custom node (handled by the main window).</summary>
        public event Action<ComponentNode> ComponentEditRequested;

        /// <summary>Opens the code editor; every Apply is one undo step.</summary>
        public ScriptEditorWindow EditScript(ScriptNode node)
        {
            var win = new ScriptEditorWindow(node);
            bool snap = false;
            win.Applied += (code, ins, outs) =>
            {
                if (!snap) { Snapshot(); snap = true; }
                node.Blocked = false;   // the user just looked at / wrote the code
                node.SetScript(code, ins, outs);
                Changed();
            };
            if (TopLevel.GetTopLevel(this) is Window owner && owner.IsVisible) win.ShowDialog(owner); else win.Show();
            return win;
        }

        /// <summary>Replaces a Stair Tower Layout node by an equivalent, editable C# Script node (same ports, wires and values).</summary>
        public ScriptNode StairTowerToScript(Node layout)
        {
            var g = Graph;
            Snapshot();
            var sc = new ScriptNode { Label = layout.Label ?? "Stair Tower (script)" };
            sc.SetScript(ScriptNode.Template("StairTower"), ScriptNode.ParseParams(ScriptNode.StairTowerInputs), ScriptNode.ParseParams(ScriptNode.StairTowerOutputs));
            for (int i = 0; i < layout.Inputs.Count && i < sc.Inputs.Count; i++) sc.Inputs[i].PersistentData = layout.Inputs[i].PersistentData;
            var ins = g.Wires.Where(w => w.Target.Owner == layout).Select(w => (w.Source, w.Target.Index)).ToList();
            var outs = g.Wires.Where(w => w.Source.Owner == layout).Select(w => (w.Source.Index, w.Target)).ToList();
            var grp = g.GroupOf(layout);
            g.Add(sc, layout.X, layout.Y);
            g.Remove(layout, notify: false);
            foreach (var (src, i) in ins) if (i < sc.Inputs.Count) g.Connect(src, sc.Inputs[i]);
            foreach (var (o, dst) in outs) if (o < sc.Outputs.Count) g.Connect(sc.Outputs[o], dst);
            if (grp != null) { grp.Members.Add(sc.Id); if (!g.Groups.Contains(grp)) g.Groups.Add(grp); }
            SetSelection(sc);
            Changed();
            EditScript(sc);
            return sc;
        }

        /// <summary>Replaces a custom node by its content (wires reconnected through the component inputs/outputs).</summary>
        public void Unpack(ComponentNode cn)
        {
            Snapshot();
            var added = ComponentOps.Unpack(Graph, cn);
            SetSelection(added.ToArray());
            Changed();
        }

        // ------------------------------------------------------------------ groups (named, coloured frames; purely visual)

        public static readonly (string Name, string Hex)[] GroupColors =
        {
            ("Blue", "#5B8DEF"), ("Green", "#3FB68B"), ("Orange", "#E5793B"), ("Yellow", "#D9B23A"),
            ("Purple", "#B07CE8"), ("Red", "#D9534F"), ("Teal", "#33B5C9"), ("Gray", "#8C99A6"),
        };

        private const double GroupPad = 14, GroupTitleH = 22;

        private IEnumerable<Node> MembersOf(NodeGroup g) => Graph.Nodes.Where(n => g.Members.Contains(n.Id));

        private Rect? GroupRect(NodeGroup g, IDictionary<Node, NodeLayout> layouts = null)
        {
            Rect? r = null;
            foreach (var n in MembersOf(g))
            {
                var b = layouts != null && layouts.TryGetValue(n, out var l) ? l.Bounds : LayoutOf(n).Bounds;
                r = r == null ? b : r.Value.Union(b);
            }
            if (r == null) return null;
            var v = r.Value;
            return new Rect(v.X - GroupPad, v.Y - GroupPad - GroupTitleH, v.Width + 2 * GroupPad, v.Height + 2 * GroupPad + GroupTitleH);
        }

        private static Color GroupColor(NodeGroup g) => EditorTheme.TryColor(g.Color, out var c) ? c : Color.Parse("#5B8DEF");

        private void DrawGroup(DrawingContext ctx, NodeGroup g, IDictionary<Node, NodeLayout> layouts)
        {
            var r = GroupRect(g, layouts);
            if (r == null) return;
            var c = GroupColor(g);
            ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x26, c.R, c.G, c.B)), new Pen(new SolidColorBrush(Color.FromArgb(0xB0, c.R, c.G, c.B)), 1.2), r.Value, 6, 6);
            var title = new Rect(r.Value.X, r.Value.Y, r.Value.Width, GroupTitleH);
            var bg = new SolidColorBrush(Color.FromArgb(0xD0, c.R, c.G, c.B));
            using (ctx.PushClip(new RoundedRect(title, 6, 6, 0, 0)))
            {
                ctx.FillRectangle(bg, title);
                ctx.DrawText(Txt(g.Name, 13, EditorTheme.TextOn(new SolidColorBrush(c)), FontWeight.SemiBold), new Point(title.X + 8, title.Y + 3));
            }
        }

        private NodeGroup HitGroupTitle(Point world)
        {
            for (int i = Graph.Groups.Count - 1; i >= 0; i--)
            {
                var r = GroupRect(Graph.Groups[i]);
                if (r != null && new Rect(r.Value.X, r.Value.Y, r.Value.Width, GroupTitleH).Contains(world)) return Graph.Groups[i];
            }
            return null;
        }

        /// <summary>Puts the selected nodes into a new group (asks for its name). A node belongs to one group.</summary>
        public void GroupSelection() => GroupSelection(null);

        /// <summary>Same, with the name given (no question).</summary>
        public void GroupSelection(string name)
        {
            var sel = Selection.ToList();
            if (sel.Count == 0) return;
            void Make(string name)
            {
                Snapshot();
                foreach (var g in Graph.Groups) foreach (var n in sel) g.Members.Remove(n.Id);
                Graph.Groups.RemoveAll(g => g.Members.Count == 0);
                var grp = new NodeGroup { Name = string.IsNullOrWhiteSpace(name) ? "Group" : name.Trim(), Color = GroupColors[Graph.Groups.Count % GroupColors.Length].Hex };
                foreach (var n in sel) grp.Members.Add(n.Id);
                Graph.Groups.Add(grp);
                Changed(false);
            }
            if (name != null || EditTextRequested == null) Make(name ?? "Group"); else EditTextRequested("Name of the group", "Group", Make);
        }

        private void RenameGroup(NodeGroup g) =>
            EditTextRequested?.Invoke("Name of the group", g.Name, s => { if (string.IsNullOrWhiteSpace(s)) return; Snapshot(); g.Name = s.Trim(); Changed(false); });

        private void FillGroupMenu(NodeGroup g, ContextMenu menu)
        {
            MenuItem Item(string header, Action a)
            {
                var mi = new MenuItem { Header = header };
                mi.Click += (s, e) => a();
                return mi;
            }
            menu.Items.Add(Item("Rename…", () => RenameGroup(g)));
            var colors = new MenuItem { Header = "Colour" };
            foreach (var (name, hex) in GroupColors)
            {
                var h = hex;
                var mi = Item((string.Equals(g.Color, hex, StringComparison.OrdinalIgnoreCase) ? "● " : "   ") + name, () => { Snapshot(); g.Color = h; Changed(false); });
                mi.Icon = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(2), Background = EditorTheme.B(hex) };
                colors.Items.Add(mi);
            }
            colors.Items.Add(new Separator());
            colors.Items.Add(Item("Custom (#RRGGBB)…", () => EditTextRequested?.Invoke("Group colour (#RRGGBB)", g.Color, txt =>
            {
                if (!EditorTheme.TryColor(txt, out _)) return;
                Snapshot(); g.Color = txt.Trim(); Changed(false);
            })));
            menu.Items.Add(colors);
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Select nodes", () => SetSelection(MembersOf(g).ToArray())));
            var add = Item("Add selected nodes", () =>
            {
                Snapshot();
                foreach (var n in Selection) { foreach (var o in Graph.Groups) o.Members.Remove(n.Id); g.Members.Add(n.Id); }
                Graph.Groups.RemoveAll(x => x.Members.Count == 0);
                if (!Graph.Groups.Contains(g)) Graph.Groups.Add(g);
                Changed(false);
            });
            add.IsEnabled = Selection.Any(n => !g.Members.Contains(n.Id));
            menu.Items.Add(add);
            menu.Items.Add(Item("Ungroup", () => { Snapshot(); Graph.Groups.Remove(g); Changed(false); }));
        }

        private void ShowContextMenu(Point world)
        {
            var menu = new ContextMenu();
            var port = HitPort(world);
            var node = HitNode(world)?.Node;
            var grpHit = port == null && node == null ? HitGroupTitle(world) : null;
            void Item(string header, Action a, bool enabled = true)
            {
                var mi = new MenuItem { Header = header, IsEnabled = enabled };
                mi.Click += (s, e) => a();
                menu.Items.Add(mi);
            }
            if (grpHit != null)
            {
                FillGroupMenu(grpHit, menu);
                menu.Open(this);
                return;
            }

            if (port is InputPort ip)
            {
                Item($"Set value of '{ip.Name}'…", () => EditTextRequested?.Invoke($"{ip.Owner.DisplayName} › {ip.Name} (one value per line)",
                    ip.PersistentData == null ? "" : string.Join("\n", ip.PersistentData.AllData().Select(DisplayFormatter.Format)),
                    txt => { Snapshot(); ip.SetPersistentValues(txt.Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Length > 0).Cast<object>()); ip.Owner.Expire(); Changed(); }));
                Item("Clear value", () => { Snapshot(); ip.PersistentData = new DataTree(); ip.Owner.Expire(); Changed(); }, ip.PersistentData != null && !ip.PersistentData.IsEmpty);
                Item("Disconnect", () => { Snapshot(); Graph.DisconnectAll(ip); Changed(); }, ip.IsConnected);
                foreach (var mod in new[] { PortModifier.None, PortModifier.Collapse, PortModifier.Separate, PortModifier.Compact, PortModifier.Reverse })
                {
                    var m = mod;
                    Item((ip.Modifier == m ? "● " : "   ") + m, () => { Snapshot(); ip.SetModifier(m); ip.Owner.Expire(); Changed(); });
                }
            }
            else if (port is OutputPort op)
            {
                Item("Disconnect all", () => { Snapshot(); Graph.DisconnectAll(op); Changed(); }, Graph.Wires.Any(w => w.Source == op));
            }
            else if (node != null)
            {
                if (!Selection.Contains(node)) SetSelection(node);
                Item("Rename…", () => EditTextRequested?.Invoke("Name of the node", node.Label ?? "", s => { Snapshot(); node.Label = string.IsNullOrWhiteSpace(s) ? null : s.Trim(); Changed(false); }));
                Item(node.Enabled ? "Disable" : "Enable", () => { Snapshot(); node.Enabled = !node.Enabled; Changed(); });
                Item("Duplicate", Duplicate);
                Item("Delete", DeleteSelection);
                menu.Items.Add(new Separator());
                Item("Group selection…", GroupSelection);
                var grpOf = Graph.GroupOf(node);
                if (grpOf != null) Item($"Remove from group '{grpOf.Name}'", () => { Snapshot(); grpOf.Members.Remove(node.Id); Graph.Groups.RemoveAll(x => x.Members.Count == 0); Changed(false); });
                if (node is ScriptNode sn)
                {
                    menu.Items.Add(new Separator());
                    Item("Edit code…", () => EditScript(sn));
                    if (sn.Blocked) Item("Allow this script to run", () => { sn.Blocked = false; sn.Expire(); RequestSolve(); InvalidateVisual(); });
                }
                if (node is Nodus.Nodes.Standard.StairTowerLayoutNode)
                    Item("Open as editable C# script…", () => StairTowerToScript(node));
                if (node is ComponentNode cn)
                {
                    menu.Items.Add(new Separator());
                    Item("Edit custom node…", () => ComponentEditRequested?.Invoke(cn));
                    Item("Unpack (replace by its content)", () => Unpack(cn));
                }
                if (node is INodeCommands nc)
                {
                    menu.Items.Add(new Separator());
                    foreach (var c in nc.GetCommands())
                    {
                        var cmd = c;
                        Item(cmd.Name, () => { Snapshot(); cmd.Execute(); Changed(); });
                    }
                }
            }
            else
            {
                Item("Add node…", () => AddNodeRequested?.Invoke(world));
                Item("Zoom to fit", ZoomToFit);
            }
            menu.Open(this);
        }
    }
}
