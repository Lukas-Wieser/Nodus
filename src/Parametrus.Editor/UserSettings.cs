// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;

namespace Parametrus.Editor
{
    /// <summary>Per-user editor settings, stored in %AppData%\Parametrus\user-settings.json.</summary>
    internal sealed class UserSettings
    {
        public const string DefaultCanvasColor = "#1E2227";

        public bool ShowRibbon { get; set; } = true;
        public bool ShowLibraryTree { get; set; } = false;
        public bool ShowPreview { get; set; } = false;
        public bool LargeNodeIcons { get; set; } = false;
        /// <summary>Text size of nodes and menus (1 = 100 %).</summary>
        public double FontScale { get; set; } = 1.0;
        public string CanvasColor { get; set; } = DefaultCanvasColor;
        public string NodeColor { get; set; } = Theme.DefaultNodeBody;
        /// <summary>Colour mode: "dark", "light" or "user" (own canvas/node colours, kept while another mode is active).</summary>
        public string ColorMode { get; set; } = "dark";
        public string UserCanvasColor { get; set; } = DefaultCanvasColor;
        public string UserNodeColor { get; set; } = Theme.DefaultNodeBody;
        /// <summary>Last colours chosen in the colour picker (newest first, max. 5).</summary>
        public List<string> RecentColors { get; set; } = new List<string>();

        public void AddRecentColor(string hex)
        {
            RecentColors.RemoveAll(x => string.Equals(x, hex, StringComparison.OrdinalIgnoreCase));
            RecentColors.Insert(0, hex);
            if (RecentColors.Count > 5) RecentColors.RemoveRange(5, RecentColors.Count - 5);
            Save();
        }
        public double PreviewWidth { get; set; } = 460;
        /// <summary>Additional folders with *.prmtrsc components (e.g. a company drive). The personal folder is always used.</summary>
        public List<string> ComponentFolders { get; set; } = new List<string>();

        private static UserSettings _current;
        public static UserSettings Current => _current ?? (_current = Load());

        public static string PersonalComponentFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Parametrus", "Components");

        public IEnumerable<string> AllComponentFolders()
        {
            yield return PersonalComponentFolder;
            foreach (var f in ComponentFolders) yield return Environment.ExpandEnvironmentVariables(f);
        }

        private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Parametrus", "user-settings.json");

        private static UserSettings Load()
        {
            var s = new UserSettings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                var j = JsonNode.Parse(File.ReadAllText(FilePath));
                bool B(string k, bool d) { try { return j?[k] != null ? (bool)j[k] : d; } catch { return d; } }
                s.ShowRibbon = B("ShowRibbon", s.ShowRibbon);
                s.ShowLibraryTree = B("ShowLibraryTree", s.ShowLibraryTree);
                s.ShowPreview = B("ShowPreview", s.ShowPreview);
                s.LargeNodeIcons = B("LargeNodeIcons", s.LargeNodeIcons);
                if (B("LightMode", false)) s.ColorMode = "light";   // older settings
                try { if (j?["ColorMode"] != null) s.ColorMode = (string)j["ColorMode"]; } catch { }
                try { if (j?["UserCanvasColor"] != null) s.UserCanvasColor = (string)j["UserCanvasColor"]; } catch { }
                try { if (j?["UserNodeColor"] != null) s.UserNodeColor = (string)j["UserNodeColor"]; } catch { }
                try { if (j?["CanvasColor"] != null) s.CanvasColor = (string)j["CanvasColor"]; } catch { }
                try { if (j?["NodeColor"] != null) s.NodeColor = (string)j["NodeColor"]; } catch { }
                if (j?["ColorMode"] == null && s.ColorMode == "dark" &&
                    (!string.Equals(s.CanvasColor, DefaultCanvasColor, StringComparison.OrdinalIgnoreCase) || !string.Equals(s.NodeColor, Theme.DefaultNodeBody, StringComparison.OrdinalIgnoreCase)))
                {
                    // own colours from before the colour modes existed
                    s.ColorMode = "user"; s.UserCanvasColor = s.CanvasColor; s.UserNodeColor = s.NodeColor;
                }
                if (j?["RecentColors"] is JsonArray rc)
                    foreach (var c in rc) if (!string.IsNullOrWhiteSpace((string)c) && s.RecentColors.Count < 5) s.RecentColors.Add((string)c);
                try { if (j?["FontScale"] != null) s.FontScale = Math.Max(0.7, Math.Min(2.0, (double)j["FontScale"])); } catch { }
                try { if (j?["PreviewWidth"] != null) s.PreviewWidth = Math.Max(200, (double)j["PreviewWidth"]); } catch { }
                if (j?["ComponentFolders"] is JsonArray cf)
                    foreach (var f in cf) if (!string.IsNullOrWhiteSpace((string)f)) s.ComponentFolders.Add((string)f);
            }
            catch { /* defaults */ }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var arr = new JsonArray();
                foreach (var f in ComponentFolders) arr.Add(f);
                var rec = new JsonArray();
                foreach (var c in RecentColors) rec.Add(c);
                var j = new JsonObject
                {
                    ["ShowRibbon"] = ShowRibbon, ["ShowLibraryTree"] = ShowLibraryTree, ["ShowPreview"] = ShowPreview,
                    ["LargeNodeIcons"] = LargeNodeIcons, ["CanvasColor"] = CanvasColor, ["PreviewWidth"] = PreviewWidth, ["FontScale"] = FontScale,
                    ["NodeColor"] = NodeColor, ["ColorMode"] = ColorMode, ["UserCanvasColor"] = UserCanvasColor, ["UserNodeColor"] = UserNodeColor, ["RecentColors"] = rec,
                    ["ComponentFolders"] = arr,
                };
                File.WriteAllText(FilePath, j.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            }
            catch { /* not critical */ }
        }
    }
}
