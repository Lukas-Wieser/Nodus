# Node-Katalog

Automatisch aus den `[Node]`-Attributen erzeugt. Die Id wird in `.prmtrs`-Dateien gespeichert; umbenannte Ids werden beim Laden über eine Kompatibilitätsliste (`GraphSerializer.LegacyIds`) umgesetzt.
Gesamt: **219 Nodes** (plus eigene Komponenten im Tab „Custom“)


## Params

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Remote | Remote Sender | `core.remote.sender` | Stores data under a name. Every Remote Receiver with the same name gets it – without a wire. |
| Remote | Remote Receiver | `core.remote.receiver` | Gets the data of the Remote Sender(s) with the same name. |
| Component | Component Input | `core.component.input` | Input of a custom component. Its label is the input name; Default is used when nothing is connected (then the input is optional). |
| Component | Component Output | `core.component.output` | Output of a custom component. Its label is the output name. |
| Geometry | Point | `core.param.point` | 3D points. |
| Geometry | Vector | `core.param.vector` | 3D vectors. |
| Input | Button | `core.input.button` | Outputs True for one solution when pressed. |
| Input | Slider | `core.input.slider` | Numeric slider. |
| Input | Text Box | `core.input.textbox` | Text input / data viewer. When connected it shows incoming data, otherwise every line is an item. |
| Input | Toggle | `core.input.toggle` | Boolean switch. |
| Input | Value Picker | `core.input.valuepicker` | Pick one value from a list of named options (Name=Value per line). |
| Primitive | Boolean | `core.param.boolean` | True/False values. |
| Primitive | Data | `core.param.data` | Generic data container / relay. |
| Primitive | Domain | `core.param.interval` | Numeric intervals (min to max). |
| Primitive | Integer | `core.param.integer` | Integer numbers. |
| Primitive | Number | `core.param.number` | Floating point numbers. |
| Primitive | Text | `core.param.text` | Text values. |
| Util | Placeholder | `core.import.placeholder` | Stands for an imported function that Parametrus does not have. Keeps ports and wires; outputs are empty until it is replaced. |

## Math

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Domain | Domain Bounds | `std.math.domainbounds` | Start, end and length of a domain. |
| Domain | Domain From Bounds | `std.math.domain` | Domain from start and end. |
| Operators | Add | `std.math.add` | A + B (numbers, points, vectors, text). |
| Operators | Divide | `std.math.divide` | A / B. |
| Operators | Integer Divide | `std.math.integerdivide` | Floor(A / B). |
| Operators | Modulo | `std.math.modulo` | Remainder of A / B (always positive for positive B). |
| Operators | Multiply | `std.math.multiply` | A * B. |
| Operators | Negate | `std.math.negate` | -x |
| Operators | Power | `std.math.power` | A raised to B. |
| Operators | Subtract | `std.math.subtract` | A - B. |
| Script | Formula | `std.math.formula` | Evaluates a formula with variables x, y, z, a, b, c, ... e.g. 'x*2 + sin(y)'. |
| Sequence | Arithmetic Sequence | `std.math.sequence` | Arithmetic series: start, start+step, ... |
| Sequence | Divide Domain | `std.math.dividedomain` | Divides a domain into N equal steps (N+1 values). |
| Sequence | Random Numbers | `std.math.random` | Reproducible random numbers within a domain. |
| Sequence | Running Total | `std.math.cumulative` | Cumulative sum of a list (starting with 0 optional). |
| Trig | Cosine | `std.math.cos` | cos(x), x in radians. |
| Trig | Sine | `std.math.sin` | sin(x), x in radians. |
| Trig | Tangent | `std.math.tan` | tan(x), x in radians. |
| Trig | To Degrees | `std.math.todegrees` | Radians to degrees. |
| Trig | To Radians | `std.math.toradians` | Degrees to radians. |
| Util | Absolute | `std.math.abs` | |x| |
| Util | Clamp | `std.math.clamp` | Limits a value to a domain. |
| Util | Constant | `std.math.constant` | Mathematical constants. |
| Util | Map Value | `std.math.mapvalue` | Maps a value from a source domain to a target domain. |
| Util | Maximum | `std.math.maximum` | Larger of A and B. |
| Util | Minimum | `std.math.minimum` | Smaller of A and B. |
| Util | Round | `std.math.round` | Rounds a number to a number of decimals or to a multiple of a step. |
| Util | Square Root | `std.math.sqrt` | Square root of x. |
| Util | Statistics | `std.math.statistics` | Sum, average, min, max, median, count of a list. |
| Util | Total | `std.math.total` | Adds all values of a list (numbers, vectors or points; text is joined) and gives the running totals. |
| Util | Differences | `std.math.differences` | Differences between consecutive values (b - a), one less than the input; optional leading zero keeps the count. |
| Util | Round Decimals | `std.math.rounddecimals` | Rounds to a number of decimal places (negative = tens, hundreds …). Mode 0 = nearest, 1 = down, 2 = up. |

