// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Parametrus.Core.Update;
using Xunit;

namespace Parametrus.Core.Tests
{
    public class UpdateCheckerTests
    {
        private const string Json = @"[
          {""tag_name"":""v0.5.0-beta.1"",""prerelease"":true,""draft"":false,""html_url"":""https://x/0.5.0-beta.1"",""body"":""beta"",""assets"":[]},
          {""tag_name"":""v0.4.1"",""prerelease"":false,""draft"":true,""html_url"":""https://x/draft"",""assets"":[]},
          {""tag_name"":""v0.4.0"",""prerelease"":false,""draft"":false,""html_url"":""https://x/0.4.0"",""body"":""notes"",""assets"":[
            {""name"":""parametrus-v0.4.0_win-x64.zip"",""browser_download_url"":""https://x/zip""},
            {""name"":""parametrus-v0.4.0_win-x64-setup.exe"",""browser_download_url"":""https://x/setup.exe""},
            {""name"":""parametrus-v0.4.0_linux-x64.tar.gz"",""browser_download_url"":""https://x/linux.tgz""}]},
          {""tag_name"":""v0.3.3"",""prerelease"":false,""draft"":false,""html_url"":""https://x/0.3.3"",""assets"":[]}
        ]";

        [Theory]
        [InlineData("v1.2.3", "1.2.3")]
        [InlineData("1.2", "1.2")]
        [InlineData("parametrus-v0.4.0", "0.4.0")]
        [InlineData("v0.5.0-beta.1", "0.5.0")]
        [InlineData("0.1.0+abc123", "0.1.0")]
        public void ParseVersion(string text, string expected) => Assert.Equal(Version.Parse(expected), UpdateChecker.ParseVersion(text));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("latest")]
        public void ParseVersionInvalid(string text) => Assert.Null(UpdateChecker.ParseVersion(text));

        [Fact]
        public void StableIgnoresPrereleasesAndDrafts()
        {
            var u = UpdateChecker.FindUpdate(Json, new Version(0, 3, 3), UpdateChecker.StableChannel, "win-x64");
            Assert.Equal("v0.4.0", u.Tag);
            Assert.Equal("https://x/setup.exe", u.DownloadUrl);
            Assert.Equal("notes", u.Notes);
        }

        [Fact]
        public void BetaSeesPrereleases()
        {
            var u = UpdateChecker.FindUpdate(Json, new Version(0, 4, 0), UpdateChecker.BetaChannel, "win-x64");
            Assert.Equal("v0.5.0-beta.1", u.Tag);
            Assert.True(u.Prerelease);
            Assert.Null(u.DownloadUrl);   // no asset: the release page is used
        }

        [Fact]
        public void LinuxPackage() =>
            Assert.Equal("https://x/linux.tgz", UpdateChecker.FindUpdate(Json, new Version(0, 3, 0), UpdateChecker.StableChannel, "linux-x64").DownloadUrl);

        [Fact]
        public void UpToDateOrSkipped()
        {
            Assert.Null(UpdateChecker.FindUpdate(Json, new Version(0, 4, 0), UpdateChecker.StableChannel, "win-x64"));
            Assert.Null(UpdateChecker.FindUpdate(Json, new Version(0, 3, 3), UpdateChecker.StableChannel, "win-x64", "v0.4.0"));
        }

        [Fact]
        public void NotAnArrayGivesNull() => Assert.Null(UpdateChecker.FindUpdate("{\"message\":\"rate limit\"}", new Version(0, 1), UpdateChecker.StableChannel, "win-x64"));

        [Fact]
        public void MarkdownToTextStripsMarkup()
        {
            var md = "## What's Changed\r\n* Editor: Panels by @Lukas-Wieser in https://github.com/Lukas-Wieser/Nodus/pull/72\r\n* **Bold** and `code` and [link](https://x.y)\r\n\r\n\r\n\r\n**Full Changelog**: https://github.com/a/b/compare/v1...v2";
            var t = UpdateChecker.MarkdownToText(md);
            Assert.Equal("What's Changed\n\u2022 Editor: Panels (#72)\n\u2022 Bold and code and link (https://x.y)\n\nFull Changelog: https://github.com/a/b/compare/v1...v2", t);
            Assert.Equal("", UpdateChecker.MarkdownToText(null));
        }
    }
}
