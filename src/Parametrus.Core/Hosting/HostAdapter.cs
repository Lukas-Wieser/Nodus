// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using Parametrus.Core.Graph;

namespace Parametrus.Core.Hosting
{
    /// <summary>
    /// The CAD/BIM application a Parametrus variant talks to (Tekla Structures, FreeCAD, ...).
    /// Core, editor and standard nodes are shared; everything host specific (connection, diagnostics,
    /// which nodes change the model) goes through this interface. One adapter is active per process.
    /// </summary>
    public interface IHostAdapter
    {
        /// <summary>Short name shown in menus and the status bar, e.g. "Tekla" or "FreeCAD".</summary>
        string Name { get; }

        /// <summary>Program name, e.g. "Parametrus" (window title).</summary>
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
        public virtual string AppName => "Parametrus (" + Name + ")";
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
        public override string AppName => "Parametrus";
        public override string NodeIdPrefix => "\u0000";
        public override bool CheckConnection(out string detail) { detail = "no host application"; return false; }
        public override bool IsModelWriter(Node node) => false;
    }

    /// <summary>
    /// Marks nodes that create or change objects in a host program (Tekla beam, FreeCAD plate, ...). In a session with
    /// several hosts, nodes of a <see cref="HostNodes"/> group that have this marker become one <see cref="MultiHostNode"/>.
    /// </summary>
    public interface IHostBakeNode { }

    /// <summary>
    /// A multi-host node (<see cref="IHostBakeNode"/>) that only reads (Get Property): its outputs carry the value of the first
    /// host that has one instead of one value per host.
    /// </summary>
    public interface IHostReadsFirst { }

    /// <summary>
    /// The host programs of this session. Several can be active at once (Tekla + FreeCAD + Blender); every host keeps its
    /// own connection and object tracking. The first one is the primary host: it decides where nodes without a group
    /// (e.g. presets, Get/Set property) go and what <see cref="Host.Current"/> returns.
    /// </summary>
    public static class Hosts
    {
        private static IReadOnlyList<IHostAdapter> _active = new IHostAdapter[0];

        /// <summary>The active hosts in priority order (never contains <see cref="NoHostAdapter"/>).</summary>
        public static IReadOnlyList<IHostAdapter> Active => _active;

        /// <summary>The first active host, or a <see cref="NoHostAdapter"/> when none is active.</summary>
        public static IHostAdapter Primary => _active.Count > 0 ? _active[0] : NoHost;

        private static readonly IHostAdapter NoHost = new NoHostAdapter();

        public static bool IsMulti => _active.Count > 1;

        /// <summary>Raised after <see cref="Set"/> changed the list.</summary>
        public static event EventHandler Changed;

        public static void Set(IEnumerable<IHostAdapter> hosts)
        {
            var list = new List<IHostAdapter>();
            foreach (var h in hosts ?? Enumerable.Empty<IHostAdapter>())
                if (h != null && !(h is NoHostAdapter) && !list.Any(x => x.NodeIdPrefix == h.NodeIdPrefix)) list.Add(h);
            _active = list;
            HostNodes.Rebuild();     // multi-host nodes exist while several hosts are active
            Changed?.Invoke(null, EventArgs.Empty);
        }

        public static IHostAdapter ByPrefix(string prefix) =>
            _active.FirstOrDefault(h => string.Equals(h.NodeIdPrefix, prefix, StringComparison.OrdinalIgnoreCase));

        /// <summary>The active host a node id belongs to (by id prefix), else null.</summary>
        public static IHostAdapter ForId(string nodeId) =>
            nodeId == null ? null : _active.FirstOrDefault(h => nodeId.StartsWith(h.NodeIdPrefix, StringComparison.OrdinalIgnoreCase));

        /// <summary>Hosts that are connected right now (cached by the hosts; used for the default targets of bake nodes).</summary>
        public static IEnumerable<IHostAdapter> Connected() => _active.Where(h => { try { return h.CheckConnection(out _); } catch { return false; } });

        /// <summary>True for nodes whose "Run" input changes a model: a node of any active host, or a multi-host node.</summary>
        public static bool IsModelWriter(Node node) =>
            node is MultiHostNode || _active.Any(h => h.IsModelWriter(node));

        /// <summary>True for writers that "Run on/off for all nodes" switches.</summary>
        public static bool IncludeInRunAll(Node node) =>
            node is MultiHostNode m ? m.IncludeInRunAll : _active.Any(h => h.IncludeInRunAll(node));

        /// <summary>Menu/status name of all hosts, e.g. "Tekla + FreeCAD".</summary>
        public static string Names => _active.Count == 0 ? "None" : string.Join(" + ", _active.Select(h => h.Name));
    }

    public static class Host
    {
        /// <summary>The primary host (see <see cref="Hosts.Primary"/>). Setting it makes it the only active host.</summary>
        public static IHostAdapter Current
        {
            get => Hosts.Primary;
            set => Hosts.Set(value == null ? null : new[] { value });
        }
    }
}
