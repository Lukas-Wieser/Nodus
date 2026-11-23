using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Nodus.Core.Graph;

namespace Nodus.Editor
{
    internal static class Theme
    {
        public static SolidColorBrush B(string hex)
        {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            return b;
        }

        public static readonly Brush CanvasBackground = B("#1E2227");
        public static readonly Brush GridLine = B("#262B31");
        public static readonly Brush NodeBody = B("#2C323A");
        public static readonly Brush NodeBorder = B("#46505C");
        public static readonly Brush NodeSelected = B("#4FB0FF");
        public static readonly Brush Text = B("#E3E7EC");
        public static readonly Brush TextDim = B("#9AA5B1");
        public static readonly Brush HeaderOk = B("#3A4452");
        public static readonly Brush HeaderWarning = B("#B5781E");
        public static readonly Brush HeaderError = B("#B23A3A");
        public static readonly Brush HeaderDisabled = B("#555555");
        public static readonly Brush HeaderInput = B("#2F5D50");
        public static readonly Brush HeaderTekla = B("#2E4F7A");
        public static readonly Brush HeaderDrawing = B("#5B3F7A");
        public static readonly Brush PortItem = B("#C8D2DC");
        public static readonly Brush PortList = B("#6FC2FF");
        public static readonly Brush PortTree = B("#FFB454");
        public static readonly Brush Wire = B("#8C99A6");
        public static readonly Brush WireTree = B("#FFB454");
        public static readonly Brush WireList = B("#6FC2FF");
        public static readonly Brush WireSelected = B("#4FB0FF");
        public static readonly Brush Selection = B("#334FB0FF");
        public static readonly Brush PanelBackground = B("#F4F1D6");
        public static readonly Brush PanelText = B("#202020");
        public static readonly Brush ModifierMark = B("#FFD54F");
        public static readonly Brush ChromeBackground = B("#252A30");

        public static Brush Header(Node n)
        {
            switch (n.State)
            {
                case NodeState.Error: return HeaderError;
                case NodeState.Warning: return HeaderWarning;
                case NodeState.Disabled: return HeaderDisabled;
            }
            var cat = n.Info?.Category ?? "";
            if (cat == "Params") return HeaderInput;
            if (cat.StartsWith("Tekla Drawing", StringComparison.Ordinal)) return HeaderDrawing;
            if (cat.StartsWith("Tekla", StringComparison.Ordinal)) return HeaderTekla;
            return HeaderOk;
        }

        public static Brush Port(Port p) => p.Access == Access.Tree ? PortTree : p.Access == Access.List ? PortList : PortItem;

        public static void Apply(Control c)
        {
            c.Background = ChromeBackground;
            c.Foreground = Text;
        }
    }

    /// <summary>Minimal modal text input dialog.</summary>
    internal sealed class InputDialog : Window
    {
        private readonly TextBox _box;

        private InputDialog(string title, string prompt, string value, bool multiline)
        {
            Title = title;
            Width = multiline ? 480 : 380;
            Height = multiline ? 380 : 160;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = multiline ? ResizeMode.CanResize : ResizeMode.NoResize;
            Background = Theme.ChromeBackground;

            var grid = new Grid { Margin = new Thickness(10) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var label = new TextBlock { Text = prompt, Foreground = Theme.Text, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap };
            grid.Children.Add(label);

            _box = new TextBox
            {
                Text = value ?? "",
                AcceptsReturn = multiline,
                VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
                FontFamily = new FontFamily("Consolas"),
                VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center,
            };
            if (!multiline) _box.Height = 24;
            Grid.SetRow(_box, 1);
            grid.Children.Add(_box);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var ok = new Button { Content = "OK", Width = 80, IsDefault = !multiline, Margin = new Thickness(0, 0, 6, 0) };
            ok.Click += (s, e) => { DialogResult = true; };
            var cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            Grid.SetRow(buttons, 2);
            grid.Children.Add(buttons);

            Content = grid;
            Loaded += (s, e) => { _box.Focus(); _box.SelectAll(); };
        }

        public static string Show(Window owner, string title, string prompt, string value, bool multiline = false)
        {
            var d = new InputDialog(title, prompt, value, multiline) { Owner = owner };
            return d.ShowDialog() == true ? d._box.Text : null;
        }
    }
}
