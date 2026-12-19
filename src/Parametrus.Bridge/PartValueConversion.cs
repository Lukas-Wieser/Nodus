using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Parametrus.Core.Data;

namespace Parametrus.Bridge
{
    /// <summary>
    /// Converts the bundled part values between the host neutral Bridge types and the Tekla ones
    /// (Parametrus.Tekla.PartAttributes / PartPositionValue) when several hosts are active at once.
    /// Works by reflection over same-named fields (enums by name), because Parametrus.Tekla is net48 and cannot be referenced here.
    /// </summary>
    public static class PartValueConversion
    {
        private static bool _registered;
        private static readonly object _lock = new object();

        public static void EnsureRegistered()
        {
            lock (_lock)
            {
                if (_registered) return;
                _registered = true;
                ValueConverter.Register(Convert);
            }
        }

        private static string Kind(Type t)
        {
            if (t == typeof(BridgePartAttributes)) return "attributes";
            if (t == typeof(BridgePartPositionValue)) return "position";
            if (t.Namespace == "Parametrus.Tekla" && t.Name == "PartAttributes") return "attributes";
            if (t.Namespace == "Parametrus.Tekla" && t.Name == "PartPositionValue") return "position";
            return null;
        }

        private static bool IsBridge(Type t) => t == typeof(BridgePartAttributes) || t == typeof(BridgePartPositionValue);

        private static bool Convert(object value, Type target, out object result)
        {
            result = null;
            if (value == null) return false;
            var src = value.GetType();
            if (src == target) return false;
            var k = Kind(src);
            if (k == null || k != Kind(target) || IsBridge(src) == IsBridge(target)) return false;
            try
            {
                var o = Activator.CreateInstance(target);
                foreach (var tf in target.GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    var sf = src.GetField(tf.Name, BindingFlags.Public | BindingFlags.Instance);
                    if (sf == null) continue;
                    var v = sf.GetValue(value);
                    if (v != null && tf.FieldType.IsEnum && !tf.FieldType.IsInstanceOfType(v)) v = Enum.Parse(tf.FieldType, v.ToString(), true);
                    else if (v is IList list && tf.FieldType != typeof(string) && tf.FieldType.IsInstanceOfType(Activator.CreateInstance(typeof(List<string>))))
                        v = new List<string>((IEnumerable<string>)list);
                    tf.SetValue(o, v);
                }
                result = o;
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
