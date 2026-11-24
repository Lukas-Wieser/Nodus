using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Nodus.Core.Graph;

namespace Nodus.FreeCAD
{
    /// <summary>Remembers which FreeCAD objects ("Doc#Name") a node created, per iteration (same idea as the Tekla tracker).</summary>
    public sealed class FcObjectTracker
    {
        private readonly List<string> _ids = new List<string>();
        private List<string> _current = new List<string>();
        private int _cursor;

        public IReadOnlyList<string> Ids => _ids;
        public void Begin() { _cursor = 0; _current = new List<string>(); }
        public string Previous => _cursor < _ids.Count ? _ids[_cursor] : null;
        public void Record(string id) { _current.Add(id); _cursor++; }

        public List<string> End()
        {
            var stale = _ids.Skip(_cursor).Where(g => !string.IsNullOrEmpty(g) && !_current.Contains(g)).ToList();
            _ids.Clear();
            _ids.AddRange(_current);
            return stale;
        }

        public void Cancel() { _cursor = 0; _current = new List<string>(); }
        public void Clear() { _ids.Clear(); _current.Clear(); _cursor = 0; }
        public string Serialize() => string.Join(";", _ids);

        public void Deserialize(string s)
        {
            _ids.Clear();
            if (string.IsNullOrWhiteSpace(s)) return;
            _ids.AddRange(s.Split(';'));
        }
    }

    /// <summary>
    /// Base class for nodes that create FreeCAD objects which follow the graph: on the next solution the same objects
    /// are updated (by name) instead of created again, surplus objects are deleted. A trailing "Run" input disables changes.
    /// </summary>
    public abstract class FreeCadBakeNode : Node, INodeCommands, Nodus.Core.Nodes.IPreviewSource
    {
        protected readonly FcObjectTracker Tracker = new FcObjectTracker();
        private int _runIndex;
        private bool _ranAny, _changed;
        private readonly List<object> _preview = new List<object>();

        public bool DeleteOnRemove { get; set; } = true;
        public IEnumerable<object> PreviewGeometry => _preview;

        protected virtual string OutputName => "Object";

        /// <summary>Bridge command, e.g. "beam", "plate", "solid".</summary>
        protected abstract string Command { get; }
        protected abstract void DefineInputs();

        /// <summary>Arguments for the bridge command of this iteration; "name" (object to update) is added by the base class.</summary>
        protected abstract JsonObject BuildArgs(SolveAccess da);

        protected virtual object PreviewOf(SolveAccess da) => null;

        protected sealed override void DefinePorts()
        {
            DefineInputs();
            _runIndex = Inputs.Count;
            AddInput<bool>("Run", "Run", "Create/update objects in FreeCAD (false = keep existing objects unchanged)", Access.Item, true);
            AddOutput<FcObject>(OutputName, "O", "FreeCAD objects");
        }

        protected override void BeforeSolve()
        {
            _preview.Clear();
            Tracker.Begin();
            _ranAny = _changed = false;
        }

        protected override void Solve(SolveAccess da)
        {
            try { var pg = PreviewOf(da); if (pg != null) _preview.Add(pg); } catch { /* preview only */ }
            var prev = Tracker.Previous;
            if (!da.GetOrDefault(_runIndex, true))
            {
                Tracker.Record(prev);
                if (!string.IsNullOrEmpty(prev)) da.Set(0, FcObject.Parse(prev));
                return;
            }
            if (!FreeCadContext.IsConnected)
            {
                Tracker.Record(prev);
                throw new InvalidOperationException("Not connected to FreeCAD. " + FreeCadContext.LastError);
            }
            _ranAny = true;
            JsonObject args;
            try { args = BuildArgs(da); }
            catch { Tracker.Record(prev); throw; }
            if (!string.IsNullOrEmpty(prev)) args["name"] = prev;
            FcObject obj;
            try { obj = FcObject.FromJson(FreeCadContext.Call(Command, args)); }
            catch (FreeCadException ex)
            {
                Tracker.Record(prev);
                da.Error("FreeCAD: " + ex.Message);
                return;
            }
            _changed = true;
            Tracker.Record(obj.Key);
            da.Set(0, obj);
        }

        protected override void AfterSolve()
        {
            if (!_ranAny) { Tracker.Cancel(); return; }
            var stale = Tracker.End();
            try
            {
                if (stale.Count > 0) { Delete(stale); _changed = true; }
                if (_changed) FreeCadContext.Call("doc.recompute");
            }
            catch (Exception) { /* reported by the next solution */ }
        }

        private static void Delete(IEnumerable<string> keys) =>
            FreeCadContext.Call("delete", new JsonObject { ["names"] = new JsonArray(keys.Select(k => (JsonNode)k).ToArray()) });

        public void DeleteCreatedObjects()
        {
            if (!FreeCadContext.IsConnected) return;
            if (Tracker.Ids.Count > 0) Delete(Tracker.Ids.Where(i => !string.IsNullOrEmpty(i)));
            Tracker.Clear();
            FreeCadContext.Call("doc.recompute");
        }

        public void ReleaseObjects() => Tracker.Clear();
        public override void OnDuplicated() => Tracker.Clear();

        public IEnumerable<NodeCommand> GetCommands()
        {
            yield return new NodeCommand($"Delete created FreeCAD objects ({Tracker.Ids.Count})", DeleteCreatedObjects, "Deletes all objects this node created in FreeCAD.");
            yield return new NodeCommand("Release FreeCAD objects", ReleaseObjects, "Objects stay in the document but are no longer updated by this node.");
            yield return new NodeCommand(DeleteOnRemove ? "Keep objects when node is deleted" : "Delete objects when node is deleted", () => DeleteOnRemove = !DeleteOnRemove);
        }

        public override void OnRemoved(NodeGraph graph)
        {
            if (!DeleteOnRemove) return;
            try { DeleteCreatedObjects(); } catch { /* FreeCAD not available */ }
        }

        public override void WriteState(IDictionary<string, string> state)
        {
            state["objects"] = Tracker.Serialize();
            state["deleteOnRemove"] = DeleteOnRemove ? "1" : "0";
        }

        public override void ReadState(IReadOnlyDictionary<string, string> state)
        {
            if (state.TryGetValue("objects", out var s)) Tracker.Deserialize(s);
            if (state.TryGetValue("deleteOnRemove", out var d)) DeleteOnRemove = d == "1";
        }
    }
}
