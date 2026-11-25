using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Nodus.Core.Data;
using Nodus.Core.Geometry;
using Nodus.Core.Graph;
using Nodus.Core.Hosting;
using Nodus.Core.Serialization;
using Nodus.FreeCAD;
using Xunit;
using Xunit.Abstractions;

namespace Nodus.FreeCAD.Tests
{
    /// <summary>Starts freecadcmd with the bridge once for all tests (console mode, own port, new document per test).</summary>
    public sealed class FreeCadFixture : IDisposable
    {
        public Process Proc { get; }
        public string Exe { get; }
        public string Skip { get; }
        public string Log => Path.Combine(Path.GetTempPath(), "nodus-freecad-test.log");

        public FreeCadFixture()
        {
            NodeRegistry.Register(typeof(Node).Assembly);
            NodeRegistry.Register(typeof(Nodus.Nodes.Standard.AddNode).Assembly);
            NodeRegistry.Register(typeof(FreeCadLibrary).Assembly);

            Exe = new[] { Environment.GetEnvironmentVariable("NODUS_FREECADCMD"), "/opt/fc/squashfs-root/usr/bin/freecadcmd", "/usr/bin/freecadcmd", "/usr/bin/FreeCADCmd" }
                .FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));
            if (Exe == null) { Skip = "freecadcmd not found (set NODUS_FREECADCMD)"; return; }

