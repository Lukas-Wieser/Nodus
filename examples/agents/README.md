# Examples for agents

Small, complete `.prmtrs` files that show one thing each. JSON has no comments, so every file explains itself in
`meta.description` and node labels. All of them pass `parametrus-cli validate --solve` without any message
(checked by `tests/Parametrus.Cli.Tests`). File format: [AGENTS.md](../../AGENTS.md).

| File | Shows | Result (`--solve --print`) |
|---|---|---|
| `01-formula.prmtrs` | slider state, typed input value, wires by port index | Result = 300 |
| `02-point-grid.prmtrs` | lists, data trees, `Separate` / `Collapse` modifiers, Text Box lines as items | 12 points in 3 branches |
| `03-columns-and-beams.prmtrs` | host nodes with only some inputs listed, stored points, enum value | 3 columns, 2 beams (in Tekla, FreeCAD or Blender) |
| `04-script-nodes.prmtrs` | C# and Python script nodes (ports in `state`) | 5 points, sum of X = 15000 |
| `05-custom-node.prmtrs` | embedded custom node (`components`) and its instance | depths 190, 240, 300 |
