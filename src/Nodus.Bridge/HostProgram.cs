using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Nodus.Bridge
{
    /// <summary>Finds and starts the host program (FreeCAD, Blender) on Windows and Linux.</summary>
    public static class HostProgram
    {
        public static bool IsWindows => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        /// <summary>First existing file of: env variable, the given candidates, the names on PATH, AppImages in ~/Applications and ~/Downloads.</summary>
        public static string Find(string envVar, IEnumerable<string> candidates, params string[] names)
        {
            var env = string.IsNullOrEmpty(envVar) ? null : Environment.GetEnvironmentVariable(envVar);
            if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;
            var hit = (candidates ?? Enumerable.Empty<string>()).FirstOrDefault(File.Exists);
            if (hit != null) return hit;
            var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Where(p => p.Length > 0);
            foreach (var dir in path)
                foreach (var n in names)
                {
                    var f = Path.Combine(dir, IsWindows && !n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n + ".exe" : n);
                    if (File.Exists(f)) return f;
                }
            if (!IsWindows)
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                foreach (var d in new[] { "Applications", "Downloads", "bin", ".local/bin" }.Select(x => Path.Combine(home, x)).Where(Directory.Exists))
                    foreach (var n in names)
                    {
                        var app = Directory.GetFiles(d, "*.AppImage").Where(f => Path.GetFileName(f).StartsWith(n, StringComparison.OrdinalIgnoreCase)).OrderByDescending(f => f).FirstOrDefault();
                        if (app != null) return app;
                    }
            }
            return null;
        }

        /// <summary>Starts the program detached (Windows: shell execute, Linux: direct).</summary>
        public static string Start(string exe, string args = "")
        {
            try
            {
                Process.Start(new ProcessStartInfo(exe, args ?? "") { UseShellExecute = IsWindows });
                return "Started " + exe + (string.IsNullOrEmpty(args) ? "" : " " + args);
            }
            catch (Exception ex) { return $"Could not start {exe}: {ex.Message}"; }
        }
    }
}
