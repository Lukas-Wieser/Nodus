using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Nodus.Core.Graph;
using Nodus.Core.Hosting;
using Nodus.Core.Serialization;

namespace Nodus.Editor.Avalonia
{
    /// <summary>
    /// Start-up of the cross-platform editor (Linux, Windows, macOS). Launchers call <see cref="Run"/> from Main:
    /// <c>AvaloniaEditor.Run(args, new FreeCadHost())</c>.
    /// Arguments: <c>[file.nodus]</c>, <c>--screenshot out.png [file.nodus]</c> (renders the window and exits).
    /// </summary>
    public static class AvaloniaEditor
    {
        internal static string StartFile, ScreenshotFile;

        public static int Run(string[] args, IHostAdapter host)
        {
            Host.Current = host ?? new NoHostAdapter();
            LoadLibraries();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--screenshot" && i + 1 < args.Length) ScreenshotFile = Path.GetFullPath(args[++i]);
                else if (File.Exists(args[i])) StartFile = Path.GetFullPath(args[i]);
            }
            return AppBuilder.Configure<EditorApplication>().UsePlatformDetect().WithInterFont().LogToTrace()
                             .StartWithClassicDesktopLifetime(args);
        }

        public static void LoadLibraries()
        {
            var appDir = AppContext.BaseDirectory;
            NodeRegistry.Register(typeof(Node).Assembly);
            NodeRegistry.Register(typeof(Nodus.Nodes.Standard.AddNode).Assembly);
            NodeRegistry.Register(typeof(Nodus.Scripting.ScriptNode).Assembly);
            NodeRegistry.LoadFrom(appDir, "Nodus.*.dll");
            NodeRegistry.LoadFrom(Path.Combine(appDir, "plugins"), "*.dll");
        }

        /// <summary>Fluent theme + styles of the code editor control (AvaloniaEdit).</summary>
        public static void AddStyles(Application app)
        {
            app.Styles.Add(new FluentTheme());
            app.Styles.Add(new global::Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://Nodus.Editor.Avalonia/"))
            {
                Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml"),
            });
        }

        internal static WindowIcon Icon()
        {
            try
            {
                using (var s = typeof(AvaloniaEditor).Assembly.GetManifestResourceStream("Nodus.Editor.Avalonia.nodus.png"))
                    return s == null ? null : new WindowIcon(new Bitmap(s));
            }
            catch { return null; }
        }
    }

    internal sealed class EditorApplication : Application
    {
        public override void Initialize()
        {
            AvaloniaEditor.AddStyles(this);
            RequestedThemeVariant = ThemeVariant.Dark;
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var win = new MainWindow();
                desktop.MainWindow = win;
                if (AvaloniaEditor.StartFile != null) win.Opened += (s, e) => win.OpenFile(AvaloniaEditor.StartFile, askModelWriters: AvaloniaEditor.ScreenshotFile == null);
                if (AvaloniaEditor.ScreenshotFile != null)
                    win.Opened += (s, e) => DispatcherTimer.RunOnce(() =>
                    {
                        try { win.SaveScreenshot(AvaloniaEditor.ScreenshotFile); Console.WriteLine("Screenshot: " + AvaloniaEditor.ScreenshotFile); }
                        catch (Exception ex) { Console.Error.WriteLine("Screenshot failed: " + ex); }
                        desktop.Shutdown();
                    }, TimeSpan.FromMilliseconds(1500));
            }
            base.OnFrameworkInitializationCompleted();
        }
    }
}
