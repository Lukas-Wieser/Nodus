// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Parametrus.Core.Graph;
using Parametrus.Core.Hosting;
using Parametrus.Core.Nodes;
using Parametrus.Core.Serialization;

namespace Parametrus.Editor
{
    internal sealed class MainWindow : Window
    {
        private readonly GraphCanvas _canvas = new GraphCanvas();
        private readonly TextBlock _status = new TextBlock { Foreground = Theme.TextDim, Margin = new Thickness(8, 2, 8, 2) };
        private readonly TextBlock _tekla = new TextBlock { Foreground = Theme.TextDim, Margin = new Thickness(8, 2, 8, 2) };
        private readonly TreeView _library = new TreeView();
        private readonly TextBox _search = new TextBox { Margin = new Thickness(4) };
        private string _file;
        private readonly UserSettings _settings = UserSettings.Current;
        private NodeRibbon _ribbon;
        private FrameworkElement _libraryPanel;
        private PreviewPanel _preview;
        private MenuItem _autoSolveItem;
        private ColumnDefinition _previewColumn, _splitterColumn;
        private GridSplitter _splitter;
        private MenuItem _showPreviewItem;

        public static readonly RoutedUICommand RecomputeCmd = new RoutedUICommand("Recompute", "Recompute", typeof(MainWindow), new InputGestureCollection { new KeyGesture(Key.F5) });
        public static readonly RoutedUICommand DuplicateCmd = new RoutedUICommand("Duplicate", "Duplicate", typeof(MainWindow), new InputGestureCollection { new KeyGesture(Key.D, ModifierKeys.Control) });
        public static readonly RoutedUICommand FitCmd = new RoutedUICommand("Zoom to fit", "Fit", typeof(MainWindow), new InputGestureCollection { new KeyGesture(Key.F, ModifierKeys.Control | ModifierKeys.Shift) });
        public static readonly RoutedUICommand ComponentCmd = new RoutedUICommand("Create custom node", "Component", typeof(MainWindow), new InputGestureCollection { new KeyGesture(Key.G, ModifierKeys.Control | ModifierKeys.Shift) });
        public static readonly RoutedUICommand GroupCmd = new RoutedUICommand("Group", "Group", typeof(MainWindow), new InputGestureCollection { new KeyGesture(Key.G, ModifierKeys.Control) });
        public static readonly RoutedUICommand PreviewCmd = new RoutedUICommand("Preview", "Preview", typeof(MainWindow), new InputGestureCollection { new KeyGesture(Key.F9) });
        public static readonly RoutedUICommand AddCmd = new RoutedUICommand("Add node", "Add", typeof(MainWindow), new InputGestureCollection { new KeyGesture(Key.Space, ModifierKeys.Control) });

