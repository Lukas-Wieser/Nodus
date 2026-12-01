// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;

namespace Nodus.Core.Hosting
{
    /// <summary>
    /// Lets a node ask the user during a solution (e.g. "create the missing property?"). The editor installs
    /// <see cref="Handler"/> and shows a modal dialog; without an editor (tests, command line) nothing is asked.
    /// </summary>
    public static class UserPrompt
    {
        /// <summary>(title, text, buttons) → index of the pressed button, -1 = closed. Null = no user interface.</summary>
        public static Func<string, string, string[], int> Handler { get; set; }

        /// <summary>True when a user can be asked.</summary>
        public static bool Available => Handler != null;

        /// <summary>Shows the question and waits for the answer; -1 when closed or no user interface is available.</summary>
        public static int Ask(string title, string text, params string[] buttons)
        {
            var h = Handler;
            if (h == null) return -1;
            try { return h(title, text, buttons); }
            catch { return -1; }
        }
    }
}
