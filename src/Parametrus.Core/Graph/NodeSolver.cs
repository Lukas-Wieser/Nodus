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
using Parametrus.Core.Data;

namespace Parametrus.Core.Graph
{
    /// <summary>
    /// Collects input data, matches branches and items according to the access mode and lacing of a node
    /// and calls <see cref="Node.Solve"/> for every iteration.
    /// </summary>
    public static class NodeSolver
    {
        /// <summary>Merges the data of all sources (or the persistent data) and applies the port modifier.</summary>
        public static DataTree CollectInput(InputPort port)
        {
            DataTree tree;
            if (port.Sources.Count == 0)
            {
                tree = port.PersistentData?.Duplicate() ?? new DataTree();
            }
            else if (port.Sources.Count == 1)
            {
                tree = port.Sources[0].Data.Duplicate();
            }
            else
            {
                tree = new DataTree();
                foreach (var s in port.Sources) tree.MergeWith(s.Data);
            }
            return ApplyExpression(ApplyModifier(tree, port.Modifier), port.Expression);
        }

        /// <summary>
        /// Evaluates <paramref name="expression"/> for every item with the item as x (numbers, integers, booleans,
        /// numeric text). Integers stay integers when the result is whole, booleans stay booleans; null stays null.
        /// </summary>
        public static DataTree ApplyExpression(DataTree tree, string expression)
        {
            if (string.IsNullOrWhiteSpace(expression)) return tree;
            var vars = new Dictionary<string, double>();
            return tree.Select(v =>
            {
                if (v == null) return null;
                double x;
                switch (v)
                {
                    case bool b: x = b ? 1 : 0; break;
                    case double d: x = d; break;
                    case float f: x = f; break;
                    case int i: x = i; break;
                    case long l: x = l; break;
                    case decimal m: x = (double)m; break;
                    case string s when double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ds): x = ds; break;
                    default: throw new FormatException($"Expression '{expression}' needs numbers, got {v.GetType().Name}.");
                }
                vars["x"] = x;
                var r = ExpressionEvaluator.Evaluate(expression, vars);
                if (v is bool) return Math.Abs(r) > 1e-12;
                if ((v is int || v is long) && r == Math.Floor(r) && Math.Abs(r) <= int.MaxValue) return v is int ? (object)(int)r : (long)r;
                return r;
            });
        }

        public static DataTree ApplyModifier(DataTree tree, PortModifier mod)
        {
            if (mod.HasFlag(PortModifier.Collapse)) tree = tree.Collapse();
            if (mod.HasFlag(PortModifier.Separate)) tree = tree.Separate();
            if (mod.HasFlag(PortModifier.Compact)) tree = tree.Simplify();
            if (mod.HasFlag(PortModifier.Reverse)) tree = tree.ReverseLists();
            return tree;
        }

        public static void Run(Node node)
        {
            var sw = Stopwatch.StartNew();
            node.ClearMessages();
            var results = node.Outputs.Select(_ => new DataTree()).ToArray();
            bool cancelled = false;
            node.IsExpired = false;     // set again when the user changes the node while it waits for the host

            try
            {
                if (!node.Enabled)
                {
                    node.State = NodeState.Disabled;
                    return;
                }

                // 1. collect
                var trees = new DataTree[node.Inputs.Count];
                for (int i = 0; i < node.Inputs.Count; i++)
                {
                    trees[i] = CollectInput(node.Inputs[i]);
                    node.Inputs[i].CollectedData = trees[i];
                }

                bool missing = false;
                for (int i = 0; i < node.Inputs.Count; i++)
                {
                    var p = node.Inputs[i];
                    if (!p.Optional && trees[i].IsEmpty)
                    {
                        node.AddMessage(MessageLevel.Warning, $"Input '{p.Name}' has no data.");
                        missing = true;
                    }
                }

                node.InvokeBeforeSolve();
                try
                {
                    if (!missing) Iterate(node, trees, results);
                }
                finally
                {
                    node.InvokeAfterSolve();
                }
            }
            catch (SolveCancelledException)
            {
                cancelled = true;     // the node stays expired and is solved again by the next solution
                throw;
            }
            catch (Exception ex)
            {
                node.AddMessage(MessageLevel.Error, ex.Message);
            }
            finally
            {
                for (int o = 0; o < node.Outputs.Count; o++)
                {
                    var data = ApplyModifier(results[o], node.Outputs[o].Modifier);
                    try { data = ApplyExpression(data, node.Outputs[o].Expression); }
                    catch (Exception ex) when (!(ex is SolveCancelledException))
                    {
                        node.AddMessage(MessageLevel.Error, $"Output '{node.Outputs[o].Name}': {ex.Message}");
                        data = new DataTree();
                    }
                    node.Outputs[o].Data = data;
                }
                node.State = !node.Enabled ? NodeState.Disabled
                    : node.Messages.Any(m => m.Level == MessageLevel.Error) ? NodeState.Error
                    : node.Messages.Any(m => m.Level == MessageLevel.Warning) ? NodeState.Warning
                    : NodeState.Ok;
                // stays expired when cancelled, or when changed meanwhile (that change cancelled the solution and solves again)
                node.IsExpired = cancelled || (node.IsExpired && SolveControl.CancelRequested);
                node.LastSolveTime = sw.Elapsed;
                node.RaiseSolved();
            }
        }

