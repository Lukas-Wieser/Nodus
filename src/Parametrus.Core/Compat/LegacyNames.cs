using System;
using System.IO;

namespace Parametrus.Core.Compat
{
    /// <summary>
    /// The program was called "Nodus" until the rename to Parametrus: files, environment variables and the settings folder of the old
    /// name are still read, new files are written with the new names (.prmtrs / .prmtrsc).
    /// </summary>
    public static class LegacyNames
    {
        public const string GraphExtension = ".nodus";
        public const string ComponentExtension = ".nodusc";
        public const string GraphFormat = "nodus-graph";
        public const string ComponentFormat = "nodus-component";
        public const string AppFolder = "Parametrus";
        public const string LegacyAppFolder = "Nodus";

        public static bool IsGraphFile(string path) =>
            path != null && (path.EndsWith(".prmtrs", StringComparison.OrdinalIgnoreCase) || path.EndsWith(GraphExtension, StringComparison.OrdinalIgnoreCase));

        /// <summary>Environment variable; for PARAMETRUS_X the old name NODUS_X is used when the new one is not set.</summary>
        public static string Env(string name)
        {
            var v = Environment.GetEnvironmentVariable(name);
            if (v == null && name != null && name.StartsWith("PARAMETRUS_", StringComparison.Ordinal))
                v = Environment.GetEnvironmentVariable("NODUS_" + name.Substring("PARAMETRUS_".Length));
            return v;
        }

        /// <summary>
        /// Copies the settings folder of the old name (%AppData%\Nodus: user-settings.json, app.json, bridge.json, Components) to
        /// %AppData%\Parametrus when the new folder does not exist yet. The old folder stays untouched (older versions keep working).
        /// Components are renamed from .nodusc to .prmtrsc in the copy. Never throws.
        /// </summary>
        public static void MigrateAppData()
        {
            try
            {
                var root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                var oldDir = Path.Combine(root, LegacyAppFolder);
                var newDir = Path.Combine(root, AppFolder);
                if (!Directory.Exists(oldDir) || Directory.Exists(newDir)) return;
                CopyDir(oldDir, newDir);
            }
            catch (Exception) { }
        }

        private static void CopyDir(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from))
            {
                var name = Path.GetFileName(f);
                if (name.EndsWith(ComponentExtension, StringComparison.OrdinalIgnoreCase))
                    name = name.Substring(0, name.Length - ComponentExtension.Length) + ".prmtrsc";
                File.Copy(f, Path.Combine(to, name), false);
            }
            foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
        }
    }
}
