// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace Parametrus.GhImport
{
    /// <summary>One value of a chunk (name, index, type code, value).</summary>
    public sealed class ArchiveItem
    {
        public string Name;
        public int Index;
        public int Type;
        public object Value;
    }

    /// <summary>A chunk of the binary archive: items and child chunks.</summary>
    public sealed class ArchiveChunk
    {
        public string Name;
        public int Index;
        public List<ArchiveItem> Items = new List<ArchiveItem>();
        public List<ArchiveChunk> Chunks = new List<ArchiveChunk>();

        /// <summary>Items by name; indexed items as "Name[i]". Later duplicates overwrite earlier ones.</summary>
        public Dictionary<string, object> Map()
        {
            var d = new Dictionary<string, object>();
            foreach (var it in Items) d[it.Index < 0 ? it.Name : it.Name + "[" + it.Index.ToString(CultureInfo.InvariantCulture) + "]"] = it.Value;
            return d;
        }

        public IEnumerable<ArchiveChunk> Sub(string name) => Chunks.Where(c => c.Name == name);
        public ArchiveChunk First(string name) => Chunks.FirstOrDefault(c => c.Name == name);
    }

    /// <summary>Reader for the deflate-compressed binary archive format of .gh files.</summary>
    public static class ArchiveReader
    {
        public static ArchiveChunk Read(byte[] compressed) => new Reader(Inflate(compressed)).Chunk();

        public static byte[] Inflate(byte[] data)
        {
            using (var src = new MemoryStream(data))
            using (var z = new DeflateStream(src, CompressionMode.Decompress))
            using (var dst = new MemoryStream())
            {
                z.CopyTo(dst);
                return dst.ToArray();
            }
        }

        private sealed class Reader
        {
            private readonly byte[] _d;
            private int _p;
            public Reader(byte[] d) { _d = d; }

            private byte[] Take(int n)
            {
                if (n < 0 || _p + n > _d.Length) throw new InvalidDataException($"Unexpected end of archive at {_p}.");
                var b = new byte[n];
                Buffer.BlockCopy(_d, _p, b, 0, n);
                _p += n;
                return b;
            }

            private int I32() { var v = BitConverter.ToInt32(_d, _p); _p += 4; return v; }
            private long I64() { var v = BitConverter.ToInt64(_d, _p); _p += 8; return v; }
            private float F32() { var v = BitConverter.ToSingle(_d, _p); _p += 4; return v; }
            private double F64() { var v = BitConverter.ToDouble(_d, _p); _p += 8; return v; }
            private byte U8() => _d[_p++];

            private string Str7()
            {
                int n = 0, sh = 0;
                while (true)
                {
                    byte b = U8();
                    n |= (b & 0x7f) << sh;
                    sh += 7;
                    if (b < 0x80) break;
                }
                return Encoding.UTF8.GetString(Take(n));
            }

            private double[] Doubles(int n) { var a = new double[n]; for (int i = 0; i < n; i++) a[i] = F64(); return a; }
            private double[] Floats(int n) { var a = new double[n]; for (int i = 0; i < n; i++) a[i] = F32(); return a; }
            private int[] Ints(int n) { var a = new int[n]; for (int i = 0; i < n; i++) a[i] = I32(); return a; }

            private object Value(int t)
            {
                switch (t)
                {
                    case 1: return U8() != 0;
                    case 2: return (int)U8();
                    case 3: return I32();
                    case 4: return I64();
                    case 5: return (double)F32();
                    case 6: return F64();
                    case 7: Take(16); return "decimal";
                    case 8: return I64();
                    case 9: return new Guid(Take(16)).ToString();
                    case 10: return Str7();
                    case 20: return Take(I32());
                    case 21: return Doubles(I32());
                    case 30: case 32: return Ints(2);
                    case 31: case 33: return Floats(2);
                    case 34: return Ints(4);
                    case 35: return Floats(4);
                    case 36: return string.Concat(Take(4).Select(b => b.ToString("x2")));
                    case 37: Take(I32()); return "bitmap";
                    case 50: case 53: case 60: return Doubles(2);
                    case 51: return Doubles(3);
                    case 52: case 54: case 61: return Doubles(4);
                    case 55: case 56: return Doubles(6);
                    case 57: case 72: return Doubles(9);   // 72: plane (origin, x axis, y axis)
                    case 80: return Ints(3);
                }
                throw new InvalidDataException($"Unknown value type {t} at {_p}.");
            }

            public ArchiveChunk Chunk()
            {
                var c = new ArchiveChunk { Name = Str7(), Index = I32() };
                int ni = I32(), nc = I32();
                for (int i = 0; i < ni; i++)
                {
                    var it = new ArchiveItem { Name = Str7(), Index = I32(), Type = I32() };
                    it.Value = Value(it.Type);
                    c.Items.Add(it);
                }
                for (int i = 0; i < nc; i++) c.Chunks.Add(Chunk());
                return c;
            }
        }
    }
}
