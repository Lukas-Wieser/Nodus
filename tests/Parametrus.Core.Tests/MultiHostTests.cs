// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Parametrus.Core.Data;
using Parametrus.Core.Graph;
using Parametrus.Core.Hosting;
using Parametrus.Core.Serialization;
using Xunit;

namespace Parametrus.Core.Tests
{
    public sealed class AObj { public string Tag; public override string ToString() => "A" + Tag; }
    public sealed class BObj { public string Tag; public override string ToString() => "B" + Tag; }

    /// <summary>A bake node of a fake host: sleeps, counts parallel runs, remembers its "objects".</summary>
    public abstract class FakeBake<T> : Node, IHostBakeNode where T : class, new()
    {
        public static int Running, MaxRunning, BeforeCalls, AfterCalls;
        public static double FailOn = double.NaN;
        public static readonly List<double> Seen = new List<double>();
        public string Objects = "";
        protected abstract string Prefix { get; }
        protected override void DefinePorts()
        {
            AddInput<double>("X", "X", "");
            AddInput<bool>("Run", "Run", "", Access.Item, true);
            AddOutput<object>("Object", "O", "objects");
        }
        protected override void BeforeSolve() => Interlocked.Increment(ref BeforeCalls);
        protected override void AfterSolve() => Interlocked.Increment(ref AfterCalls);
        protected override void Solve(SolveAccess da)
        {
            var x = da.Get<double>(0);
            var n = Interlocked.Increment(ref Running);
            lock (Seen) { MaxRunning = Math.Max(MaxRunning, n); Seen.Add(x); }
            try
            {
                Thread.Sleep(80);
                if (x == FailOn) throw new InvalidOperationException("boom " + x);
                var o = new T();
                typeof(T).GetField("Tag").SetValue(o, x.ToString());
                da.Set(0, o);
            }
            finally { Interlocked.Decrement(ref Running); }
        }
        public override void WriteState(IDictionary<string, string> s) => s["objects"] = Objects;
        public override void ReadState(IReadOnlyDictionary<string, string> s) { if (s.TryGetValue("objects", out var o)) Objects = o; }
        public static void Reset() { Running = MaxRunning = BeforeCalls = AfterCalls = 0; FailOn = double.NaN; Seen.Clear(); }
    }

    [Node("fakea.beam", "Beam", "Fake", "Model")] public sealed class FakeABeam : FakeBake<AObj> { protected override string Prefix => "fakea."; }
    [Node("fakeb.beam", "Beam", "Fake", "Model")] public sealed class FakeBBeam : FakeBake<BObj> { protected override string Prefix => "fakeb."; }

    /// <summary>Reads a value per object; the object comes from a multi-host node (only the own host's object is usable).</summary>
    public abstract class FakeGet<T> : Node, IHostBakeNode, IHostReadsFirst where T : class
    {
        protected override void DefinePorts()
        {
            AddInput<T>("Object", "O", "");
            AddOutput<object>("Value", "V", "");
        }
        protected override void Solve(SolveAccess da) => da.Set(0, typeof(T).Name + ":" + da.Get<T>(0));
    }
    [Node("fakea.get", "Get", "Fake", "Model")] public sealed class FakeAGet : FakeGet<AObj> { }
    [Node("fakeb.get", "Get", "Fake", "Model")] public sealed class FakeBGet : FakeGet<BObj> { }

    public sealed class FakeHost : HostAdapterBase
    {
        public FakeHost(string name, string prefix) { Name = name; NodeIdPrefix = prefix; }
        public bool Connected = true;
        public override string Name { get; }
        public override string NodeIdPrefix { get; }
        public override bool CheckConnection(out string detail) { detail = Connected ? "ok" : "off"; return Connected; }
    }

    [Collection("hosts")]
    public sealed class MultiHostTests : IDisposable
    {
        private readonly FakeHost _a = new FakeHost("A", "fakea."), _b = new FakeHost("B", "fakeb.");

