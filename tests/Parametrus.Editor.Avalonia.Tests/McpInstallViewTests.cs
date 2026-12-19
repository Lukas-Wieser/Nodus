// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Parametrus.Editor.Avalonia;
using Xunit;

namespace Parametrus.Editor.Avalonia.Tests
{
    public class McpInstallViewTests
    {
        [AvaloniaFact]
        public void The_dialog_lists_every_client_and_offers_the_json_for_others()
        {
            var view = new McpInstallView();
            var win = new Window { Content = view, Width = 700, Height = 700 };
            win.Show();
            try
            {
                Assert.Equal(5, view.FindControl<StackPanel>("ClientList").Children.Count);                  // Claude Desktop, Claude Code, Cursor, LM Studio, Windsurf
                Assert.Equal(5, view.GetVisualDescendants().OfType<Button>().Count(b => (b.Content as string) == "Connect" || (b.Content as string) == "Update"));
                Assert.Equal("propose", view.Settings.ApplyMode);
                var dir = System.Environment.GetEnvironmentVariable("PARAMETRUS_TEST_SHOTS");
                if (dir != null) win.CaptureRenderedFrame().Save(System.IO.Path.Combine(dir, "mcp-install-dialog.png"));
            }
            finally { win.Close(); }
        }
    }
}
