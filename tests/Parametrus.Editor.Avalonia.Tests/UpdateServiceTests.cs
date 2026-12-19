// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Parametrus.Core.Update;
using Parametrus.Editor.Avalonia;
using Xunit;

namespace Parametrus.Editor.Avalonia.Tests
{
    public class UpdateServiceTests
    {
        [Fact]
        public async Task Check_uses_the_override_and_reports_errors()
        {
            try
            {
                UpdateService.CheckOverride = (cur, ch, skip) => Task.FromResult(new UpdateInfo { Version = new Version(9, 0), Tag = "v9.0.0" });
                var (u, err) = await UpdateService.Check(true);
                Assert.Null(err);
                Assert.Equal("v9.0.0", u.Tag);

                UpdateService.CheckOverride = (cur, ch, skip) => throw new InvalidOperationException("offline");
                (u, err) = await UpdateService.Check(true);
                Assert.Null(u);
                Assert.Equal("offline", err);
            }
            finally { UpdateService.CheckOverride = null; }
        }

        [AvaloniaFact]
        public void Help_menu_has_the_update_entries()
        {
            var win = new MainWindow();
            win.Show();
            Assert.NotNull(win.FindControl<MenuItem>("AutoUpdateItem"));
            Assert.NotNull(win.FindControl<MenuItem>("ChannelBetaItem"));
            Assert.False(win.FindControl<TextBlock>("UpdateText").IsVisible);
        }
    }
}