## Logic & Sets

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Boolean | And | `std.logic.and` | A AND B |
| Boolean | Not | `std.logic.not` | NOT A |
| Boolean | Or | `std.logic.or` | A OR B |
| Boolean | Xor | `std.logic.xor` | A XOR B |
| Comparison | Compare | `std.logic.compare` | Compares A and B (numbers with tolerance, otherwise text). |
| Flow | If Else | `std.logic.ifelse` | Returns A if the condition is true, otherwise B. |
| Flow | Is Valid | `std.logic.isvalid` | Checks whether a value exists (not null, not empty text). |
| Flow | Pick By Pattern | `std.flow.pickpattern` | For every pattern entry: takes the item at the same index from the stream whose number is given by Pattern (a shorter stream repeats its last item); the pattern length gives the output count. |
| Flow | Null Check | `std.logic.nullcheck` | Tells whether an item is null (missing) or invalid, with a short description. An empty input counts as one null item. |
| Flow | Pick Stream | `std.flow.pickstream` | Passes on one of several input trees: the one whose number is given by Gate (0 = first stream). |
| Flow | Route Stream | `std.flow.routestream` | Sends the input tree to one of several outputs (Gate = output number); the other outputs stay empty. Number of outputs: right click. |
| Sets | Distinct | `std.set.distinct` | Unique items of a list plus a map from every original item to its unique index. |
| Sets | Group By Key | `std.set.groupby` | Groups values by equal keys into branches. |
| Set Info | Contains | `std.set.contains` | Tests whether a set contains an item. |
| Set Info | Is Subset | `std.set.subset` | Checks whether all items of A are in B. |
| Set Operations | Difference | `std.set.difference` | Items in A that are not in B. |
| Set Operations | Intersection | `std.set.intersection` | Distinct items contained in A and B. |
| Set Operations | Symmetric Difference | `std.set.symdifference` | Items in A or B but not in both. |
| Set Operations | Union | `std.set.union` | Distinct items contained in A or B. |

## Lists

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Access | First And Last | `std.list.firstlast` | First and last item of a list. |
| Access | Get Item | `std.list.getitem` | Item at an index. Negative indices count from the end. |
| Create | Combinations | `std.list.combinations` | All combinations of A and B (cartesian product). |
| Create | Consecutive Pairs | `std.list.pairs` | Pairs each item with the next one (optionally closing the loop). |
| Create | Repeat Each | `std.list.repeateach` | Duplicates every item (or the whole list) N times. |
| Create | Repeat To Length | `std.list.repeatto` | Repeats a list pattern until a length is reached. |
| Filter | Filter By Pattern | `std.list.filter` | Keeps items where the (repeating) boolean pattern is true. |
| Filter | Remove At | `std.list.removeat` | Removes items at the given indices. |
| Filter | Remove Nulls | `std.list.removenulls` | Removes null items (and optionally empty texts). |
| Filter | Split By Mask | `std.list.splitmask` | Sends items to A or B according to a (repeating) boolean pattern. |
| Structure | Group By Max Sum | `std.list.groupbysum` | Puts consecutive values into groups whose sum does not exceed a maximum; each group becomes a branch. |
| Filter | Remove Consecutive Duplicates | `std.list.removeconsecutive` | Removes items that equal the item before them (optionally also last = first). |
| Filter | Sift By Pattern | `std.list.sift` | Sends every item to the output given by a repeating index pattern. The other outputs get null at that position, so the lists stay aligned. |
| Info | Count Items | `std.list.count` | Number of items in a list. |
| Info | Index Of | `std.list.indexof` | Indices where an item occurs in a list. |
| Modify | Align Lists | `std.list.align` | Makes two lists the same length (repeat last, trim, or pad with nulls). |
| Modify | Chunk List | `std.list.chunk` | Splits a list into chunks; the sizes list repeats its last value. A size of 0 gives an empty chunk. |
| Modify | Insert At | `std.list.insertat` | Inserts items at indices. |
| Modify | Interleave | `std.list.interleave` | Interleaves the lists A, B, ... following an index pattern (default 0,1). |
| Modify | Replace At | `std.list.replaceat` | Replaces items at indices. |
| Modify | Reverse Order | `std.list.reverseorder` | Reverses the item order. |
| Modify | Rotate List | `std.list.rotate` | Offsets items by a number of positions. |
| Modify | Slice | `std.list.slice` | Items from Start with given Count. |
| Modify | Sort Items | `std.list.sortitems` | Sorts keys (numbers or text) and reorders an optional value list in sync. |
| Modify | Split At Index | `std.list.splitat` | Splits a list at an index into two lists. |
| Modify | Replace Nulls | `std.list.replacenulls` | Replaces null items with values from Replacements (the last replacement repeats). |
| Modify | Replace Values | `std.list.replacevalues` | Replaces every item that equals an entry of Find by the entry of Replace at the same position (the last one repeats). Without replacements the found items are removed. Empty text in Find also finds nulls. |

