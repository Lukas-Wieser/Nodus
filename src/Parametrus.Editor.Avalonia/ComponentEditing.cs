// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Parametrus.Core.Graph;
using Parametrus.Core.Nodes;
using Parametrus.Core.Serialization;

namespace Parametrus.Editor.Avalonia
{
    /// <summary>Folders with custom nodes (*.prmtrsc): own folder plus the folders of the shared user settings file.</summary>
    public static class ComponentFolders
    {
        private static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        /// <summary>&lt;AppData&gt;/Parametrus/Components (Windows %APPDATA%, Linux ~/.config) – same place as the WPF editor.</summary>
        public static string Personal => Path.Combine(AppData, "Parametrus", "Components");

        /// <summary>Own folder + "ComponentFolders" of Parametrus/user-settings.json (written by the WPF editor; read only here).</summary>
        public static IEnumerable<string> All()
        {
            yield return Personal;
            List<string> extra = new List<string>();
            try
            {
                var file = Path.Combine(AppData, "Parametrus", "user-settings.json");
                if (File.Exists(file) && JsonNode.Parse(File.ReadAllText(file))?["ComponentFolders"] is JsonArray a)
                    extra.AddRange(a.Select(x => (string)x).Where(x => !string.IsNullOrWhiteSpace(x)).Select(Environment.ExpandEnvironmentVariables));
            }
            catch { }
            foreach (var f in extra) yield return f;
        }

        public static List<string> Load() => ComponentLibrary.LoadFolders(All());

