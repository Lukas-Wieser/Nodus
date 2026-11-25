using Avalonia.VisualTree;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Themes.Fluent;
using Nodus.Core.Graph;
using Nodus.Core.Nodes;
using Nodus.Core.Serialization;
using Nodus.Editor.Avalonia;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(Nodus.Editor.Avalonia.Tests.TestApp))]

namespace Nodus.Editor.Avalonia.Tests
{
    public sealed class TestApp : Application
    {
        public override void Initialize() => Styles.Add(new FluentTheme());

        public static AppBuilder BuildAvaloniaApp()
        {
            NodeRegistry.Register(typeof(Nodus.Blender.BlenderHost).Assembly);
            AvaloniaEditor.LoadLibraries();
            return AppBuilder.Configure<TestApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
        }
    }

    public class EditorTests
    {
        private static NodeGraph Portal(string hostPrefix)
        {
            var json = File.ReadAllText("portal-frame.nodus").Replace("tekla.model.beam", hostPrefix + "beam").Replace("tekla.model.column", hostPrefix + "column");
            return GraphSerializer.Deserialize(json).Graph;
        }

        [AvaloniaFact]
        public void Window_opens_solves_and_renders_the_graph()
        {
            var win = new MainWindow();
            win.Show();
            var canvas = win.GetVisualDescendants().OfType<GraphCanvas>().Single();
            var g = Portal("blender.struct.");
            foreach (var n in g.Nodes.Where(n => n.Inputs.Any(i => i.Name == "Run"))) n.Inputs.First(i => i.Name == "Run").PersistentData = Nodus.Core.Data.DataTree.FromItem(false);
            canvas.LoadGraph(g);
            var report = canvas.SolveNow();
            Assert.Equal(12, g.Nodes.Count);
            Assert.Equal(0, report.Errors);
            var panel = g.Nodes.OfType<PanelNode>().Single();
            Assert.Contains("24000", panel.DisplayText);

            var frame = win.CaptureRenderedFrame();
            Assert.NotNull(frame);
            Assert.True(frame.PixelSize.Width > 600);
        }

        [AvaloniaFact]
        public void Add_connect_and_delete_with_the_canvas_api()
        {
            var win = new MainWindow();
            win.Show();
            var canvas = win.GetVisualDescendants().OfType<GraphCanvas>().Single();
            var slider = canvas.AddNode(NodeRegistry.All.First(i => i.Id == "core.input.slider"), new Point(0, 0));
            var add = canvas.AddNode(NodeRegistry.All.First(i => i.Id == "std.math.add"), new Point(200, 0));
            Assert.NotNull(slider); Assert.NotNull(add);
            canvas.Graph.Connect(slider.Outputs[0], add.Inputs[0]);
            add.Inputs[1].SetPersistentValue(2.0);
            ((SliderNode)slider).Value = 5;
            canvas.SolveNow();
            Assert.Equal(7.0, add.Outputs[0].Data.FirstItem);
            Assert.True(canvas.IsDirty);

            canvas.SetSelection(add);
            canvas.Duplicate();
            Assert.Equal(3, canvas.Graph.Nodes.Count);
            canvas.DeleteSelection();
            Assert.Equal(2, canvas.Graph.Nodes.Count);
        }

        [AvaloniaFact]
        public void Keyboard_select_all_and_delete()
        {
            var win = new MainWindow();
            win.Show();
            var canvas = win.GetVisualDescendants().OfType<GraphCanvas>().Single();
            canvas.LoadGraph(Portal("blender.struct."));
            canvas.Focus();
            win.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Assert.Equal(12, canvas.Selection.Count);
            win.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
            Assert.Empty(canvas.Graph.Nodes);
        }
    }
}
