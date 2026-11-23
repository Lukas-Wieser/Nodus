using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Nodus.Core.Geometry;
using Nodus.Core.Graph;
using Nodus.Core.Nodes;

namespace Nodus.Editor
{
    /// <summary>Wireframe preview of the geometry in the graph: orbit, pan, zoom, standard views.</summary>
    internal sealed class PreviewPanel : DockPanel
    {
        private readonly GraphCanvas _canvas;
        private readonly PreviewView _view = new PreviewView();
        private readonly CheckBox _selectedOnly = new CheckBox { Content = "Selected only", Foreground = Theme.Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
        private readonly CheckBox _points = new CheckBox { Content = "Points", IsChecked = true, Foreground = Theme.Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
        private bool _pending;

        public PreviewPanel(GraphCanvas canvas)
        {
            _canvas = canvas;
            Background = Theme.ChromeBackground;
            var bar = new WrapPanel { Margin = new Thickness(4, 3, 4, 3) };
            Button B(string text, string tip, Action a)
            {
                var b = new Button { Content = text, Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(0, 0, 3, 0), ToolTip = tip, FocusVisualStyle = null };
                b.Click += (s, e) => a();
                bar.Children.Add(b);
                return b;
            }
            B("3D", "Isometric view", () => _view.SetView(-35, 30));
            B("Top", "Plan view (from +Z)", () => _view.SetView(0, 90));
            B("Bottom", "View from below", () => _view.SetView(0, -90));
            B("Front", "Front view (looking +Y)", () => _view.SetView(0, 0));
            B("Back", "Back view (looking −Y)", () => _view.SetView(180, 0));
            B("Left", "Left view (looking +X)", () => _view.SetView(-90, 0));
            B("Right", "Right view (looking −X)", () => _view.SetView(90, 0));
            B("Fit", "Zoom to all geometry (or double-click)", () => _view.Fit());
            _selectedOnly.Click += (s, e) => Schedule();
            _points.Click += (s, e) => Schedule();
            bar.Children.Add(_selectedOnly);
            bar.Children.Add(_points);
            DockPanel.SetDock(bar, Dock.Top);
            Children.Add(bar);
            var hint = new TextBlock
            {
                Text = "Left drag = rotate · right/middle drag = pan · wheel = zoom · double-click = fit",
                Foreground = Theme.TextDim, FontSize = 10.5, Margin = new Thickness(6, 1, 6, 3), TextTrimming = TextTrimming.CharacterEllipsis,
            };
            DockPanel.SetDock(hint, Dock.Bottom);
            Children.Add(hint);
            Children.Add(new Border { Child = _view, BorderBrush = Theme.NodeBorder, BorderThickness = new Thickness(1, 1, 0, 0) });

            _canvas.Solved += (s, e) => Schedule();
            _canvas.SelectionChanged += (s, e) => Schedule();
            IsVisibleChanged += (s, e) => { if (IsVisible) Schedule(true); };
        }

        private void Schedule(bool fit = false)
        {
            if (!IsVisible || _pending) return;
            _pending = true;
            Dispatcher.BeginInvoke(new Action(() => { _pending = false; Collect(fit); }), System.Windows.Threading.DispatcherPriority.Background);
        }

        private void Collect(bool fit)
        {
            var selected = new HashSet<Node>(_canvas.SelectedViews.Select(v => v.Node));
            var items = new List<PreviewView.Item>();
            foreach (var n in _canvas.Graph.Nodes)
            {
                if (!n.Enabled) continue;
                bool sel = selected.Contains(n);
                if (_selectedOnly.IsChecked == true && !sel) continue;
                var color = Theme.Accent(n.Info?.Category);
                void Add(object o)
                {
                    switch (o)
                    {
                        case Point3 p: if (_points.IsChecked == true) items.Add(new PreviewView.Item { Points = new[] { p }, IsPoint = true, Color = color, Selected = sel }); break;
                        case Line3 l: items.Add(new PreviewView.Item { Points = new[] { l.Start, l.End }, Color = color, Selected = sel }); break;
                        case Polyline3 pl: if (pl.Points.Count > 1) items.Add(new PreviewView.Item { Points = pl.Points.ToArray(), Color = color, Selected = sel }); break;
                        case Plane3 pn:
                        {
                            var o0 = pn.Origin; var x = pn.XAxis * 300; var y = pn.YAxis * 300;
                            items.Add(new PreviewView.Item { Points = new[] { o0 + x, o0 }, Color = Color.FromRgb(0xE0, 0x50, 0x50), Selected = sel });
                            items.Add(new PreviewView.Item { Points = new[] { o0 + y, o0 }, Color = Color.FromRgb(0x50, 0xC0, 0x60), Selected = sel });
                            break;
                        }
                    }
                }
                if (n is IPreviewSource ps)
                {
                    foreach (var g in ps.PreviewGeometry) Add(g);
                    continue;   // its outputs are model objects
                }
                foreach (var o in n.Outputs)
                {
                    int count = 0;
                    foreach (var d in o.Data.AllData())
                    {
                        if (++count > 20000) break;
                        Add(d);
                    }
                }
            }
            _view.SetItems(items, fit);
        }
    }

    /// <summary>Orthographic wireframe renderer (no 3D engine needed).</summary>
    internal sealed class PreviewView : FrameworkElement
    {
        public sealed class Item
        {
            public Point3[] Points;
            public bool IsPoint;
            public Color Color;
            public bool Selected;
        }

        private List<Item> _items = new List<Item>();
        private double _yaw = -35 * Math.PI / 180, _pitch = 30 * Math.PI / 180;
        private double _scale = 0.05;
        private Vector _pan;
        private Point3 _center;
        private Point _last;
        private enum Mode { None, Orbit, Pan }
        private Mode _mode;
        private bool _everFitted;
        private static readonly Color SelectedColor = Color.FromRgb(0xFF, 0xB0, 0x30);

        public PreviewView()
        {
            ClipToBounds = true;
            Focusable = true;
            Cursor = Cursors.Cross;
        }

        public void SetItems(List<Item> items, bool fit)
        {
            _items = items;
            if (fit || !_everFitted) Fit();
            else InvalidateVisual();
        }

        public void SetView(double yawDeg, double pitchDeg)
        {
            _yaw = yawDeg * Math.PI / 180;
            _pitch = pitchDeg * Math.PI / 180;
            Fit();
        }

        private (Vector3 right, Vector3 up) Basis()
        {
            double cy = Math.Cos(_yaw), sy = Math.Sin(_yaw), cp = Math.Cos(_pitch), sp = Math.Sin(_pitch);
            return (new Vector3(cy, sy, 0), new Vector3(-sy * sp, cy * sp, cp));
        }

        private Point Project(Point3 p, Vector3 right, Vector3 up)
        {
            var d = p - _center;
            double x = d.X * right.X + d.Y * right.Y + d.Z * right.Z;
            double y = d.X * up.X + d.Y * up.Y + d.Z * up.Z;
            return new Point(ActualWidth / 2 + _pan.X + x * _scale, ActualHeight / 2 + _pan.Y - y * _scale);
        }

        public void Fit()
        {
            _everFitted = _items.Count > 0 || _everFitted;
            var pts = _items.SelectMany(i => i.Points).ToList();
            if (pts.Count == 0) { _center = Point3.Origin; _pan = new Vector(); _scale = 0.05; InvalidateVisual(); return; }
            _center = new Point3((pts.Min(p => p.X) + pts.Max(p => p.X)) / 2, (pts.Min(p => p.Y) + pts.Max(p => p.Y)) / 2, (pts.Min(p => p.Z) + pts.Max(p => p.Z)) / 2);
            var (r, u) = Basis();
            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
            foreach (var p in pts)
            {
                var d = p - _center;
                double x = d.X * r.X + d.Y * r.Y + d.Z * r.Z, y = d.X * u.X + d.Y * u.Y + d.Z * u.Z;
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
            }
            double w = Math.Max(1, maxX - minX), h = Math.Max(1, maxY - minY);
            double aw = Math.Max(50, ActualWidth - 40), ah = Math.Max(50, ActualHeight - 40);
            _scale = Math.Min(aw / w, ah / h);
            if (double.IsInfinity(_scale) || _scale <= 0) _scale = 0.05;
            _pan = new Vector(-(minX + maxX) / 2 * _scale, (minY + maxY) / 2 * _scale);
            InvalidateVisual();
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            if (sizeInfo.PreviousSize.Width < 60 || sizeInfo.PreviousSize.Height < 60) Fit(); else InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x17, 0x1A, 0x1E)), null, new Rect(0, 0, ActualWidth, ActualHeight));
            var (r, u) = Basis();

