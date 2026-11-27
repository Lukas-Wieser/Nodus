// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using Nodus.Core.Graph;

namespace Nodus.Core.Hosting
{
    /// <summary>
    /// The CAD/BIM application a Nodus variant talks to (Tekla Structures, FreeCAD, ...).
    /// Core, editor and standard nodes are shared; everything host specific (connection, diagnostics,
    /// which nodes change the model) goes through this interface. One adapter is active per process.
    /// </summary>
    public interface IHostAdapter
    {
        /// <summary>Short name shown in menus and the status bar, e.g. "Tekla" or "FreeCAD".</summary>
        string Name { get; }

        /// <summary>Program name, e.g. "Nodus" (window title).</summary>
        string AppName { get; }

        /// <summary>Id prefix of the host's nodes, e.g. "tekla.".</summary>
        string NodeIdPrefix { get; }

        /// <summary>Checks the connection to the running application. <paramref name="detail"/>: reason when not connected or extra info.</summary>
        bool CheckConnection(out string detail);

        /// <summary>Text for the diagnostics dialog (search paths, load errors, versions, ...).</summary>
        string Diagnostics();

        /// <summary>True for nodes whose "Run" input changes the model (used for "Run on/off for all" and the warning when opening a file).</summary>
        bool IsModelWriter(Node node);

        /// <summary>True for writers that "Run on/off for all nodes" switches (delete/save nodes are left alone).</summary>
        bool IncludeInRunAll(Node node);

        /// <summary>Extra host commands for the Solution menu (install, start, ...).</summary>
        IEnumerable<HostCommand> Commands { get; }
    }

    /// <summary>A menu command of the host. <see cref="Execute"/> returns a message for the user (null = none).</summary>
    public sealed class HostCommand
    {
        public HostCommand(string name, Func<string> execute, string description = null, bool briefMessage = false) { Name = name; Execute = execute; Description = description; BriefMessage = briefMessage; }
        /// <summary>The message is only a confirmation (e.g. "Started …"): the editor closes it after a few seconds.</summary>
        public bool BriefMessage { get; }
        /// <summary>Menu text; '_' marks the access key.</summary>
        public string Name { get; }
        public string Description { get; }
        public Func<string> Execute { get; }
    }

    /// <summary>Common behaviour; hosts override what they need.</summary>
    public abstract class HostAdapterBase : IHostAdapter
    {
        public abstract string Name { get; }
        public virtual string AppName => "Nodus (" + Name + ")";
        public abstract string NodeIdPrefix { get; }
        public abstract bool CheckConnection(out string detail);
        public virtual string Diagnostics() => "";
        public virtual IEnumerable<HostCommand> Commands => Enumerable.Empty<HostCommand>();

        /// <summary>Node ids that have a Run input but are never switched by "Run on for all" (e.g. delete nodes).</summary>
        protected virtual IEnumerable<string> RunExcluded => Enumerable.Empty<string>();

        public virtual bool IsModelWriter(Node node) =>
            node?.Info != null && node.Info.Id.StartsWith(NodeIdPrefix, StringComparison.OrdinalIgnoreCase)
            && node.Inputs.Any(i => i.Name == "Run");

        public virtual bool IncludeInRunAll(Node node) =>
            IsModelWriter(node) && !RunExcluded.Contains(node.Info.Id, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>No host: only the standard nodes (tests, plain editor).</summary>
    public sealed class NoHostAdapter : HostAdapterBase
    {
        public override string Name => "None";
        public override string AppName => "Nodus";
        public override string NodeIdPrefix => "\u0000";
        public override bool CheckConnection(out string detail) { detail = "no host application"; return false; }
        public override bool IsModelWriter(Node node) => false;
    }

    public static class Host
    {
        private static IHostAdapter _current = new NoHostAdapter();

        /// <summary>The active host of this process (set once at start-up by the launcher).</summary>
        public static IHostAdapter Current
        {
            get => _current;
            set => _current = value ?? new NoHostAdapter();
        }
    }
}