        public MainWindow()
        {
            Icon = AppIcon.Image;
            Width = 1400;
            Height = 850;
            Background = Theme.ChromeBackground;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            LoadComponents();
            var dock = new DockPanel();
            var menu = BuildMenu();
            DockPanel.SetDock(menu, Dock.Top);
            dock.Children.Add(menu);

            var statusBar = new StatusBar { Background = Theme.ChromeBackground };
            statusBar.Items.Add(_status);
            statusBar.Items.Add(new Separator());
            statusBar.Items.Add(_tekla);
            DockPanel.SetDock(statusBar, Dock.Bottom);
            dock.Children.Add(statusBar);

            _ribbon = new NodeRibbon(_canvas);
            DockPanel.SetDock(_ribbon, Dock.Top);
            dock.Children.Add(_ribbon);

            _libraryPanel = BuildLibrary();
            DockPanel.SetDock(_libraryPanel, Dock.Left);
            dock.Children.Add(_libraryPanel);
            var work = new Grid();
            work.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _splitterColumn = new ColumnDefinition { Width = GridLength.Auto };
            _previewColumn = new ColumnDefinition { Width = new GridLength(_settings.PreviewWidth), MinWidth = 0 };
            work.ColumnDefinitions.Add(_splitterColumn);
            work.ColumnDefinitions.Add(_previewColumn);
            work.Children.Add(_canvas);
            _splitter = new GridSplitter { Width = 5, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Theme.ChromeBackground, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
            _splitter.DragCompleted += (s, e) => { if (_previewColumn.ActualWidth > 150) { _settings.PreviewWidth = _previewColumn.ActualWidth; _settings.Save(); } };
            Grid.SetColumn(_splitter, 1);
            work.Children.Add(_splitter);
            _preview = new PreviewPanel(_canvas);
            Grid.SetColumn(_preview, 2);
            work.Children.Add(_preview);
            ApplyLayoutSettings();
            if (Math.Abs(_settings.FontScale - 1) > 1e-3) FontSize = 12 * _settings.FontScale;
            dock.Children.Add(work);
            Content = dock;

            Bindings();
            _canvas.Solved += (s, r) => _status.Text = r.ToString();
            _canvas.DirtyChanged += (s, e) => UpdateTitle();
            UpdateTitle();
            Loaded += (s, e) => { _canvas.Focus(); UpdateTeklaStatus(); };
            Activated += (s, e) => UpdateTeklaStatus();

            NodeRegistry.Changed += (s, e) => Dispatcher.BeginInvoke(new Action(FillLibrary));
            var errors = NodeRegistry.LoadErrors;
            if (errors.Count > 0) _status.Text = "Library warnings: " + string.Join(" | ", errors);
        }

        private void UpdateTeklaStatus()
        {
            var host = Host.Current;
            string text;
            try
            {
                var connected = host.CheckConnection(out var detail);
                text = connected ? $"{host.Name}: connected" + (string.IsNullOrEmpty(detail) ? "" : " (" + detail + ")")
                                 : $"{host.Name}: not connected" + (string.IsNullOrEmpty(detail) ? "" : " (" + detail + ")");
            }
            catch (Exception ex)
            {
                text = $"{host.Name}: not available (" + (ex.InnerException?.Message ?? ex.Message) + $") – see Solution > {host.Name} diagnostics";
            }
            _tekla.Text = text;
        }

        private Menu BuildMenu()
        {
            var menu = new Menu { Background = Theme.ChromeBackground, Foreground = Theme.Text, Padding = new Thickness(2) };
            MenuItem M(string header, ICommand cmd = null, Action a = null, string gesture = null)
            {
                var mi = new MenuItem { Header = header, Command = cmd, Foreground = Brushes.Black };
                if (gesture != null) mi.InputGestureText = gesture;
                if (a != null) mi.Click += (s, e) => a();
                return mi;
            }
            var file = new MenuItem { Header = "_File", Foreground = Theme.Text };
            file.Items.Add(M("_New", ApplicationCommands.New));
            file.Items.Add(M("_Open…", ApplicationCommands.Open));
            file.Items.Add(M("_Save", ApplicationCommands.Save));
            file.Items.Add(M("Save _As…", ApplicationCommands.SaveAs, gesture: "Ctrl+Shift+S"));
            file.Items.Add(new Separator());
            file.Items.Add(M("E_xit", a: Close));
            menu.Items.Add(file);

            var edit = new MenuItem { Header = "_Edit", Foreground = Theme.Text };
            edit.Items.Add(M("_Undo", ApplicationCommands.Undo));
            edit.Items.Add(M("_Redo", ApplicationCommands.Redo));
            edit.Items.Add(new Separator());
            edit.Items.Add(M("_Copy", ApplicationCommands.Copy));
            edit.Items.Add(M("_Paste", ApplicationCommands.Paste));
            edit.Items.Add(M("_Duplicate", DuplicateCmd, gesture: "Ctrl+D"));
            edit.Items.Add(M("_Delete", ApplicationCommands.Delete));
            edit.Items.Add(M("Select _All", ApplicationCommands.SelectAll));
            edit.Items.Add(M("_Group selection…", GroupCmd, gesture: "Ctrl+G"));
            var alignHost = new MenuItem { Header = "_Align", Foreground = Brushes.Black };
            alignHost.Items.Add(new MenuItem());   // placeholder, filled on open
            alignHost.SubmenuOpened += (s, e) =>
            {
                if (e.OriginalSource != alignHost) return;
                alignHost.Items.Clear();
                var src = _canvas.AlignMenu();
                foreach (var it in src.Items.Cast<object>().ToList()) { src.Items.Remove(it); if (it is MenuItem mi) mi.Foreground = Brushes.Black; alignHost.Items.Add(it); }
            };
            edit.Items.Add(alignHost);
            edit.Items.Add(new Separator());
            edit.Items.Add(M("Add _node…", AddCmd, gesture: "Ctrl+Space / double click"));
            edit.Items.Add(new Separator());
            edit.Items.Add(M("_Enable/disable selected", a: () => _canvas.ToggleEnabledSelection(), gesture: "Ctrl+E"));
            edit.Items.Add(M("Preview on/off for _selected", a: () => _canvas.TogglePreviewSelection(), gesture: "Ctrl+H"));
            menu.Items.Add(edit);

            var settings = new MenuItem { Header = "S_ettings", Foreground = Theme.Text };
            var showRibbon = new MenuItem { Header = "Show node _ribbon", IsCheckable = true, IsChecked = _settings.ShowRibbon, Foreground = Brushes.Black };
            showRibbon.Click += (s, e) => { _settings.ShowRibbon = showRibbon.IsChecked; _settings.Save(); ApplyLayoutSettings(); };
            var showTree = new MenuItem { Header = "Show node _tree (sidebar)", IsCheckable = true, IsChecked = _settings.ShowLibraryTree, Foreground = Brushes.Black };
            showTree.Click += (s, e) => { _settings.ShowLibraryTree = showTree.IsChecked; _settings.Save(); ApplyLayoutSettings(); };
            _showPreviewItem = new MenuItem { Header = "Show 3D _preview", IsCheckable = true, IsChecked = _settings.ShowPreview, Foreground = Brushes.Black, InputGestureText = "F9" };
            _showPreviewItem.Click += (s, e) => TogglePreview(_showPreviewItem.IsChecked);
            var largeIcons = new MenuItem { Header = "_Large node symbols", IsCheckable = true, IsChecked = _settings.LargeNodeIcons, Foreground = Brushes.Black };
            largeIcons.Click += (s, e) => { _settings.LargeNodeIcons = largeIcons.IsChecked; _settings.Save(); _canvas.ReloadViews(_canvas.SelectedViews.Select(v => v.Node).ToList()); };
            var modeMenu = new MenuItem { Header = "Color _mode", Foreground = Brushes.Black };
            foreach (var (key, label) in new[] { ("dark", "_Dark mode"), ("light", "_Light mode"), ("user", "_User mode") })
            {
                var mi = new MenuItem { Header = label, IsCheckable = true, Tag = key };
                mi.Click += (s, e) => SetColorMode(key);
                modeMenu.Items.Add(mi);
            }
            modeMenu.SubmenuOpened += (s, e) => { foreach (MenuItem mi in modeMenu.Items) mi.IsChecked = (string)mi.Tag == _settings.ColorMode; };
            var bg = M("_Background color…", a: () =>
            {
                var old = _settings.CanvasColor;
                var dlg = new ColorPickerDialog(ParseColor(old), "Background color", c => _canvas.Background = new SolidColorBrush(c),
                                                ParseColor(Theme.Light ? Theme.LightCanvas : Theme.DarkCanvas)) { Owner = this };
                if (dlg.ShowDialog() == true) { ToUserMode(); _settings.UserCanvasColor = ColorPickerDialog.Hex(dlg.Color); SetColorMode("user"); }
                else _canvas.Background = new SolidColorBrush(ParseColor(old));   // undo the live preview
            });
            settings.Items.Add(showRibbon);
            settings.Items.Add(showTree);
            settings.Items.Add(_showPreviewItem);
            settings.Items.Add(new Separator());
            settings.Items.Add(modeMenu);
            settings.Items.Add(largeIcons);
            settings.Items.Add(M("_Text size…", a: EditFontScale));
            settings.Items.Add(bg);
            settings.Items.Add(M("_Node color…", a: () =>
            {
                var old = Theme.NodeBody.Color;
                void Live(Color c) { Theme.SetNodeBody(c); _canvas.ApplyBodyColor(); }
                var dlg = new ColorPickerDialog(old, "Node color", Live, ParseColor(Theme.Light ? Theme.LightNodeBody : Theme.DefaultNodeBody)) { Owner = this };
                if (dlg.ShowDialog() == true) { ToUserMode(); _settings.UserNodeColor = ColorPickerDialog.Hex(dlg.Color); SetColorMode("user"); }
                else Live(old);   // undo the live preview
            }));
            settings.Items.Add(new Separator());
            settings.Items.Add(M("Component _folders…", a: EditComponentFolders));
            menu.Items.Add(settings);

            var comp = new MenuItem { Header = "_Components", Foreground = Theme.Text };
            comp.Items.Add(M("_Create custom node from selection…", ComponentCmd, gesture: "Ctrl+Shift+G"));
            comp.Items.Add(M("_Edit selected custom node…", a: () =>
            {
                var cn = _canvas.SelectedViews.Select(v => v.Node).OfType<ComponentNode>().FirstOrDefault();
                if (cn != null) ComponentEditing.Edit(_canvas, cn);
                else MessageBox.Show(this, "Select a custom node first (or double-click it).", "Parametrus");
            }));
            comp.Items.Add(new Separator());
            comp.Items.Add(M("_Open my component folder", a: () =>
            {
                System.IO.Directory.CreateDirectory(UserSettings.PersonalComponentFolder);
                System.Diagnostics.Process.Start("explorer.exe", "\"" + UserSettings.PersonalComponentFolder + "\"");
            }));
            comp.Items.Add(M("_Reload component library", a: () => { LoadComponents(); _status.Text = $"{ComponentLibrary.All.Count} custom node(s) loaded."; }));
            comp.Items.Add(new Separator());
            comp.Items.Add(M("Zoom to _fit", FitCmd, gesture: "Ctrl+Shift+F"));
            menu.Items.Add(comp);

            var solve = new MenuItem { Header = "_Solution", Foreground = Theme.Text };
            var auto = _autoSolveItem = new MenuItem { Header = "_Automatic solving", IsCheckable = true, IsChecked = true, Foreground = Brushes.Black };
            auto.Click += (s, e) => { _canvas.AutoSolve = auto.IsChecked; if (auto.IsChecked) _canvas.RequestSolve(); };
            solve.Items.Add(auto);
            solve.Items.Add(M("_Recompute all", RecomputeCmd, gesture: "F5"));
            solve.Items.Add(new Separator());
            var hostName = Host.Current.Name;
            void TeklaRun(bool on)
            {
                var (changed, wired) = _canvas.SetTeklaRun(on);
                _status.Text = $"Run {(on ? "on" : "off")} for {changed} {hostName} node(s)" + (wired > 0 ? $", {wired} with a wired Run input unchanged" : "") + " (Delete Objects is never switched).";
            }
            solve.Items.Add(M($"{hostName}: Run _on for all nodes", a: () => TeklaRun(true)));
            solve.Items.Add(M($"{hostName}: Run o_ff for all nodes", a: () => TeklaRun(false)));
            solve.Items.Add(M($"_Check {hostName} connection", a: UpdateTeklaStatus));
            solve.Items.Add(M($"{hostName} _diagnostics…", a: () => { UpdateTeklaStatus(); MessageBox.Show(this, _tekla.Text + "\n\n" + Host.Current.Diagnostics(), $"{hostName} diagnostics"); }));
            foreach (var hc in Host.Current.Commands)
            {
                var cmd = hc;
                var mi = M(cmd.Name, a: () => { var msg = cmd.Execute(); UpdateTeklaStatus(); if (!string.IsNullOrEmpty(msg)) MessageBox.Show(this, msg, Host.Current.AppName); });
                if (cmd.Description != null) mi.ToolTip = cmd.Description;
                solve.Items.Add(mi);
            }
            menu.Items.Add(solve);

            var help = new MenuItem { Header = "_Help", Foreground = Theme.Text };
            help.Items.Add(M("_Shortcuts", a: () => MessageBox.Show(this,
                "Double click / right click on canvas: add node\n" +
                "Drag from port to port: connect (Shift = add, Ctrl = remove)\n" +
                "Right click on port: Collapse / Separate / Compact / Reverse, stored values\n" +
                $"Right click on node: rename, matching, enable, inputs, {Host.Current.Name} options\n" +
                "Middle/right drag or Space+drag: pan, wheel: zoom\n" +
                "Ctrl+C/V/D: copy/paste/duplicate, Del: delete, Ctrl+Z/Y: undo/redo, F5: recompute",
                "Parametrus", MessageBoxButton.OK, MessageBoxImage.Information)));
            help.Items.Add(M("_About", a: () => MessageBox.Show(this,
                $"Parametrus {typeof(MainWindow).Assembly.GetName().Version}\nVisual programming for structural BIM models.\n\nNode libraries:\n" +
                string.Join("\n", NodeRegistry.All.GroupBy(i => i.Library).Select(g => $"  {g.Key}: {g.Count()} nodes")),
                "Parametrus", MessageBoxButton.OK, MessageBoxImage.Information)));
            menu.Items.Add(help);
            return menu;
        }

        private FrameworkElement BuildLibrary()
        {
            var panel = new DockPanel { Width = 250, Background = Theme.ChromeBackground };
            var label = new TextBlock { Text = "Nodes", Foreground = Theme.Text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 6, 6, 0) };
            DockPanel.SetDock(label, Dock.Top);
            DockPanel.SetDock(_search, Dock.Top);
            panel.Children.Add(label);
            panel.Children.Add(_search);
            _library.Background = Theme.ChromeBackground;
            _library.BorderThickness = new Thickness(0);
            panel.Children.Add(_library);
            _search.TextChanged += (s, e) => FillLibrary();
            FillLibrary();

            Point start = default;
            _library.PreviewMouseLeftButtonDown += (s, e) => start = e.GetPosition(null);
            _library.PreviewMouseMove += (s, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed) return;
                var d = e.GetPosition(null) - start;
                if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
                if (_library.SelectedItem is TreeViewItem ti && ti.Tag is NodeInfo info)
                    DragDrop.DoDragDrop(_library, new DataObject(typeof(NodeInfo), info), DragDropEffects.Copy);
            };
            _library.MouseDoubleClick += (s, e) =>
            {
                if (_library.SelectedItem is TreeViewItem ti && ti.Tag is NodeInfo info)
                    _canvas.AddNode(info, _canvas.ViewCenterWorld());
            };
            return new Border { BorderBrush = Theme.NodeBorder, BorderThickness = new Thickness(0, 0, 1, 0), Child = panel };
        }

