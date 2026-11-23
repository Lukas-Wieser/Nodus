using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Nodus.Core.Graph;

namespace Nodus.Editor
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            var appDir = AppDomain.CurrentDomain.BaseDirectory;
            TeklaAssemblyResolver.Install(appDir);

            NodeRegistry.Register(typeof(Node).Assembly);                          // Nodus.Core (params, inputs)
            NodeRegistry.Register(typeof(Nodus.Nodes.Standard.AddNode).Assembly);  // standard library
            NodeRegistry.LoadFrom(appDir, "Nodus.*.dll");                          // Nodus.Tekla + further libraries
            var plugins = Path.Combine(appDir, "plugins");
            NodeRegistry.LoadFrom(plugins, "*.dll");

            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.DispatcherUnhandledException += OnUnhandled;
            var win = new MainWindow();
            if (args.Length > 0 && File.Exists(args[0])) win.Loaded += (s, e) => win.OpenFile(args[0]);
            return app.Run(win);
        }

        private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show(e.Exception.ToString(), "Nodus – unexpected error", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }
    }
}
