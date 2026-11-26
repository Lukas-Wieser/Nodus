using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Nodus.Editor.Avalonia
{
    /// <summary>
    /// Main area: canvas plus a side column with panes (3D preview, inspector). The column can sit left or right and be
    /// resized; each pane can float in its own window (movable, e.g. to a second screen) and be docked again.
    /// </summary>
    public sealed class SideDock : Grid
    {
        public sealed class Pane
        {
            public string Title;
            public Control Content;
            internal DockPanel Root;
            internal Window Float;
            internal Button FloatButton;
            public bool IsFloating => Float != null;
        }

        private readonly Control _canvas;
        private readonly Grid _side = new Grid();
        private readonly GridSplitter _split = new GridSplitter { Width = 5, Background = EditorTheme.WidgetBack, ResizeDirection = GridResizeDirection.Columns };
        private readonly List<Pane> _panes = new List<Pane>();
        private GridLength _sideWidth = new GridLength(380);
        private bool _hidden;

        public IReadOnlyList<Pane> Panes => _panes;
        public bool SideLeft { get; private set; }
        public bool SideVisible => !_hidden && _panes.Any(p => !p.IsFloating);
        public event Action LayoutChanged;

        public SideDock(Control canvas, bool sideLeft, params (string Title, Control Content)[] panes)
        {
            _canvas = canvas;
            SideLeft = sideLeft;
            foreach (var (title, content) in panes) _panes.Add(MakePane(title, content));
            Children.Add(_canvas);
            Children.Add(_split);
            Children.Add(_side);
            Relayout();
        }

        private Pane MakePane(string title, Control content)
        {
            var p = new Pane { Title = title, Content = content };
            var bar = new DockPanel { Background = EditorTheme.WidgetBack, Height = 22 };
            Button B(string text, string tip, Action a)
            {
                var b = new Button { Content = text, FontSize = 11, Padding = new Thickness(6, 0), Height = 20, MinHeight = 0, Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
                ToolTip.SetTip(b, tip);
                b.Click += (s, e) => a();
                DockPanel.SetDock(b, Dock.Right);
                bar.Children.Add(b);
                return b;
            }
            p.FloatButton = B("⧉", "Float in its own window / dock again", () => { if (p.IsFloating) DockPane(p); else FloatPane(p); });
            B("⇄", "Move the side panel to the other side", () => SetSideLeft(!SideLeft));
            bar.Children.Add(new TextBlock { Text = title, FontSize = 11, Foreground = EditorTheme.TextDim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0) });
            DockPanel.SetDock(bar, Dock.Top);
            p.Root = new DockPanel { Children = { bar, content } };
            return p;
        }

        public void SetSideLeft(bool left)
        {
            if (left == SideLeft) return;
            RememberWidth();
            SideLeft = left;
            Relayout();
        }

        public void ToggleSide()
        {
            if (!_panes.Any(p => !p.IsFloating)) { foreach (var p in _panes.ToList()) DockPane(p); _hidden = false; return; }
            RememberWidth();
            _hidden = !_hidden;
            Relayout();
        }

        public void FloatPane(Pane p)
        {
            if (p.IsFloating) { p.Float.Activate(); return; }
            RememberWidth();
            var size = p.Root.Bounds.Size;
            Detach(p.Root);
            var w = new Window
            {
                Title = "Nodus – " + p.Title, Content = p.Root, Icon = AvaloniaEditor.Icon(), Background = EditorTheme.Panel,
                Width = Math.Max(320, size.Width), Height = Math.Max(240, size.Height),
            };
            p.Float = w;
            p.FloatButton.Content = "⇥";
            w.Closing += (s, e) =>
            {
                if (p.Float != w) return;      // DockPane already took the content back
                p.Float = null;
                w.Content = null;
                p.FloatButton.Content = "⧉";
                Relayout();
            };
            if (VisualRoot is Window owner) w.Show(owner); else w.Show();
            Relayout();
        }

        public void DockPane(Pane p)
        {
            if (!p.IsFloating) return;
            var w = p.Float;
            p.Float = null;
            w.Content = null;
            w.Close();
            p.FloatButton.Content = "⧉";
            _hidden = false;
            Relayout();
        }

        private static void Detach(Control c)
        {
            switch (c.Parent)
            {
                case Panel panel: panel.Children.Remove(c); break;
                case ContentControl cc: cc.Content = null; break;
                case Decorator d: d.Child = null; break;
            }
        }

        private void RememberWidth()
        {
            if (!SideVisible) return;
            var col = ColumnDefinitions.Count == 3 ? ColumnDefinitions[SideLeft ? 0 : 2] : null;
            if (col != null && col.ActualWidth > 0) _sideWidth = new GridLength(col.ActualWidth);
        }

        private void Relayout()
        {
            // side column: the docked panes, one above the other with a splitter between
            foreach (var p in _panes.Where(p => !p.IsFloating)) Detach(p.Root);
            _side.Children.Clear();
            _side.RowDefinitions.Clear();
            var docked = _panes.Where(p => !p.IsFloating).ToList();
            for (int i = 0; i < docked.Count; i++)
            {
                if (i > 0)
                {
                    _side.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                    var hs = new GridSplitter { Height = 5, Background = EditorTheme.WidgetBack, ResizeDirection = GridResizeDirection.Rows };
                    SetRow(hs, _side.RowDefinitions.Count - 1);
                    _side.Children.Add(hs);
                }
                _side.RowDefinitions.Add(new RowDefinition(new GridLength(i == 0 ? 3 : 2, GridUnitType.Star)) { MinHeight = 60 });
                SetRow(docked[i].Root, _side.RowDefinitions.Count - 1);
                _side.Children.Add(docked[i].Root);
            }

            ColumnDefinitions.Clear();
            bool show = SideVisible;
            var canvasCol = new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 200 };
            var splitCol = new ColumnDefinition(GridLength.Auto);
            var sideCol = new ColumnDefinition(show ? _sideWidth : new GridLength(0)) { MinWidth = show ? 160 : 0 };
            if (SideLeft) { ColumnDefinitions.Add(sideCol); ColumnDefinitions.Add(splitCol); ColumnDefinitions.Add(canvasCol); }
            else { ColumnDefinitions.Add(canvasCol); ColumnDefinitions.Add(splitCol); ColumnDefinitions.Add(sideCol); }
            SetColumn(_canvas, SideLeft ? 2 : 0);
            SetColumn(_split, 1);
            SetColumn(_side, SideLeft ? 0 : 2);
            _side.IsVisible = _split.IsVisible = show;
            LayoutChanged?.Invoke();
        }
    }
}
