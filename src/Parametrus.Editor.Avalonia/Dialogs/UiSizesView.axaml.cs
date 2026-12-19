// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.


using System;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Parametrus.Editor.Avalonia
{
    /// <summary>Node and ribbon sizes. <see cref="SizesChanged"/> fires for every change (live preview).</summary>
    public partial class UiSizesView : UserControl
    {
        public event Action SizesChanged;

        public double NodeScale => (double)(NodeScaleBox.Value ?? 115) / 100.0;
        public double RibbonFont => (double)(RibbonFontBox.Value ?? 12.5m);
        public double RibbonIcon => (double)(RibbonIconBox.Value ?? 18);
        public double HeaderFont => (double)(HeaderFontBox.Value ?? 12);
        public double HeaderIcon => (double)(HeaderIconBox.Value ?? 16);

        public UiSizesView()
        {
            InitializeComponent();
            Setup(UiSettings.NodeScale, UiSettings.RibbonFontSize, UiSettings.RibbonIconSize, UiSettings.HeaderFontSize, UiSettings.HeaderIconSize);
        }

        private void Setup(double nodeScale, double ribbonFont, double ribbonIcon, double headerFont, double headerIcon)
        {
            Set(nodeScale, ribbonFont, ribbonIcon, headerFont, headerIcon);
            foreach (var n in new[] { NodeScaleBox, RibbonFontBox, RibbonIconBox, HeaderFontBox, HeaderIconBox })
                n.ValueChanged += (s, e) => SizesChanged?.Invoke();
        }

#if HOTAVALONIA_ENABLE
        [HotAvalonia.AvaloniaHotReload]
        private void OnHotReload()
        {
            var v = (NodeScale, RibbonFont, RibbonIcon, HeaderFont, HeaderIcon);
            InitializeComponent(false);
            Setup(v.Item1, v.Item2, v.Item3, v.Item4, v.Item5);
        }
#endif

        private void Set(double nodeScale, double ribbonFont, double ribbonIcon, double headerFont, double headerIcon)
        {
            NodeScaleBox.Value = (decimal)(nodeScale * 100);
            RibbonFontBox.Value = (decimal)ribbonFont;
            RibbonIconBox.Value = (decimal)ribbonIcon;
            HeaderFontBox.Value = (decimal)headerFont;
            HeaderIconBox.Value = (decimal)headerIcon;
        }

        private void OnDefaults(object sender, RoutedEventArgs e) =>
            Set(UiSettings.DefaultNodeScale, UiSettings.DefaultRibbonFont, UiSettings.DefaultRibbonIcon, UiSettings.DefaultHeaderFont, UiSettings.DefaultHeaderIcon);
    }
}
