# Parametrus MCP server (`parametrus-mcp`)

AI agents that speak the [Model Context Protocol](https://modelcontextprotocol.io) can read, check and change `.prmtrs`
graphs with this server. It is model neutral: any MCP client works (Claude Desktop, Claude Code, and clients for local
models such as LM Studio, Open WebUI, Continue or Cline with Ollama). It runs headless, without a CAD program, and uses the
same checks as `parametrus-cli` (see [AGENTS.md](../AGENTS.md)).

The tools live in `src/Parametrus.Agent` (no protocol, no UI); `src/Parametrus.Mcp` only speaks MCP over stdio. The editor's own
agent panel (later phase) will use the same tools.

## Start

```bash
dotnet build src/Parametrus.Mcp
dotnet src/Parametrus.Mcp/bin/Debug/net8.0/parametrus-mcp.dll --root /path/to/my/graphs
```

Claude Desktop (`claude_desktop_config.json`):

```json
{ "mcpServers": { "parametrus": { "command": "dotnet",
  "args": ["/path/to/parametrus-mcp.dll", "--root", "C:\\Users\\me\\Projekte\\Graphs"] } } }
```

| Option | Meaning |
|---|---|
| `--root <folder>` | Folder whose `.prmtrs` files may be read and written (repeatable; default: current folder). Nothing outside is reachable. |
| `--file <graph.prmtrs>` | Graph used when a tool call gives no `file`. |
| `--apply-mode propose` (default) | `graph_patch` writes only after a preview: preview returns diff, validation and a proposal token; writing needs that token and the same operations. The user sees the diff in the client's tool-call confirmation. |
| `--apply-mode direct` | `graph_patch` with `apply=true` writes at once. |
| `--read-only` | No tool changes files. |
| `--allow-scripts` | Allow solving graphs with C#/Python script nodes (`node_output`, `graph_validate solve`). Off by default: their code would run inside the server. |

Whether an agent may apply changes directly is the user's choice (`--apply-mode`); in both modes a version of the file
is saved before every change.

## Context prompt

On `initialize` the server sends an `instructions` text (clients put it into the model's prompt): role ("you are working in Parametrus"),
units, the workflow (docs_read → graph_get → catalog → patch preview/apply → validate + node_output), the active apply mode,
the allowed folders and the default file, and what is not available (baking, script solving). The embedded agent will build
its system prompt from the same text plus the open file and node types.

## Tools

| Tool | Purpose |
|---|---|
| `docs_read` | The file format and data model reference (AGENTS.md). |
| `catalog_search`, `node_describe` | Find nodes; exact ports, types, defaults, enum values, state keys. |
| `graph_get` | Nodes (values, state, port lists) and wires as `id[0:Name] -> id[1:Name]`; paged, or only chosen nodes. |
| `graph_validate` | Like `parametrus-cli validate` (`solve`, `host`, `check_scripts`). |
| `node_output` | Solve without CAD program and show what nodes compute. |
| `graph_new` | Create an empty graph file. |
| `graph_patch` | Change a graph with small operations; see below. |
| `history_list`, `history_diff`, `history_restore` | Versions of the file, differences, take a change back. |

Solving for the agent (`node_output`, `graph_validate solve`) is a normal solve on a **separate copy** of the file with every
node that talks to a host program switched off (Tekla/FreeCAD/Blender nodes, bake and Get Property nodes, unknown nodes).
All pure computation runs, so the agent can look at intermediate values; nothing is created in a model and no bridge is
contacted. Editing a graph (`graph_patch`) never solves at all.

Bake / writing into Tekla, FreeCAD or Blender is deliberately **not** an agent tool: host nodes are switched off when the
server solves, and creating model objects stays a button press by the user in the editor.

Patches that add or change script code (C#/Python nodes) come back with `script_warning` / `script_review_required`: the agent has to
show the code to the user; scripts run with the user's rights inside Parametrus.

### `graph_patch`

```json
{ "file": "portal.prmtrs", "reason": "add a slider for the span", "ops": [
  { "op": "add_node", "id": "s", "type": "core.input.slider", "label": "Span", "x": 0, "y": 0,
    "state": { "min": "1000", "max": "20000", "decimals": "0", "value": "6000" } },
  { "op": "add_node", "id": "f", "type": "std.math.formula", "label": "Depth", "inputs": { "Expression": "x / 20" } },
  { "op": "connect", "from": "s", "output": "Value", "to": "f", "input": "x" }
] }
```

Operations: `add_node`, `remove_node`, `set_node`, `set_input`, `set_state`, `connect`, `disconnect`, `add_group`,
`remove_group`. Nodes are addressed by id, by an alias from an earlier `add_node`, or by a unique label; ports by name
or index. Values: `5`, `"text"`, `true`, `[1,2,3]`, `[[1,2],[3]]` (branches), `"pt:0;0;0"` (typed: `pt vec iv line pln num int bool`).
A patch is all-or-nothing, runs on a copy, and is checked with the validator; a patch that adds errors is not written
unless `allow_errors` is set. The result contains the diff, the validation, the ids of new nodes and, after writing,
`undo_to` (version id for `history_restore`).

## Version history

Every save in the editor and every change by an agent stores a gzip snapshot (identical content is skipped):

- Folder `<file>.prmtrs-history` next to the graph (`*.prmtrs-history/` is in `.gitignore`), or - if the environment variable
  `PARAMETRUS_HISTORY_DIR` is set - a sub folder of that central folder.
- Kept: the last 50 versions and everything younger than 30 days; pinned versions and the newest one are never removed.
- Restoring writes an old version as a new one; the state before is kept as a version, so a restore can be undone.
- Code: `Parametrus.Core.Serialization.GraphHistory` (also used by the editor's Save).

Not in this step: version dialog in the editor, live state of the open editor (selection, errors, preview, host
connection), the editor's own chat panel.
