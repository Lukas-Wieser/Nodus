# Nodus

Visuelle Programmierung für Tekla Structures: Node-Graph-Editor, Daten-Engine mit Listen und Datenbäumen
sowie Standard-Nodes für Modell (Teile, Schrauben, Schweißnähte, Komponenten, Attribute, Raster) und
Zeichnungen (GA/Einzelteil/Zusammenbau, Ansichten, Bemaßungen, Marken, Texte).

> Arbeitsname „Nodus". Umbenennen = Suchen/Ersetzen von `Nodus` (Namespaces, Projektnamen, Dateiendung `.nodus`).

## Struktur

```
Nodus.sln
├─ src/Nodus.Core            netstandard2.0  Graph, Solver, DataTree/DataPath, Konvertierung, Geometrie, JSON-Format, Input-Nodes
├─ src/Nodus.Nodes.Standard  netstandard2.0  Math, Logic, Lists, Sets, Trees, Text, Geometry (ohne Tekla-Abhängigkeit)
├─ src/Nodus.Tekla           net48           Tekla-Nodes (Model + Drawing), Objekt-Tracking, Typkonvertierung
├─ src/Nodus.Editor          net48 WinExe    WPF-Editor (Code-only, kein XAML), lädt Tekla-DLLs zur Laufzeit
├─ tests/Nodus.Core.Tests    net8.0          xUnit-Tests für Kern + Standard-Nodes (laufen ohne Tekla)
├─ examples/portal-frame.nodus               Beispiel: Stützenreihe + Riegel
└─ docs/NODES.md                             Node-Katalog (177 Nodes)
```

Der Kern kennt Tekla nicht. Tekla ist nur eine Node-Bibliothek, die beim Start per Reflection geladen wird
(`NodeRegistry.LoadFrom`). Weitere Bibliotheken: DLL mit `[Node]`-Klassen in den Ordner `plugins/` legen.

## Build

Voraussetzungen: .NET SDK 8 (baut auch die net48-Projekte), Windows zum Ausführen des Editors, Tekla Structures für die Tekla-Nodes.

```powershell
dotnet build Nodus.sln -c Release
dotnet test  tests/Nodus.Core.Tests
src\Nodus.Editor\bin\Release\net48\Nodus.exe examples\portal-frame.nodus
```

**Tekla-Version:** In `Directory.Build.props` ist `TeklaVersion` (Standard `2026.0.3`) gesetzt. An die installierte
Version anpassen oder beim Build überschreiben: `dotnet build -p:TeklaVersion=2024.0.4`.

**Tekla-DLLs werden nicht ausgeliefert.** Die NuGet-Pakete `Tekla.Structures.*` werden nur zum Kompilieren
referenziert (`ExcludeAssets="runtime"`). Zur Laufzeit lädt `TeklaAssemblyResolver` sie aus der lokalen Installation:
1. Umgebungsvariable `NODUS_TEKLA_BIN`
2. `nodus.settings.json` → `TeklaBinPath`
3. `C:\Program Files\Tekla Structures\<Version>\bin` (passende Hauptversion bevorzugt)

Ohne Tekla startet der Editor trotzdem; alle Nicht-Tekla-Nodes funktionieren, Tekla-Nodes melden „not connected".

## Datenmodell

