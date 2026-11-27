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
using Nodus.Core.Graph;

namespace Nodus.Editor
{
    /// <summary>
    /// Shared editor start-up. The editor is host neutral: the launcher set up their host
    /// (assembly resolving, adapter) and call <see cref="Run"/> from their [STAThread] Main.
    /// </summary>
    public static class Program
    {
        public static int Run(string[] args, Nodus.Core.Hosting.IHostAdapter host)
        {
            Nodus.Core.Hosting.Host.Current = host;
            var appDir = AppDomain.CurrentDomain.BaseDirectory;

            NodeRegistry.Register(typeof(Node).Assembly);                          // Nodus.Core (params, inputs)
            NodeRegistry.Register(typeof(Nodus.Nodes.Standard.AddNode).Assembly);  // standard library
            NodeRegistry.LoadFrom(appDir, "Nodus.*.dll");                          // host library (Nodus.Tekla / Nodus.FreeCAD) + further libraries
            var plugins = Path.Combine(appDir, "plugins");
            NodeRegistry.LoadFrom(plugins, "*.dll");

            // Nodus.exe --selftest <report file>: checks that scripts compile on this PC (no UI, no model changes)
            if (args.Length > 0 && args[0] == "--selftest") return SelfTest(args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "nodus-selftest.txt"));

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
                var sc = g.Add(new Nodus.Scripting.ScriptNode());
                sc.Inputs[0].PersistentData = Nodus.Core.Data.DataTree.FromItem(2.0);
                sc.Inputs[1].PersistentData = Nodus.Core.Data.DataTree.FromItem(3.0);
                g.Solve();
                sb.AppendLine("default script: " + (sc.LastCompile.Ok ? "compiled" : "FAILED " + string.Join(" | ", sc.LastCompile.Errors)) + ", result = " + sc.Outputs[0].Data.FirstItem);
                if (!Equals(sc.Outputs[0].Data.FirstItem, 5.0)) rc = 1;

                var st = g.Add(new Nodus.Nodes.Standard.StairTowerLayoutNode());
                var s2 = g.Add(new Nodus.Scripting.ScriptNode());
                s2.SetScript(Nodus.Scripting.ScriptNode.Template("StairTower"), Nodus.Scripting.ScriptNode.ParseParams(Nodus.Scripting.ScriptNode.StairTowerInputs), Nodus.Scripting.ScriptNode.ParseParams(Nodus.Scripting.ScriptNode.StairTowerOutputs));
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
            MessageBox.Show(e.Exception.ToString(), "Nodus – unexpected error", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }
    }

    /// <summary>Program symbol for all Nodus windows (title bar, task bar, Alt+Tab).</summary>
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
                    using (var st = typeof(AppIcon).Assembly.GetManifestResourceStream("Nodus.Editor.nodus.ico"))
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