            // ground grid around the centre, 1 m spacing (only when looking from above-ish)
            var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), 0.6); gridPen.Freeze();
            if (_items.Count > 0)
            {
                var pts = _items.SelectMany(i => i.Points);
                double minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X), minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y), z0 = pts.Min(p => p.Z);
                double step = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(maxX - minX, maxY - minY) + 1))) / 5;
                if (step < 100) step = 100;
                double gx0 = Math.Floor(minX / step) * step - step, gx1 = Math.Ceiling(maxX / step) * step + step;
                double gy0 = Math.Floor(minY / step) * step - step, gy1 = Math.Ceiling(maxY / step) * step + step;
                if ((gx1 - gx0) / step < 200 && (gy1 - gy0) / step < 200)
                {
                    var gg = new StreamGeometry();
                    using (var c = gg.Open())
                    {
                        for (double x = gx0; x <= gx1 + 1e-6; x += step) { c.BeginFigure(Project(new Point3(x, gy0, z0), r, u), false, false); c.LineTo(Project(new Point3(x, gy1, z0), r, u), true, false); }
                        for (double y = gy0; y <= gy1 + 1e-6; y += step) { c.BeginFigure(Project(new Point3(gx0, y, z0), r, u), false, false); c.LineTo(Project(new Point3(gx1, y, z0), r, u), true, false); }
                    }
                    gg.Freeze();
                    dc.DrawGeometry(null, gridPen, gg);
                }
            }

            foreach (var grp in _items.GroupBy(i => (i.Selected, i.Selected ? SelectedColor : i.Color)))
            {
                var brush = new SolidColorBrush(grp.Key.Item2); brush.Freeze();
                var pen = new Pen(brush, grp.Key.Selected ? 2.2 : 1.2); pen.Freeze();
                var geo = new StreamGeometry();
                var dots = new StreamGeometry();
                using (var c = geo.Open())
                using (var cd = dots.Open())
                {
                    foreach (var it in grp)
                    {
                        if (it.IsPoint)
                        {
                            var p = Project(it.Points[0], r, u);
                            double s = grp.Key.Selected ? 3 : 2;
                            cd.BeginFigure(new Point(p.X - s, p.Y - s), true, true);
                            cd.LineTo(new Point(p.X + s, p.Y - s), false, false);
                            cd.LineTo(new Point(p.X + s, p.Y + s), false, false);
                            cd.LineTo(new Point(p.X - s, p.Y + s), false, false);
                            continue;
                        }
                        c.BeginFigure(Project(it.Points[0], r, u), false, false);
                        for (int i = 1; i < it.Points.Length; i++) c.LineTo(Project(it.Points[i], r, u), true, false);
                    }
                }
                geo.Freeze(); dots.Freeze();
                dc.DrawGeometry(null, pen, geo);
                dc.DrawGeometry(brush, null, dots);
            }

            // axis gizmo
            var o = new Point(34, ActualHeight - 34);
            void Axis(Vector3 a, Color col, string label)
            {
                var v = new Vector(a.X * r.X + a.Y * r.Y + a.Z * r.Z, -(a.X * u.X + a.Y * u.Y + a.Z * u.Z)) * 22;
                var pen = new Pen(new SolidColorBrush(col), 2);
                dc.DrawLine(pen, o, o + v);
                var ft = new FormattedText(label, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, new SolidColorBrush(col), 1.0);
                dc.DrawText(ft, o + v * 1.25 - new Vector(3, 6));
            }
            Axis(Vector3.XAxis, Color.FromRgb(0xE0, 0x50, 0x50), "X");
            Axis(Vector3.YAxis, Color.FromRgb(0x50, 0xC0, 0x60), "Y");
            Axis(Vector3.ZAxis, Color.FromRgb(0x50, 0x90, 0xE0), "Z");

            if (_items.Count == 0)
            {
                var ft = new FormattedText("No geometry – points, lines, polylines and Tekla parts appear here.", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, Theme.TextDim, 1.0);
                dc.DrawText(ft, new Point(12, 12));
            }
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2) { Fit(); e.Handled = true; return; }
            _mode = e.ChangedButton == MouseButton.Left ? Mode.Orbit : Mode.Pan;
            _last = e.GetPosition(this);
            CaptureMouse();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_mode == Mode.None) return;
            var p = e.GetPosition(this);
            var d = p - _last;
            _last = p;
            if (_mode == Mode.Orbit)
            {
                _yaw -= d.X * 0.01;
                _pitch = Math.Max(-Math.PI / 2, Math.Min(Math.PI / 2, _pitch + d.Y * 0.01));
            }
            else _pan += d;
            InvalidateVisual();
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
            _mode = Mode.None;
            ReleaseMouseCapture();
            e.Handled = true;
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            var f = e.Delta > 0 ? 1.15 : 1 / 1.15;
            var m = e.GetPosition(this) - new Point(ActualWidth / 2, ActualHeight / 2);
            _pan = m - (m - _pan) * f;   // zoom about the cursor
            _scale *= f;
            InvalidateVisual();
            e.Handled = true;
        }
    }
}
