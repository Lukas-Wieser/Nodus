using System;
using Avalonia.Media;

namespace Nodus.Editor.Avalonia
{
    /// <summary>Colours of the cross-platform editor (dark scheme, same category colours as the WPF editor).</summary>
    internal static class EditorTheme
    {
        public static readonly IBrush Background = B("#1E1F22");
        public static readonly IBrush GridMinor = B("#26282C");
        public static readonly IBrush GridMajor = B("#2E3035");
        public static readonly IBrush NodeBody = B("#2B2D31");
        public static readonly IBrush NodeBorder = B("#45484F");
        public static readonly IBrush Selected = B("#F0B232");
        public static readonly IBrush Text = B("#E6E6E6");
        public static readonly IBrush TextDim = B("#9AA0A6");
        public static readonly IBrush PortIn = B("#8AB4F8");
        public static readonly IBrush PortOut = B("#81C995");
        public static readonly IBrush PortMissing = B("#F28B82");
        public static readonly IBrush Wire = B("#9AA0A6");
        public static readonly IBrush WireActive = B("#F0B232");
        public static readonly IBrush Error = B("#E5534B");
        public static readonly IBrush Warning = B("#E3A008");
        public static readonly IBrush Disabled = B("#5F6368");
        public static readonly IBrush WidgetBack = B("#1A1B1E");
        public static readonly IBrush WidgetFill = B("#3D8BFD");
        public static readonly IBrush Panel = B("#25272B");
        public static readonly IBrush SelectionBox = new SolidColorBrush(Color.Parse("#403D8BFD"));

        public static IBrush Header(string category)
        {
            switch (category ?? "")
            {
                case "Params": return B("#4A5568");
                case "Math": return B("#2F6F4E");
                case "Logic":
                case "Logic & Sets": return B("#6B4F2A");
                case "Lists": return B("#5B3E7A");
                case "Sets": return B("#5B3E7A");
                case "Trees": return B("#7A3E5B");
                case "Text": return B("#3E5B7A");
                case "Geometry": return B("#2E6A73");
            }
            if (category.StartsWith("Tekla", StringComparison.Ordinal) || category.StartsWith("FreeCAD", StringComparison.Ordinal) || category.StartsWith("Blender", StringComparison.Ordinal))
                return B("#2E4F7A");
            return B("#3C4043");
        }

        /// <summary>Category colour for the 3D preview (same as the WPF editor).</summary>
        public static Color Accent(string category)
        {
            switch (category ?? "")
            {
                case "Params": return Color.Parse("#3FB68B");
                case "Math": return Color.Parse("#5B8DEF");
                case "Logic":
                case "Logic & Sets": return Color.Parse("#B07CE8");
                case "Lists": return Color.Parse("#33B5C9");
                case "Sets": return Color.Parse("#E0A33B");
                case "Trees": return Color.Parse("#E5793B");
                case "Text": return Color.Parse("#D45D9A");
                case "Geometry": return Color.Parse("#8BC34A");
                case "Tekla Model":
                case "FreeCAD":
                case "Blender": return Color.Parse("#3D8BFD");
                case "Custom": return Color.Parse("#E8C547");
                case "Script": return Color.Parse("#4EC9B0");
                default: return Color.Parse("#8C99A6");
            }
        }

        /// <summary>Small symbol per category (ribbon tabs, fallback icon).</summary>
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

        /// <summary>Order of the ribbon tabs (same as the WPF editor).</summary>
        public static int CategoryOrder(string c)
        {
            switch (c)
            {
                case "Params": return 0;
                case "Math": return 1;
                case "Logic":
                case "Logic & Sets": return 2;
                case "Lists": return 3;
                case "Sets": return 4;
                case "Trees": return 5;
                case "Text": return 6;
                case "Geometry": return 7;
                case "Tekla Model":
                case "FreeCAD":
                case "Blender": return 8;
                case "Tekla Drawing": return 9;
                default: return 10;
            }
        }

        public static Color Mix(Color a, Color b, double t) =>
            Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

        public static IBrush B(string hex) => new SolidColorBrush(Color.Parse(hex));
    }
}
