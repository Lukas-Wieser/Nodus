// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Parametrus.Core.Graph;

namespace Parametrus.Editor
{
    internal static class Theme
    {
        public static SolidColorBrush B(string hex)
        {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            return b;
        }

        /// <summary>Theme brush that can change colour (dark/light mode); not frozen, UI thread only.</summary>
        private static SolidColorBrush M(string hex) => new SolidColorBrush(C(hex));

        public static readonly SolidColorBrush CanvasBackground = M("#1E2227");
        public static readonly SolidColorBrush GridLine = M("#262B31");
        public const string DefaultNodeBody = "#2C323A";
        // node body brushes are not frozen: the body colour can be changed in the settings (UI thread only)
        public static readonly SolidColorBrush NodeBody = new SolidColorBrush(C(DefaultNodeBody));
        public static readonly SolidColorBrush BodyText = new SolidColorBrush(C("#E3E7EC"));
        public static readonly SolidColorBrush BodyTextDim = new SolidColorBrush(C("#9AA5B1"));
        public static readonly SolidColorBrush NodeBorder = M("#46505C");
        public static readonly Brush NodeSelected = B("#4FB0FF");
        public static readonly SolidColorBrush Text = M("#E3E7EC");
        public static readonly SolidColorBrush TextDim = M("#9AA5B1");
        public static readonly SolidColorBrush HeaderOk = M("#3A4452");
        public static readonly Brush HeaderWarning = B("#B5781E");
        public static readonly Brush HeaderError = B("#B23A3A");
        public static readonly Brush HeaderDisabled = B("#555555");
        public static readonly SolidColorBrush HeaderInput = M("#2F5D50");
        public static readonly SolidColorBrush HeaderTekla = M("#2E4F7A");
        public static readonly SolidColorBrush HeaderDrawing = M("#5B3F7A");
        public static readonly SolidColorBrush PortItem = M("#C8D2DC");
        public static readonly Brush PortList = B("#6FC2FF");
        public static readonly Brush PortTree = B("#FFB454");
        public static readonly SolidColorBrush Wire = M("#8C99A6");
        public static readonly Brush WireTree = B("#FFB454");
        public static readonly Brush WireList = B("#6FC2FF");
        public static readonly Brush WireSelected = B("#4FB0FF");
        public static readonly Brush Selection = B("#334FB0FF");
        public static readonly Brush PanelBackground = B("#F4F1D6");
        public static readonly Brush PanelText = B("#202020");
        public static readonly Brush ModifierMark = B("#FFD54F");
        public static readonly SolidColorBrush ChromeBackground = M("#252A30");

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
            if (cat.StartsWith("Tekla", StringComparison.Ordinal) || cat.StartsWith("FreeCAD", StringComparison.Ordinal) || cat.StartsWith("Blender", StringComparison.Ordinal)) return HeaderTekla;
            return HeaderOk;
        }

        public static readonly SolidColorBrush NodeBodyTop = new SolidColorBrush(C("#323942"));

        static Theme()
        {
            ApplyMode(LightChrome(UserSettings.Current));
            if (TryColor(UserSettings.Current.NodeColor, out var c)) SetNodeBody(c);
        }

        /// <summary>Sets the node body colour; the slightly lighter top and the text colours follow.</summary>
        public static void SetNodeBody(Color c)
        {
            byte Up(byte v) => (byte)Math.Min(255, v + 7);
            NodeBody.Color = c;
            NodeBodyTop.Color = Color.FromRgb(Up(c.R), Up(c.G), Up(c.B));
            bool light = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255 > 0.55;
            BodyText.Color = light ? C("#1B1D20") : C("#E3E7EC");
            BodyTextDim.Color = light ? C("#4A525C") : C("#9AA5B1");
        }
        public static readonly Brush HintText = B("#FFB454");
        public static readonly Brush Missing = B("#FF6B6B");
        public static readonly SolidColorBrush FooterBackground = M("#262B31");

        /// <summary>Accent color per library category (left strip and header tint).</summary>
        public static Color Accent(string category)
        {
            switch (category ?? "")
            {
                case "Params": return C("#3FB68B");
                case "Math": return C("#5B8DEF");
                case "Logic":
                case "Logic & Sets": return C("#B07CE8");
                case "Lists": return C("#33B5C9");
                case "Sets": return C("#E0A33B");
                case "Trees": return C("#E5793B");
                case "Text": return C("#D45D9A");
                case "Geometry": return C("#8BC34A");
                case "Tekla Model":
                case "FreeCAD":
                case "Blender": return C("#3D8BFD");
                case "Tekla Drawing": return C("#9C6ADE");
                case "Custom": return C("#E8C547");
                case "Script": return C("#4EC9B0");
                default: return C("#8C99A6");
            }
        }

