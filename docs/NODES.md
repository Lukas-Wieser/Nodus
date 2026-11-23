# Node-Katalog

Automatisch aus den `[Node]`-Attributen erzeugt. Die Id wird in `.nodus`-Dateien gespeichert und darf sich nie ändern.
Gesamt: **177 Nodes**


## Params

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Geometry | Point | `core.param.point` | 3D points. |
| Geometry | Vector | `core.param.vector` | 3D vectors. |
| Input | Button | `core.input.button` | Outputs True for one solution when pressed. |
| Input | Panel | `core.input.panel` | Text input / data viewer. When connected it shows incoming data, otherwise every line is an item. |
| Input | Slider | `core.input.slider` | Numeric slider. |
| Input | Toggle | `core.input.toggle` | Boolean switch. |
| Input | Value Picker | `core.input.valuelist` | Pick one value from a list of named options (Name=Value per line). |
| Primitive | Boolean | `core.param.boolean` | True/False values. |
| Primitive | Data | `core.param.data` | Generic data container / relay. |
| Primitive | Domain | `core.param.interval` | Numeric intervals (min to max). |
| Primitive | Integer | `core.param.integer` | Integer numbers. |
| Primitive | Number | `core.param.number` | Floating point numbers. |
| Primitive | Text | `core.param.text` | Text values. |

## Math

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Domain | Construct Domain | `std.math.constructdomain` | Domain from start and end. |
| Domain | Deconstruct Domain | `std.math.deconstructdomain` | Start, end and length of a domain. |
| Operators | Add | `std.math.add` | A + B (numbers, points, vectors, text). |
| Operators | Divide | `std.math.divide` | A / B. |
| Operators | Integer Divide | `std.math.integerdivide` | Floor(A / B). |
| Operators | Modulo | `std.math.modulo` | Remainder of A / B (always positive for positive B). |
| Operators | Multiply | `std.math.multiply` | A * B. |
| Operators | Negate | `std.math.negate` | -x |
| Operators | Power | `std.math.power` | A raised to B. |
| Operators | Subtract | `std.math.subtract` | A - B. |
| Script | Expression | `std.math.expression` | Evaluates a formula with variables x, y, z, a, b, c, ... e.g. 'x*2 + sin(y)'. |
| Sequence | Random Numbers | `std.math.random` | Reproducible random numbers within a domain. |
| Sequence | Range | `std.math.range` | Divides a domain into N equal steps (N+1 values). |
| Sequence | Running Total | `std.math.cumulative` | Cumulative sum of a list (starting with 0 optional). |
| Sequence | Series | `std.math.series` | Arithmetic series: start, start+step, ... |
| Trig | Cosine | `std.math.cos` | cos(x), x in radians. |
| Trig | Sine | `std.math.sin` | sin(x), x in radians. |
| Trig | Tangent | `std.math.tan` | tan(x), x in radians. |
| Trig | To Degrees | `std.math.todegrees` | Radians to degrees. |
| Trig | To Radians | `std.math.toradians` | Degrees to radians. |
| Util | Absolute | `std.math.abs` | |x| |
| Util | Clamp | `std.math.clamp` | Limits a value to a domain. |
| Util | Constant | `std.math.constant` | Mathematical constants. |
| Util | Maximum | `std.math.maximum` | Larger of A and B. |
| Util | Minimum | `std.math.minimum` | Smaller of A and B. |
| Util | Remap | `std.math.remap` | Maps a value from a source domain to a target domain. |
| Util | Round | `std.math.round` | Rounds a number to a number of decimals or to a multiple of a step. |
| Util | Square Root | `std.math.sqrt` | Square root of x. |
| Util | Statistics | `std.math.statistics` | Sum, average, min, max, median, count of a list. |

## Logic

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Boolean | And | `std.logic.and` | A AND B |
| Boolean | Not | `std.logic.not` | NOT A |
| Boolean | Or | `std.logic.or` | A OR B |
| Boolean | Xor | `std.logic.xor` | A XOR B |
| Comparison | Compare | `std.logic.compare` | Compares A and B (numbers with tolerance, otherwise text). |
| Flow | If Else | `std.logic.ifelse` | Returns A if the condition is true, otherwise B. |
| Flow | Is Valid | `std.logic.isnull` | Checks whether a value exists (not null, not empty text). |

