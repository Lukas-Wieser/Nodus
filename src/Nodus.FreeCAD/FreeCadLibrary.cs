using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using Nodus.Core.Data;
using Nodus.Core.Geometry;
using Nodus.Core.Graph;
using Nodus.Core.Serialization;

namespace Nodus.FreeCAD
{
    /// <summary>Reference to a document object in FreeCAD ("Document#Name"). The internal Name is unique and stable, the Label is what the user sees.</summary>
    public sealed class FcObject : IEquatable<FcObject>
    {
        public FcObject(string doc, string name, string label = null, string typeId = null, string ifcType = null)
        {
            Doc = doc ?? ""; Name = name ?? ""; Label = label ?? name; TypeId = typeId ?? ""; IfcType = ifcType ?? "";
        }

        public string Doc { get; }
        public string Name { get; }
        public string Label { get; }
        public string TypeId { get; }
        public string IfcType { get; }

        /// <summary>"Doc#Name" – what the bridge understands as object reference.</summary>
        public string Key => string.IsNullOrEmpty(Doc) ? Name : Doc + "#" + Name;

        public static FcObject FromJson(JsonNode n)
        {
            if (!(n is JsonObject o)) return null;
            if (o["$obj"] is JsonObject inner) o = inner;
            return new FcObject((string)o["doc"], (string)o["name"], (string)o["label"], (string)o["type"], (string)o["ifc"]);
        }

        public static FcObject Parse(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return null;
            key = key.Trim();
            var i = key.IndexOf('#');
            return i > 0 ? new FcObject(key.Substring(0, i), key.Substring(i + 1)) : new FcObject("", key);
        }

        public bool Equals(FcObject other) => other != null && string.Equals(Key, other.Key, StringComparison.Ordinal);
        public override bool Equals(object obj) => Equals(obj as FcObject);
        public override int GetHashCode() => Key.GetHashCode();

        public override string ToString()
        {
            var kind = !string.IsNullOrEmpty(IfcType) ? IfcType : TypeId.Contains("::") ? TypeId.Substring(TypeId.IndexOf("::", StringComparison.Ordinal) + 2) : TypeId;
            return Label != Name ? $"{kind} '{Label}' [{Name}]" : $"{kind} [{Name}]";
        }
    }

    /// <summary>Registers conversions and preview formatting for FreeCAD objects.</summary>
    public sealed class FreeCadLibrary : INodeLibrary
    {
        public string Name => "FreeCAD";

        public void Initialize()
        {
            ValueConverter.Register(Convert);
            DisplayFormatter.Register(o => o is FcObject f ? f.ToString() : null);
            ValueSerializer.Register("fcobj", o => o is FcObject, o => ((FcObject)o).Key, FcObject.Parse);
        }

        private static bool Convert(object value, Type target, out object result)
        {
            result = null;
            if (target == typeof(FcObject))
            {
                if (value is string s) { result = FcObject.Parse(s); return result != null; }
                return false;
            }
            if (target == typeof(string) && value is FcObject f) { result = f.Key; return true; }
            return false;
        }
    }

    /// <summary>Access to the running FreeCAD (via the NodusBridge addon).</summary>
    public static class FreeCadContext
    {
        private static FreeCadClient _client;
        private static DateTime _checked = DateTime.MinValue;
        private static bool _connected;

        public static FreeCadClient Client
        {
            get => _client ?? (_client = new FreeCadClient(Environment.GetEnvironmentVariable("NODUS_FREECAD_HOST") ?? "127.0.0.1", FreeCadClient.PortFromEnvironment()));
            set { _client?.Dispose(); _client = value; _checked = DateTime.MinValue; }
        }

        /// <summary>Answer of the last successful ping (versions, active document).</summary>
        public static JsonNode LastPing { get; private set; }
        public static string LastError { get; private set; }