- **DataTree**: geordnete Zweige (`DataPath` wie `{0;2}`), jeder Zweig ist eine Liste von Items (null erlaubt).
- **Zugriff je Input**: `Item` (Node wird pro Item aufgerufen), `List` (pro Zweig), `Tree` (einmal mit allem).
- **Matching** (pro Node, Kontextmenü „Matching"): *Longest* (letztes Item wiederholen, Standard), *Shortest*, *Cross* (alle Kombinationen).
  Zweige werden in gleicher Weise gematcht; der Ausgabepfad kommt vom Input mit den meisten Zweigen.
  List-Outputs werden bei mehreren Item-Iterationen automatisch zu `{pfad;i}` aufgefächert.
- **Input-Modifier** (Rechtsklick auf Port): Collapse (alles in eine Liste), Separate (jedes Element in eigenen Zweig), Simplify, Reverse.
- **Gespeicherte Werte**: unverbundene Inputs haben persistente Werte (Rechtsklick → „Set value(s)…").
- **Typkonvertierung** zentral über `ValueConverter` (Text→Zahl, Punkt↔Vektor, Tekla-Punkt↔Point3, GUID→ModelObject, Enum aus Text, …).

## Tekla-Verhalten („Live"-Objekte)

Erzeugende Model-Nodes (Beam, Column, Plate, Bolts, Weld, Component, Connection, Cuts, Grid) merken sich
die GUIDs ihrer Objekte pro Iteration (in der `.nodus`-Datei gespeichert):
- erneutes Lösen → bestehende Objekte werden **geändert**, nicht neu eingefügt;
- weniger Ergebnisse → überzählige Objekte werden gelöscht;
- `Run = false` → Objekte bleiben unverändert;
- Node löschen → erzeugte Objekte werden gelöscht (abschaltbar im Kontextmenü), Datei schließen/neu laden löscht nichts;
- Kontextmenü: „Delete created Tekla objects", „Release Tekla objects" (Objekte bleiben, Verknüpfung wird gelöst);
- kopierte/eingefügte Nodes übernehmen die Verknüpfung nicht.

Koordinaten sind global (die Nodes schalten während des Lösens auf die globale Arbeitsebene und stellen sie danach wieder her).
Zeichnungs-Nodes erzeugen nur bei `Run = true` (z. B. mit einem *Button*) und ersetzen beim nächsten Lauf ihre eigenen Objekte.

## Editor

| Aktion | Bedienung |
|---|---|
| Node hinzufügen | Doppelklick/Rechtsklick auf leere Fläche, Ctrl+Space, oder aus der Bibliothek ziehen |
| Verbinden | Port auf Port ziehen (Shift = zusätzlich, Ctrl = trennen) |
| Draht löschen | Draht anklicken, Entf |
| Pan / Zoom | Mittel-/Rechtsziehen oder Leertaste+Ziehen / Mausrad |
| Bearbeiten | Ctrl+C/V/D, Entf, Ctrl+Z/Y, Ctrl+A, F5 = alles neu rechnen |
| Port-Optionen | Rechtsklick: Modifier, gespeicherte Werte, trennen; Tooltip zeigt Daten |
| Node-Optionen | Rechtsklick: Umbenennen, Matching, Aktiv, Inputs +/- , Tekla-Optionen |

Farben: Port weiß = Item, blau = Liste, orange = Baum; Draht gestrichelt = mehrere Zweige. Kopf orange/rot = Warnung/Fehler (Tooltip am Kopf).

## Eigene Nodes

```csharp
[Node("my.offsetpoints", "Offset Points", "My Tools", "Geometry", Description = "...")]
public sealed class OffsetPointsNode : Node
{
    protected override void DefinePorts()
    {
        AddInput<Point3>("Points", "P", "Points", Access.List);
        AddInput<double>("Distance", "D", "Offset", Access.Item, 100.0);
        AddOutput<Point3>("Result", "R", "Moved points", Access.List);
    }

    protected override void Solve(SolveAccess da)
    {
        var d = da.Get<double>(1);
        da.SetList(0, da.GetList<Point3>(0).Select(p => new Point3(p.X, p.Y, p.Z + d)));
    }
}
```

`Get<T>` überspringt die Iteration mit Warnung, wenn ein Pflicht-Input fehlt. Für Tekla-Objekte mit Tracking von
`TeklaBakeNode<T>` ableiten und nur `DefineInputs()` + `Build()` implementieren.

## Rechtliches / Abgrenzung

- Eigene Implementierung; kein Code, keine Namen, Icons oder UI-Elemente aus Grasshopper/McNeel oder Trimble-Produkten.
  Funktionsumfang orientiert sich an üblichen Visual-Programming- und Tekla-API-Workflows.
- Tekla Open API: nur Referenz über NuGet zum Kompilieren, keine Weitergabe der DLLs. Nutzung zur Laufzeit erfordert
  eine lizenzierte Tekla-Structures-Installation.
- Verwendete Bibliotheken: System.Text.Json (MIT), Microsoft.NETFramework.ReferenceAssemblies (MIT, nur Build),
  xUnit (Apache-2.0, nur Tests). Keine Lizenz für Nodus selbst festgelegt.

## Stand / offene Punkte

- Kern, Standard-Nodes, Serialisierung: getestet (28 Tests).
- Tekla- und Editor-Code kompiliert gegen Tekla Open API 2026, ist aber **noch nicht gegen ein laufendes Tekla getestet**.
- Noch nicht enthalten: Bewehrung (Rebar), Polygon-Schnitte, 3D-Vorschau im Editor, Zeichnungs-Linien/Symbole,
  Undo für Slider-Bewegungen, Gruppen/Cluster.