        private void FillLibrary()
        {
            _library.Items.Clear();
            var filter = _search.Text;
            foreach (var cat in NodeRegistry.Search(filter).GroupBy(i => i.Category).OrderBy(g => CategoryOrder(g.Key)).ThenBy(g => g.Key))
            {
                var ci = new TreeViewItem { Header = cat.Key, Foreground = Theme.Text, IsExpanded = !string.IsNullOrWhiteSpace(filter), FontWeight = FontWeights.SemiBold };
                foreach (var sub in cat.GroupBy(i => i.Subcategory))
                {
                    var parent = ci;
                    if (!string.IsNullOrEmpty(sub.Key))
                    {
                        parent = new TreeViewItem { Header = sub.Key, Foreground = Theme.TextDim, IsExpanded = !string.IsNullOrWhiteSpace(filter), FontWeight = FontWeights.Normal };
                        ci.Items.Add(parent);
                    }
                    foreach (var n in sub)
                    {
                        var hp = new StackPanel { Orientation = Orientation.Horizontal };
                        var ic = NodeIcons.Create(n, new SolidColorBrush(Theme.Mix(Theme.Accent(n.Category), Colors.White, 0.3)), 14);
                        ic.Margin = new Thickness(0, 0, 6, 0);
                        hp.Children.Add(ic);
                        hp.Children.Add(new TextBlock { Text = n.Name });
                        var item = new TreeViewItem { Header = hp, Tag = n, Foreground = Theme.Text, FontWeight = FontWeights.Normal, ToolTip = new ToolTip() };
                        var nn = n;
                        item.ToolTipOpening += (o, e) => { Node sample = null; try { sample = NodeRegistry.Create(nn.Id); } catch { } ((ToolTip)item.ToolTip).Content = NodeHelp.Build(nn, sample, false); };
                        ToolTipService.SetShowDuration(item, 60000);
                        parent.Items.Add(item);
                    }
                }
                _library.Items.Add(ci);
            }
        }

