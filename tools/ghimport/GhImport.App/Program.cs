// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace Parametrus.GhImport.App
{
    /// <summary>
    /// gh2parametrus.exe – without arguments: file dialog for the .gh file, conversion, save dialog for the .prmtrs file.
    /// With arguments (no dialogs): gh2parametrus.exe input.gh output.prmtrs [--report report.md]
    /// </summary>
    internal static class Program
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length >= 2) return RunSilent(args);
            Application.EnableVisualStyles();
            try
            {
                string input;
                using (var open = new OpenFileDialog { Title = "Select .gh file to convert", Filter = ".gh files (*.gh)|*.gh|All files (*.*)|*.*" })
                {
                    if (open.ShowDialog() != DialogResult.OK) return 0;
                    input = open.FileName;
                }

                ConvertResult r;
                Cursor.Current = Cursors.WaitCursor;
                try { r = Converter.ConvertFile(input); }
                finally { Cursor.Current = Cursors.Default; }

                string output;
                using (var save = new SaveFileDialog
                {
                    Title = "Save .prmtrs file",
                    Filter = "Parametrus graph (*.prmtrs)|*.prmtrs",
                    InitialDirectory = Path.GetDirectoryName(input),
                    FileName = Path.GetFileNameWithoutExtension(input) + ".prmtrs",
                    OverwritePrompt = true,
                })
                {
                    if (save.ShowDialog() != DialogResult.OK) return 0;
                    output = save.FileName;
                }
                File.WriteAllText(output, r.Json, Utf8);

                var summary =
                    $"Saved: {output}\n\n" +
                    $"Objects read: {r.Objects}\n" +
                    $"Top-level nodes: {r.Nodes}, wires: {r.Wires}, groups: {r.Groups}\n" +
                    $"Custom nodes (clusters): {r.ClusterDefinitions} definitions, {r.ClusterInstances} instances\n" +
                    $"Placeholders: {r.Placeholders}, problems: {r.Problems}\n\n" +
                    "Tekla parts are created as soon as the graph runs (\"Run\" is on by default).\n\n" +
                    "Save the import report next to the file?";
                if (MessageBox.Show(summary, "gh2parametrus", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    var report = Path.ChangeExtension(output, null) + ".import-report.md";
                    File.WriteAllText(report, r.Report, Utf8);
                }
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Conversion failed:\n\n" + ex.Message, "gh2parametrus", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static int RunSilent(string[] args)
        {
            try
            {
                var r = Converter.ConvertFile(args[0]);
                File.WriteAllText(args[1], r.Json, Utf8);
                int i = Array.IndexOf(args, "--report");
                if (i >= 0 && i + 1 < args.Length) File.WriteAllText(args[i + 1], r.Report, Utf8);
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.ChangeExtension(args[1], ".error.txt"), ex.ToString(), Utf8);
                return 1;
            }
        }
    }
}