## Trees

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Access | Get Branch | `std.tree.getbranch` | Returns a branch by path ({0;1}) or by index. |
| Access | Get Item At Path | `std.tree.itemat` | Item at a path and index. |
| Combine | Combine Trees | `std.tree.combine` | Merges all inputs into one tree (equal paths are joined). |
| Combine | Inputs To Branches | `std.tree.inputbranches` | Puts every input (collapsed) into its own branch {i}. |
| Combine | Branches By Input | `std.tree.branchesbyinput` | Combines inputs; the input number is put in front of every path: input k, branch {p} → {k;p}. |
| Filter | Filter By Path | `std.tree.filterpaths` | Splits branches by path masks, e.g. {0;*} or {?;(0,2)}. |
| Filter | Filter By Size | `std.tree.filtersize` | Keeps branches whose item count is within [Min, Max] (Max < 0 = unlimited). |
| Filter | Remove Empty | `std.tree.removeempty` | Removes nulls and/or empty branches. |
| Info | Make Path | `std.tree.makepath` | Creates a path from integers. |
| Info | Path Indices | `std.tree.pathindices` | Indices of a path. |
| Info | Tree Structure | `std.tree.structure` | Paths, branch sizes and counts of a tree. |
| Structure | Collapse Tree | `std.tree.collapse` | Moves all items into one branch. |
| Structure | Drop Last Levels | `std.tree.droplast` | Removes the last N path indices, merging branches. |
| Structure | Drop Path Levels | `std.tree.droplevels` | Removes indices from the front (positive) or back (negative) of all paths. |
| Structure | Map Paths | `std.tree.mappaths` | Rewrites paths with a pattern. Source like {A;B;C}, target like {A;C} or {B}(i) or {A;i} where i is the item index. |
| Structure | Renumber Branches | `std.tree.renumber` | Renames branches to {0},{1},... keeping their order. |
| Structure | Reshape Like | `std.tree.reshape` | Gives the data the branch structure of a guide tree (items are distributed in order). |
| Structure | Separate Items | `std.tree.separate` | Puts every item in its own branch. |
| Structure | Strip Shared Indices | `std.tree.stripprefix` | Removes path indices shared by all branches (only the leading ones if 'Leading Only'). |
| Structure | Transpose Tree | `std.tree.transpose` | Swaps rows and columns of a two-level tree ({i}(j) -> {j}(i)). |
| Structure | Branches To Outputs | `std.tree.branchoutputs` | Puts the first branches of a tree on separate outputs (Branch 0, Branch 1, …). Number of outputs: right click. |
| Structure | Swap Last Level | `std.tree.swaplast` | Swaps the last path index with the item index: {…;B}(i) becomes {…;i}(B), {B}(i) becomes {i}(B). Paths that only differ in their first index ({A;0}) count as {A}. |
| Structure | Replace Paths | `std.tree.replacepaths` | Gives branches that match a mask (Search) a new path (Replace at the same position). |

