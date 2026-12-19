// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;

namespace Parametrus.Core.Graph
{
    /// <summary>One entry of a project settings dialog contributed by a plugin.</summary>
    public sealed class ProjectSetting
    {
        /// <summary>Key in <see cref="NodeGraph.Metadata"/> (saved in the .prmtrs file). Use a plugin prefix, e.g. "structural.code".</summary>
        public string Key { get; set; }
        public string Label { get; set; }
        public string Description { get; set; }
        /// <summary>Allowed values; null or empty = free text.</summary>
        public IReadOnlyList<string> Choices { get; set; }
        /// <summary>Display texts of <see cref="Choices"/> (same length); null = the values themselves.</summary>
        public IReadOnlyList<string> ChoiceLabels { get; set; }
        public string Value { get; set; }
        /// <summary>Greyed out and not editable (e.g. a setting that does not apply to the chosen code).</summary>
        public bool ReadOnly { get; set; }
    }

    /// <summary>
    /// A library (<see cref="INodeLibrary"/>) that also implements this interface gets an entry in the editor's
    /// project menu. The editor shows <see cref="Describe"/> as a dialog and stores the values in <see cref="NodeGraph.Metadata"/>.
    /// </summary>
    public interface IProjectSettingsProvider
    {
        /// <summary>Menu entry and dialog title, e.g. "Structural analysis settings…".</summary>
        string SettingsTitle { get; }
        /// <summary>
        /// The settings for the given values (key -> value; missing keys = defaults). Called again after every change so that
        /// dependent entries (e.g. national annex of the chosen code) can update. Must return a value for every setting.
        /// </summary>
        IReadOnlyList<ProjectSetting> Describe(IReadOnlyDictionary<string, string> values);
    }
}
