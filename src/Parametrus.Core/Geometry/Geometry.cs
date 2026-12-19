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

namespace Parametrus.Core.Geometry
{
    /// <summary>Tolerances used by geometry helpers (model units, usually mm).</summary>
    public static class Tolerance
    {
        public const double Length = 1e-6;
        public const double Angle = 1e-9;
    }

    public readonly struct Vector3 : IEquatable<Vector3>, IFormattable
    {
        public readonly double X, Y, Z;
        public Vector3(double x, double y, double z) { X = x; Y = y; Z = z; }

        public static readonly Vector3 Zero = new Vector3(0, 0, 0);
        public static readonly Vector3 XAxis = new Vector3(1, 0, 0);
        public static readonly Vector3 YAxis = new Vector3(0, 1, 0);
        public static readonly Vector3 ZAxis = new Vector3(0, 0, 1);

        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public bool IsZero => Length < Tolerance.Length;

        public Vector3 Unitize()
        {
            var l = Length;
            return l < Tolerance.Length ? Zero : new Vector3(X / l, Y / l, Z / l);
        }

        public static double Dot(Vector3 a, Vector3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static Vector3 Cross(Vector3 a, Vector3 b) => new Vector3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        /// <summary>Angle in radians between two vectors.</summary>
        public static double Angle(Vector3 a, Vector3 b)
        {
            var d = a.Length * b.Length;
            if (d < Tolerance.Length) return 0;
            return Math.Acos(Math.Max(-1, Math.Min(1, Dot(a, b) / d)));
        }

        /// <summary>Rotates the vector around an axis (Rodrigues).</summary>
        public Vector3 Rotate(double angleRad, Vector3 axis)
        {
            var k = axis.Unitize();
            double c = Math.Cos(angleRad), s = Math.Sin(angleRad);
            return this * c + Cross(k, this) * s + k * (Dot(k, this) * (1 - c));
        }

        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vector3 operator -(Vector3 a) => new Vector3(-a.X, -a.Y, -a.Z);
        public static Vector3 operator *(Vector3 a, double f) => new Vector3(a.X * f, a.Y * f, a.Z * f);
        public static Vector3 operator *(double f, Vector3 a) => a * f;
        public static Vector3 operator /(Vector3 a, double f) => new Vector3(a.X / f, a.Y / f, a.Z / f);

        public bool Equals(Vector3 o) => X == o.X && Y == o.Y && Z == o.Z;
        public override bool Equals(object obj) => obj is Vector3 v && Equals(v);
        public override int GetHashCode() => (X, Y, Z).GetHashCode();
        public override string ToString() => ToString(null, CultureInfo.InvariantCulture);
        public string ToString(string format, IFormatProvider fp) =>
            string.Format(CultureInfo.InvariantCulture, "<{0:0.###}, {1:0.###}, {2:0.###}>", X, Y, Z);
    }

    public readonly struct Point3 : IEquatable<Point3>, IFormattable
    {
        public readonly double X, Y, Z;
        public Point3(double x, double y, double z) { X = x; Y = y; Z = z; }

        public static readonly Point3 Origin = new Point3(0, 0, 0);

        public double DistanceTo(Point3 o) => (this - o).Length;

        public static Point3 operator +(Point3 p, Vector3 v) => new Point3(p.X + v.X, p.Y + v.Y, p.Z + v.Z);
        public static Point3 operator -(Point3 p, Vector3 v) => new Point3(p.X - v.X, p.Y - v.Y, p.Z - v.Z);
        public static Vector3 operator -(Point3 a, Point3 b) => new Vector3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Point3 operator *(Point3 p, double f) => new Point3(p.X * f, p.Y * f, p.Z * f);

        public static Point3 Lerp(Point3 a, Point3 b, double t) => new Point3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);

        public static Point3 Average(IEnumerable<Point3> pts)
        {
            double x = 0, y = 0, z = 0; int n = 0;
            foreach (var p in pts) { x += p.X; y += p.Y; z += p.Z; n++; }
            return n == 0 ? Origin : new Point3(x / n, y / n, z / n);
        }

        public bool EpsilonEquals(Point3 o, double tol = Tolerance.Length) => DistanceTo(o) <= tol;

        public bool Equals(Point3 o) => X == o.X && Y == o.Y && Z == o.Z;
        public override bool Equals(object obj) => obj is Point3 p && Equals(p);
        public override int GetHashCode() => (X, Y, Z).GetHashCode();
        public override string ToString() => ToString(null, CultureInfo.InvariantCulture);
        public string ToString(string format, IFormatProvider fp) =>
            string.Format(CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###}, {2:0.###})", X, Y, Z);

        /// <summary>Parses "x,y,z", "x;y;z", "(x, y, z)" or "x y z" (invariant culture). Missing Z = 0.</summary>
        public static bool TryParse(string s, out Point3 p)
        {
            p = Origin;
            if (string.IsNullOrWhiteSpace(s)) return false;
            var parts = s.Trim().Trim('(', ')', '{', '}', '<', '>', '[', ']')
                .Split(new[] { ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts.Length > 3) return false;
            var v = new double[3];
            for (int i = 0; i < parts.Length; i++)
                if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return false;
            p = new Point3(v[0], v[1], v[2]);
            return true;
        }
    }

    public sealed class Line3 : IFormattable
    {
        public Point3 Start { get; }
        public Point3 End { get; }
        public Line3(Point3 start, Point3 end) { Start = start; End = end; }

        public Vector3 Direction => End - Start;
        public double Length => Direction.Length;
        public Point3 PointAt(double t) => Point3.Lerp(Start, End, t);
        public Point3 MidPoint => PointAt(0.5);
        public Line3 Reversed() => new Line3(End, Start);

        /// <summary>Normalized parameter of the closest point on the infinite line.</summary>
        public double ClosestParameter(Point3 p)
        {
            var d = Direction;
            var l2 = Vector3.Dot(d, d);
            return l2 < Tolerance.Length ? 0 : Vector3.Dot(p - Start, d) / l2;
        }

        public Point3 ClosestPoint(Point3 p, bool limitToSegment = true)
        {
            var t = ClosestParameter(p);
            if (limitToSegment) t = Math.Max(0, Math.Min(1, t));
            return PointAt(t);
        }

        public override string ToString() => ToString(null, CultureInfo.InvariantCulture);
        public string ToString(string format, IFormatProvider fp) => $"Line {Start} -> {End}";
    }

    /// <summary>Right handed coordinate system (origin + orthonormal axes).</summary>
    public sealed class Plane3 : IFormattable
    {
        public Point3 Origin { get; }
        public Vector3 XAxis { get; }
        public Vector3 YAxis { get; }
        public Vector3 ZAxis => Vector3.Cross(XAxis, YAxis);

        public Plane3(Point3 origin, Vector3 xAxis, Vector3 yAxis)
        {
            var x = xAxis.Unitize();
            var z = Vector3.Cross(x, yAxis).Unitize();
            if (x.IsZero || z.IsZero) throw new ArgumentException("Plane axes are parallel or zero.");
            Origin = origin;
            XAxis = x;
            YAxis = Vector3.Cross(z, x).Unitize();
        }

        public static Plane3 WorldXY => new Plane3(Point3.Origin, Vector3.XAxis, Vector3.YAxis);
        public static Plane3 WorldXZ => new Plane3(Point3.Origin, Vector3.XAxis, Vector3.ZAxis);
        public static Plane3 WorldYZ => new Plane3(Point3.Origin, Vector3.YAxis, Vector3.ZAxis);

        public static Plane3 FromNormal(Point3 origin, Vector3 normal)
        {
            var n = normal.Unitize();
            var helper = Math.Abs(n.Z) < 0.9 ? Vector3.ZAxis : Vector3.XAxis;
            var x = Vector3.Cross(helper, n).Unitize();
            return new Plane3(origin, x, Vector3.Cross(n, x));
        }

        public Point3 PointAt(double u, double v, double w = 0) => Origin + XAxis * u + YAxis * v + ZAxis * w;

        /// <summary>Local coordinates of a world point.</summary>
        public Point3 ToLocal(Point3 p)
        {
            var d = p - Origin;
            return new Point3(Vector3.Dot(d, XAxis), Vector3.Dot(d, YAxis), Vector3.Dot(d, ZAxis));
        }

        public Point3 Project(Point3 p) { var l = ToLocal(p); return PointAt(l.X, l.Y); }

        public override string ToString() => ToString(null, CultureInfo.InvariantCulture);
        public string ToString(string format, IFormatProvider fp) => $"Plane O{Origin} X{XAxis} Y{YAxis}";
    }

    public readonly struct Interval : IFormattable
    {
        public readonly double Min, Max;
        public Interval(double a, double b) { Min = a; Max = b; }
        public double Length => Max - Min;
        public double ValueAt(double t) => Min + (Max - Min) * t;
        public bool Contains(double v) => v >= Math.Min(Min, Max) && v <= Math.Max(Min, Max);
        public override string ToString() => ToString(null, CultureInfo.InvariantCulture);
        public string ToString(string f, IFormatProvider fp) => string.Format(CultureInfo.InvariantCulture, "[{0:0.###} To {1:0.###}]", Min, Max);

        public static bool TryParse(string s, out Interval iv)
        {
            iv = default;
            if (string.IsNullOrWhiteSpace(s)) return false;
            var t = s.Trim().Trim('[', ']', '(', ')');
            var parts = t.Split(new[] { " To ", " to ", "..", ";", "," }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2) return false;
            if (!double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var a)) return false;
            if (!double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var b)) return false;
            iv = new Interval(a, b);
            return true;
        }
    }

    /// <summary>Open or closed polyline.</summary>
    public sealed class Polyline3 : IFormattable
    {
        public IReadOnlyList<Point3> Points { get; }
        public Polyline3(IEnumerable<Point3> pts) { Points = pts.ToList(); }
        public bool IsClosed => Points.Count > 2 && Points[0].EpsilonEquals(Points[Points.Count - 1]);
        public double Length
        {
            get { double l = 0; for (int i = 1; i < Points.Count; i++) l += Points[i].DistanceTo(Points[i - 1]); return l; }
        }
        public IEnumerable<Line3> Segments()
        {
            for (int i = 1; i < Points.Count; i++) yield return new Line3(Points[i - 1], Points[i]);
        }
        public override string ToString() => ToString(null, CultureInfo.InvariantCulture);
        public string ToString(string f, IFormatProvider fp) => $"Polyline ({Points.Count} points)";
    }
}