## Text

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Build | Combine Text | `std.text.combine` | Joins the texts A, B, ... into one. |
| Build | Format Text | `std.text.format` | Composite format: 'Beam {0} L={1:0.0}' with values 0, 1, ... (invariant culture). |
| Build | Join Text | `std.text.join` | Joins a list of texts with a separator. |
| Convert | Number To Text | `std.text.fromnumber` | Formats a number, e.g. '0.00', 'F1', '000'. |
| Convert | Text To Number | `std.text.tonumber` | Parses a number (accepts '.' and ',' as decimal separator). |
| Info | Regex Match | `std.text.regex` | Matches a regular expression; returns success, match and groups. |
| Info | Text Info | `std.text.info` | Length and tests of a text. |
| Info | Text Matches | `std.text.matches` | Tests text against a pattern: * = any text, ? = one character, # = one digit – or a regular expression. |
| Modify | Change Case | `std.text.case` | Upper, lower, title case or trim. |
| Modify | Replace Text | `std.text.replace` | Replaces occurrences of a text (optionally as regular expression). |
| Modify | Split Text | `std.text.split` | Splits a text at any of the separator characters. |
| Modify | Substring | `std.text.substring` | Part of a text. |

## Geometry

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Structures | Stair Tower Layout | `std.struct.stairtower` | Axis lines and points of a free-standing switchback stair tower: columns, landing beams, stringers, treads, bracing and railing. Geometry only – no structural design or code check. |
| Curve | Closest Point On Line | `std.geo.closestpoint` | Closest point on a line segment. |
| Curve | Divide By Length | `std.geo.divideLength` | Points along a line at a fixed spacing (remainder at the end). |
| Curve | Divide Into Segments | `std.geo.dividecount` | Points dividing a line or polyline into N equal segments. |
| Curve | Line | `std.geo.line` | Line between two points. |
| Curve | Line By Direction | `std.geo.linedir` | Line from start, direction and length. |
| Curve | Line Properties | `std.geo.lineprops` | Start, end, direction, length and midpoint of a line. |
| Curve | Point On Line | `std.geo.pointonline` | Point at a normalized parameter (0..1) or at a distance from the start. |
| Curve | Polyline | `std.geo.polyline` | Polyline through points. |
| Curve | Polyline Parts | `std.geo.polylineparts` | Vertices and segments of a polyline. |
| Curve | Divide By Length | `std.geo.divideLength` | Points along a line at a fixed spacing (remainder at the end). |
| Intersect | Line Line Intersection | `std.geo.lineline` | Closest points between two (infinite) lines. |
| Plane | Plane From Axes | `std.geo.planeaxes` | Plane from origin, X and Y axis. |
| Plane | Plane Properties | `std.geo.planeprops` | Origin and axes of a plane. |
| Plane | Point In Plane | `std.geo.planepoint` | Converts local plane coordinates (u, v, w) to a world point and back. |
| Plane | World Plane | `std.geo.worldplane` | World XY, XZ or YZ plane at an origin. |
| Point | Bounding Box | `std.geo.bounds` | Axis aligned bounds and center of points. |
| Point | Distance | `std.geo.distance` | Distance between two points. |
| Point | Point Coordinates | `std.geo.pointcoords` | X, Y, Z of a point. |
| Point | Point Grid | `std.geo.grid` | Rectangular grid of points in a plane, one branch per column. |
| Point | Point XYZ | `std.geo.pointxyz` | Point from X, Y, Z coordinates. |
| Point | Remove Duplicate Points | `std.geo.uniquepoints` | Removes points closer than a tolerance. |
| Point | Sort Points Along | `std.geo.sortalong` | Sorts points by their projection on a direction. |
| Transform | Move | `std.geo.move` | Moves points, lines, polylines or planes by a vector. |
| Transform | Rotate | `std.geo.rotate` | Rotates geometry around an axis through a center point (angle in degrees). |
| Vector | Scale Vector | `std.geo.scalevector` | Sets the length of a vector. |
| Vector | Vector Between Points | `std.geo.vectorbetween` | Vector from A to B. |
| Vector | Vector Operations | `std.geo.vectorops` | Unit vector, length, dot and cross product, angle. |
| Vector | Vector XYZ | `std.geo.vectorxyz` | Vector from X, Y, Z. |
| Curve | Divide By Distances | `std.geo.dividedistances` | Points along a line or polyline at the start, after each distance of the sequence (cumulative) and at the end. |
| Curve | Remove Duplicate Curves | `std.geo.uniquecurves` | Removes lines/polylines with the same points (also reversed) within a tolerance; Map gives each input the index of its kept curve. |
| Curve | Split Curve At Parameters | `std.geo.splitatparams` | Splits a line or polyline at normalized parameters (0..1 by length) into segments. |
| Intersect | Curve Intersections | `std.geo.curveintersect` | Intersection points of two lines or polylines (within the segments). |
| Line | Extend Line | `std.geo.extendline` | Makes a line longer (or shorter with negative values) at its start and end. |
| Line | Flip Line | `std.geo.flipline` | Reverses a line; with a guide it is only reversed when it points against the guide. |

