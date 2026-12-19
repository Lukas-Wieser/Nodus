// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace Parametrus.Editor.Avalonia.Themes
{
    /// <summary>Colours, sizes and styles of the editor frame (ParametrusTheme.axaml).</summary>
    public class ParametrusTheme : Styles
    {
        public ParametrusTheme() => AvaloniaXamlLoader.Load(this);

#if HOTAVALONIA_ENABLE
        /// <summary>Hot reload (Debug): colours edited in ParametrusTheme.axaml show at once, also on the canvas.</summary>
        [HotAvalonia.AvaloniaHotReload]
        private void OnHotReload() => EditorTheme.Reapply(this);
#endif
    }
}