        private static Color ParseColor(string hex)
        {
            try { return (Color)ColorConverter.ConvertFromString(hex); }
            catch { return (Color)ColorConverter.ConvertFromString(UserSettings.DefaultCanvasColor); }
        }

        /// <summary>Dark/light mode: also resets canvas and node colour to the colours of the mode.</summary>
        /// <summary>A colour picked in dark/light mode switches to user mode; the other colour starts from the current one.</summary>
        private void ToUserMode()
        {
            if (_settings.ColorMode == "user") return;
            _settings.UserCanvasColor = _settings.CanvasColor;
            _settings.UserNodeColor = _settings.NodeColor;
        }

        /// <summary>Dark, light or user mode; user mode restores the own colours.</summary>
        private void SetColorMode(string mode)
        {
            _settings.ColorMode = mode;
            _settings.CanvasColor = mode == "light" ? Theme.LightCanvas : mode == "user" ? _settings.UserCanvasColor : Theme.DarkCanvas;
            _settings.NodeColor = mode == "light" ? Theme.LightNodeBody : mode == "user" ? _settings.UserNodeColor : Theme.DefaultNodeBody;
            _settings.Save();
            Theme.ApplyMode(Theme.LightChrome(_settings));
            Theme.SetNodeBody(ParseColor(_settings.NodeColor));
            ApplyLayoutSettings();
            _canvas.ReloadViews(_canvas.SelectedViews.Select(v => v.Node).ToList());
        }

