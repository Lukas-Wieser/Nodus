// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Parametrus.GhImport
{
    /// <summary>Archive type codes used by the writer.</summary>
    public static class ArchiveType
    {
        public const int Bool = 1, Int = 3, Long = 4, Float = 5, Double = 6, Decimal = 7, Date = 8, Guid = 9, String = 10, Bytes = 20, Point = 30,
                         PointF = 31, RectangleF = 35, Colour = 36, Point3D = 51, Interval = 60, Plane = 72, Version = 80;
    }

    /// <summary>Builder helpers for <see cref="ArchiveChunk"/>.</summary>
    public static class ArchiveBuild
    {
        public static ArchiveChunk Set(this ArchiveChunk c, string name, object value, int? type = null, int index = -1)
        {
            c.Items.Add(new ArchiveItem { Name = name, Index = index, Type = type ?? Infer(value), Value = value });
            return c;
        }

        public static ArchiveChunk Add(this ArchiveChunk c, string name, int index = -1)
        {
            var k = new ArchiveChunk { Name = name, Index = index };
            c.Chunks.Add(k);
            return k;
        }

        private static int Infer(object v)
        {
            switch (v)
            {
                case bool _: return ArchiveType.Bool;
                case int _: return ArchiveType.Int;
                case long _: return ArchiveType.Long;
                case float _: return ArchiveType.Float;
                case double _: return ArchiveType.Double;
                case decimal _: return ArchiveType.Decimal;
                case Guid _: return ArchiveType.Guid;
                case string _: return ArchiveType.String;
                case byte[] _: return ArchiveType.Bytes;
                case float[] f when f.Length == 2: return ArchiveType.PointF;
                case float[] f when f.Length == 4: return ArchiveType.RectangleF;
                case double[] d when d.Length == 3: return ArchiveType.Point3D;
                case int[] i when i.Length == 2: return ArchiveType.Point;
                case int[] i when i.Length == 3: return ArchiveType.Version;
            }
            throw new ArgumentException($"No archive type for {v?.GetType().Name ?? "null"}.");
        }
    }

    /// <summary>Writer for the deflate-compressed binary archive format (counterpart of <see cref="ArchiveReader"/>).</summary>
    public static class ArchiveWriter
    {
        public static byte[] Write(ArchiveChunk root) => Deflate(WriteRaw(root));

        public static byte[] WriteRaw(ArchiveChunk root)
        {
            using (var ms = new MemoryStream())
            {
                using (var w = new BinaryWriter(ms, Encoding.UTF8, true)) Chunk(w, root);
                return ms.ToArray();
            }
        }

        public static byte[] Deflate(byte[] raw)
        {
            using (var dst = new MemoryStream())
            {
                using (var z = new DeflateStream(dst, CompressionLevel.Optimal, true)) z.Write(raw, 0, raw.Length);
                return dst.ToArray();
            }
        }

        private static void Str7(BinaryWriter w, string s)
        {
            var b = Encoding.UTF8.GetBytes(s ?? "");
            uint n = (uint)b.Length;
            while (n >= 0x80) { w.Write((byte)(n | 0x80)); n >>= 7; }
            w.Write((byte)n);
            w.Write(b);
        }

        private static void Chunk(BinaryWriter w, ArchiveChunk c)
        {
            Str7(w, c.Name);
            w.Write(c.Index);
            w.Write(c.Items.Count);
            w.Write(c.Chunks.Count);
            foreach (var it in c.Items)
            {
                Str7(w, it.Name);
                w.Write(it.Index);
                w.Write(it.Type);
                Value(w, it.Type, it.Value);
            }
            foreach (var k in c.Chunks) Chunk(w, k);
        }

        private static Guid AsGuid(object v) => v is Guid g ? g : Guid.Parse((string)v);

        private static void Value(BinaryWriter w, int t, object v)
        {
            switch (t)
            {
                case ArchiveType.Bool: w.Write((byte)((bool)v ? 1 : 0)); return;
                case ArchiveType.Int: w.Write(Convert.ToInt32(v, CultureInfo.InvariantCulture)); return;
                case ArchiveType.Long: case ArchiveType.Date: w.Write(Convert.ToInt64(v, CultureInfo.InvariantCulture)); return;
                case ArchiveType.Float: w.Write(Convert.ToSingle(v, CultureInfo.InvariantCulture)); return;
                case ArchiveType.Double: w.Write(Convert.ToDouble(v, CultureInfo.InvariantCulture)); return;
                case ArchiveType.Decimal: w.Write(Convert.ToDecimal(v, CultureInfo.InvariantCulture)); return;   // lo, mid, hi, flags
                case ArchiveType.Guid: w.Write(AsGuid(v).ToByteArray()); return;
                case ArchiveType.String: Str7(w, (string)v); return;
                case ArchiveType.Bytes: { var b = (byte[])v; w.Write(b.Length); w.Write(b); return; }
                case ArchiveType.PointF: case ArchiveType.RectangleF: foreach (var f in (float[])v) w.Write(f); return;
                case ArchiveType.Colour:
                    {
                        // stored as Int32 ARGB (little endian: B, G, R, A); value given as "#RRGGBB" or "#AARRGGBB"
                        var s = ((string)v).TrimStart('#');
                        if (s.Length == 6) s = "FF" + s;
                        w.Write(uint.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        return;
                    }
                case ArchiveType.Point3D: case ArchiveType.Interval: case ArchiveType.Plane: foreach (var d in (double[])v) w.Write(d); return;
                case ArchiveType.Point: case ArchiveType.Version: foreach (var i in (int[])v) w.Write(i); return;
            }
            throw new ArgumentException($"Archive type {t} cannot be written.");
        }
    }
}
