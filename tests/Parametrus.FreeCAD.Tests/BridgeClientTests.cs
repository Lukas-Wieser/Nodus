// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Parametrus.Bridge;
using Xunit;

namespace Parametrus.FreeCAD.Tests
{
    /// <summary>Bridge client against a fake host (no FreeCAD needed).</summary>
    public class BridgeClientTests
    {
        [Fact]
        public async Task SameArgsCanBeSentTwice()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            var port = ((IPEndPoint)l.LocalEndpoint).Port;
            var seen = new List<string>();
            var server = Task.Run(() =>
            {
                using (var c = l.AcceptTcpClient())
                using (var s = c.GetStream())
                using (var r = new StreamReader(s))
                using (var w = new StreamWriter(s) { AutoFlush = true, NewLine = "\n" })
                {
                    for (int i = 0; i < 2; i++)
                    {
                        var req = JsonNode.Parse(r.ReadLine());
                        lock (seen) seen.Add(req["args"].ToJsonString());
                        w.WriteLine(i == 0
                            ? "{\"id\":" + req["id"] + ",\"ok\":false,\"error\":\"ValueError: Object 'STUETZE' has no property 'USER_FIELD_1'\"}"
                            : "{\"id\":" + req["id"] + ",\"ok\":true,\"result\":1}");
                    }
                }
            });
            try
            {
                var client = new BridgeClient("127.0.0.1", port);
                var a = new JsonObject { ["prop"] = "USER_FIELD_1", ["create"] = false };
                Assert.Throws<BridgeException>(() => client.Call("props.set", a));
                a["create"] = true;                            // threw "The node already has a parent" before
                Assert.Equal(1, (int)client.Call("props.set", a));
                Assert.Same(server, await Task.WhenAny(server, Task.Delay(5000)));
                await server;
                Assert.Contains("\"create\":true", seen[1]);
            }
            finally { l.Stop(); }
        }

        [Fact]
        public void ModFoldersIncludeEveryFreeCadVersionFolder()
        {
            var root = Path.Combine(Path.GetTempPath(), "parametrus-fcmod-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                foreach (var d in new[] { "Mod", "v1-1", "v26-3", "v27-0", "Macro", "vX-1" }) Directory.CreateDirectory(Path.Combine(root, d));
                var names = new List<string>();
                foreach (var m in BridgeInstaller.ModFoldersIn(root)) names.Add(Path.GetRelativePath(root, m).Replace('\\', '/'));
                Assert.Equal(new[] { "Mod", "v1-1/Mod", "v26-3/Mod", "v27-0/Mod" }, names);
            }
            finally { Directory.Delete(root, true); }
        }
    }
}