        private void TogglePreview(bool show)
        {
            _settings.ShowPreview = show;
            _settings.Save();
            ApplyLayoutSettings();
        }

        private void LoadComponents()
        {
            var errors = ComponentLibrary.LoadFolders(_settings.AllComponentFolders());
            if (errors.Count > 0) _status.Text = "Component warnings: " + string.Join(" | ", errors);
        }

        private void EditComponentFolders()
        {
            var txt = InputDialog.Show(this, "Component folders",
                "Additional folders with custom nodes (*.prmtrsc), one per line – e.g. a shared company drive.\nYour own folder is always used: " + UserSettings.PersonalComponentFolder,
                string.Join(Environment.NewLine, _settings.ComponentFolders), true);
            if (txt == null) return;
            _settings.ComponentFolders = txt.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            _settings.Save();
            LoadComponents();
        }

        private void ApplyLayoutSettings()
        {
            if (_ribbon != null) _ribbon.Visibility = _settings.ShowRibbon ? Visibility.Visible : Visibility.Collapsed;
            if (_libraryPanel != null) _libraryPanel.Visibility = _settings.ShowLibraryTree ? Visibility.Visible : Visibility.Collapsed;
            if (_preview != null)
            {
                _preview.Visibility = _splitter.Visibility = _settings.ShowPreview ? Visibility.Visible : Visibility.Collapsed;
                _previewColumn.Width = _settings.ShowPreview ? new GridLength(Math.Max(200, _settings.PreviewWidth)) : new GridLength(0);
            }
            if (_showPreviewItem != null) _showPreviewItem.IsChecked = _settings.ShowPreview;
            _canvas.Background = new SolidColorBrush(ParseColor(_settings.CanvasColor));
        }