        public static string NewFileName(ComponentDefinition def)
        {
            var safe = new string(def.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '/' || c == '\\' ? '_' : c).ToArray()).Trim();
            if (safe.Length == 0) safe = "component";
            var file = Path.Combine(Personal, safe + ComponentDefinition.FileExtension);
            for (int i = 2; File.Exists(file); i++) file = Path.Combine(Personal, $"{safe} {i}{ComponentDefinition.FileExtension}");
            return file;
        }
    }

    /// <summary>Graph operations on custom nodes (no UI).</summary>
    public static class ComponentOps
    {
        /// <summary>Moves a file to the trash (Windows recycle bin, freedesktop trash on Linux); returns an error text or null.</summary>
        public static string MoveToTrash(string file)
        {
            try
            {
                if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
                {
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(file, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    return null;
                }
                var data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
                if (string.IsNullOrEmpty(data)) data = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
                var trash = System.IO.Path.Combine(data, "Trash");
                System.IO.Directory.CreateDirectory(System.IO.Path.Combine(trash, "files"));
                System.IO.Directory.CreateDirectory(System.IO.Path.Combine(trash, "info"));
                var name = System.IO.Path.GetFileName(file);
                var baseName = System.IO.Path.GetFileNameWithoutExtension(file);
                var ext = System.IO.Path.GetExtension(file);
                for (int i = 2; System.IO.File.Exists(System.IO.Path.Combine(trash, "files", name)) || System.IO.File.Exists(System.IO.Path.Combine(trash, "info", name + ".trashinfo")); i++)
                    name = baseName + "." + i + ext;
                System.IO.File.WriteAllText(System.IO.Path.Combine(trash, "info", name + ".trashinfo"),
                    "[Trash Info]\nPath=" + string.Join("/", System.IO.Path.GetFullPath(file).Split('/').Select(Uri.EscapeDataString)) + "\nDeletionDate=" + DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss") + "\n");
                System.IO.File.Move(file, System.IO.Path.Combine(trash, "files", name));
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        /// <summary>Replaces an instance by a copy of its content and reconnects the wires; returns the added nodes.</summary>
        public static List<Node> Unpack(NodeGraph g, ComponentNode inst)
        {
            var ins = Enumerable.Range(0, inst.Inputs.Count).Select(i => g.Wires.Where(w => w.Target == inst.Inputs[i]).Select(w => w.Source).ToList()).ToList();
            var outs = Enumerable.Range(0, inst.Outputs.Count).Select(o => g.Wires.Where(w => w.Source == inst.Outputs[o]).Select(w => w.Target).ToList()).ToList();
            var innerNodes = inst.InnerGraph.Nodes.ToList();
            double ox = inst.X - (innerNodes.Count > 0 ? innerNodes.Average(n => n.X) : 0);
            double oy = inst.Y - (innerNodes.Count > 0 ? innerNodes.Average(n => n.Y) : 0);

            var before = new HashSet<Node>(g.Nodes);
            GraphSerializer.Deserialize(inst.Definition.Graph, g, newIds: true, offsetX: ox, offsetY: oy);
            var added = g.Nodes.Where(n => !before.Contains(n)).ToList();

            // hand over the model objects of the instance to the unpacked nodes
            if (added.Count == innerNodes.Count)
                for (int k = 0; k < added.Count; k++)
                {
                    if (added[k].GetType() != innerNodes[k].GetType()) continue;
                    var st = new Dictionary<string, string>();
                    innerNodes[k].WriteState(st);
                    if (st.Count > 0) added[k].ReadState(st);
                }

            var bIn = added.OfType<ComponentInputNode>().OrderBy(n => n.Y).ThenBy(n => n.X).ToList();
            var bOut = added.OfType<ComponentOutputNode>().OrderBy(n => n.Y).ThenBy(n => n.X).ToList();
            for (int i = 0; i < bIn.Count && i < ins.Count; i++)
            {
                if (ins[i].Count == 0) continue; // not connected: keep the node, it delivers its default
                var targets = g.Wires.Where(w => w.Source.Owner == bIn[i]).Select(w => w.Target).ToList();
                foreach (var src in ins[i]) foreach (var t in targets) g.Connect(src, t);
                g.Remove(bIn[i], false);
                added.Remove(bIn[i]);
            }
            for (int o = 0; o < bOut.Count && o < outs.Count; o++)
            {
                var src = g.Wires.Where(w => w.Target.Owner == bOut[o]).Select(w => w.Source).FirstOrDefault();
                if (src == null) continue;
                foreach (var t in outs[o]) g.Connect(src, t);
                g.Remove(bOut[o], false);
                added.Remove(bOut[o]);
            }
            g.Remove(inst, false);
            foreach (var n in added) g.Expire(n);
            return added;
        }

        public static bool Contains(NodeGraph g, string id) =>
            g.Nodes.OfType<ComponentNode>().Any(c => c.Definition.Id == id || (c.InnerGraph != null && Contains(c.InnerGraph, id)));

        internal static bool WritesModel(NodeGraph g, int depth = 0) =>
            g.Nodes.Any(n => n is ComponentNode cn ? cn.InnerGraph != null && depth < 20 && WritesModel(cn.InnerGraph, depth + 1)
                : Parametrus.Core.Hosting.Hosts.IsModelWriter(n));

        public static bool TrySave(ComponentDefinition def, string file, out string error)
        {
            error = null;
            try { Directory.CreateDirectory(Path.GetDirectoryName(file)); ComponentLibrary.Save(def, file); return true; }
            catch (Exception ex) { error = $"The custom node could not be saved to\n{file}\n\n{ex.Message}"; return false; }
        }
    }

    /// <summary>Creating, editing, unpacking and exporting custom nodes in the editor.</summary>
    public static class ComponentEditing
    {
        public static async Task CreateFromSelection(Window owner, GraphCanvas canvas)
        {
            var sel = canvas.Selection.ToList();
            if (sel.Count == 0) { await Dialogs.Info(owner, "Parametrus", "Select the nodes that should become the custom node first."); return; }

            if (sel.Count == 1 && !(sel[0] is ComponentNode))
            {
                // one node: store the node itself with its current settings (no nested custom node)
                var node = sel[0];
                var pre = ComponentDefinition.PresetFrom(canvas.Graph, node, node.Label ?? node.Info?.Name ?? "Preset");
                pre.Subcategory = node.Info?.Category ?? "";
                var save = await ComponentPropertiesDialog.Show(owner, pre, true, isNew: true);
                if (save == null) return;
                pre.Id = ComponentDefinition.MakeId(pre.Name);
                if (save == true && !ComponentOps.TrySave(pre, ComponentFolders.NewFileName(pre), out var err)) { await Dialogs.Info(owner, "Parametrus", err); return; }
                ComponentLibrary.Register(pre);
                canvas.Snapshot();
                node.PresetName = pre.Name;
                canvas.MarkChanged(false);
                return;
            }

            var def = ComponentLibrary.FromSelection(canvas.Graph, sel, "New component", out var srcs, out var dsts);
            var saveLib = await ComponentPropertiesDialog.Show(owner, def, true, isNew: true);
            if (saveLib == null) return;
            def.Id = ComponentDefinition.MakeId(def.Name);
            if (saveLib == true && !ComponentOps.TrySave(def, ComponentFolders.NewFileName(def), out var e2)) { await Dialogs.Info(owner, "Parametrus", e2); return; }
            ComponentLibrary.Register(def);

            canvas.Snapshot();
            var inst = ComponentLibrary.ReplaceSelection(canvas.Graph, sel, def, srcs, dsts);
            canvas.SetSelection(inst);
            canvas.MarkChanged();
        }

        public static async Task<bool> Edit(Window owner, GraphCanvas canvas, ComponentNode node)
        {
            var def = ComponentLibrary.Find(node.Definition.Id) ?? node.Definition;
            var win = new ComponentEditorWindow(def, node);
            var ok = await win.ShowDialog<bool>(owner);
            if (!ok) return false;
            canvas.Snapshot();
            ComponentLibrary.UpdateInstances(canvas.Graph, def);
            canvas.MarkChanged();
            return true;
        }

        public static async Task Export(Window owner, ComponentDefinition def)
        {
            var f = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export custom node", DefaultExtension = "parametrusc", SuggestedFileName = Path.GetFileName(ComponentFolders.NewFileName(def)),
                FileTypeChoices = new[] { new FilePickerFileType("Parametrus custom node") { Patterns = new[] { "*.prmtrsc" } } },
            });
            var path = f?.TryGetLocalPath();
            if (path == null) return;
            try { File.WriteAllText(path, def.ToJson()); }
            catch (Exception ex) { await Dialogs.Info(owner, "Parametrus", ex.Message); }
        }
    }
}
