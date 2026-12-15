// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Threading.Tasks;
using Nodus.Core.Update;

namespace Nodus.Editor.Avalonia
{
    /// <summary>
    /// Update check settings (app.json: UpdateCheck "off", UpdateChannel "stable"/"beta", UpdateSkip, UpdateLast) and the check itself.
    /// Nothing is installed automatically: the user downloads the new installer from the release page.
    /// </summary>
    public static class UpdateService
    {
        /// <summary>Tests: no settings file, no network.</summary>
        public static Func<Version, string, string, Task<UpdateInfo>> CheckOverride { get; set; }

        public static Version CurrentVersion
        {
            get
            {
                var asm = Assembly.GetEntryAssembly() ?? typeof(UpdateService).Assembly;
                var info = (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(asm, typeof(AssemblyInformationalVersionAttribute));
                return UpdateChecker.ParseVersion(info?.InformationalVersion) ?? asm.GetName().Version ?? new Version(0, 0);
            }
        }

        public static bool AutoCheck
        {
            get => AvaloniaEditor.ReadSetting("UpdateCheck") != "off" && !UpdateChecker.DisabledByEnvironment;
            set => AvaloniaEditor.WriteSetting("UpdateCheck", value ? "on" : "off");
        }

        public static string Channel
        {
            get => AvaloniaEditor.ReadSetting("UpdateChannel") == UpdateChecker.BetaChannel ? UpdateChecker.BetaChannel : UpdateChecker.StableChannel;
            set => AvaloniaEditor.WriteSetting("UpdateChannel", value == UpdateChecker.BetaChannel ? UpdateChecker.BetaChannel : UpdateChecker.StableChannel);
        }

        public static void Skip(UpdateInfo u) => AvaloniaEditor.WriteSetting("UpdateSkip", u.Tag);

        /// <summary>The automatic check runs at most once per day.</summary>
        public static bool AutoCheckDue()
        {
            if (!AutoCheck) return false;
            return !DateTime.TryParse(AvaloniaEditor.ReadSetting("UpdateLast"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var last)
                   || DateTime.UtcNow - last.ToUniversalTime() > TimeSpan.FromHours(24);
        }

        /// <summary>Asks for a newer release. Manual checks ignore "skip this version"; errors: null result and <paramref name="error"/>.</summary>
        public static async Task<(UpdateInfo update, string error)> Check(bool manual)
        {
            try
            {
                if (!manual) AvaloniaEditor.WriteSetting("UpdateLast", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                var skip = manual ? null : AvaloniaEditor.ReadSetting("UpdateSkip");
                var u = CheckOverride != null ? await CheckOverride(CurrentVersion, Channel, skip)
                                              : await UpdateChecker.CheckAsync(CurrentVersion, Channel, skip);
                return (u, null);
            }
            catch (Exception ex) { return (null, ex.Message); }
        }

        /// <summary>Opens the installer download (or the release page) in the browser.</summary>
        public static void OpenDownload(UpdateInfo u)
        {
            var url = u.DownloadUrl ?? u.PageUrl;
            if (string.IsNullOrEmpty(url)) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }
    }
}