        internal static int CategoryOrder(string c)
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
                case "Tekla Model": return 8;
                case "Tekla Drawing": return 9;
                case "FreeCAD":
                case "Blender": return 8;
                default: return 10;
            }
        }

        private void Bindings()
        {
            void Bind(ICommand cmd, Action a) => CommandBindings.Add(new CommandBinding(cmd, (s, e) => { if (!(Keyboard.FocusedElement is TextBox) || cmd == ApplicationCommands.Save || cmd == ApplicationCommands.Open || cmd == ApplicationCommands.New) a(); else e.Handled = false; }));
            Bind(ApplicationCommands.New, () => { if (ConfirmDiscard()) { _canvas.NewGraph(); _file = null; UpdateTitle(); } });
            Bind(ApplicationCommands.Open, Open);
            Bind(ApplicationCommands.Save, () => Save(false));
            Bind(ApplicationCommands.SaveAs, () => Save(true));
            Bind(ApplicationCommands.Undo, _canvas.Undo);
            Bind(ApplicationCommands.Redo, _canvas.Redo);
            Bind(ApplicationCommands.Copy, _canvas.CopySelection);
            Bind(ApplicationCommands.Paste, () => _canvas.Paste());
            Bind(ApplicationCommands.Delete, _canvas.DeleteSelection);
            Bind(ApplicationCommands.SelectAll, _canvas.SelectAll);
            Bind(DuplicateCmd, _canvas.Duplicate);
            Bind(RecomputeCmd, _canvas.Recompute);
            Bind(FitCmd, _canvas.ZoomToFit);
            Bind(ComponentCmd, () => ComponentEditing.CreateFromSelection(_canvas));
            Bind(GroupCmd, _canvas.GroupSelection);
            Bind(PreviewCmd, () => TogglePreview(!_settings.ShowPreview));
            Bind(AddCmd, () => _canvas.ShowQuickAdd(new Point(_canvas.ActualWidth / 2 - 140, _canvas.ActualHeight / 3), _canvas.ViewCenterWorld()));
            InputBindings.Add(new KeyBinding(ApplicationCommands.SaveAs, Key.S, ModifierKeys.Control | ModifierKeys.Shift));
            InputBindings.Add(new KeyBinding(ApplicationCommands.Redo, Key.Z, ModifierKeys.Control | ModifierKeys.Shift));
        }

        private void UpdateTitle()
        {
            Title = $"{Host.Current.AppName} – {(_file == null ? "Untitled" : Path.GetFileName(_file))}{(_canvas.IsDirty ? " *" : "")}";
        }

        private bool ConfirmDiscard()
        {
            if (!_canvas.IsDirty) return true;
            var r = MessageBox.Show(this, "Save changes?", "Parametrus", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) return false;
            if (r == MessageBoxResult.Yes) return Save(false);
            return true;
        }

        public void OpenFile(string path)
        {
            try
            {
                var res = GraphSerializer.Load(path);
                var scripts = ScriptEditing.FindScripts(res.Graph);
                if (scripts.Count > 0 &&
                    MessageBox.Show(this, $"This file contains {scripts.Count} C# script node(s).\n\nScripts run with full rights on this PC and can change files and the {Host.Current.Name} model. " +
                                          "Only run them if you trust the source of the file.\n\nRun the scripts?", "Parametrus – scripts in file",
                                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                    foreach (var sn in scripts) sn.Blocked = true;
                // Tekla nodes with Run on would change the open model as soon as the file solves: ask once
                int tekla = CountTeklaWriters(res.Graph);
                if (tekla > 0)
                {
                    var run = MessageBox.Show(this, $"This file creates or changes objects in the open {Host.Current.Name} model ({tekla} {Host.Current.Name} node(s) with Run on).\n\n" +
                                                    "Solve it now?\n\nNo = open with automatic solving switched off; press F5 or switch it on (Solution menu) to create the objects.",
                                              $"Parametrus – {Host.Current.Name} objects", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
                    SetAutoSolve(run);
                    if (!run) _status.Text = $"Automatic solving is off – nothing was created in {Host.Current.Name}. F5 = solve now.";
                }
                _canvas.LoadGraph(res.Graph);
                _canvas.IsDirty = false;
                _file = path;
                UpdateTitle();
                if (res.Warnings.Count > 0)
                    MessageBox.Show(this, string.Join("\n", res.Warnings), "Loaded with warnings", MessageBoxButton.OK, MessageBoxImage.Warning);
                Dispatcher.BeginInvoke(new Action(_canvas.ZoomToFit), System.Windows.Threading.DispatcherPriority.Loaded);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Open failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ApplyFontScale()
        {
            FontSize = 12 * _settings.FontScale;   // menus, ribbon, dialogs (where no own size is set)
            _canvas.ReloadViews(_canvas.SelectedViews.Select(v => v.Node).ToList());
        }

        /// <summary>Slider for the general text size with live preview.</summary>
        private void EditFontScale()
        {
            var old = _settings.FontScale;
            var win = new Window { Title = "Text size", Owner = this, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var panel = new StackPanel { Margin = new Thickness(12) };
            var label = new TextBlock { Margin = new Thickness(0, 0, 0, 6) };
            var slider = new Slider { Minimum = 70, Maximum = 200, Value = old * 100, Width = 300, TickFrequency = 10, IsSnapToTickEnabled = true, TickPlacement = System.Windows.Controls.Primitives.TickPlacement.BottomRight };
            void Show() => label.Text = $"Text size: {slider.Value:0} %";
            Show();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            timer.Tick += (s, e) => { timer.Stop(); _settings.FontScale = slider.Value / 100; ApplyFontScale(); };
            slider.ValueChanged += (s, e) => { Show(); timer.Stop(); timer.Start(); };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            var reset = new Button { Content = "100 %", Width = 70, Margin = new Thickness(0, 0, 6, 0) };
            reset.Click += (s, e) => slider.Value = 100;
            var ok = new Button { Content = "OK", Width = 70, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
            ok.Click += (s, e) => win.DialogResult = true;
            var cancel = new Button { Content = "Cancel", Width = 70, IsCancel = true };
            buttons.Children.Add(reset); buttons.Children.Add(ok); buttons.Children.Add(cancel);
            panel.Children.Add(label); panel.Children.Add(slider); panel.Children.Add(buttons);
            win.Content = panel;
            bool accepted = win.ShowDialog() == true;
            timer.Stop();
            _settings.FontScale = accepted ? slider.Value / 100 : old;
            _settings.Save();
            ApplyFontScale();
        }

        private void SetAutoSolve(bool on)
        {
            _canvas.AutoSolve = on;
            if (_autoSolveItem != null) _autoSolveItem.IsChecked = on;
        }

        /// <summary>Tekla nodes (also inside custom nodes) whose "Run" input is connected or switched on.</summary>
        private static int CountTeklaWriters(NodeGraph g, int depth = 0)
        {
            int count = 0;
            foreach (var n in g.Nodes)
            {
                if (n is ComponentNode cn && cn.InnerGraph != null && depth < 20) { count += CountTeklaWriters(cn.InnerGraph, depth + 1); continue; }
                if (!n.Enabled || !Host.Current.IsModelWriter(n)) continue;
                var run = n.Inputs.FirstOrDefault(i => i.Name == "Run");
                if (run == null) continue;
                if (run.Sources.Count > 0 || (run.PersistentData != null && run.PersistentData.AllData().Any(v => v is bool b && b))) count++;
            }
            return count;
        }

        private void Open()
        {
            if (!ConfirmDiscard()) return;
            var dlg = new OpenFileDialog { Filter = "Parametrus graph (*.prmtrs;*.nodus)|*.prmtrs;*.nodus|All files|*.*" };
            if (dlg.ShowDialog(this) == true) OpenFile(dlg.FileName);
        }

        private bool Save(bool saveAs)
        {
            if (_file == null || saveAs)
            {
                var dlg = new SaveFileDialog { Filter = "Parametrus graph (*.prmtrs)|*.prmtrs", DefaultExt = GraphSerializer.FileExtension, FileName = _file ?? "graph.prmtrs" };
                if (dlg.ShowDialog(this) != true) return false;
                _file = dlg.FileName;
            }
            try
            {
                GraphSerializer.Save(_canvas.Graph, _file);
                _canvas.IsDirty = false;
                UpdateTitle();
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Save failed", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (!ConfirmDiscard()) e.Cancel = true;
        }
    }
}
