// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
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

        /// <summary>Host programs of the combined app (null when started for one host only).</summary>
        public static IReadOnlyList<HostOption> Hosts { get; private set; }
        public static HostOption ActiveHost { get; private set; }

        /// <summary>Editor for one host program.</summary>
        public static int Run(string[] args, IHostAdapter host)
        {
            Host.Current = host ?? new NoHostAdapter();
            LoadLibraries();
            return Start(args);
        }

        /// <summary>
        /// Combined app: the host comes from <c>--host id</c> (used by a restart), else the user picks it in the start window
        /// shown at every start (the last choice, AppData/Nodus/app.json, is preselected). Only the active host's node library is loaded. Switching restarts the app.
        /// </summary>
        public static int Run(string[] args, IReadOnlyList<HostOption> hosts)
        {
            Hosts = hosts;
            string wanted = null;
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--host") wanted = args[i + 1];
            var opt = hosts.FirstOrDefault(h => string.Equals(h.Id, wanted, StringComparison.OrdinalIgnoreCase) && h.Unavailable == null);
            if (opt == null && ScreenshotRequested(args)) opt = hosts.FirstOrDefault(h => string.Equals(h.Id, ReadSetting("host"), StringComparison.OrdinalIgnoreCase) && h.Unavailable == null);
            if (opt == null && hosts.Count(h => h.Unavailable == null) == 1) opt = hosts.First(h => h.Unavailable == null);
            if (opt != null) Activate(opt);
            return Start(args.Where((a, i) => a != "--host" && (i == 0 || args[i - 1] != "--host")).ToArray());
        }

        private static bool ScreenshotRequested(string[] args) => args.Contains("--screenshot");

        private static int Start(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--screenshot" && i + 1 < args.Length) ScreenshotFile = Path.GetFullPath(args[++i]);
                else if (File.Exists(args[i])) StartFile = Path.GetFullPath(args[i]);
            }
            return BuildApp().StartWithClassicDesktopLifetime(args);
        }

        /// <summary>Makes <paramref name="opt"/> the host: creates its adapter, loads the node libraries, remembers the choice.</summary>
        public static void Activate(HostOption opt)
        {
            ActiveHost = opt;
            Host.Current = opt.Create();
            var others = new HashSet<string>(Hosts.Where(h => h != opt).SelectMany(h => h.Libraries), StringComparer.OrdinalIgnoreCase);
            LoadLibraries(others);
            WriteSetting("host", opt.Id);
        }

        /// <summary>Starts a new instance with another host (and the given file) and closes this one.</summary>
        public static void Restart(string hostId, string file)
        {
            var exe = Process.GetCurrentProcess().MainModule?.FileName;
            if (exe == null) return;
            WriteSetting("host", hostId);
            var args = "--host " + hostId + (file != null ? " \"" + file + "\"" : "");
            if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                args = "\"" + Assembly.GetEntryAssembly()?.Location + "\" " + args;
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false });
        }

        public static void LoadLibraries() => LoadLibraries(null);

        /// <summary>Standard libraries, Nodus.*.dll next to the program (except <paramref name="skip"/>, the other hosts' libraries) and plugins.</summary>
        public static void LoadLibraries(ICollection<string> skip)
        {
            var appDir = AppContext.BaseDirectory;
            NodeRegistry.Register(typeof(Node).Assembly);
            NodeRegistry.Register(typeof(Nodus.Nodes.Standard.AddNode).Assembly);
            NodeRegistry.Register(typeof(Nodus.Scripting.ScriptNode).Assembly);
            if (Host.Current != null && !(Host.Current is NoHostAdapter)) NodeRegistry.Register(Host.Current.GetType().Assembly);
            foreach (var file in Directory.GetFiles(appDir, "Nodus.*.dll"))
            {
                if (skip != null && skip.Contains(Path.GetFileName(file))) continue;
                try { NodeRegistry.Register(Assembly.LoadFrom(file)); } catch { /* reported by the registry */ }
            }
            NodeRegistry.LoadFrom(Path.Combine(appDir, "plugins"), "*.dll");
        }

        private static string SettingsFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nodus", "app.json");

        public static string ReadSetting(string key)
        {
            try { return File.Exists(SettingsFile) ? (string)JsonNode.Parse(File.ReadAllText(SettingsFile))?[key] : null; }
            catch { return null; }
        }

        public static void WriteSetting(string key, string value)
        {
            try
            {
                var o = (File.Exists(SettingsFile) ? JsonNode.Parse(File.ReadAllText(SettingsFile)) as JsonObject : null) ?? new JsonObject();
                o[key] = value;
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile));
                File.WriteAllText(SettingsFile, o.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        /// <summary>
        /// The editor application (App.axaml). Launchers expose it as <c>public static AppBuilder BuildAvaloniaApp()</c>
        /// so that the XAML designer of Visual Studio / Rider can show the windows of this library.
        /// </summary>
        public static AppBuilder BuildApp()
        {
            var builder = AppBuilder.Configure<EditorApplication>().UsePlatformDetect().WithInterFont().LogToTrace()
                                    // Linux: menus and tooltips inside the window instead of own X11 windows (those show black for a moment, e.g. in VMs)
                                    .With(new X11PlatformOptions { OverlayPopups = Environment.GetEnvironmentVariable("NODUS_X11_POPUP_WINDOWS") != "1" });
#if HOTAVALONIA_ENABLE
            builder = HotAvalonia.AvaloniaHotReloadExtensions.UseHotReload(builder);   // Debug + net8.0: saved .axaml changes show in the running app
#endif
            return builder;
        }

        /// <summary>Styles of App.axaml for another Application (UI tests): Fluent theme, code editor control (AvaloniaEdit), Nodus theme.</summary>
        public static void AddStyles(Application app)
        {
            app.Styles.Add(new FluentTheme());
            app.Styles.Add(new global::Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://Nodus.Editor.Avalonia/"))
            {
                Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml"),
            });
            var theme = new Themes.NodusTheme();
            app.Styles.Add(theme);
            EditorTheme.Attach(app, theme);
        }

        internal static WindowIcon Icon()
        {
            try
            {
                // Windows picks the hand-tuned size (16/20/24/32/48) from the multi-size .ico for the taskbar.
                if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
                    using (var i = typeof(AvaloniaEditor).Assembly.GetManifestResourceStream("Nodus.Editor.Avalonia.nodus.ico"))
                        if (i != null) return new WindowIcon(i);
                using (var s = typeof(AvaloniaEditor).Assembly.GetManifestResourceStream("Nodus.Editor.Avalonia.nodus.png"))
                    return s == null ? null : new WindowIcon(new Bitmap(s));
            }
            catch { return null; }
        }
    }

    /// <summary>One host program of the combined app.</summary>
    public sealed class HostOption
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        /// <summary>File names of the host's node libraries (not loaded for the other hosts), e.g. Nodus.Blender.dll.</summary>
        public string[] Libraries { get; set; } = new string[0];
        public Func<IHostAdapter> Create { get; set; }
        /// <summary>Why the host cannot be used here (null = available).</summary>
        public string Unavailable { get; set; }
    }
}
