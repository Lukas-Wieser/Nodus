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
        /// <summary>Additional folders with *.nodusc components (e.g. a company drive). The personal folder is always used.</summary>
        public System.Collections.Generic.List<string> ComponentFolders { get; set; } = new System.Collections.Generic.List<string>();

        public static string PersonalComponentFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nodus", "Components");

        public System.Collections.Generic.IEnumerable<string> AllComponentFolders()
        {
            yield return PersonalComponentFolder;
            foreach (var f in ComponentFolders) yield return Environment.ExpandEnvironmentVariables(f);
        }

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
                    if (j?["ComponentFolders"] is JsonArray cf)
                        foreach (var f in cf) if (!string.IsNullOrWhiteSpace((string)f)) s.ComponentFolders.Add((string)f);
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
                var arr = new JsonArray();
                foreach (var f in ComponentFolders) arr.Add(f);
                j["ComponentFolders"] = arr;
                File.WriteAllText(FilePath, j.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            }
            catch { /* not critical */ }
        }
    }
}