        public MultiHostTests()
        {
            Fixture.Init();
            NodeRegistry.Register(typeof(FakeABeam).Assembly);
            HostNodes.AddGroup("fakea.beam", "fakeb.beam");
            HostNodes.AddGroup("fakea.get", "fakeb.get");
            FakeBake<AObj>.Reset(); FakeBake<BObj>.Reset();
            Hosts.Set(new IHostAdapter[] { _a, _b });
        }

        public void Dispose() => Hosts.Set(null);

        private static (NodeGraph g, Node n) Graph(params double[] xs)
        {
            var g = new NodeGraph();
            var n = g.Add(NodeRegistry.Create(HostNodes.Resolve("fakea.beam")));
            n.Inputs[0].PersistentData = DataTree.FromList(xs.Cast<object>());
            return (g, n);
        }

        [Fact]
        public void SeveralHostsGiveOneNodeOfTheGroup()
        {
            Assert.Equal("multi.fakea.beam", HostNodes.Resolve("fakea.beam"));
            Assert.Equal("multi.fakea.beam", HostNodes.Resolve("fakeb.beam"));
            Assert.True(NodeRegistry.Find("fakea.beam").Hidden);
            // one node per function also with a single host (the host buttons show which hosts are available)
            Hosts.Set(new IHostAdapter[] { _b });
            Assert.Equal("multi.fakea.beam", HostNodes.Resolve("fakeb.beam"));
            Assert.True(NodeRegistry.Find("fakea.beam").Hidden);
            Assert.NotNull(NodeRegistry.Find("multi.fakea.beam"));
            var m = (MultiHostNode)NodeRegistry.Create("multi.fakea.beam");
            Assert.Equal(MultiHostNode.ToggleState.Unavailable, m.HostToggles().First(t => t.Prefix == "fakea.").State);
            Assert.Equal(MultiHostNode.ToggleState.On, m.HostToggles().First(t => t.Prefix == "fakeb.").State);
        }

        [Fact]
        public void EveryConnectedHostBakesAtTheSameTime()
        {
            var (g, n) = Graph(1, 2, 3, 4);
            var sw = Stopwatch.StartNew();
            g.Solve();
            sw.Stop();
            Assert.Equal(NodeState.Ok, n.State);
            var items = n.Outputs[0].Data.AllData().Cast<HostObjects>().ToList();
            Assert.Equal(4, items.Count);
            Assert.All(items, o => Assert.Equal(2, o.ByHost.Count));
            // one object type per host: a node that needs a host's type gets the matching object
            Assert.True(ValueConverter.TryConvert<AObj>(items[2], out var a)); Assert.Equal("3", a.Tag);
            Assert.True(ValueConverter.TryConvert<BObj>(items[2], out var b)); Assert.Equal("3", b.Tag);
            Assert.Equal(1, FakeBake<AObj>.BeforeCalls); Assert.Equal(1, FakeBake<BObj>.AfterCalls);
            // 4 items x 80 ms per host: one after the other would take > 640 ms
            Assert.True(sw.ElapsedMilliseconds < 600, "took " + sw.ElapsedMilliseconds + " ms");
        }

        [Fact]
        public void HostsRunInParallel()
        {
            var (g, _) = Graph(1);
            var t = Stopwatch.StartNew();
            g.Solve();
            // one item takes 80 ms per host: 160 ms or more when the hosts took turns
            Assert.True(t.ElapsedMilliseconds < 150, "took " + t.ElapsedMilliseconds + " ms");
        }

        [Fact]
        public void ReadNodeTakesTheFirstValueOfTheHostsThatHaveTheObject()
        {
            var (g, beam) = Graph(7);
            var get = g.Add(NodeRegistry.Create(HostNodes.Resolve("fakeb.get")));
            Assert.IsType<MultiHostNode>(get);
            g.Connect(beam.Outputs[0], get.Inputs[0]);
            g.Solve();
            Assert.Equal(NodeState.Ok, get.State);
            Assert.Equal(new object[] { "AObj:A7" }, get.Outputs[0].Data.AllData().ToArray());
        }

        [Fact]
        public void DefaultIsEveryConnectedHost()
        {
            _b.Connected = false;
            var (g, n) = Graph(1, 2);
            g.Solve();
            var o = n.Outputs[0].Data.AllData().Cast<HostObjects>().First();
            Assert.Equal(new[] { "fakea." }, o.ByHost.Keys.ToArray());
            Assert.Empty(FakeBake<BObj>.Seen);
        }