## Lists

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Access | First And Last | `std.list.firstlast` | First and last item of a list. |
| Access | List Item | `std.list.item` | Item at an index. Negative indices count from the end. |
| Create | Combinations | `std.list.crossref` | All combinations of A and B (cartesian product). |
| Create | Consecutive Pairs | `std.list.pairs` | Pairs each item with the next one (optionally closing the loop). |
| Create | Duplicate Data | `std.list.duplicate` | Duplicates every item (or the whole list) N times. |
| Create | Repeat Data | `std.list.repeat` | Repeats a list pattern until a length is reached. |
| Filter | Clean List | `std.list.clean` | Removes null items (and optionally empty texts). |
| Filter | Dispatch | `std.list.dispatch` | Sends items to A or B according to a (repeating) boolean pattern. |
| Filter | Filter By Pattern | `std.list.filter` | Keeps items where the (repeating) boolean pattern is true. |
| Filter | Remove Items | `std.list.removeat` | Removes items at the given indices. |
| Info | Index Of | `std.list.indexof` | Indices where an item occurs in a list. |
| Info | List Length | `std.list.length` | Number of items in a list. |
| Modify | Align Lists | `std.list.align` | Makes two lists the same length (repeat last, trim, or pad with nulls). |
| Modify | Insert Items | `std.list.insert` | Inserts items at indices. |
| Modify | Interleave | `std.list.weave` | Interleaves the lists A, B, ... following an index pattern (default 0,1). |
| Modify | Partition List | `std.list.partition` | Splits a list into chunks; the sizes list repeats its last value. |
| Modify | Replace Items | `std.list.replace` | Replaces items at indices. |
| Modify | Reverse List | `std.list.reverse` | Reverses the item order. |
| Modify | Shift List | `std.list.shift` | Offsets items by a number of positions. |
| Modify | Sort List | `std.list.sort` | Sorts keys (numbers or text) and reorders an optional value list in sync. |
| Modify | Split List | `std.list.split` | Splits a list at an index into two lists. |
| Modify | Sub List | `std.list.sublist` | Items from Start with given Count. |

## Sets

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Create | Distinct | `std.set.distinct` | Unique items of a list plus a map from every original item to its unique index. |
| Create | Group By Key | `std.set.groupby` | Groups values by equal keys into branches. |
| Info | Is Subset | `std.set.subset` | Checks whether all items of A are in B. |
| Info | Set Contains | `std.set.contains` | Tests whether a set contains an item. |
| Operations | Set Difference | `std.set.difference` | Items in A that are not in B. |
| Operations | Set Exclusive | `std.set.symdifference` | Items in A or B but not in both. |
| Operations | Set Intersection | `std.set.intersection` | Distinct items contained in A and B. |
| Operations | Set Union | `std.set.union` | Distinct items contained in A or B. |

## Trees

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Access | Get Branch | `std.tree.branch` | Returns a branch by path ({0;1}) or by index. |
| Access | Tree Item | `std.tree.item` | Item at a path and index. |
| Combine | Inputs To Branches | `std.tree.inputbranches` | Puts every input (collapsed) into its own branch {i}. |
| Combine | Merge | `std.tree.merge` | Merges all inputs into one tree (equal paths are joined). |
| Filter | Clean Tree | `std.tree.clean` | Removes nulls and/or empty branches. |
| Filter | Prune Tree | `std.tree.prune` | Keeps branches whose item count is within [Min, Max] (Max < 0 = unlimited). |
| Filter | Split Tree | `std.tree.split` | Splits branches by path masks, e.g. {0;*} or {?;(0,2)}. |
| Info | Construct Path | `std.tree.path` | Creates a path from integers. |
| Info | Deconstruct Path | `std.tree.deconstructpath` | Indices of a path. |
| Info | Tree Info | `std.tree.info` | Paths, branch sizes and counts of a tree. |
| Structure | Collapse Tree | `std.tree.collapse` | Moves all items into one branch (one list). |
| Structure | Flip Matrix | `std.tree.flip` | Swaps rows and columns of a two-level tree ({i}(j) -> {j}(i)). |
| Structure | Separate Items | `std.tree.separate` | Puts every item in its own branch. |
| Structure | Match Tree | `std.tree.match` | Gives the data the branch structure of a guide tree (items are distributed in order). |
| Structure | Remap Paths | `std.tree.remap` | Rewrites paths with a pattern. Source like {A;B;C}, target like {A;C} or {B}(i) or {A;i} where i is the item index. |
| Structure | Renumber Tree | `std.tree.renumber` | Renames branches to {0},{1},... keeping their order. |
| Structure | Shift Paths | `std.tree.shiftpaths` | Removes indices from the front (positive) or back (negative) of all paths. |
| Structure | Simplify Tree | `std.tree.simplify` | Removes leading path indices shared by all branches. |
| Structure | Trim Tree | `std.tree.trim` | Removes the last N path indices, merging branches. |