            var port = FreePort();
            var bridgeDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "freecad", "NodusBridge"));
            var script = Path.Combine(Path.GetTempPath(), $"nodus-serve-{port}.py");
            File.WriteAllText(script, $"import sys\nsys.path.insert(0, r'{bridgeDir}')\nimport nodus_bridge\nnodus_bridge.Server({port}, gui=False).serve_forever()\n");
            var psi = new ProcessStartInfo(Exe, script) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            Proc = Process.Start(psi);
            var log = new StreamWriter(Log) { AutoFlush = true };
            Proc.OutputDataReceived += (s, e) => { if (e.Data != null) lock (log) log.WriteLine(e.Data); };
            Proc.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (log) log.WriteLine(e.Data); };
            Proc.BeginOutputReadLine(); Proc.BeginErrorReadLine();

            FreeCadContext.Client = new Nodus.Bridge.BridgeClient("127.0.0.1", port);
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < TimeSpan.FromSeconds(60))
            {
                if (FreeCadContext.Client.TryPing(out _, out _)) return;
                if (Proc.HasExited) break;
                System.Threading.Thread.Sleep(300);
            }
            Skip = "FreeCAD bridge did not start, see " + Log;
        }

        private static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            var p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        public void Dispose()
        {
            try { FreeCadContext.Client.Close(); } catch { }
            try { if (Proc != null && !Proc.HasExited) Proc.Kill(); } catch { }
        }
    }

    [CollectionDefinition("FreeCAD")]
    public sealed class FreeCadCollection : ICollectionFixture<FreeCadFixture> { }

    [Collection("FreeCAD")]
    public class FreeCadIntegrationTests
    {
        private readonly FreeCadFixture _fc;
        private readonly ITestOutputHelper _out;

        public FreeCadIntegrationTests(FreeCadFixture fc, ITestOutputHelper output)
        {
            _fc = fc; _out = output;
            if (_fc.Skip == null) FreeCadContext.Call("doc.new", new JsonObject { ["name"] = "Test" });
        }

        private bool Available()
        {
            if (_fc.Skip == null) return true;
            _out.WriteLine("SKIPPED: " + _fc.Skip);
            return false;
        }

        private static void Set(Node n, string input, object value) =>
            n.Inputs.First(i => i.Name == input).PersistentData = value is System.Collections.IEnumerable e && !(value is string)
                ? DataTree.FromList(e.Cast<object>()) : DataTree.FromItem(value);

        private static JsonObject Details(FcObject o) => (JsonObject)((JsonArray)FreeCadContext.Call("details", new JsonObject { ["names"] = new JsonArray(o.Key) }))[0];
        private static double[] BBox(FcObject o) => ((JsonArray)Details(o)["bbox"]).Select(v => v.GetValue<double>()).ToArray();
        private static int Count(string type) => ((JsonArray)FreeCadContext.Call("list", new JsonObject { ["type"] = type })).Count;
        private static string Errors(Node n) => string.Join(" | ", n.Messages.Select(m => m.ToString()));

        [Fact]
        public void BeamIsCreatedThenUpdatedInPlace()
        {
            if (!Available()) return;
            var g = new NodeGraph();
            var b = g.Add(new FcBeamNode());
            Set(b, "Start", new Point3(0, 0, 0));
            Set(b, "End", new Point3(6000, 0, 0));
            Set(b, "Profile", "HEA200");
            g.Solve();
            var o = (FcObject)b.Outputs[0].Data.FirstItem;
            Assert.True(o != null, Errors(b));
            Assert.Equal("Beam", o.IfcType);
            var bb = BBox(o);
            Assert.Equal(6000, bb[3] - bb[0], 3);
            Assert.Equal(200, bb[4] - bb[1], 3);   // HEA200: width 200 horizontal
            Assert.Equal(190, bb[5] - bb[2], 3);   // height 190 vertical (web upright)
            Assert.Equal("HEA200", (string)Details(o)["profile"]);
            Assert.Equal("S355", (string)Details(o)["material"]);

            Set(b, "End", new Point3(0, 4000, 0));
            Set(b, "Profile", "IPE300");
            b.Expire();
            g.Solve();
            var o2 = (FcObject)b.Outputs[0].Data.FirstItem;
            Assert.Equal(o.Name, o2.Name);                 // same FreeCAD object
            Assert.Equal(1, Count("Beam"));
            bb = BBox(o2);
            Assert.Equal(4000, bb[4] - bb[1], 3);
            Assert.Equal(150, bb[3] - bb[0], 3);           // IPE300 width 150, now along X
            Assert.Equal(300, bb[5] - bb[2], 3);
        }

        [Theory]
        [InlineData("UPN200", "UPN200", 75, 200, 3229.5)]
        [InlineData("UPE200", "UPE200", 80, 200, 2828.0)]
        [InlineData("L100x10", "L100X100X10", 100, 100, 1900.0)]
        [InlineData("L100x65x8", "L100X65X8", 65, 100, 1256.0)]
        [InlineData("CFRHS100x5", "CFRHS100X100X5", 100, 100, 1829.6)]
        [InlineData("HFRHS200x100x8", "HFRHS200X100X8", 100, 200, 4468.9)]
        [InlineData("CHS114.3x5", "CHS114.3X5", 114.3, 114.3, 1712.0)]
        [InlineData("C200x70x20x2", "C200X70X20X2", 70, 200, 744.0)]
        [InlineData("Z200x70x20x2", "Z200X70X20X2", 138, 200, 744.0)]
        [InlineData("KU200x80x3", "KU200X80X3", 80, 200, 1062.0)]
        [InlineData("KL80x60x4", "KL80X60X4", 60, 80, 544.0)]
        public void SectionTableProfilesAreBuilt(string profile, string tableName, double width, double height, double area)
        {
            if (!Available()) return;
            var g = new NodeGraph();
            var b = g.Add(new FcBeamNode());
            Set(b, "Start", new Point3(0, 0, 0));
            Set(b, "End", new Point3(2000, 0, 0));
            Set(b, "Profile", profile);
            g.Solve();
            var o = (FcObject)b.Outputs[0].Data.FirstItem;
            Assert.True(o != null, Errors(b));
            var bb = BBox(o);
            Assert.Equal(width, bb[4] - bb[1], tolerance: width * 0.01);
            Assert.Equal(height, bb[5] - bb[2], tolerance: height * 0.01);
            var d = Details(o);
            Assert.Equal(tableName, (string)d["profile"]);
            Assert.Equal(area * 2000, d["volume"].GetValue<double>(), tolerance: area * 2000 * 0.01);
        }

        [Fact]
        public void IterationsCreateSeveralObjectsAndStaleOnesAreDeleted()
        {
            if (!Available()) return;
            var g = new NodeGraph();
            var c = g.Add(new FcColumnNode());
            Set(c, "Base", new object[] { new Point3(0, 0, 0), new Point3(5000, 0, 0), new Point3(10000, 0, 0) });
            Set(c, "Height", 3500.0);
            g.Solve();
            Assert.Equal(3, c.Outputs[0].Data.AllData().Count());
            Assert.Equal(3, Count("Column"));
            var bb = BBox((FcObject)c.Outputs[0].Data.AllData().Last());
            Assert.Equal(3500, bb[5] - bb[2], 3);
            Assert.Equal(10000, (bb[0] + bb[3]) / 2, 3);

            Set(c, "Base", new object[] { new Point3(0, 0, 0), new Point3(5000, 0, 0) });
            c.Expire();
            g.Solve();
            Assert.Equal(2, Count("Column"));

            // Run off: objects stay untouched
            Set(c, "Run", false);
            Set(c, "Base", new object[] { new Point3(0, 0, 0) });
            c.Expire();
            g.Solve();
            Assert.Equal(2, Count("Column"));

            // node deleted from the graph: its objects go too
            g.Remove(c);
            Assert.Equal(0, Count("Column"));
        }

        [Fact]
        public void PlateBoxAndBooleanCut()
        {
            if (!Available()) return;
            var g = new NodeGraph();
            var p = g.Add(new FcPlateNode());
            Set(p, "Points", new object[] { new Point3(0, 0, 0), new Point3(1000, 0, 0), new Point3(1000, 500, 0), new Point3(0, 500, 0) });
            Set(p, "Thickness", 20.0);
            var box = g.Add(new FcBoxNode());
            Set(box, "Plane", new Plane3(new Point3(100, 100, -10), Vector3.XAxis, Vector3.YAxis));
            Set(box, "X", 100.0); Set(box, "Y", 100.0); Set(box, "Z", 100.0);
            var cut = g.Add(new FcBooleanNode());
            Assert.True(g.Connect(p.Outputs[0], cut.Inputs[0]));
            Assert.True(g.Connect(box.Outputs[0], cut.Inputs[1]));
            g.Solve();
            var plate = (FcObject)p.Outputs[0].Data.FirstItem;
            Assert.True(plate != null, Errors(p));
            Assert.Equal(1000.0 * 500 * 20, Details(plate)["volume"].GetValue<double>(), 0);
            var res = (FcObject)cut.Outputs[0].Data.FirstItem;
            Assert.True(res != null, Errors(cut));
            FreeCadContext.Call("doc.recompute");
            Assert.Equal(1000.0 * 500 * 20 - 100 * 100 * 20, Details(res)["volume"].GetValue<double>(), 0);
        }

        [Fact]
        public void QueryNodesReadAndWrite()
        {
            if (!Available()) return;
            var g = new NodeGraph();
            var b = g.Add(new FcBeamNode());
            Set(b, "Start", new Point3(0, 0, 0)); Set(b, "End", new Point3(3000, 0, 0)); Set(b, "Label", "B1");
            var objs = g.Add(new FcObjectsNode());
            Set(objs, "Type", "Beam");
            var info = g.Add(new FcObjectInfoNode());
            g.Connect(objs.Outputs[0], info.Inputs[0]);
            var set = g.Add(new FcSetPropertyNode());
            g.Connect(b.Outputs[0], set.Inputs[0]);
            Set(set, "Property", "Phase"); Set(set, "Value", "Montage 1"); Set(set, "Create", true);
            var get = g.Add(new FcGetPropertyNode());
            g.Connect(set.Outputs[0], get.Inputs[0]);
            Set(get, "Property", "Phase");
            var py = g.Add(new FcPythonNode());
            Set(py, "Code", "result = [o.Label for o in doc.Objects if getattr(o, 'IfcType', '') == x]");
            Set(py, "x", "Beam");
            g.Solve();
            Assert.True(b.Outputs[0].Data.FirstItem != null, Errors(b));
            // Objects runs before or after the beam depending on order: re-solve to read the final state
            objs.Expire(); g.Solve();
            Assert.Equal("B1", info.Outputs[1].Data.FirstItem);
            Assert.Equal("Beam", info.Outputs[3].Data.FirstItem);
            Assert.Equal(new Point3(3000, 50, 0).X, ((Point3)info.Outputs[6].Data.FirstItem).X, 3);
            Assert.Equal("Montage 1", get.Outputs[0].Data.FirstItem);
            Assert.Equal(new object[] { "B1" }, py.Outputs[0].Data.AllData().ToArray());

            var doc = g.Add(new FcDocumentNode());
            g.Solve();
            Assert.Equal(true, doc.Outputs[0].Data.FirstItem);
            Assert.StartsWith("FreeCAD 1.", (string)doc.Outputs[4].Data.FirstItem);
        }

        [Fact]
        public void SavedGraphKeepsTrackOfItsObjects()
        {
            if (!Available()) return;
            var g = new NodeGraph();
            var b = g.Add(new FcBeamNode());
            Set(b, "Start", new Point3(0, 0, 0)); Set(b, "End", new Point3(2000, 0, 0));
            g.Solve();
            var name = ((FcObject)b.Outputs[0].Data.FirstItem).Name;
            var json = GraphSerializer.Serialize(g);

            var g2 = GraphSerializer.Deserialize(json).Graph;
            var b2 = g2.Nodes.OfType<FcBeamNode>().Single();
            Set(b2, "End", new Point3(2500, 0, 0));
            g2.Solve();
            Assert.Equal(name, ((FcObject)b2.Outputs[0].Data.FirstItem).Name);
            Assert.Equal(1, Count("Beam"));

            // FcObject values survive in persistent data
            var info = g2.Add(new FcObjectInfoNode());
            info.Inputs[0].PersistentData = DataTree.FromItem(b2.Outputs[0].Data.FirstItem);
            var g3 = GraphSerializer.Deserialize(GraphSerializer.Serialize(g2)).Graph;
            var info3 = g3.Nodes.OfType<FcObjectInfoNode>().Single();
            Assert.IsType<FcObject>(info3.Inputs[0].PersistentData.FirstItem);
        }

        [Fact]
        public void BadProfileIsReportedOnTheNode()
        {
            if (!Available()) return;
            var g = new NodeGraph();
            var b = g.Add(new FcBeamNode());
            Set(b, "Start", new Point3(0, 0, 0)); Set(b, "End", new Point3(1000, 0, 0)); Set(b, "Profile", "XYZ999");
            g.Solve();
            Assert.Contains(b.Messages, m => m.Level == MessageLevel.Error && m.Text.Contains("Unknown profile"));
        }
    }

    [Collection("FreeCAD")]   // changes the shared client: not in parallel with the integration tests
    public class OfflineTests
    {
        public OfflineTests()
        {
            NodeRegistry.Register(typeof(Node).Assembly);
            NodeRegistry.Register(typeof(FreeCadLibrary).Assembly);
        }

        [Fact]
        public void SectionTableIsTheSameForFreeCadAndBlender()
        {
            var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            var fc = File.ReadAllText(Path.Combine(root, "freecad", "NodusBridge", "nodus_profiles.py"));
            var bl = File.ReadAllText(Path.Combine(root, "blender", "nodus_bridge", "profiles.py"));
            Assert.True(fc == bl, "freecad/NodusBridge/nodus_profiles.py and blender/nodus_bridge/profiles.py differ: copy the changed one over the other");
        }

        [Fact]
        public void HostAdapterClassifiesWriters()
        {
            var h = new FreeCadHost();
            Assert.True(h.IsModelWriter(new FcBeamNode()));
            Assert.True(h.IncludeInRunAll(new FcBeamNode()));
            Assert.True(h.IsModelWriter(new FcDeleteNode()));
            Assert.False(h.IncludeInRunAll(new FcDeleteNode()));
            Assert.False(h.IsModelWriter(new FcObjectsNode()));
            Assert.False(new NoHostAdapter().IsModelWriter(new FcBeamNode()));
        }

        [Fact]
        public void BridgeAddonIsEmbeddedAndInstallable()
        {
            var dir = Path.Combine(Path.GetTempPath(), "nodus-mod-" + Guid.NewGuid().ToString("N"));
            BridgeInstaller.InstallTo(dir);
            var files = Directory.GetFiles(Path.Combine(dir, "NodusBridge")).Select(Path.GetFileName).OrderBy(x => x).ToArray();
            Assert.Equal(new[] { "Init.py", "InitGui.py", "nodus_bridge.py", "nodus_bridge_gui.py", "nodus_profiles.py" }.OrderBy(x => x).ToArray(), files);
            Directory.Delete(dir, true);
        }

        [Fact]
        public void ObjectReferencesParseAndFormat()
        {
            var o = FcObject.Parse("Doc#Structure001");
            Assert.Equal("Doc", o.Doc);
            Assert.Equal("Structure001", o.Name);
            Assert.Equal("Doc#Structure001", o.Key);
            Assert.True(ValueConverter.TryConvert("Doc#Box", typeof(FcObject), out var c));
            Assert.Equal("Box", ((FcObject)c).Name);
        }

        [Fact]
        public void NotConnectedGivesAClearError()
        {
            var g = new NodeGraph();
            var saved = FreeCadContext.Client;
            try
            {
                // unused port: nothing listens
                FreeCadContext.Client = new Nodus.Bridge.BridgeClient("127.0.0.1", 1) { ConnectTimeoutMs = 300 };
                var b = g.Add(new FcBeamNode());
                b.Inputs[0].PersistentData = DataTree.FromItem(new Point3(0, 0, 0));
                b.Inputs[1].PersistentData = DataTree.FromItem(new Point3(1, 0, 0));
                g.Solve();
                Assert.Contains(b.Messages, m => m.Text.Contains("Not connected to FreeCAD"));
                Assert.NotNull(b.PreviewGeometry.FirstOrDefault());   // preview still works offline
            }
            finally { FreeCadContext.Client = saved; }
        }
    }
}
