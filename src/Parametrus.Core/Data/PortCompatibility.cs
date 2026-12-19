// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Concurrent;

namespace Parametrus.Core.Data
{
    public enum Compatibility { Yes, Maybe, No }

    /// <summary>
    /// Type level check whether data of one port type can flow into another (used by the editor to highlight ports while
    /// dragging a wire). "Maybe" = depends on the values (e.g. text → number) or on converters that cannot be probed.
    /// </summary>
    public static class PortCompatibility
    {
        private static readonly ConcurrentDictionary<(Type, Type), Compatibility> _cache = new ConcurrentDictionary<(Type, Type), Compatibility>();

        private static bool IsNumber(Type t) => t == typeof(double) || t == typeof(int) || t == typeof(long) || t == typeof(float) || t == typeof(bool);

        public static Compatibility Check(Type from, Type to)
        {
            if (from == null || to == null) return Compatibility.Maybe;
            return _cache.GetOrAdd((from, to), k => Compute(k.Item1, k.Item2));
        }

        private static Compatibility Compute(Type from, Type to)
        {
            from = Nullable.GetUnderlyingType(from) ?? from;
            to = Nullable.GetUnderlyingType(to) ?? to;
            if (to == typeof(object) || to.IsAssignableFrom(from) || to == typeof(string)) return Compatibility.Yes;
            if (from == typeof(object) || from == typeof(string)) return Compatibility.Maybe;
            if (IsNumber(from) && IsNumber(to)) return Compatibility.Yes;
            if (IsNumber(from) && to.IsEnum) return Compatibility.Maybe;
            if (from.IsAssignableFrom(to)) return Compatibility.Maybe;     // base type → derived type: depends on the object

            // probe with a sample value where that is safe (value types and Parametrus' own types)
            object sample = null;
            try
            {
                if (from.IsValueType) sample = Activator.CreateInstance(from);
                else if (from.Assembly == typeof(PortCompatibility).Assembly && from.GetConstructor(Type.EmptyTypes) != null) sample = Activator.CreateInstance(from);
            }
            catch { sample = null; }
            if (sample == null) return Compatibility.Maybe;
            try { return ValueConverter.TryConvert(sample, to, out _) ? Compatibility.Yes : (from.Assembly == typeof(PortCompatibility).Assembly || from.IsPrimitive ? Compatibility.No : Compatibility.Maybe); }
            catch { return Compatibility.Maybe; }
        }
    }
}
