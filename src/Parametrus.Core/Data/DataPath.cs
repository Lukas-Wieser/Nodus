// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parametrus.Core.Data
{
    /// <summary>
    /// Immutable address of a branch in a <see cref="DataTree"/>, e.g. {0;2;1}.
    /// Ordering is lexicographic on the indices, shorter paths first on equal prefix.
    /// </summary>
    public sealed class DataPath : IEquatable<DataPath>, IComparable<DataPath>
    {
        private readonly int[] _indices;
        private readonly int _hash;

        public static readonly DataPath Root = new DataPath(0);

        public DataPath(params int[] indices)
        {
            if (indices == null || indices.Length == 0) indices = new[] { 0 };
            _indices = (int[])indices.Clone();
            unchecked
            {
                int h = 17;
                foreach (var i in _indices) h = h * 31 + i;
                _hash = h;
            }
        }

        public DataPath(IEnumerable<int> indices) : this(indices?.ToArray()) { }

        public int Length => _indices.Length;
        public int this[int i] => _indices[i];
        public IReadOnlyList<int> Indices => _indices;
        public int Last => _indices[_indices.Length - 1];

        public DataPath Append(params int[] more)
        {
            var arr = new int[_indices.Length + more.Length];
            _indices.CopyTo(arr, 0);
            more.CopyTo(arr, _indices.Length);
            return new DataPath(arr);
        }

        public DataPath Prepend(params int[] more)
        {
            var arr = new int[_indices.Length + more.Length];
            more.CopyTo(arr, 0);
            _indices.CopyTo(arr, more.Length);
            return new DataPath(arr);
        }

        /// <summary>Removes the last index. A path of length 1 becomes {0}.</summary>
        public DataPath Parent() => _indices.Length <= 1 ? Root : new DataPath(_indices.Take(_indices.Length - 1));

        /// <summary>Removes <paramref name="count"/> indices from the end (keeps at least one).</summary>
        public DataPath Trim(int count)
        {
            int keep = Math.Max(1, _indices.Length - Math.Max(0, count));
            return new DataPath(_indices.Take(keep));
        }

        public DataPath SubPath(int start, int length) => new DataPath(_indices.Skip(start).Take(length));

        public bool StartsWith(DataPath prefix)
        {
            if (prefix.Length > Length) return false;
            for (int i = 0; i < prefix.Length; i++) if (prefix[i] != _indices[i]) return false;
            return true;
        }

        public bool Equals(DataPath other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null || other._hash != _hash || other._indices.Length != _indices.Length) return false;
            for (int i = 0; i < _indices.Length; i++) if (_indices[i] != other._indices[i]) return false;
            return true;
        }

        public override bool Equals(object obj) => Equals(obj as DataPath);
        public override int GetHashCode() => _hash;

        public int CompareTo(DataPath other)
        {
            if (other is null) return 1;
            int n = Math.Min(Length, other.Length);
            for (int i = 0; i < n; i++)
            {
                int c = _indices[i].CompareTo(other._indices[i]);
                if (c != 0) return c;
            }
            return Length.CompareTo(other.Length);
        }

        public static bool operator ==(DataPath a, DataPath b) => a is null ? b is null : a.Equals(b);
        public static bool operator !=(DataPath a, DataPath b) => !(a == b);

        public override string ToString() => "{" + string.Join(";", _indices.Select(i => i.ToString(CultureInfo.InvariantCulture))) + "}";

        /// <summary>Parses "{0;1;2}", "0;1;2" or "0,1,2".</summary>
        public static DataPath Parse(string text)
        {
            if (!TryParse(text, out var p)) throw new FormatException($"Invalid path '{text}'.");
            return p;
        }

        public static bool TryParse(string text, out DataPath path)
        {
            path = null;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var t = text.Trim().TrimStart('{').TrimEnd('}');
            var parts = t.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return false;
            var idx = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (!int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out idx[i])) return false;
            path = new DataPath(idx);
            return true;
        }
    }
}
