// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using Parametrus.Core.Geometry;

namespace Parametrus.Core.Data
{
    /// <summary>A converter attempts to turn a value into the target type.</summary>
    public delegate bool ConversionHandler(object value, Type target, out object result);

    /// <summary>
    /// Central, extensible type conversion used when a node reads its inputs.
    /// Libraries (e.g. the Tekla library) register additional converters on startup.
    /// </summary>
    public static class ValueConverter
    {
        private static readonly List<ConversionHandler> _handlers = new List<ConversionHandler>();
        private static readonly object _lock = new object();

        public static void Register(ConversionHandler handler)
        {
            lock (_lock) _handlers.Insert(0, handler);
        }

        public static bool TryConvert<T>(object value, out T result)
        {
            if (TryConvert(value, typeof(T), out var o)) { result = (T)o; return true; }
            result = default;
            return false;
        }

        public static T Convert<T>(object value)
        {
            if (TryConvert<T>(value, out var r)) return r;
            throw new InvalidCastException($"Cannot convert {Describe(value)} to {typeof(T).Name}.");
        }

        public static string Describe(object v) => v == null ? "<null>" : $"'{DisplayFormatter.Format(v)}' ({v.GetType().Name})";

        public static bool TryConvert(object value, Type target, out object result)
        {
            result = null;
            if (target == null) return false;
            if (value == null)
            {
                // null is only valid for reference types and Nullable<T>
                return !target.IsValueType || Nullable.GetUnderlyingType(target) != null;
            }
            var underlying = Nullable.GetUnderlyingType(target);
            if (underlying != null) target = underlying;

            // objects of a multi-host node: the one that fits the target type
            if (value is Parametrus.Core.Hosting.HostObjects ho && target != typeof(object) && !target.IsInstanceOfType(value) && target != typeof(string))
            {
                foreach (var v in ho.ByHost.Values)
                    if (TryConvert(v, target, out result)) return true;
                return false;
            }

            if (target == typeof(object) || target.IsInstanceOfType(value)) { result = value; return true; }

            ConversionHandler[] snapshot;
            lock (_lock) snapshot = _handlers.ToArray();
            foreach (var h in snapshot)
            {
                try
                {
                    if (h(value, target, out result)) return true;
                }
                catch { /* try next */ }
            }
            return BuiltIn(value, target, out result);
        }

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static bool BuiltIn(object value, Type target, out object result)
        {
            result = null;
            if (target == typeof(string))
            {
                result = DisplayFormatter.Format(value);
                return true;
            }

            if (target == typeof(double) || target == typeof(int) || target == typeof(long) || target == typeof(float) || target == typeof(bool))
            {
                double d;
                switch (value)
                {
                    case string s:
                        s = s.Trim();
                        if (target == typeof(bool))
                        {
                            if (bool.TryParse(s, out var b)) { result = b; return true; }
                            if (s == "1" || s.Equals("yes", StringComparison.OrdinalIgnoreCase) || s.Equals("ja", StringComparison.OrdinalIgnoreCase)) { result = true; return true; }
                            if (s == "0" || s.Equals("no", StringComparison.OrdinalIgnoreCase) || s.Equals("nein", StringComparison.OrdinalIgnoreCase)) { result = false; return true; }
                            return false;
                        }
                        if (!double.TryParse(s, NumberStyles.Float, Inv, out d)) return false;
                        break;
                    case bool bb: d = bb ? 1 : 0; break;
                    case IConvertible c when !(value is string) && !(value is char):
                        try { d = c.ToDouble(Inv); } catch { return false; }
                        break;
                    default: return false;
                }
                if (target == typeof(double)) result = d;
                else if (target == typeof(float)) result = (float)d;
                else if (target == typeof(int))
                {
                    if (double.IsNaN(d) || d > int.MaxValue || d < int.MinValue) return false;
                    result = (int)Math.Round(d, MidpointRounding.AwayFromZero);
                }
                else if (target == typeof(long)) result = (long)Math.Round(d, MidpointRounding.AwayFromZero);
                else result = Math.Abs(d) > 1e-12;
                return true;
            }

            if (target == typeof(Point3))
            {
                switch (value)
                {
                    case Vector3 v: result = new Point3(v.X, v.Y, v.Z); return true;
                    case Plane3 pl: result = pl.Origin; return true;
                    case string s when Point3.TryParse(s, out var p): result = p; return true;
                }
                return false;
            }
            if (target == typeof(Vector3))
            {
                switch (value)
                {
                    case Point3 p: result = new Vector3(p.X, p.Y, p.Z); return true;
                    case Line3 l: result = l.Direction; return true;
                    case string s when Point3.TryParse(s, out var p2): result = new Vector3(p2.X, p2.Y, p2.Z); return true;
                }
                return false;
            }
            if (target == typeof(Plane3))
            {
                switch (value)
                {
                    case Point3 p: result = new Plane3(p, Vector3.XAxis, Vector3.YAxis); return true;
                }
                return false;
            }
            if (target == typeof(Interval))
            {
                switch (value)
                {
                    case string s when Interval.TryParse(s, out var iv): result = iv; return true;
                    case string s2 when double.TryParse(s2, NumberStyles.Float, Inv, out var d1): result = new Interval(0, d1); return true;
                    case Line3 l: result = new Interval(0, l.Length); return true;
                }
                if (value is IConvertible && !(value is string))
                {
                    try { result = new Interval(0, ((IConvertible)value).ToDouble(Inv)); return true; } catch { return false; }
                }
                return false;
            }
            if (target == typeof(Polyline3))
            {
                if (value is Line3 l) { result = new Polyline3(new[] { l.Start, l.End }); return true; }
                return false;
            }
            if (target == typeof(DataPath))
            {
                if (value is string s && DataPath.TryParse(s, out var path)) { result = path; return true; }
                if (value is int i) { result = new DataPath(i); return true; }
                return false;
            }
            if (target.IsEnum)
            {
                try
                {
                    if (value is string es) { result = Enum.Parse(target, es.Trim(), true); return true; }
                    if (value is IConvertible) { result = Enum.ToObject(target, System.Convert.ToInt32(value, Inv)); return true; }
                }
                catch { return false; }
            }
            return false;
        }
    }
}