## Text

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Build | Concatenate | `std.text.concat` | Joins the texts A, B, ... into one. |
| Build | Format Text | `std.text.format` | Composite format: 'Beam {0} L={1:0.0}' with values 0, 1, ... (invariant culture). |
| Build | Join Text | `std.text.join` | Joins a list of texts with a separator. |
| Convert | Number To Text | `std.text.fromnumber` | Formats a number, e.g. '0.00', 'F1', '000'. |
| Convert | Text To Number | `std.text.tonumber` | Parses a number (accepts '.' and ',' as decimal separator). |
| Info | Regex Match | `std.text.regex` | Matches a regular expression; returns success, match and groups. |
| Info | Text Info | `std.text.info` | Length and tests of a text. |
| Modify | Replace Text | `std.text.replace` | Replaces occurrences of a text (optionally as regular expression). |
| Modify | Split Text | `std.text.split` | Splits a text at any of the separator characters. |
| Modify | Substring | `std.text.substring` | Part of a text. |
| Modify | Text Case | `std.text.case` | Upper, lower, title case or trim. |

## Geometry

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Curve | Closest Point On Line | `std.geo.closestpoint` | Closest point on a line segment. |
| Curve | Deconstruct Line | `std.geo.deconstructline` | Start, end, direction, length and midpoint of a line. |
| Curve | Divide By Length | `std.geo.divideLength` | Points along a line at a fixed spacing (remainder at the end). |
| Curve | Divide Line | `std.geo.divideline` | Points dividing a line or polyline into N equal segments. |
| Curve | Evaluate Line | `std.geo.evaluateline` | Point at a normalized parameter (0..1) or at a distance from the start. |
| Curve | Explode Polyline | `std.geo.explodepolyline` | Vertices and segments of a polyline. |
| Curve | Line | `std.geo.line` | Line between two points. |
| Curve | Line SDL | `std.geo.linesdl` | Line from start, direction and length. |
| Curve | Polyline | `std.geo.polyline` | Polyline through points. |
| Intersect | Line Line Intersection | `std.geo.lineline` | Closest points between two (infinite) lines. |
| Plane | Construct Plane | `std.geo.plane` | Plane from origin, X and Y axis. |
| Plane | Deconstruct Plane | `std.geo.deconstructplane` | Origin and axes of a plane. |
| Plane | Point In Plane | `std.geo.planepoint` | Converts local plane coordinates (u, v, w) to a world point and back. |
| Plane | World Plane | `std.geo.worldplane` | World XY, XZ or YZ plane at an origin. |
| Point | Bounding Box | `std.geo.bounds` | Axis aligned bounds and center of points. |
| Point | Construct Point | `std.geo.point` | Point from X, Y, Z coordinates. |
| Point | Cull Duplicate Points | `std.geo.cullduplicates` | Removes points closer than a tolerance. |
| Point | Deconstruct Point | `std.geo.deconstructpoint` | X, Y, Z of a point. |
| Point | Distance | `std.geo.distance` | Distance between two points. |
| Point | Point Grid | `std.geo.grid` | Rectangular grid of points in a plane, one branch per column. |
| Point | Sort Points Along | `std.geo.sortalong` | Sorts points by their projection on a direction. |
| Transform | Move | `std.geo.move` | Moves points, lines, polylines or planes by a vector. |
| Transform | Rotate | `std.geo.rotate` | Rotates geometry around an axis through a center point (angle in degrees). |
| Vector | Construct Vector | `std.geo.vector` | Vector from X, Y, Z. |
| Vector | Scale Vector | `std.geo.amplitude` | Sets the length of a vector. |
| Vector | Vector 2Pt | `std.geo.vector2pt` | Vector from A to B. |
| Vector | Vector Operations | `std.geo.vectorops` | Unit vector, length, dot and cross product, angle. |

