// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Nodus.Agent;

namespace Nodus.Mcp
{
    /// <summary>
    /// Minimal Model Context Protocol server over stdio (one JSON message per line): initialize, ping, tools/list, tools/call.
    /// Protocol output goes to stdout only; messages for people go to stderr.
    /// </summary>
    public sealed class McpServer
    {
        private static readonly string[] KnownVersions = { "2025-06-18", "2025-03-26", "2024-11-05" };
        private readonly AgentTools _tools;
        private readonly TextReader _in;
        private readonly TextWriter _out;
        private readonly TextWriter _log;

        public McpServer(AgentTools tools, TextReader input, TextWriter output, TextWriter log)
        {
            _tools = tools; _in = input; _out = output; _log = log;
        }

        public void Run()
        {
            string line;
            while ((line = _in.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var reply = Handle(line);
                if (reply != null) Send(reply);
            }
        }

        private void Send(JsonNode message)
        {
            _out.Write(message.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            _out.Write('\n');
            _out.Flush();
        }

        /// <summary>Handles one incoming message; returns the response (null for notifications).</summary>
        public JsonNode Handle(string line)
        {
            JsonObject msg;
            try { msg = JsonNode.Parse(line) as JsonObject; }
            catch (JsonException) { return Error(null, -32700, "Parse error"); }
            if (msg == null) return Error(null, -32600, "Invalid request");
            var id = msg["id"]?.DeepClone();
            var method = (string)msg["method"];
            if (method == null) return null; // a response to us: nothing to do
            if (id == null) return null;      // notification (notifications/initialized, cancelled, ...)
            try
            {
                switch (method)
                {
                    case "initialize": return Result(id, Initialize(msg["params"] as JsonObject));
                    case "ping": return Result(id, new JsonObject());
                    case "tools/list": return Result(id, ToolsList());
                    case "tools/call": return Result(id, ToolsCall(msg["params"] as JsonObject));
                    case "resources/list": return Result(id, new JsonObject { ["resources"] = new JsonArray() });
                    case "prompts/list": return Result(id, new JsonObject { ["prompts"] = new JsonArray() });
                    default: return Error(id, -32601, "Method not found: " + method);
                }
            }
            catch (Exception ex)
            {
                _log.WriteLine("error: " + ex);
                return Error(id, -32603, ex.Message);
            }
        }

        private JsonObject Initialize(JsonObject p)
        {
            var asked = (string)p?["protocolVersion"];
            var version = KnownVersions.Contains(asked) ? asked : KnownVersions[0];
            return new JsonObject
            {
                ["protocolVersion"] = version,
                ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                ["serverInfo"] = new JsonObject { ["name"] = "nodus", ["version"] = typeof(McpServer).Assembly.GetName().Version?.ToString(3) ?? "0.1.0" },
                ["instructions"] =
                    "Nodus is a visual programming tool (node graphs in .nodus files) for Tekla Structures, FreeCAD and Blender. " +
                    "Start with docs_read, find nodes with catalog_search/node_describe (never guess ids or port names), change graphs with graph_patch " +
                    "(preview first, then apply), and check with graph_validate and node_output after every change. " +
                    (_tools.Options.Mode == ApplyMode.Propose
                        ? "Writing needs the user's confirmation flow: preview with graph_patch, show the user the diff, then apply with the proposal token."
                        : "Changes are written directly; every change is saved as a version first (history_list / history_restore)."),
            };
        }

        private JsonObject ToolsList() => new JsonObject
        {
            ["tools"] = new JsonArray(AgentToolDefinitions.All(_tools.Options).Select(t => (JsonNode)new JsonObject
            {
                ["name"] = t.Name, ["description"] = t.Description, ["inputSchema"] = t.Schema.DeepClone(),
                ["annotations"] = new JsonObject { ["readOnlyHint"] = !t.Writes, ["destructiveHint"] = false },
            }).ToArray()),
        };

        private JsonObject ToolsCall(JsonObject p)
        {
            var name = (string)p?["name"] ?? throw new ArgumentException("tools/call: missing name");
            var args = p["arguments"] as JsonObject ?? new JsonObject();
            try
            {
                var result = _tools.Call(name, args);
                return Content(result.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), false);
            }
            catch (ToolException ex) { return Content(ex.Message, true); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException || ex is FormatException)
            {
                _log.WriteLine("tool error: " + ex);
                return Content(ex.Message, true);
            }
        }

        private static JsonObject Content(string text, bool isError) => new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
            ["isError"] = isError,
        };

        private static JsonObject Result(JsonNode id, JsonNode result) => new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };

        private static JsonObject Error(JsonNode id, int code, string message) =>
            new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };
    }
}
