// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using Parametrus.Core.Compat;
using Parametrus.Core.Graph;
using Parametrus.Core.Nodes;
using Parametrus.Core.Serialization;
using Xunit;

namespace Parametrus.Core.Tests
{
    /// <summary>Files, environment variables and settings of the old name "Nodus" are still read.</summary>
    public class LegacyCompatTests
    {
        [Fact]
        public void NewFilesUseNewNames()
        {
            Assert.Equal(".prmtrs", GraphSerializer.FileExtension);
            Assert.Equal(".prmtrsc", ComponentDefinition.FileExtension);
            Assert.Contains("\"parametrus-graph\"", GraphSerializer.Serialize(new NodeGraph()));
        }

        [Fact]
        public void OldGraphFormatIsStillRead()
        {
            var json = GraphSerializer.Serialize(new NodeGraph()).Replace("\"parametrus-graph\"", "\"" + LegacyNames.GraphFormat + "\"");
            var res = GraphSerializer.Deserialize(json);
            Assert.NotNull(res.Graph);
            Assert.Throws<FormatException>(() => GraphSerializer.Deserialize(json.Replace(LegacyNames.GraphFormat, "other-graph")));
        }

        [Theory]
        [InlineData("a.prmtrs", true)]
        [InlineData("a.NODUS", true)]
        [InlineData("a.txt", false)]
        public void GraphFileExtensions(string path, bool ok) => Assert.Equal(ok, LegacyNames.IsGraphFile(path));

        [Fact]
        public void OldEnvironmentVariableIsUsedWhenNewOneIsMissing()
        {
            const string newName = "PARAMETRUS_COMPAT_TEST", oldName = "NODUS_COMPAT_TEST";
            try
            {
                Environment.SetEnvironmentVariable(newName, null);
                Environment.SetEnvironmentVariable(oldName, "old");
                Assert.Equal("old", LegacyNames.Env(newName));
                Environment.SetEnvironmentVariable(newName, "new");
                Assert.Equal("new", LegacyNames.Env(newName));
            }
            finally { Environment.SetEnvironmentVariable(newName, null); Environment.SetEnvironmentVariable(oldName, null); }
        }

        [Fact]
        public void OldComponentFilesAreLoadedFromFolder()
        {
            var dir = Path.Combine(Path.GetTempPath(), "prmtrs-compat-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var errors = ComponentLibrary.LoadFolders(new[] { dir });
                Assert.Empty(errors);
                File.WriteAllText(Path.Combine(dir, "broken.nodusc"), "{}");
                Assert.Single(ComponentLibrary.LoadFolders(new[] { dir }));    // the old extension is looked at (the broken file is reported)
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