## Tekla Model

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Assemblies | Add To Assembly | `tekla.model.addtoassembly` | Adds parts as secondaries to the assembly of a main part (Run = true). |
| Assemblies | Assembly Info | `tekla.model.assembly` | Assembly, main part and secondaries of a part or assembly. |
| Connections | Bolt Group | `tekla.model.bolts` | Bolt array between parts along a line (first point -> second point). |
| Connections | Bolt Group at Face | `tekla.model.facebolts` | Bolt group at a planar face, same ports as FreeCAD `freecad.aet.bolts` (clamped parts found along the bolt axes). |
| Connections | Component | `tekla.model.component` | Inserts a custom/system component with input objects and/or points. |
| Connections | Connection | `tekla.model.connection` | Inserts a connection (system or custom) between a primary and secondary parts. |
| Connections | Weld | `tekla.model.weld` | Weld between a main and a secondary object. |
| Cuts | Cut Plane | `tekla.model.cutplane` | Cuts a part with a plane (removes the side the plane normal points to). |
| Cuts | Fitting | `tekla.model.fitting` | Fits a part end to a plane. |
| Cuts | Part Cut | `tekla.model.partcut` | Cuts a part with the shape of another part (the cutter becomes a cut body). |
| Model | Delete Objects | `tekla.model.delete` | Deletes model objects when Run is true. |
| Model | Model Info | `tekla.model.info` | Connection state and information about the open model. |
| Model | Work Plane | `tekla.model.workplane` | The current work plane of the model view as plane. |
| Position | Position Plane | `tekla.preset.plane` | Drop-down: Left, Middle, Right → 'Position Plane'. |
| Position | Rotation | `tekla.preset.rotation` | Drop-down: Front, Top, Back, Below → 'Rotation'. |
| Position | Position Depth | `tekla.preset.depth` | Drop-down: Middle, Front, Behind → 'Position Depth'. |
| Position | Part Position | `tekla.preset.position` | Plane, rotation, depth and their offsets in one node. |
| Position | Class | `tekla.preset.class` | Drop-down: class numbers with their default colours → 'Class'. |
| Position | Weld Type | `tekla.preset.weldtype` | Drop-down: all Tekla weld types → 'Type' of Weld. |
| Position | Bolt Type | `tekla.preset.bolttype` | Drop-down: Site / Workshop → 'Type' of Bolt Group. |
| Position | Part Attributes | `tekla.part.attributes` | Bundles name, profile, material, finish, class, phase and user attributes into one value for 'Beam From Line'. |
| Position | Position Settings | `tekla.part.positionsettings` | Bundles position plane, rotation, depth and offsets into one value for 'Beam From Line'. |
| Parts | Beam | `tekla.model.beam` | Creates/updates a beam between two points. |
| Parts | Column | `tekla.model.column` | Creates/updates a column from a base point and height. |
| Parts | Contour Plate | `tekla.model.contourplate` | Creates/updates a plate from a closed outline. |
| Parts | Poly Beam | `tekla.model.polybeam` | Creates/updates a polybeam through points. |
| Parts | Beam From Line | `tekla.model.beamfromline` | Creates/updates a beam along a line, with bundled 'Part Attributes' and 'Position Settings'. Profile overrides the profile of the attributes. |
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
| Select | Pick Point | `tekla.model.pickpoint` | Lets the user pick one point in Tekla when Pick is True (use a Button). The point is kept and saved with the file. |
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

## Script

| Gruppe | Node | Id | Beschreibung |
|---|---|---|---|
| Code | C# Script | `script.csharp` | Runs your own C# code. Inputs and outputs are defined in the code editor (double-click the node). |
| Code | Python Script | `script.python` | Runs your own Python code (IronPython 3.4, built in – no Python installation needed). Inputs and outputs are defined in the code editor (double-click the node). |
