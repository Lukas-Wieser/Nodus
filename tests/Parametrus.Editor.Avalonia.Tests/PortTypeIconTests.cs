// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.


using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Parametrus.Core.Data;
using Parametrus.Core.Geometry;
using Xunit;

namespace Parametrus.Editor.Avalonia.Tests
{
    public class PortTypeIconTests
    {
        [AvaloniaTheory]   // PortTypeIcons builds Avalonia resources in its static constructor: needs the UI thread of the headless session
        [InlineData(typeof(object), PortTypeKind.Generic)]
        [InlineData(typeof(double), PortTypeKind.Number)]
        [InlineData(typeof(int), PortTypeKind.Integer)]
        [InlineData(typeof(long?), PortTypeKind.Integer)]
        [InlineData(typeof(bool), PortTypeKind.Boolean)]
        [InlineData(typeof(string), PortTypeKind.Text)]
        [InlineData(typeof(DayOfWeek), PortTypeKind.Enum)]
        [InlineData(typeof(Interval), PortTypeKind.Interval)]
        [InlineData(typeof(DataPath), PortTypeKind.Path)]
        [InlineData(typeof(Point3), PortTypeKind.Point)]
        [InlineData(typeof(Vector3), PortTypeKind.Vector)]
        [InlineData(typeof(Plane3), PortTypeKind.Plane)]
        [InlineData(typeof(Line3), PortTypeKind.Line)]
        [InlineData(typeof(Polyline3), PortTypeKind.Polyline)]
        [InlineData(typeof(Uri), PortTypeKind.Generic)]
        public void Kinds(Type t, PortTypeKind k) => Assert.Equal(k, PortTypeIcons.KindOf(t));

        [AvaloniaFact]
        public void NullIsGeneric() => Assert.Equal(PortTypeKind.Generic, PortTypeIcons.KindOf(null));

        [AvaloniaFact]
        public void AddNodeListShowsIcons()
        {
            var w = new AddNodeWindow();
            w.Show();
            try
            {
                var lb = w.FindControl<ListBox>("Results");
                Assert.NotEmpty(lb.ItemsSource.Cast<AddNodeEntry>());
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Contains(w.GetVisualDescendants().OfType<NodeIconView>(), v => v.Child != null);
            }
            finally { w.Close(); }
        }
    }
}