        private static void Iterate(Node node, DataTree[] trees, DataTree[] results)
        {
            var inputs = node.Inputs;
            var da = new SolveAccess(node);

            // inputs that take part in branch iteration
            var branchInputs = Enumerable.Range(0, inputs.Count).Where(i => inputs[i].Access != Access.Tree).ToList();
            var itemInputs = branchInputs.Where(i => inputs[i].Access == Access.Item).ToList();

            foreach (var i in Enumerable.Range(0, inputs.Count).Where(i => inputs[i].Access == Access.Tree))
                da.InputValues[i] = trees[i];

            // branch lists per input (empty optional input = one empty branch)
            var branchLists = new List<object>[inputs.Count][];
            var branchPaths = new DataPath[inputs.Count][];
            foreach (var i in branchInputs)
            {
                if (trees[i].BranchCount == 0)
                {
                    branchLists[i] = new[] { new List<object>() };
                    branchPaths[i] = new[] { DataPath.Root };
                }
                else
                {
                    branchLists[i] = trees[i].Branches.ToArray();
                    branchPaths[i] = trees[i].Paths.ToArray();
                }
            }

            int branchIterations;
            int master = -1;
            if (branchInputs.Count == 0)
            {
                branchIterations = 1;
            }
            else
            {
                int maxB = branchInputs.Max(i => branchLists[i].Length);
                int minB = branchInputs.Min(i => branchLists[i].Length);
                branchIterations = node.Lacing == Lacing.Truncate ? minB : maxB;
                // the input with the most branches gives the output paths; on a tie a deeper input wins over a
                // shallower one whose paths are all its prefixes ({0},{1} vs {0;0},{1;0}), otherwise the earlier input
                master = -1;
                foreach (var c in branchInputs.Where(i => branchLists[i].Length == maxB))
                {
                    if (master < 0) { master = c; continue; }
                    int dc = branchPaths[c].Max(p => p.Length), dm = branchPaths[master].Max(p => p.Length);
                    if (dc > dm && branchPaths[master].All(p => branchPaths[c].Any(q => q.StartsWith(p)))) master = c;
                }
            }

            // an item input that supplies more than one value overall drives the iteration:
            // list outputs then get one sub-branch per call (a single setting value does not)
            bool itemDriven = itemInputs.Any(i => branchLists[i] != null && branchLists[i].Sum(l => l.Count) > 1);
            // several branches: list outputs also get one sub-branch per call when an item input other than a pure option exists
            if (!itemDriven && branchIterations > 1 && itemInputs.Any(i => !inputs[i].IsSetting))
                itemDriven = true;

            int callIndex = 0;
            for (int b = 0; b < branchIterations; b++)
            {
                var path = master < 0 ? DataPath.Root : branchPaths[master][Math.Min(b, branchPaths[master].Length - 1)];
                da.Path = path;

                // current branch per input
                var current = new List<object>[inputs.Count];
                foreach (var i in branchInputs)
                {
                    current[i] = branchLists[i][Math.Min(b, branchLists[i].Length - 1)];
                    if (inputs[i].Access == Access.List) da.InputValues[i] = current[i];
                }

                // ensure output branches exist for item/list outputs
                for (int o = 0; o < node.Outputs.Count; o++)
                    if (node.Outputs[o].Access == Access.Item) results[o].EnsureBranch(path);

                // item counts
                bool skipBranch = false;
                var counts = new Dictionary<int, int>();
                foreach (var i in itemInputs)
                {
                    int n = current[i].Count;
                    if (n == 0 && !inputs[i].Optional) { skipBranch = true; break; }
                    counts[i] = n;
                }
                if (skipBranch) continue;

                var nonEmpty = counts.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToList();
                int itemIterations;
                if (nonEmpty.Count == 0) itemIterations = 1;
                else if (node.Lacing == Lacing.Truncate) itemIterations = nonEmpty.Min(i => counts[i]);
                else if (node.Lacing == Lacing.AllCombinations)
                {
                    long prod = 1;
                    foreach (var i in nonEmpty) prod *= counts[i];
                    if (prod > 10_000_000) throw new InvalidOperationException("All combinations would create more than 10 million iterations.");
                    itemIterations = (int)prod;
                }
                else itemIterations = nonEmpty.Max(i => counts[i]);

                for (int k = 0; k < itemIterations; k++)
                {
                    SolveControl.ReportItem(b, branchIterations, k, itemIterations);
                    // assign item values
                    if (node.Lacing == Lacing.AllCombinations)
                    {
                        int rest = k;
                        for (int n = nonEmpty.Count - 1; n >= 0; n--)
                        {
                            int i = nonEmpty[n];
                            da.InputValues[i] = current[i][rest % counts[i]];
                            rest /= counts[i];
                        }
                    }
                    else
                    {
                        foreach (var i in nonEmpty) da.InputValues[i] = current[i][Math.Min(k, counts[i] - 1)];
                    }
                    foreach (var i in itemInputs.Where(i => counts[i] == 0)) da.InputValues[i] = SolveAccess.Missing;

                    da.Iteration = callIndex++;
                    da.ItemIteration = k;
                    da.ResetOutputs();

                    try
                    {
                        node.InvokeSolve(da);
                    }
                    catch (SkipIterationException sk)
                    {
                        node.AddMessage(sk.Level, sk.Message);
                        // unusable data keeps its place in the result as null (item outputs only)
                        if (sk.YieldsNull)
                            for (int o = 0; o < node.Outputs.Count; o++)
                                if (node.Outputs[o].Access == Access.Item) results[o].Add(null, path);
                        continue;
                    }

                    // store outputs
                    for (int o = 0; o < node.Outputs.Count; o++)
                    {
                        var port = node.Outputs[o];
                        if (port.Access == Access.Tree)
                        {
                            if (da.OutputSet[o] && da.OutputValues[o] is DataTree t)
                            {
                                // a tree made from a branch lives below that branch's path (also for a single branch)
                                if (branchIterations > 1 || itemIterations > 1 || master >= 0)
                                {
                                    var basePath = itemIterations > 1 ? path.Append(k) : path;
                                    foreach (var kv in t) results[o].AddRange(kv.Value, basePath.Append(kv.Key.Indices.ToArray()));
                                }
                                else results[o].MergeWith(t);
                            }
                            continue;
                        }
                        if (port.Access == Access.List)
                        {
                            // like item-wise data matching elsewhere: a list per item gets its own sub-branch {path;k}
                            // as soon as there is more than one iteration (several items or several branches)
                            var target = itemIterations > 1 || (itemDriven && branchIterations > 1) ? path.Append(k) : path;
                            var branch = results[o].EnsureBranch(target);
                            if (da.OutputSet[o])
                            {
                                if (da.OutputValues[o] is List<object> lst) branch.AddRange(lst);
                                else if (da.OutputValues[o] != null) branch.Add(da.OutputValues[o]);
                            }
                            continue;
                        }
                        if (da.OutputSet[o]) results[o].Add(da.OutputValues[o], path);
                    }
                }
            }
        }
    }
}
