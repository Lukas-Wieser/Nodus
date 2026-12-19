// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using Parametrus.Core.Graph;

namespace Parametrus.Editor
{
    /// <summary>
    /// Shared editor start-up. The editor is host neutral: the launcher set up their host
    /// (assembly resolving, adapter) and call <see cref="Run"/> from their [STAThread] Main.
    /// </summary>
    public static class Program
    {
        public static int Run(string[] args, Parametrus.Core.Hosting.IHostAdapter host)
        {
            Parametrus.Core.Compat.LegacyNames.MigrateAppData();
            Parametrus.Core.Hosting.Host.Current = host;
            var appDir = AppDomain.CurrentDomain.BaseDirectory;

            NodeRegistry.Register(typeof(Node).Assembly);                          // Parametrus.Core (params, inputs)
            NodeRegistry.Register(typeof(Parametrus.Nodes.Standard.AddNode).Assembly);  // standard library
            NodeRegistry.LoadFrom(appDir, "Parametrus.*.dll");                          // host library (Parametrus.Tekla / Parametrus.FreeCAD) + further libraries
            var plugins = Path.Combine(appDir, "plugins");
            NodeRegistry.LoadFrom(plugins, "*.dll");

            // Parametrus.exe --selftest <report file>: checks that scripts compile on this PC (no UI, no model changes)
            if (args.Length > 0 && args[0] == "--selftest") return SelfTest(args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "parametrus-selftest.txt"));

            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            AppIcon.Register();
            app.DispatcherUnhandledException += OnUnhandled;
            var win = new MainWindow();
            if (args.Length > 0 && File.Exists(args[0])) win.Loaded += (s, e) => win.OpenFile(args[0]);
            return app.Run(win);
        }

        private static int SelfTest(string report)
        {
            var sb = new System.Text.StringBuilder();
            int rc = 0;
            try
            {
                var g = new NodeGraph();
                var sc = g.Add(new Parametrus.Scripting.ScriptNode());
                sc.Inputs[0].PersistentData = Parametrus.Core.Data.DataTree.FromItem(2.0);
                sc.Inputs[1].PersistentData = Parametrus.Core.Data.DataTree.FromItem(3.0);
                g.Solve();
                sb.AppendLine("default script: " + (sc.LastCompile.Ok ? "compiled" : "FAILED " + string.Join(" | ", sc.LastCompile.Errors)) + ", result = " + sc.Outputs[0].Data.FirstItem);
                if (!Equals(sc.Outputs[0].Data.FirstItem, 5.0)) rc = 1;

                var st = g.Add(new Parametrus.Nodes.Standard.StairTowerLayoutNode());
                var s2 = g.Add(new Parametrus.Scripting.ScriptNode());
                s2.SetScript(Parametrus.Scripting.ScriptNode.Template("StairTower"), Parametrus.Scripting.ScriptNode.ParseParams(Parametrus.Scripting.ScriptNode.StairTowerInputs), Parametrus.Scripting.ScriptNode.ParseParams(Parametrus.Scripting.ScriptNode.StairTowerOutputs));
                for (int i = 0; i < st.Inputs.Count; i++) s2.Inputs[i].PersistentData = st.Inputs[i].PersistentData;
                g.Solve();
                bool same = Enumerable.Range(0, st.Outputs.Count).All(o => st.Outputs[o].Data.ToDisplayString(5000, 5000) == s2.Outputs[o].Data.ToDisplayString(5000, 5000));
                sb.AppendLine("stair tower script: " + (s2.LastCompile.Ok ? "compiled" : "FAILED " + string.Join(" | ", s2.LastCompile.Errors)) + ", same result as node = " + same);
                if (!same) rc = 1;
                foreach (var m in s2.Messages) sb.AppendLine("  " + m);
            }
            catch (Exception ex) { sb.AppendLine("EXCEPTION " + ex); rc = 2; }
            File.WriteAllText(report, sb.ToString());
            return rc;
        }

        private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show(e.Exception.ToString(), "Parametrus – unexpected error", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }
    }

    /// <summary>Program symbol for all Parametrus windows (title bar, task bar, Alt+Tab).</summary>
    internal static class AppIcon
    {
        private static System.Windows.Media.ImageSource _icon;

        public static System.Windows.Media.ImageSource Image
        {
            get
            {
                if (_icon != null) return _icon;
                try
                {
                    using (var st = typeof(AppIcon).Assembly.GetManifestResourceStream("Parametrus.Editor.parametrus.ico"))
                    {
                        if (st == null) return null;
                        var dec = new System.Windows.Media.Imaging.IconBitmapDecoder(st, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                        var best = dec.Frames.OrderByDescending(f => f.PixelWidth).First();
                        best.Freeze();
                        _icon = best;
                    }
                }
                catch { }
                return _icon;
            }
        }

        public static void Register()
        {
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, e) =>
            {
                if (s is Window w && w.Icon == null && Image != null) w.Icon = Image;
            }));
        }
    }
}
