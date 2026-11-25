using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Nodus.Blender;
using Nodus.Bridge;
using Nodus.Core.Data;
using Nodus.Core.Geometry;
using Nodus.Core.Graph;
using Nodus.Core.Hosting;
using Nodus.Core.Serialization;
using Xunit;
using Xunit.Abstractions;

namespace Nodus.Blender.Tests
{
    /// <summary>Starts Blender in background mode with the bridge once for all tests.</summary>
    public sealed class BlenderFixture : IDisposable
    {
        public Process Proc { get; }
        public string Skip { get; }
        public string Log => Path.Combine(Path.GetTempPath(), "nodus-blender-test.log");

        public BlenderFixture()
        {
            NodeRegistry.Register(typeof(Node).Assembly);
            NodeRegistry.Register(typeof(Nodus.Nodes.Standard.AddNode).Assembly);
            NodeRegistry.Register(typeof(BlenderLibrary).Assembly);
            NodeRegistry.Register(typeof(Nodus.FreeCAD.FreeCadLibrary).Assembly);

            var exe = new[] { Environment.GetEnvironmentVariable("NODUS_BLENDER_EXE"), "/usr/bin/blender" }
                .FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));
            if (exe == null) { Skip = "Blender not found (set NODUS_BLENDER_EXE)"; return; }

