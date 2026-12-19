// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using Parametrus.GhImport;
using Xunit;

namespace Parametrus.Core.Tests
{
    public class GhImportTests
    {
        // minimal writer for the binary archive format (only what the tests need)
        private sealed class W
        {
            private readonly BinaryWriter _w;
            public W(Stream s) { _w = new BinaryWriter(s, Encoding.UTF8, true); }
            private void Str(string s)
            {
                var b = Encoding.UTF8.GetBytes(s);
                int n = b.Length;
                while (n >= 0x80) { _w.Write((byte)(n | 0x80)); n >>= 7; }
                _w.Write((byte)n);
                _w.Write(b);
            }
            public void Chunk(string name, (string n, int i, object v)[] items, params Action[] chunks)
            {
                Str(name); _w.Write(-1); _w.Write(items.Length); _w.Write(chunks.Length);
                foreach (var (n, i, v) in items)
                {
                    Str(n); _w.Write(i);
                    switch (v)
                    {
                        case bool b: _w.Write(1); _w.Write((byte)(b ? 1 : 0)); break;
                        case int k: _w.Write(3); _w.Write(k); break;
                        case double d: _w.Write(6); _w.Write(d); break;
                        case Guid g: _w.Write(9); _w.Write(g.ToByteArray()); break;
                        case string s: _w.Write(10); Str(s); break;
                        case float[] f: _w.Write(31); _w.Write(f[0]); _w.Write(f[1]); break;
                    }
                }
                foreach (var c in chunks) c();
            }
        }

        private static (string, int, object) It(string n, object v, int i = -1) => (n, i, v);

        private static byte[] SampleFile()
        {
            Guid slider = Guid.NewGuid(), comp = Guid.NewGuid(), pin = Guid.NewGuid(), pout = Guid.NewGuid();
            var raw = new MemoryStream();
            var w = new W(raw);
            w.Chunk("Archive", new (string, int, object)[0], () =>
                w.Chunk("Definition", new (string, int, object)[0], () =>
                    w.Chunk("DefinitionObjects", new[] { It("ObjectCount", 2) },
                        () => w.Chunk("Object", new[] { It("Name", "Number Slider"), It("GUID", Guid.NewGuid()) }, () =>
                            w.Chunk("Container", new[] { It("Name", "Number Slider"), It("NickName", "Width"), It("InstanceGuid", slider), It("SourceCount", 0) },
                                () => w.Chunk("Attributes", new[] { It("Pivot", new float[] { 10, 20 }) }),
                                () => w.Chunk("Slider", new[] { It("Min", 0.0), It("Max", 10.0), It("Value", 2.5), It("Digits", 1) }))),
                        () => w.Chunk("Object", new[] { It("Name", "Negative"), It("GUID", Guid.NewGuid()) }, () =>
                            w.Chunk("Container", new[] { It("Name", "Negative"), It("NickName", "Neg"), It("InstanceGuid", comp) },
                                () => w.Chunk("Attributes", new[] { It("Pivot", new float[] { 100, 20 }) }),
                                () => w.Chunk("param_input", new[] { It("Name", "Value"), It("InstanceGuid", pin), It("SourceCount", 1), It("Source", slider, 0) }),
                                () => w.Chunk("param_output", new[] { It("Name", "Result"), It("InstanceGuid", pout), It("SourceCount", 0) }))))));
            var z = new MemoryStream();
            using (var d = new DeflateStream(z, CompressionLevel.Optimal, true)) d.Write(raw.ToArray(), 0, (int)raw.Length);
            return z.ToArray();
        }

