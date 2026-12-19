// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parametrus.Core.Data
{
    /// <summary>Converts values to short human readable strings for previews. Libraries can register formatters for their types.</summary>
    public static class DisplayFormatter
    {
        private static readonly List<Func<object, string>> _formatters = new List<Func<object, string>>();
        private static readonly object _lock = new object();

        /// <summary>Registers a formatter; return null to pass to the next one.</summary>
        public static void Register(Func<object, string> formatter)
        {
            lock (_lock) _formatters.Insert(0, formatter);
        }

        public static string Format(object value)
        {
            if (value == null) return "<null>";
            Func<object, string>[] snapshot;
            lock (_lock) snapshot = _formatters.ToArray();
            foreach (var f in snapshot)
            {
                try
                {
                    var s = f(value);
                    if (s != null) return s;
                }
                catch { /* ignore broken formatter */ }
            }
            switch (value)
            {
                case double d: return d.ToString("0.######", CultureInfo.InvariantCulture);
                case float f: return f.ToString("0.######", CultureInfo.InvariantCulture);
                case bool b: return b ? "True" : "False";
                case IFormattable fo: return fo.ToString(null, CultureInfo.InvariantCulture);
                default: return value.ToString();
            }
        }
    }
}