            var port = FreePort();
            var addonParent = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "blender"));
            var script = Path.Combine(Path.GetTempPath(), $"nodus-blender-serve-{port}.py");
            File.WriteAllText(script, $"import sys\nsys.path.insert(0, r'{addonParent}')\nimport nodus_bridge.bridge as b\nb.Server({port}, gui=False).serve_forever()\n");
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in new[] { "-b", "--factory-startup", "--python", script }) psi.ArgumentList.Add(a);
            Proc = Process.Start(psi);
            var log = new StreamWriter(Log) { AutoFlush = true };
            Proc.OutputDataReceived += (s, e) => { if (e.Data != null) lock (log) log.WriteLine(e.Data); };
            Proc.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (log) log.WriteLine(e.Data); };
            Proc.BeginOutputReadLine(); Proc.BeginErrorReadLine();

            BlenderContext.Connection.Client = new BridgeClient("127.0.0.1", port, "Blender");
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < TimeSpan.FromSeconds(60))
            {
                if (BlenderContext.Connection.Client.TryPing(out _, out _)) return;
                if (Proc.HasExited) break;
                System.Threading.Thread.Sleep(300);
            }
            Skip = "Blender bridge did not start, see " + Log;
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
            try { BlenderContext.Connection.Client.Close(); } catch { }
            try { if (Proc != null && !Proc.HasExited) Proc.Kill(); } catch { }
        }
    }

    [CollectionDefinition("Blender")]
    public sealed class BlenderCollection : ICollectionFixture<BlenderFixture> { }

    [Collection("Blender")]
    public class BlenderIntegrationTests
    {
        private readonly BlenderFixture _bl;
        private readonly ITestOutputHelper _out;

        public BlenderIntegrationTests(BlenderFixture bl, ITestOutputHelper output)
        {
            _bl = bl; _out = output;
            if (_bl.Skip == null) Call("doc.new");
        }

        private static JsonNode Call(string cmd, JsonObject a = null) => BlenderContext.Connection.Call(cmd, a);

        private bool Available()
        {
            if (_bl.Skip == null) return true;
            _out.WriteLine("SKIPPED: " + _bl.Skip);
            return false;
        }

        private static void Set(Node n, string input, object value) =>
            n.Inputs.First(i => i.Name == input).PersistentData = value is System.Collections.IEnumerable e && !(value is string)
                ? DataTree.FromList(e.Cast<object>()) : DataTree.FromItem(value);

        private static JsonObject Details(BlObject o) => (JsonObject)((JsonArray)Call("details", new JsonObject { ["names"] = new JsonArray(o.Name) }))[0];
        private static double[] BBox(BlObject o) => ((JsonArray)Details(o)["bbox"]).Select(v => v.GetValue<double>()).ToArray();
        private static int Count(string type) => ((JsonArray)Call("list", new JsonObject { ["type"] = type })).Count;
        private static string Errors(Node n) => string.Join(" | ", n.Messages.Select(m => m.ToString()));

        [Fact]
        public void BeamIsCreatedThenUpdatedInPlace()
        {
            if (!Available()) return;
            var g = new NodeGraph();
            var b = g.Add(new BlBeamNode());
            Set(b, "Start", new Point3(0, 0, 0));
            Set(b, "End", new Point3(6000, 0, 0));
            Set(b, "Profile", "HEA200");
            g.Solve();
            var o = (BlObject)b.Outputs[0].Data.FirstItem;
            Assert.True(o != null, Errors(b));
            Assert.Equal("Beam", o.Kind);
            var bb = BBox(o);                       // bridge answers in mm (Blender itself works in metres)
            Assert.Equal(6000, bb[3] - bb[0], 1);
            Assert.Equal(200, bb[4] - bb[1], 1);
            Assert.Equal(190, bb[5] - bb[2], 1);
            var d = Details(o);
            Assert.Equal("HEA200", (string)d["profile"]);
            Assert.Equal("S355", (string)d["material"]);
            // HEA200: area 53.8 cm² (with root radii); without radii (b*h - (b-tw)*(h-2tf)) = 200*190 - 193.5*170 = 5105 mm²
            Assert.Equal(5105.0 * 6000, d["volume"].GetValue<double>(), tolerance: 500.0);

            Set(b, "End", new Point3(0, 4000, 0));
            Set(b, "Profile", "IPE300");
            b.Expire();
            g.Solve();
            var o2 = (BlObject)b.Outputs[0].Data.FirstItem;
            Assert.Equal(1, Count("Beam"));
            Assert.Equal("Beam IPE300", o2.Name);   // automatic name follows the profile
            bb = BBox(o2);
            Assert.Equal(4000, bb[4] - bb[1], 1);
            Assert.Equal(150, bb[3] - bb[0], 1);
            Assert.Equal(300, bb[5] - bb[2], 1);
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
            var b = g.Add(new BlBeamNode());
            Set(b, "Start", new Point3(0, 0, 0));
            Set(b, "End", new Point3(2000, 0, 0));
            Set(b, "Profile", profile);
            g.Solve();
            var o = (BlObject)b.Outputs[0].Data.FirstItem;
            Assert.True(o != null, Errors(b));
            var bb = BBox(o);
            Assert.Equal(width, bb[4] - bb[1], tolerance: width * 0.01);
            Assert.Equal(height, bb[5] - bb[2], tolerance: height * 0.01);
            var d = Details(o);
            Assert.Equal(profile, (string)d["profile"]);
            Assert.Equal(area * 2000, d["volume"].GetValue<double>(), tolerance: area * 2000 * 0.01);
        }

        [Fact]
        public void IterationsCreateSeveralObjectsAndStaleOnesAreDeleted()
        {
            if (!Available()) return;
            var g = new NodeGraph();
            var c = g.Add(new BlColumnNode());
            Set(c, "Base", new object[] { new Point3(0, 0, 0), new Point3(5000, 0, 0), new Point3(10000, 0, 0) });
            Set(c, "Height", 3500.0);
            Set(c, "Profile", "RHS200x100x8");
            g.Solve();
            Assert.Equal(3, Count("Column"));
            var bb = BBox((BlObject)c.Outputs[0].Data.AllData().Last());
            Assert.Equal(3500, bb[5] - bb[2], 1);
            Assert.Equal(10000, (bb[0] + bb[3]) / 2, 1);

            Set(c, "Base", new object[] { new Point3(0, 0, 0), new Point3(5000, 0, 0) });
            c.Expire();
            g.Solve();
            Assert.Equal(2, Count("Column"));

            Set(c, "Run", false);
            Set(c, "Base", new object[] { new Point3(0, 0, 0) });
            c.Expire();
            g.Solve();
            Assert.Equal(2, Count("Column"));

            g.Remove(c);
            Assert.Equal(0, Count("Column"));
        }

        [Fact]
        public void PlateBoxAndBooleanCut()
        {
            if (!Available()) return;
            var g = new NodeGraph();
            var p = g.Add(new BlPlateNode());
            Set(p, "Points", new object[] { new Point3(0, 0, 0), new Point3(1000, 0, 0), new Point3(1000, 500, 0), new Point3(0, 500, 0) });
            Set(p, "Thickness", 20.0);
            Set(p, "Color", "#3366CC");
            var box = g.Add(new BlBoxNode());
            Set(box, "Plane", new Plane3(new Point3(100, 100, -10), Vector3.XAxis, Vector3.YAxis));
            Set(box, "X", 100.0); Set(box, "Y", 100.0); Set(box, "Z", 100.0);
            var cut = g.Add(new BlBooleanNode());
            Assert.True(g.Connect(p.Outputs[0], cut.Inputs[0]));
            Assert.True(g.Connect(box.Outputs[0], cut.Inputs[1]));
            g.Solve();
            var plate = (BlObject)p.Outputs[0].Data.FirstItem;
            Assert.True(plate != null, Errors(p));
            Assert.Equal(1000.0 * 500 * 20, Details(plate)["volume"].GetValue<double>(), tolerance: 50.0);
            var res = (BlObject)cut.Outputs[0].Data.FirstItem;
            Assert.True(res != null, Errors(cut));
            Assert.Equal(1000.0 * 500 * 20 - 100 * 100 * 20, Details(res)["volume"].GetValue<double>(), tolerance: 50.0);
        }

        [Fact]
        public void QueryNodesReadAndWrite()
        {
            if (!Available()) return;
            var g = new NodeGraph();
            var b = g.Add(new BlBeamNode());
            Set(b, "Start", new Point3(0, 0, 0)); Set(b, "End", new Point3(3000, 0, 0)); Set(b, "Label", "B1");
            var objs = g.Add(new BlObjectsNode());
            Set(objs, "Type", "Beam");
            var info = g.Add(new BlObjectInfoNode());
            g.Connect(objs.Outputs[0], info.Inputs[0]);
            var set = g.Add(new BlSetPropertyNode());
            g.Connect(b.Outputs[0], set.Inputs[0]);
            Set(set, "Property", "phase"); Set(set, "Value", "Montage 1"); Set(set, "Create", true);
            var get = g.Add(new BlGetPropertyNode());
            g.Connect(set.Outputs[0], get.Inputs[0]);
            Set(get, "Property", "phase");
            var loc = g.Add(new BlGetPropertyNode());
            g.Connect(b.Outputs[0], loc.Inputs[0]);
            Set(loc, "Property", "location");
            var py = g.Add(new BlPythonNode());
            Set(py, "Code", "result = [o.name for o in scene.objects if o.get('nodus_kind') == x]");
            Set(py, "x", "Beam");
            g.Solve();
            objs.Expire(); g.Solve();
            Assert.Equal("B1", info.Outputs[1].Data.FirstItem);
            Assert.Equal("Beam", info.Outputs[3].Data.FirstItem);
            Assert.Equal(3000, ((Point3)info.Outputs[6].Data.FirstItem).X, 1);
            Assert.Equal("Montage 1", get.Outputs[0].Data.FirstItem);
            Assert.Equal(new Point3(0, 0, 0), (Point3)loc.Outputs[0].Data.FirstItem);
            Assert.Equal(new object[] { "B1" }, py.Outputs[0].Data.AllData().ToArray());

            var doc = g.Add(new BlSceneNode());
            g.Solve();
            Assert.Equal(true, doc.Outputs[0].Data.FirstItem);
            Assert.StartsWith("Blender ", (string)doc.Outputs[4].Data.FirstItem);
        }

        [Fact]
        public void SavedGraphKeepsTrackOfItsObjectsAndFileSaves()
        {
            if (!Available()) return;
            var g = new NodeGraph();
            var b = g.Add(new BlBeamNode());
            Set(b, "Start", new Point3(0, 0, 0)); Set(b, "End", new Point3(2000, 0, 0)); Set(b, "Label", "Keep");
            g.Solve();
            var g2 = GraphSerializer.Deserialize(GraphSerializer.Serialize(g)).Graph;
            var b2 = g2.Nodes.OfType<BlBeamNode>().Single();
            Set(b2, "End", new Point3(2500, 0, 0));
            g2.Solve();
            Assert.Equal("Keep", ((BlObject)b2.Outputs[0].Data.FirstItem).Name);
            Assert.Equal(1, Count("Beam"));

            var file = Path.Combine(Path.GetTempPath(), "nodus-test-" + Guid.NewGuid().ToString("N") + ".blend");
            var save = g2.Add(new BlSaveNode());
            Set(save, "File", file); Set(save, "Run", true);
            g2.Solve();
            Assert.True(File.Exists(file), Errors(save));
            File.Delete(file);
        }

        [Fact]
        public void BadProfileIsReportedOnTheNode()
        {
            if (!Available()) return;
            var g = new NodeGraph();
            var b = g.Add(new BlBeamNode());
            Set(b, "Start", new Point3(0, 0, 0)); Set(b, "End", new Point3(1000, 0, 0)); Set(b, "Profile", "XYZ999");
            g.Solve();
            Assert.Contains(b.Messages, m => m.Level == MessageLevel.Error && m.Text.Contains("Unknown profile"));
        }
    }

    [Collection("Blender")]
    public class BlenderOfflineTests
    {
        [Fact]
        public void HostAdapterClassifiesWriters()
        {
            var h = new BlenderHost();
            Assert.True(h.IsModelWriter(new BlBeamNode()));
            Assert.True(h.IsModelWriter(new BlDeleteNode()));
            Assert.False(h.IncludeInRunAll(new BlDeleteNode()));
            Assert.False(h.IsModelWriter(new BlObjectsNode()));
            Assert.False(h.IsModelWriter(new Nodus.FreeCAD.FcBeamNode()));   // other host's nodes
        }

        [Fact]
        public void BlenderAndFreeCadNodesShareTheirPorts()
        {
            // same logic class: a graph built for one host can be ported by swapping node ids
            var pairs = new (Node bl, Node fc)[]
            {
                (new BlBeamNode(), new Nodus.FreeCAD.FcBeamNode()), (new BlPlateNode(), new Nodus.FreeCAD.FcPlateNode()),
                (new BlBooleanNode(), new Nodus.FreeCAD.FcBooleanNode()), (new BlObjectInfoNode(), new Nodus.FreeCAD.FcObjectInfoNode()),
            };
            foreach (var (bl, fc) in pairs)
            {
                Assert.Equal(fc.Inputs.Select(i => i.Name), bl.Inputs.Select(i => i.Name));
                Assert.Equal(fc.Outputs.Select(i => i.Name), bl.Outputs.Select(i => i.Name));
            }
        }

        [Fact]
        public void BridgeAddonIsEmbeddedAndInstallable()
        {
            var dir = Path.Combine(Path.GetTempPath(), "nodus-addons-" + Guid.NewGuid().ToString("N"));
            BlenderInstaller.InstallTo(dir);
            var files = Directory.GetFiles(Path.Combine(dir, "nodus_bridge")).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            Assert.Equal(new[] { "__init__.py", "bridge.py", "profiles.py" }, files);
            Directory.Delete(dir, true);
        }

        [Fact]
        public void ObjectReferencesConvert()
        {
            Assert.True(ValueConverter.TryConvert("Cube", typeof(BlObject), out var o));
            Assert.Equal("Cube", ((BlObject)o).Name);
        }
    }
}