        /// <summary>Small symbol per category shown in the header.</summary>
        public static string Glyph(string category)
        {
            switch (category ?? "")
            {
                case "Params": return "◆";
                case "Math": return "∑";
                case "Logic":
                case "Logic & Sets": return "≟";
                case "Lists": return "≡";
                case "Sets": return "∪";
                case "Trees": return "⌥";
                case "Text": return "T";
                case "Geometry": return "△";
                case "Tekla Model":
                case "FreeCAD":
                case "Blender": return "▣";
                case "Tekla Drawing": return "▤";
                case "Custom": return "★";
                case "Script": return "{}";
                default: return "●";
            }
        }

        public static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

        public static bool TryColor(string hex, out Color c)
        {
            c = Colors.Black;
            if (string.IsNullOrEmpty(hex)) return false;
            try { c = C(hex); return true; } catch { return false; }
        }

        private static readonly Brush DarkText = B("#1B1D20");
        private static readonly Brush LightText = B("#E3E7EC");

        public const string DarkCanvas = "#1E2227", LightCanvas = "#D4D4D4", LightNodeBody = "#E8E8E8";
        public static bool Light { get; private set; }

        /// <summary>Light chrome in light mode, and in user mode when the canvas colour is light.</summary>
        public static bool LightChrome(UserSettings s)
        {
            if (s.ColorMode == "light") return true;
            if (s.ColorMode != "user" || !TryColor(s.CanvasColor, out var c)) return false;
            return (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255 > 0.55;
        }

        /// <summary>Switches the chrome, header, text, border and wire colours between dark and light mode.</summary>
        public static void ApplyMode(bool light)
        {
            Light = light;
            void S(SolidColorBrush b, string dark, string lite) => b.Color = C(light ? lite : dark);
            S(CanvasBackground, DarkCanvas, LightCanvas);
            S(GridLine, "#262B31", "#C6C6C6");
            S(NodeBorder, "#46505C", "#A4ACB5");
            S(Text, "#E3E7EC", "#1B1D20");
            S(TextDim, "#9AA5B1", "#59626C");
            S(HeaderOk, "#3A4452", "#C3CBD5");
            S(HeaderInput, "#2F5D50", "#A9D3C3");
            S(HeaderTekla, "#2E4F7A", "#AFC7E8");
            S(HeaderDrawing, "#5B3F7A", "#CDB8E6");
            S(PortItem, "#C8D2DC", "#59636E");
            S(Wire, "#8C99A6", "#6E7984");
            S(ChromeBackground, "#252A30", "#EDEDED");
            S(FooterBackground, "#262B31", "#D9D9D9");
        }

        /// <summary>Readable text colour on a background: dark on light colours, light on dark ones.</summary>
        public static Brush TextOn(Color bg)
        {
            double l = (0.2126 * bg.R + 0.7152 * bg.G + 0.0722 * bg.B) / 255;
            return l > 0.55 ? DarkText : LightText;
        }

        /// <summary>Title colour of a node header.</summary>
        public static Brush HeaderText(Node n) =>
            n.State != NodeState.Disabled && TryColor(n.Color, out var c) ? TextOn(c) : Text;

        public static Brush HeaderGradient(Node n)
        {
            Color top, bottom;
            switch (n.State)
            {
                case NodeState.Disabled: top = C("#5A5A5A"); bottom = C("#444444"); break;
                default:
                    if (TryColor(n.Color, out var own)) { top = own; bottom = Mix(own, Colors.Black, 0.18); break; }
                    var a = Accent(n.Info?.Category);
                    top = Light ? Mix(C("#E2E6EB"), a, 0.30) : Mix(C("#3A424D"), a, 0.35);
                    bottom = Light ? Mix(C("#D2D8DF"), a, 0.18) : Mix(C("#2F363F"), a, 0.18);
                    break;
            }
            var g = new LinearGradientBrush(top, bottom, 90);
            g.Freeze();
            return g;
        }

        public static Color Mix(Color a, Color b, double t) =>
            Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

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
