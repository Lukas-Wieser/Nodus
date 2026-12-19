// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Parametrus.Core.Update
{
    /// <summary>A newer Parametrus release found on GitHub.</summary>
    public sealed class UpdateInfo
    {
        public Version Version { get; set; }
        public string Tag { get; set; }
        public bool Prerelease { get; set; }
        /// <summary>Release page (release notes, all downloads).</summary>
        public string PageUrl { get; set; }
        /// <summary>Direct download of the installer / package for this platform (null: none found, use the release page).</summary>
        public string DownloadUrl { get; set; }
        public string DownloadName { get; set; }
        /// <summary>Release notes (Markdown text from GitHub).</summary>
        public string Notes { get; set; }
        public override string ToString() => Tag;
    }

    /// <summary>
    /// Looks for a newer release in the GitHub Releases of Parametrus. Only checks and reports (nothing is downloaded or installed):
    /// the user downloads the installer from the release page. Channels: "stable" = releases only, "beta" = also pre-releases.
    /// </summary>
    public static class UpdateChecker
    {
        public const string Repository = "Lukas-Wieser/Parametrus";
        public const string StableChannel = "stable";
        public const string BetaChannel = "beta";
        public static string ApiUrl => $"https://api.github.com/repos/{Repository}/releases?per_page=20";

        /// <summary>Set PARAMETRUS_NO_UPDATE_CHECK=1 to switch off every network access of the update check (e.g. offline companies).</summary>
        public static bool DisabledByEnvironment => Parametrus.Core.Compat.LegacyNames.Env("PARAMETRUS_NO_UPDATE_CHECK") == "1";

        /// <summary>"v1.2.3", "parametrus-v1.2.3-beta.1" or "1.2" to a Version; pre-release suffixes are dropped (null if no version).</summary>
        public static Version ParseVersion(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var s = text.Trim();
            var start = -1;
            for (int i = 0; i < s.Length; i++)
                if (char.IsDigit(s[i]) && (i == 0 || !char.IsLetterOrDigit(s[i - 1]) || s[i - 1] == 'v' || s[i - 1] == 'V')) { start = i; break; }
            if (start < 0) return null;
            int end = start;
            while (end < s.Length && (char.IsDigit(s[end]) || s[end] == '.')) end++;
            var core = s.Substring(start, end - start).TrimEnd('.');
            if (!core.Contains(".")) core += ".0";
            return Version.TryParse(core, out var v) ? v : null;
        }

        /// <summary>
        /// Picks the newest release that is newer than <paramref name="current"/> from the JSON of the GitHub releases API
        /// (drafts are ignored, pre-releases only on the beta channel). Returns null when there is none.
        /// </summary>
        public static UpdateInfo FindUpdate(string releasesJson, Version current, string channel, string platform, string skippedTag = null)
        {
            if (!(JsonNode.Parse(releasesJson) is JsonArray releases)) return null;
            UpdateInfo best = null;
            foreach (var node in releases)
            {
                if (!(node is JsonObject r)) continue;
                if (Bool(r, "draft")) continue;
                var pre = Bool(r, "prerelease");
                if (pre && channel != BetaChannel) continue;
                var tag = Str(r, "tag_name");
                var v = ParseVersion(tag);
                if (v == null || v <= current) continue;
                if (skippedTag != null && string.Equals(tag, skippedTag, StringComparison.OrdinalIgnoreCase)) continue;
                if (best != null && v <= best.Version) continue;
                var info = new UpdateInfo { Version = v, Tag = tag, Prerelease = pre, PageUrl = Str(r, "html_url"), Notes = Str(r, "body") };
                if (r["assets"] is JsonArray assets)
                    foreach (var a in assets)
                    {
                        var name = Str(a as JsonObject, "name");
                        if (name != null && IsPackageFor(name, platform)) { info.DownloadName = name; info.DownloadUrl = Str(a as JsonObject, "browser_download_url"); break; }
                    }
                best = info;
            }
            return best;
        }

        /// <summary>Release notes (GitHub Markdown) as plain text: headings, bold, links and bullets without markup, "by @x in .../pull/12" as "(#12)".</summary>
        public static string MarkdownToText(string md)
        {
            if (string.IsNullOrWhiteSpace(md)) return "";
            var lines = new List<string>();
            foreach (var raw in md.Replace("\r", "").Split('\n'))
            {
                var l = raw.TrimEnd();
                l = Regex.Replace(l, @"^\s{0,3}#{1,6}\s*", "");
                l = Regex.Replace(l, @"^(\s*)[*+-]\s+", "$1\u2022 ");
                l = Regex.Replace(l, @"\s+by @\S+ in https://github\.com/\S+/pull/(\d+)", " (#$1)");
                l = Regex.Replace(l, @"\[([^\]]+)\]\((https?://[^)]+)\)", "$1 ($2)");
                l = Regex.Replace(l, @"(\*\*|__)(.+?)\1", "$2");
                l = Regex.Replace(l, @"`([^`]*)`", "$1");
                lines.Add(l);
            }
            return Regex.Replace(string.Join("\n", lines).Trim(), @"\n{3,}", "\n\n");
        }

        /// <summary>Platform of this process: "win-x64" (installer), "linux-x64" (tar.gz) or null.</summary>
        public static string CurrentPlatform()
        {
            var p = Environment.OSVersion.Platform;
            if (p == PlatformID.Win32NT) return "win-x64";
            if (p == PlatformID.Unix) return "linux-x64";
            return null;
        }

        private static bool IsPackageFor(string name, string platform)
        {
            var n = name.ToLowerInvariant();
            if (platform == "win-x64") return n.EndsWith("_win-x64-setup.exe");
            if (platform == "linux-x64") return n.EndsWith("_linux-x64.tar.gz");
            return false;
        }

        /// <summary>Asks GitHub (one anonymous GET) and returns the update or null. Throws on network errors (callers decide whether to show them).</summary>
        public static async Task<UpdateInfo> CheckAsync(Version current, string channel, string skippedTag = null, CancellationToken ct = default(CancellationToken), HttpMessageHandler handler = null)
        {
            using (var http = handler != null ? new HttpClient(handler) : new HttpClient())
            {
                http.Timeout = TimeSpan.FromSeconds(15);
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Parametrus-UpdateCheck/" + current);   // generic, no user data
                http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                using (var resp = await http.GetAsync(ApiUrl, ct).ConfigureAwait(false))
                {
                    resp.EnsureSuccessStatusCode();
                    var json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    return FindUpdate(json, current, channel, CurrentPlatform(), skippedTag);
                }
            }
        }

        private static bool Bool(JsonObject o, string key) { try { return o?[key] != null && (bool)o[key]; } catch { return false; } }
        private static string Str(JsonObject o, string key) { try { return o?[key] != null ? (string)o[key] : null; } catch { return null; } }
    }
}