        private static byte[] SubtractionWithFourInputs()
        {
            Guid slider = Guid.NewGuid(), comp = Guid.NewGuid();
            var raw = new MemoryStream();
            var w = new W(raw);
            Action Input(string name) => () => w.Chunk("param_input", new[] { It("Name", name), It("InstanceGuid", Guid.NewGuid()), It("SourceCount", 1), It("Source", slider, 0) });
            w.Chunk("Archive", new (string, int, object)[0], () =>
                w.Chunk("Definition", new (string, int, object)[0], () =>
                    w.Chunk("DefinitionObjects", new[] { It("ObjectCount", 2) },
                        () => w.Chunk("Object", new[] { It("Name", "Number Slider"), It("GUID", Guid.NewGuid()) }, () =>
                            w.Chunk("Container", new[] { It("Name", "Number Slider"), It("NickName", "X"), It("InstanceGuid", slider), It("SourceCount", 0) },
                                () => w.Chunk("Attributes", new[] { It("Pivot", new float[] { 10, 20 }) }),
                                () => w.Chunk("Slider", new[] { It("Min", 0.0), It("Max", 10.0), It("Value", 2.0), It("Digits", 1) }))),
                        () => w.Chunk("Object", new[] { It("Name", "Subtraction"), It("GUID", Guid.NewGuid()) }, () =>
                            w.Chunk("Container", new[] { It("Name", "Subtraction"), It("NickName", "Sub"), It("InstanceGuid", comp) },
                                () => w.Chunk("Attributes", new[] { It("Pivot", new float[] { 100, 20 }) }),
                                Input("A"), Input("B"), Input("C"), Input("D"),
                                () => w.Chunk("param_output", new[] { It("Name", "Result"), It("InstanceGuid", Guid.NewGuid()), It("SourceCount", 0) }))))));
            var z = new MemoryStream();
            using (var d = new DeflateStream(z, CompressionLevel.Optimal, true)) d.Write(raw.ToArray(), 0, (int)raw.Length);
            return z.ToArray();
        }

        [Fact]
        public void SubtractionWithMoreThanTwoInputsBecomesAChain()
        {
            var r = new Converter().Convert(SubtractionWithFourInputs(), "sub.gh");
            Assert.Equal(0, r.Problems);
            using var doc = JsonDocument.Parse(r.Json);
            var subs = doc.RootElement.GetProperty("nodes").EnumerateArray().Where(n => n.GetProperty("type").GetString() == "std.math.subtract").ToList();
            Assert.Equal(3, subs.Count);
            // chain: slider feeds both inputs of the first node and the second input of every further node
            var ids = subs.Select(n => n.GetProperty("id").GetString()).ToList();
            var wires = doc.RootElement.GetProperty("wires").EnumerateArray().Select(x => (From: x.GetProperty("from").GetString(), To: x.GetProperty("to").GetString())).ToList();
            Assert.Equal(6, wires.Count);
            Assert.Contains(wires, x => x.From == ids[0] && x.To == ids[1]);
            Assert.Contains(wires, x => x.From == ids[1] && x.To == ids[2]);
            Assert.Equal("Sub", subs[2].GetProperty("label").GetString());
        }

        [Fact]
        public void ConvertsSliderAndComponentWithWire()
        {
            var r = new Converter().Convert(SampleFile(), "sample.gh");
            using var doc = JsonDocument.Parse(r.Json);
            var nodes = doc.RootElement.GetProperty("nodes").EnumerateArray().ToList();
            Assert.Equal(new[] { "core.input.slider", "std.math.negate" }, nodes.Select(n => n.GetProperty("type").GetString()));
            Assert.Equal("2.5", nodes[0].GetProperty("state").GetProperty("value").GetString());
            Assert.Equal(22.0, nodes[0].GetProperty("x").GetDouble());
            var wire = doc.RootElement.GetProperty("wires").EnumerateArray().Single();
            Assert.Equal(nodes[0].GetProperty("id").GetString(), wire.GetProperty("from").GetString());
            Assert.Equal(nodes[1].GetProperty("id").GetString(), wire.GetProperty("to").GetString());
            Assert.Equal(0, r.Problems);
        }

        [Fact]
        public void NodeIdsAreNameBasedUuids()
        {
            // same ids as the reference script (uuid5 with the tool namespace)
            Assert.Equal("4d1d9261-b629-5c61-a128-65723d502d60", Converter.Nid("root", null, ""));
            Assert.Equal("cc1193fa-b440-550c-b56b-0618cd39b11e", Converter.Nid("c1a2b3c4d", "abc", "add1"));
        }

        [Fact]
        public void NumbersAreWrittenLikeTheReference()
        {
            Assert.Equal("1.0", MiniJson.Repr(1));
            Assert.Equal("-5680.0", MiniJson.Repr(-5680));
            Assert.Equal("0.1", MiniJson.Repr(0.1));
            Assert.Equal("0.10000000149011612", MiniJson.Repr((double)0.1f));
        }
    }
}