        [Fact]
        public void TargetsChosenAtTheNode()
        {
            var (g, n) = Graph(1, 2);
            ((MultiHostNode)n).SetTargets(new[] { "fakeb." });
            g.Solve();
            Assert.Empty(FakeBake<AObj>.Seen);
            Assert.Equal(2, FakeBake<BObj>.Seen.Count);
            Assert.Equal(new[] { "fakeb." }, n.Outputs[0].Data.AllData().Cast<HostObjects>().First().ByHost.Keys.ToArray());
        }

        [Fact]
        public void ErrorInOneHostKeepsTheOther()
        {
            FakeBake<BObj>.FailOn = 2;
            var (g, n) = Graph(1, 2, 3);
            g.Solve();
            Assert.Equal(NodeState.Error, n.State);
            Assert.Contains(n.Messages, m => m.Level == MessageLevel.Error && m.Text == "B: boom 2");
            var items = n.Outputs[0].Data.AllData().Cast<HostObjects>().ToList();
            Assert.Equal(3, items.Count);
            Assert.Single(items[1].ByHost);
            Assert.Equal(2, items[0].ByHost.Count);
        }

        [Fact]
        public void HostButtonsToggleTargets()
        {
            var (_, n) = Graph(1);
            var m = (MultiHostNode)n;
            Assert.All(m.HostToggles().Where(t => t.Prefix == "fakea." || t.Prefix == "fakeb."), t => { });
            Assert.True(m.ToggleHost("fakea."));
            Assert.Equal(new[] { "fakeb." }, m.Targets.ToArray());
            Assert.True(m.ToggleHost("fakea."));
            Assert.Equal(2, m.Targets.Count);
            Assert.False(m.ToggleHost("tekla."));      // not available: no change
            Assert.Equal(MultiHostNode.ToggleState.Unavailable, m.HostToggles().First(t => t.Prefix == "tekla.").State);
        }

        [Fact]
        public void TargetsAndTrackingPerHostAreSaved()
        {
            var (g, n) = Graph(1);
            var m = (MultiHostNode)n;
            m.SetTargets(new[] { "fakea." });
            var json = GraphSerializer.Serialize(g);
            var g2 = new NodeGraph();
            GraphSerializer.Deserialize(json, g2);
            var m2 = Assert.IsType<MultiHostNode>(g2.Nodes.Single());
            Assert.Equal(new[] { "fakea." }, m2.Targets.ToArray());
        }

        [Fact]
        public void FileFromOneHostLoadsAsMultiNodeWithItsTracking()
        {
            Hosts.Set(new IHostAdapter[] { _a });
            var g = new NodeGraph();
            var single = Assert.IsType<FakeABeam>(g.Add(NodeRegistry.Create("fakea.beam")));      // as in a file saved by an older version
            single.Objects = "guid-1;guid-2";
            var json = GraphSerializer.Serialize(g);

            Hosts.Set(new IHostAdapter[] { _a, _b });
            var g2 = new NodeGraph();
            GraphSerializer.Deserialize(json, g2);
            var m = Assert.IsType<MultiHostNode>(g2.Nodes.Single());
            Assert.Equal(new[] { "fakea." }, m.Targets.ToArray());     // old single-host node: only that host's button is on
            var again = new Dictionary<string, string>();
            m.WriteState(again);
            Assert.Equal("guid-1;guid-2", again["h.fakea.|objects"]);
        }

        [Fact]
        public void StateOfAHostThatIsNotActiveSurvives()
        {
            var (g, n) = Graph(1);
            var m = (MultiHostNode)n;
            var st = new Dictionary<string, string> { ["h.fakeb.|objects"] = "x;y" };
            Hosts.Set(new IHostAdapter[] { _a, new FakeHost("C", "fakec.") });   // B not active (no multi node: two hosts, only A has a node)
            m.ReadState(st);
            var back = new Dictionary<string, string>();
            m.WriteState(back);
            Assert.Equal("x;y", back["h.fakeb.|objects"]);
        }
    }
}
