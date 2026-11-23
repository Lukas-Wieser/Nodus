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
using Nodus.Core.Graph;
using Nodus.Core.Nodes;
using Nodus.Core.Serialization;

namespace Nodus.Editor
{
    internal sealed class MainWindow : Window
    {
        private readonly GraphCanvas _canvas = new GraphCanvas();
        private readonly TextBlock _status = new TextBlock { Foreground = Theme.TextDim, Margin = new Thickness(8, 2, 8, 2) };
        private readonly TextBlock _tekla = new TextBlock { Foreground = Theme.TextDim, Margin = new Thickness(8, 2, 8, 2) };
        private readonly TreeView _library = new TreeView();
        private readonly TextBox _search = new TextBox { Margin = new Thickness(4) };
        private string _file;
        private readonly UserSettings _settings = UserSettings.Load();
        private NodeRibbon _ribbon;
        private FrameworkElement _libraryPanel;

        public static readonly RoutedUICommand RecomputeCmd = new RoutedUICommand("Recompute", "Recompute", typeof(MainWindow), new InputGestureCollection { new KeyGesture(Key.F5) });
        public static readonly RoutedUICommand DuplicateCmd = new RoutedUICommand("Duplicate", "Duplicate", typeof(MainWindow), new InputGestureCollection { new KeyGesture(Key.D, ModifierKeys.Control) });
        public static readonly RoutedUICommand FitCmd = new RoutedUICommand("Zoom to fit", "Fit", typeof(MainWindow), new InputGestureCollection { new KeyGesture(Key.F, ModifierKeys.Control | ModifierKeys.Shift) });
        public static readonly RoutedUICommand ComponentCmd = new RoutedUICommand("Create custom node", "Component", typeof(MainWindow), new InputGestureCollection { new KeyGesture(Key.G, ModifierKeys.Control) });
        public static readonly RoutedUICommand AddCmd = new RoutedUICommand("Add node", "Add", typeof(MainWindow), new InputGestureCollection { new KeyGesture(Key.Space, ModifierKeys.Control) });