## Tekla Model

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Assemblies | Add To Assembly | `tekla.model.addtoassembly` | Adds parts as secondaries to the assembly of a main part (Run = true). |
| Assemblies | Assembly Info | `tekla.model.assembly` | Assembly, main part and secondaries of a part or assembly. |
| Connections | Bolt Group | `tekla.model.bolts` | Bolt array between parts along a line (first point -> second point). |
| Connections | Component | `tekla.model.component` | Inserts a custom/system component with input objects and/or points. |
| Connections | Connection | `tekla.model.connection` | Inserts a connection (system or custom) between a primary and secondary parts. |
| Connections | Weld | `tekla.model.weld` | Weld between a main and a secondary object. |
| Cuts | Cut Plane | `tekla.model.cutplane` | Cuts a part with a plane (removes the side the plane normal points to). |
| Cuts | Fitting | `tekla.model.fitting` | Fits a part end to a plane. |
| Cuts | Part Cut | `tekla.model.partcut` | Cuts a part with the shape of another part (the cutter becomes a cut body). |
| Model | Delete Objects | `tekla.model.delete` | Deletes model objects when Run is true. |
| Model | Model Info | `tekla.model.info` | Connection state and information about the open model. |
| Model | Work Plane | `tekla.model.workplane` | The current work plane of the model view as plane. |
| Parts | Beam | `tekla.model.beam` | Creates/updates a beam between two points. |
| Parts | Column | `tekla.model.column` | Creates/updates a column from a base point and height. |
| Parts | Contour Plate | `tekla.model.contourplate` | Creates/updates a plate from a closed outline. |
| Parts | Poly Beam | `tekla.model.polybeam` | Creates/updates a polybeam through points. |
| Properties | Deconstruct Part | `tekla.model.deconstructpart` | Main properties and geometry of a part. |
| Properties | Get User Attribute | `tekla.model.getuda` | Reads a user-defined attribute (UDA). |
| Properties | Modify Part | `tekla.model.modifypart` | Changes properties of existing parts (only connected/set inputs are applied). |
| Properties | Report Property | `tekla.model.reportproperty` | Reads a report property (template attribute) such as LENGTH, WEIGHT, ASSEMBLY_POS. |
| Properties | Set User Attribute | `tekla.model.setuda` | Writes a user-defined attribute (UDA). |
| Reference | Deconstruct Grid | `tekla.model.gridinfo` | Coordinates, labels and intersection points of a grid. |
| Reference | Grid | `tekla.model.grid` | Creates/updates a grid. Coordinates in Tekla syntax: '0 4*6000'. |
| Select | Objects By GUID | `tekla.model.byguid` | Finds model objects by GUID. |
| Select | Objects By Type | `tekla.model.objectsbytype` | All model objects of a type, optionally restricted by a selection filter name. |
| Select | Pick Objects | `tekla.model.pick` | Lets the user pick objects or points in Tekla when Pick is set to True (use a Button). |
| Select | Select In Tekla | `tekla.model.highlight` | Selects (highlights) objects in the Tekla model view. |
| Select | Selected Objects | `tekla.model.selected` | Objects currently selected in Tekla. Connect a Button to Refresh to re-read. |

## Tekla Drawing

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Annotation | Dimension Line | `tekla.drawing.dimension` | Creates a straight dimension set through points (model coordinates) in a view. |
| Annotation | Mark | `tekla.drawing.mark` | Adds marks to drawing objects (parts, bolts) using a mark property file. |
| Annotation | Text | `tekla.drawing.text` | Places a text in a view (position in view coordinates). |
| Drawings | Active Drawing | `tekla.drawing.active` | The drawing currently open in the drawing editor. |
| Drawings | Close Drawing | `tekla.drawing.close` | Closes the active drawing (optionally saving). |
| Drawings | Create Drawing | `tekla.drawing.create` | Creates a GA, single-part or assembly drawing using a saved drawing property file. |
| Drawings | Deconstruct Drawing | `tekla.drawing.deconstruct` | Name, titles, mark, type and sheet of a drawing. |
| Drawings | Drawings | `tekla.drawing.list` | All drawings of the model, filtered by type. |
| Drawings | Open Drawing | `tekla.drawing.open` | Opens a drawing in the drawing editor (Run = true). |
| Views | Create View | `tekla.drawing.createview` | Creates a view on a drawing sheet from a model plane and a restriction box (local coordinates of the plane). |
| Views | Deconstruct View | `tekla.drawing.deconstructview` | Origin, scale, size and coordinate systems of a view. |
| Views | Modify View | `tekla.drawing.modifyview` | Changes scale and/or sheet position of a view. |
| Views | Objects In View | `tekla.drawing.objectsinview` | Drawing objects (parts, bolts, welds) shown in a view and their model objects. |
