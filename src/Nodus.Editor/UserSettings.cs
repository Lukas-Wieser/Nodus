using System;
using System.IO;
using System.Text.Json.Nodes;

namespace Nodus.Editor
{
    /// <summary>Per-user editor settings, stored in %AppData%\Nodus\user-settings.json.</summary>
    internal sealed class UserSettings
    {
        public bool ShowRibbon { get; set; } = true;
        public bool ShowLibraryTree { get; set; } = false;

        private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nodus", "user-settings.json");

        public static UserSettings Load()
        {
            var s = new UserSettings();
            try
            {
                if (File.Exists(FilePath))
                {
                    var j = JsonNode.Parse(File.ReadAllText(FilePath));
                    if (j?["ShowRibbon"] != null) s.ShowRibbon = (bool)j["ShowRibbon"];
                    if (j?["ShowLibraryTree"] != null) s.ShowLibraryTree = (bool)j["ShowLibraryTree"];
                }
            }
            catch { /* defaults */ }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var j = new JsonObject { ["ShowRibbon"] = ShowRibbon, ["ShowLibraryTree"] = ShowLibraryTree };
                File.WriteAllText(FilePath, j.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            }
            catch { /* not critical */ }
        }
    }
}