        public MainWindow()
        {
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
            ApplyLayoutSettings();
            dock.Children.Add(_canvas);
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
            string text;
            try
            {
                var t = Type.GetType("Nodus.Tekla.TeklaContext, Nodus.Tekla");
                var connected = t != null && (bool)t.GetProperty("IsConnected").GetValue(null);
                var err = connected ? null : t?.GetProperty("LastError")?.GetValue(null) as string;
                text = connected ? "Tekla: connected" : "Tekla: not connected" + (string.IsNullOrEmpty(err) ? "" : " (" + err + ")");
            }
            catch (Exception ex)
            {
                text = "Tekla: not available (" + (ex.InnerException?.Message ?? ex.Message) + ") – see Solution > Tekla diagnostics";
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
            edit.Items.Add(new Separator());
            edit.Items.Add(M("Add _node…", AddCmd, gesture: "Ctrl+Space / double click"));
            menu.Items.Add(edit);

            var view = new MenuItem { Header = "_View", Foreground = Theme.Text };
            view.Items.Add(M("Zoom to _fit", FitCmd, gesture: "Ctrl+Shift+F"));
            menu.Items.Add(view);

            var settings = new MenuItem { Header = "S_ettings", Foreground = Theme.Text };
            var showRibbon = new MenuItem { Header = "Show node _ribbon", IsCheckable = true, IsChecked = _settings.ShowRibbon, Foreground = Brushes.Black };
            showRibbon.Click += (s, e) => { _settings.ShowRibbon = showRibbon.IsChecked; _settings.Save(); ApplyLayoutSettings(); };
            var showTree = new MenuItem { Header = "Show node _tree (sidebar)", IsCheckable = true, IsChecked = _settings.ShowLibraryTree, Foreground = Brushes.Black };
            showTree.Click += (s, e) => { _settings.ShowLibraryTree = showTree.IsChecked; _settings.Save(); ApplyLayoutSettings(); };
            settings.Items.Add(showRibbon);
            settings.Items.Add(showTree);
            settings.Items.Add(new Separator());
            settings.Items.Add(M("Component _folders…", a: EditComponentFolders));
            menu.Items.Add(settings);

            var comp = new MenuItem { Header = "_Components", Foreground = Theme.Text };
            comp.Items.Add(M("_Create custom node from selection…", ComponentCmd, gesture: "Ctrl+G"));
            comp.Items.Add(M("_Edit selected custom node…", a: () =>
            {
                var cn = _canvas.SelectedViews.Select(v => v.Node).OfType<ComponentNode>().FirstOrDefault();
                if (cn != null) ComponentEditing.Edit(_canvas, cn);
                else MessageBox.Show(this, "Select a custom node first (or double-click it).", "Nodus");
            }));
            comp.Items.Add(new Separator());
            comp.Items.Add(M("_Open my component folder", a: () =>
            {
                System.IO.Directory.CreateDirectory(UserSettings.PersonalComponentFolder);
                System.Diagnostics.Process.Start("explorer.exe", "\"" + UserSettings.PersonalComponentFolder + "\"");
            }));
            comp.Items.Add(M("_Reload component library", a: () => { LoadComponents(); _status.Text = $"{ComponentLibrary.All.Count} custom node(s) loaded."; }));
            menu.Items.Add(comp);

            var solve = new MenuItem { Header = "_Solution", Foreground = Theme.Text };
            var auto = new MenuItem { Header = "_Automatic solving", IsCheckable = true, IsChecked = true, Foreground = Brushes.Black };
            auto.Click += (s, e) => { _canvas.AutoSolve = auto.IsChecked; if (auto.IsChecked) _canvas.RequestSolve(); };
            solve.Items.Add(auto);
            solve.Items.Add(M("_Recompute all", RecomputeCmd, gesture: "F5"));
            solve.Items.Add(M("_Check Tekla connection", a: UpdateTeklaStatus));
            solve.Items.Add(M("Tekla _diagnostics…", a: () => { UpdateTeklaStatus(); MessageBox.Show(this, _tekla.Text + "\n\n" + TeklaAssemblyResolver.Diagnostics(), "Tekla diagnostics"); }));
            menu.Items.Add(solve);

            var help = new MenuItem { Header = "_Help", Foreground = Theme.Text };
            help.Items.Add(M("_Shortcuts", a: () => MessageBox.Show(this,
                "Double click / right click on canvas: add node\n" +
                "Drag from port to port: connect (Shift = add, Ctrl = remove)\n" +
                "Right click on port: Collapse / Separate / Compact / Reverse, stored values\n" +
                "Right click on node: rename, matching, enable, inputs, Tekla options\n" +
                "Middle/right drag or Space+drag: pan, wheel: zoom\n" +
                "Ctrl+C/V/D: copy/paste/duplicate, Del: delete, Ctrl+Z/Y: undo/redo, F5: recompute",
                "Nodus", MessageBoxButton.OK, MessageBoxImage.Information)));
            help.Items.Add(M("_About", a: () => MessageBox.Show(this,
                $"Nodus {typeof(MainWindow).Assembly.GetName().Version}\nVisual programming for structural BIM models.\n\nNode libraries:\n" +
                string.Join("\n", NodeRegistry.All.GroupBy(i => i.Library).Select(g => $"  {g.Key}: {g.Count()} nodes")),
                "Nodus", MessageBoxButton.OK, MessageBoxImage.Information)));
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

        private void LoadComponents()
        {
            var errors = ComponentLibrary.LoadFolders(_settings.AllComponentFolders());
            if (errors.Count > 0) _status.Text = "Component warnings: " + string.Join(" | ", errors);
        }

        private void EditComponentFolders()
        {
            var txt = InputDialog.Show(this, "Component folders",
                "Additional folders with custom nodes (*.nodusc), one per line – e.g. a shared company drive.\nYour own folder is always used: " + UserSettings.PersonalComponentFolder,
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
        }

        internal static int CategoryOrder(string c)
        {
            switch (c)
            {
                case "Params": return 0;
                case "Math": return 1;
                case "Logic": return 2;
                case "Lists": return 3;
                case "Sets": return 4;
                case "Trees": return 5;
                case "Text": return 6;
                case "Geometry": return 7;
                case "Tekla Model": return 8;
                case "Tekla Drawing": return 9;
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
            Bind(AddCmd, () => _canvas.ShowQuickAdd(new Point(_canvas.ActualWidth / 2 - 140, _canvas.ActualHeight / 3), _canvas.ViewCenterWorld()));
            InputBindings.Add(new KeyBinding(ApplicationCommands.SaveAs, Key.S, ModifierKeys.Control | ModifierKeys.Shift));
            InputBindings.Add(new KeyBinding(ApplicationCommands.Redo, Key.Z, ModifierKeys.Control | ModifierKeys.Shift));
        }

        private void UpdateTitle()
        {
            Title = $"Nodus – {(_file == null ? "Untitled" : Path.GetFileName(_file))}{(_canvas.IsDirty ? " *" : "")}";
        }

        private bool ConfirmDiscard()
        {
            if (!_canvas.IsDirty) return true;
            var r = MessageBox.Show(this, "Save changes?", "Nodus", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) return false;
            if (r == MessageBoxResult.Yes) return Save(false);
            return true;
        }

        public void OpenFile(string path)
        {
            try
            {
                var res = GraphSerializer.Load(path);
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

        private void Open()
        {
            if (!ConfirmDiscard()) return;
            var dlg = new OpenFileDialog { Filter = "Nodus graph (*.nodus)|*.nodus|All files|*.*" };
            if (dlg.ShowDialog(this) == true) OpenFile(dlg.FileName);
        }

        private bool Save(bool saveAs)
        {
            if (_file == null || saveAs)
            {
                var dlg = new SaveFileDialog { Filter = "Nodus graph (*.nodus)|*.nodus", DefaultExt = GraphSerializer.FileExtension, FileName = _file ?? "graph.nodus" };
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