        /// <summary>Checks the connection; the result is cached for one second (many nodes ask during one solution).</summary>
        public static bool IsConnected
        {
            get
            {
                if ((DateTime.UtcNow - _checked).TotalSeconds < 1) return _connected;
                _connected = Client.TryPing(out var info, out var err);
                LastPing = info; LastError = err;
                _checked = DateTime.UtcNow;
                return _connected;
            }
        }

        public static void EnsureConnected()
        {
            if (!IsConnected) throw new InvalidOperationException("No connection to FreeCAD. Start FreeCAD with the NodusBridge addon (Solution > FreeCAD: install bridge). " + LastError);
        }

        public static JsonNode Call(string cmd, JsonObject args = null)
        {
            try { return Client.Call(cmd, args); }
            catch (System.IO.IOException) { _checked = DateTime.MinValue; throw; }
        }

        // ------------------------------------------------------------ JSON helpers

        public static JsonArray J(Point3 p) => new JsonArray(p.X, p.Y, p.Z);
        public static JsonArray J(Vector3 v) => new JsonArray(v.X, v.Y, v.Z);
        public static JsonObject J(Plane3 p) => new JsonObject { ["o"] = J(p.Origin), ["x"] = J(p.XAxis), ["y"] = J(p.YAxis) };
        public static JsonArray J(IEnumerable<Point3> pts) => new JsonArray(pts.Select(p => (JsonNode)J(p)).ToArray());

        public static Point3 P(JsonNode n) => n is JsonArray a && a.Count >= 3 ? new Point3(D(a[0]), D(a[1]), D(a[2])) : Point3.Origin;
        public static Vector3 Vec(JsonNode n) => n is JsonArray a && a.Count >= 3 ? new Vector3(D(a[0]), D(a[1]), D(a[2])) : new Vector3(0, 0, 0);
        public static Plane3 Pl(JsonNode n) => n is JsonObject o ? new Plane3(P(o["o"]), Vec(o["x"]), Vec(o["y"])) : null;
        public static double D(JsonNode n) => n == null ? 0 : n.GetValue<double>();

        /// <summary>Nodus value to bridge JSON (points, vectors, planes and objects get tags the bridge turns into FreeCAD types).</summary>
        public static JsonNode ToJson(object v)
        {
            switch (v)
            {
                case null: return null;
                case bool b: return b;
                case int i: return i;
                case long l: return l;
                case double d: return d;
                case float f: return f;
                case string s: return s;
                case Point3 p: return new JsonObject { ["$v"] = J(p) };
                case Vector3 vec: return new JsonObject { ["$v"] = J(vec) };
                case Plane3 pl: return new JsonObject { ["$pl"] = J(pl) };
                case FcObject o: return new JsonObject { ["$obj"] = new JsonObject { ["doc"] = o.Doc, ["name"] = o.Name } };
                case System.Collections.IEnumerable e: return new JsonArray(e.Cast<object>().Select(ToJson).ToArray());
            }
            return System.Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        /// <summary>Bridge JSON to Nodus values.</summary>
        public static object FromJson(JsonNode n)
        {
            switch (n)
            {
                case null: return null;
                case JsonObject o when o["$v"] != null: { var p = P(o["$v"]); return p; }
                case JsonObject o when o["$pl"] != null: return Pl(o["$pl"]);
                case JsonObject o when o["$obj"] != null: return FcObject.FromJson(o);
                case JsonArray a: return a.Select(FromJson).ToList();
                case JsonObject o: return o.ToJsonString();
                case JsonValue v:
                    if (v.TryGetValue<bool>(out var b)) return b;
                    if (v.TryGetValue<long>(out var l)) return l >= int.MinValue && l <= int.MaxValue ? (object)(int)l : (double)l;
                    if (v.TryGetValue<double>(out var d)) return d;
                    if (v.TryGetValue<string>(out var s)) return s;
                    return v.ToJsonString();
            }
            return n.ToJsonString();
        }
    }
}
