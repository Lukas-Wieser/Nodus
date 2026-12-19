// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.


using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using Xunit;

namespace Parametrus.Editor.Avalonia.Tests
{
    /// <summary>The XAML frame UI: designer constructors, theme resources, live colour mode switch.</summary>
    public class XamlViewTests
    {
        private static void Shot(Window w, string name)
        {
            var dir = System.Environment.GetEnvironmentVariable("PARAMETRUS_SCREENSHOTS");
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            var frame = w.CaptureRenderedFrame();
            if (!string.IsNullOrEmpty(dir) && frame != null) frame.Save(System.IO.Path.Combine(dir, name));
        }

        private static Window Host(Control c) => new Window { Content = c, SizeToContent = SizeToContent.WidthAndHeight };

        [AvaloniaFact]
        public void Designer_constructors_create_every_view()
        {
            // what the XAML designer does: parameterless constructors with sample data
            var windows = new Window[]
            {
                new HostPickerWindow(), new DialogWindow(), new AddNodeWindow(), new ComponentPropertiesDialog(), new ComponentEditorWindow(),
                Host(new CustomColorsView()), Host(new PreviewColorsView()), Host(new UiSizesView()), Host(new ShortcutsView()), Host(new ColorPaletteView()), Host(new PaneHeader()),
            };
            foreach (var w in windows)
            {
                w.Show();
                Shot(w, "xaml-" + (w.Content is Control c && w.GetType() == typeof(Window) ? c.GetType().Name : w.GetType().Name) + ".png");
                Assert.True(w.GetVisualDescendants().Any());
                if (w is ComponentEditorWindow ce) ce.Canvas.IsDirty = false;
                w.Close();
            }
        }

        [AvaloniaFact]
        public void Component_editor_panes_can_be_closed_and_reopened()
        {
            // closing the panes saves the layout in the user's app.json: start from the default layout and restore the user's afterwards
            var savedLayout = AvaloniaEditor.ReadSetting("componentPanelLayout");
            AvaloniaEditor.WriteSetting("componentPanelLayout", null);
            try { PanesCanBeClosedAndReopened(); }
            finally { AvaloniaEditor.WriteSetting("componentPanelLayout", savedLayout); }
        }

        private static void PanesCanBeClosedAndReopened()
        {
            var w = new ComponentEditorWindow();
            w.Show();
            var menu = w.GetVisualDescendants().OfType<Menu>().Single();
            Assert.Contains(menu.Items.OfType<MenuItem>(), m => (m.Header as string) == "_View");
            var close = w.GetVisualDescendants().OfType<Button>().Where(b => (b.Content as string) == "\u2715").ToList();
            Assert.Equal(2, close.Count);
            Assert.All(close, b => Assert.True(b.IsVisible));
            close[0].RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            close[1].RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Shot(w, "component-editor-panes-closed.png");
            Assert.DoesNotContain(w.GetVisualDescendants().OfType<InspectorPanel>(), i => i.IsEffectivelyVisible);
            w.Canvas.IsDirty = false;
            w.Close();
        }

        [AvaloniaFact]
        public void Host_picker_lists_hosts_and_starts_with_the_ticked_ones()
        {
            IReadOnlyList<HostOption> picked = null;
            var w = new HostPickerWindow(DesignData.Hosts, "freecad,blender", o => picked = o);
            w.Show();
            var buttons = w.GetVisualDescendants().OfType<ToggleButton>().Where(b => b.Classes.Contains("host")).ToList();
            Assert.Equal(3, buttons.Count);
            Assert.False(buttons[2].IsEnabled);                       // unavailable host
            Assert.True(buttons[1].IsChecked == true);                 // last choice is preselected
            Assert.False(buttons[0].IsChecked == true);
            var start = w.GetVisualDescendants().OfType<Button>().First(b => b.Name == "StartButton");
            start.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(new[] { "freecad" }, picked?.Select(h => h.Id).ToArray());
        }

        [AvaloniaFact]
        public void Theme_resources_follow_the_colour_mode()
        {
            var app = Application.Current;
            Assert.True(app.TryGetResource("Parametrus.Panel", null, out var panel));
            Assert.IsAssignableFrom<ISolidColorBrush>(panel);
            Assert.True(app.TryGetResource("Parametrus.RibbonButtonHeight", null, out var h));
            Assert.Equal(System.Math.Ceiling(System.Math.Max(UiSettings.RibbonIconSize + 6, UiSettings.RibbonFontSize * 1.8)), (double)h);

            var win = new MainWindow { Width = 900, Height = 500 };
            win.Show();
            var ribbon = win.Ribbon;
            try
            {
                ColorSettings.Preview("light", ColorSettings.UserCanvas, ColorSettings.UserNode, ColorSettings.UserRibbon);
                Assert.Equal(Color.Parse("#EDEDED"), ((ISolidColorBrush)ribbon.Background).Color);   // Light dictionary of ParametrusTheme.axaml
                ColorSettings.Preview("dark", ColorSettings.UserCanvas, ColorSettings.UserNode, ColorSettings.UserRibbon);
                Assert.Equal(Color.Parse("#25272B"), ((ISolidColorBrush)ribbon.Background).Color);
            }
            finally
            {
                ColorSettings.Preview("dark", ColorSettings.UserCanvas, ColorSettings.UserNode, ColorSettings.UserRibbon);
                win.GetVisualDescendants().OfType<GraphCanvas>().Single().IsDirty = false;
                win.Close();
            }
        }
    }
}
