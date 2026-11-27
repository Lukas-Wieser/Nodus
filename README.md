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
├─ src/Nodus.Editor          net48 Library   alter WPF-Editor (wird von keinem Launcher mehr genutzt)
├─ src/Nodus                 net48 + net8.0  Die App „Nodus“: Avalonia-Editor + alle Hosts (Tekla nur net48/Windows)
├─ src/Nodus.Bridge          netstandard2.0  gemeinsame Basis für Python-Bridge-Hosts: TCP/JSON-Client, Objekt-Tracking, alle Node-Logik
├─ src/Nodus.FreeCAD         netstandard2.0  FreeCAD-Nodes (nur IDs/Namen, Logik aus Nodus.Bridge)
├─ src/Nodus.Editor.Avalonia net48 + net8.0  Plattformübergreifender Editor (Avalonia, Linux/Windows/macOS)
├─ src/Nodus.Blender         netstandard2.0  Blender-Nodes (nur IDs/Namen, Logik aus Nodus.Bridge)
├─ freecad/NodusBridge       Python          FreeCAD-Addon: Socket-Server in FreeCAD (127.0.0.1:47800)
├─ blender/nodus_bridge       Python          Blender-Addon: Socket-Server in Blender (127.0.0.1:47801)
├─ tests/Nodus.FreeCAD.Tests net8.0          Integrationstests gegen echtes FreeCAD (freecadcmd)
├─ tests/Nodus.Blender.Tests net8.0          Integrationstests gegen echtes Blender (blender -b)
├─ tests/Nodus.Editor.Avalonia.Tests net8.0 UI-Tests des Avalonia-Editors ohne Bildschirm (Avalonia.Headless)
├─ tests/Nodus.Core.Tests    net8.0          xUnit-Tests für Kern + Standard-Nodes (laufen ohne Tekla)
├─ examples/portal-frame.nodus               Beispiel: Stützenreihe + Riegel
├─ examples/beam-pick-point.nodus            Vorlage: Träger ab gepicktem Punkt, Richtung + Länge per Slider
├─ examples/stair-tower-exc2.nodus           Vorlage: freistehender Industrie-Treppenturm, EXC2 als UDA
├─ tools/ghimport/gh2nodus.py                 Entwickler-Werkzeug: .gh-Definitionen nach .nodus übersetzen (Referenz)
├─ tools/ghimport/GhImport.App/               dasselbe als gh2nodus.exe (net48, Dateidialoge, ohne Python)
└─ docs/NODES.md                             Node-Katalog (219 Nodes)
```

Der Kern kennt Tekla nicht. Tekla ist nur eine Node-Bibliothek, die beim Start per Reflection geladen wird
(`NodeRegistry.LoadFrom`). Weitere Bibliotheken: DLL mit `[Node]`-Klassen in den Ordner `plugins/` legen.

## Eine App, mehrere Hosts

Es gibt eine Anwendung **Nodus** (`src/Nodus`, Avalonia-Editor). Pro Sitzung ist genau ein Host aktiv; geladen wird nur
dessen Node-Bibliothek. Alles Host-spezifische läuft über `Nodus.Core.Hosting.IHostAdapter` (Verbindungsstatus,
Diagnose, welche Nodes das Modell ändern, Zusatzbefehle im Menü *Solution*).

| Host | Node-Bibliothek | Verbindung | Verfügbar |
|---|---|---|---|
| Tekla | `Nodus.Tekla` (`tekla.*`) | Tekla Open API (Remoting) | nur Windows-Build (net48) |
| FreeCAD | `Nodus.FreeCAD` (`freecad.*`) | NodusBridge-Addon, TCP/JSON auf 127.0.0.1:47800 | Windows, Linux |
| Blender | `Nodus.Blender` (`blender.*`) | nodus_bridge-Addon, TCP/JSON auf 127.0.0.1:47801 | Windows, Linux |

Host-Auswahl: `--host tekla|freecad|blender`, sonst der zuletzt gewählte (`<AppData>/Nodus/app.json`), sonst ein
Startfenster. Wechsel über *Solution → Host program* (Nodus startet neu und öffnet die aktuelle Datei wieder).
Dank der Host-Gruppen (siehe unten) öffnet jeder Host Dateien der anderen.

Ein weiterer Host = neue Node-Bibliothek + Adapter + Eintrag in `src/Nodus/Program.cs`, ohne Änderungen an Editor oder Core.

FreeCAD und Blender teilen sich zusätzlich `Nodus.Bridge`: Die Node-Klassen (Beam, Column, Plate, Box, …, Object Info,
Python) existieren dort einmal generisch; jeder Host deklariert nur `[Node("<host>.…")] class X : BridgeBeamNode<Obj, Binding> { }`.
Beide Python-Bridges sprechen dasselbe Protokoll (Befehle `beam`, `column`, `plate`, `solid`, `boolean`, `list`, `details`, …;
Längen immer in mm). Ein neuer Python-fähiger Host braucht also nur ein Bridge-Addon und eine Binding-Klasse.

### FreeCAD einrichten

1. Nodus mit Host FreeCAD starten, Menü *Solution → FreeCAD: install bridge addon* (kopiert `freecad/NodusBridge` nach
   `%APPDATA%\FreeCAD\Mod` bzw. `...\FreeCAD\v1-1\Mod`). Alternativ den Ordner `FreeCAD\NodusBridge` neben der exe manuell kopieren.
2. FreeCAD (1.0+) neu starten. Die Bridge startet automatisch (Report-Ansicht: „Nodus bridge … listening on 127.0.0.1:47800").
   Befehle `Nodus_StartBridge`/`Nodus_StopBridge` über *Werkzeuge → Anpassen*; Autostart/Port über die Parameter
   `BaseApp/Preferences/Mod/NodusBridge` (`Autostart`, `Port`).
3. Statusleiste in Nodus zeigt „FreeCAD: connected". Port ändern: Umgebungsvariable `NODUS_FREECAD_PORT` (beide Seiten).

FreeCAD-Nodes (Kategorie *FreeCAD*): Beam, Column, Plate (BIM/Arch-Structure mit Profil aus dem FreeCAD-Katalog wie
HEA200/IPE300 oder parametrisch `R200x100`, `PL20*200`, `RHS200x100x8`, `CHS114.3x6`, `D60`), Box, Cylinder, Sphere,
Extrude, Polyline, Boolean, Objects, Selected Objects, Object Info, Get/Set Property, Delete Objects, FreeCAD Python,
Document, Recompute, Save Document. Erzeugte Objekte werden wie bei Tekla verfolgt: neu lösen aktualisiert dieselben
Objekte, überzählige werden gelöscht, `Run = false` lässt sie unverändert.

### Blender einrichten

1. Nodus mit Host Blender starten, *Solution → Blender: install bridge addon* (kopiert `blender/nodus_bridge` nach
   `%APPDATA%\Blender Foundation\Blender\<Version>\scripts\addons`; Blender muss vorher einmal gestartet worden sein).
2. In Blender *Edit → Preferences → Add-ons*, „Nodus Bridge" einmal aktivieren, oder *Solution → Blender: start Blender with bridge*
   (`blender --addons nodus_bridge`). Panel in der 3D-Ansicht: Sidebar → *Nodus* (Start/Stop). Port in den Addon-Einstellungen
   bzw. `NODUS_BLENDER_PORT`.
3. Einheiten: Nodus rechnet in mm, Blender in m (Faktor 0.001, `NODUS_BLENDER_SCALE`). Alles, was über die Bridge zurückkommt, ist in mm.

Blender-Nodes (Kategorie *Blender*): dieselben wie bei FreeCAD; Träger/Stützen/Platten sind Meshes (Profile: I/H-Katalog
HEA/HEB/HEM/IPE oder parametrisch, zusätzlich `I300x150x7x10`), Boolean mit exaktem Solver, Get/Set Property auch für
Pfade (`location`, `data.name`) und Custom Properties, Material mit Farbe (`#RRGGBB`).

**Profile (FreeCAD und Blender):** eigene Querschnittstabelle `blender/nodus_bridge/profiles.py` (identische Kopie
`freecad/NodusBridge/nodus_profiles.py`, ein Test prüft die Gleichheit), von Hand nach den Normen erstellt und mit
öffentlichen Herstellertabellen abgeglichen, Quellen im Dateikopf:

| Reihe | Norm | Schreibweise |
|---|---|---|
| HEA, HEB, HEM, IPE | EN 10365 | `HEA200`, `HE 200 A`, `IPE300` |
| UPN, UPE | EN 10365 | `UPN200` (`U200`), `UPE200` |
| L gleich-/ungleichschenklig | EN 10056-1 | `L100x10`, `L100x65x8` |
| Formrohr kaltgefertigt | EN 10219-2 | `CFRHS100x5`, `CFRHS200x100x8` |
| Formrohr warmgefertigt | EN 10210-2 | `HFRHS100x5`, `HFRHS200x100x8` |
| Rundrohr | EN 10210-2 / 10219-2 | `CHS114.3x5` |
| Kantprofile C, Z (mit Lippe), U, L | gängige Händlermaße | `C200x70x20x2`, `Z200x70x20x2`, `KU200x80x3`, `KL80x60x4` |
| Kaltprofile CFU, CFC (= KC), CFS (Sigma), CFO (Omega), CFL | nur parametrisch | `CFU200x80x3`, `CFC60*40*15*3` (h×b×Abkantung×t), `CFS180*60*20*2`, `CFO140*120*4` (h×b×t, Fußflansch b/4; oder `CFO140*120*30*4`), `CFL80x60x4` |

**Performance:** Gleiche Träger/Stützen (Profil, Länge, Attribute) teilen sich eine Geometrie: in FreeCAD als App::Link auf
einen versteckten Master (Gruppe „Nodus shared parts“), in Blender als gemeinsame Mesh-Daten. Abschaltbar unter
*Solution → FreeCAD/Blender: identical members …*. Python-Code sieht in FreeCAD dann Links (`o.getLinkedObject(True)`).
Eigenschaften werden nur geschrieben, wenn sie sich ändern (sonst rechnet FreeCAD alles neu).

Kantprofile, Formrohre und Rundrohre gehen auch mit beliebigen Maßen (gleiche Schreibweise). Formrohre werden mit
Eckradien nach Norm modelliert (CF: ro = 2t/2,5t/3t, HF: ro = 1,5t), Walzprofile und Kantprofile mit scharfen Kanten.
UPN mit parallelen Flanschen (mittlere Flanschdicke). Namen, die nicht in der Tabelle stehen, sucht FreeCAD weiter in
seinem eigenen Katalog.

Tests: `dotnet test tests/Nodus.Blender.Tests` startet `blender -b` (Pfad über `NODUS_BLENDER_EXE`).

Tests: `dotnet test tests/Nodus.FreeCAD.Tests` startet `freecadcmd` mit der Bridge (Pfad über `NODUS_FREECADCMD`);
ohne FreeCAD laufen nur die Offline-Tests.

### Gleiche Datei, gleiches Ergebnis in allen Hosts

Beam, Column, Poly Beam, Contour Plate und die Positions-Picker (Position Plane, Rotation, Position Depth, Part
Position, Class) gibt es für Tekla, FreeCAD und Blender mit identischen Ports (Reihenfolge, Namen,
Defaults wie bei Tekla). Beim Laden wird eine Node-ID des anderen Hosts auf die eigene abgebildet
(`Nodus.Core.Hosting.HostNodes`, z. B. `tekla.model.beam` ↔ `freecad.bim.beam` ↔ `blender.struct.beam`), daher liefert eine
.nodus-Datei überall dieselben Bauteile.

- Querschnitte: gemeinsame Tabelle `profiles.py`/`nodus_profiles.py` (auch R, PL, RHS, D, I parametrisch).
- Lage nach den Tekla-Regeln, einmal implementiert in `member_frame`/`polybeam_rings`/`plate_solid` (Arbeitsebene = global XY):
  Tiefenrichtung F = global Z senkrecht zur Achse (vertikale Stäbe: −X), Ebenenrichtung L = F × Achse (links).
  Rotation TOP: Profil-Oberseite = F, FRONT = −L, BACK = +L, BELOW = −F. Plane LEFT/RIGHT und Depth FRONT/BEHIND
  verschieben um die halbe Profilausdehnung, Plane/Depth Offset entlang +L/+F, Rotation Offset dreht um die Bezugslinie.
- Platte: Dicke aus dem Profil (PL20), Fasen je Ecke, Normale +Z (sonst aus der Punktreihenfolge).
- Class → Farbe nach der Tekla-Standardklassenfarbe; Name, Class, Prefixe und Finish als Eigenschaften am Objekt.
- Prüfdatei: `examples/host-compat-check.nodus` (erwartete Bounding-Boxen im Textfeld). In FreeCAD und Blender per Test geprüft;
  in Tekla noch abzugleichen (Vorzeichen der Offsets, Lage von U-/L-Profilen, PL-Ausrichtung).

### Linux (FreeCAD und Blender)

Unter Linux läuft Nodus (Ziel `net8.0`) mit den Hosts FreeCAD und Blender. Gleiche Graphen (`*.nodus`),
gleiche Nodes und Bridges wie unter Windows; der Editor bietet Canvas (Pan/Zoom, Verbinden, Slider/Toggle/Button/Panel/Picker),
Node-Suche, Inspector (Eingänge/Ausgänge/Meldungen), Kontextmenüs für Ports und Nodes, Run on/off, Host-Befehle und Diagnose.
Außerdem: Undo/Redo (Strg+Z/Strg+Y), C#-Script-Editor (Syntax-Highlighting mit AvaloniaEdit, MIT; Ein-/Ausgänge,
Compile-Prüfung), eigene Komponenten (aus Auswahl erstellen Strg+G, bearbeiten mit Live-Vorschau, entpacken, exportieren;
Bibliothek `~/.config/Nodus/Components`), die 3D-Drahtgittervorschau (Ansichten, Orbit/Pan/Zoom) und das Node-Ribbon
(Tabs pro Kategorie, gleiche Icons wie unter Windows, Klick/Ziehen, Suche mit Strg+F, Rechtsklick auf eigene Nodes).
Gruppen (Strg+G; Titel ziehen verschiebt die Gruppe, Doppelklick benennt um, Rechtsklick: Farbe/Auflösen), Farbmodus
*View → Colour mode* (Dunkel, Hell, eigene Farben für Canvas und Nodes; gespeichert in `user-settings.json`) und
*File → Import .gh file…* (Strg+I; ausgeblendete/blasse Fäden werden übernommen). Node-Bearbeitung: Enable/Disable
(Strg+E) und Vorschau (Strg+H) für alle selektierten Nodes, Header-Symbole, Größe *Full/Compact/Symbol only* im
Kontextmenü (Remote-Nodes starten kompakt), farbige Kompatibilitätsanzeige beim Fadenziehen, Panels mit Größengriff und
direkter Bearbeitung (Doppelklick), Werte von Param-Nodes per Klick setzen, *Edit…* und F2 (Umbenennen) im Kontextmenü,
*Store current data as value* am Eingang, *Wires* (normal/blass/versteckt) am Eingang; beim Rauszoomen werden Texte
ausgeblendet und Gruppentitel vergrößert. *View → UI sizes* stellt Node-Größe (Standard 115 %) sowie Text- und Symbolgröße
des Ribbons ein, *Custom colours* hat eine eigene Ribbon-Farbe. Das Startfenster zur Programmwahl erscheint bei jedem
Start (`--host` überspringt es). 3D-Vorschau und Info-Panel lassen sich in eigene Fenster abdocken (⧉) und links oder rechts
andocken (⇄); Header-Schrift und -Symbole sind unter *UI sizes* separat einstellbar, Farben auch per Palette. Noch nicht im Avalonia-Editor: Einstellungsdialog für Komponentenordner
(werden aus `user-settings.json` gelesen).

```bash
dotnet build src/Nodus -c Release   # unter Linux nur net8.0
src/Nodus/bin/Release/net8.0/Nodus --host freecad examples/my-graph.nodus
# eigenständiges Paket (ohne installiertes .NET):
dotnet publish src/Nodus -c Release -f net8.0 -r linux-x64 --self-contained
```

- Bridge installieren: *Solution → FreeCAD: install bridge addon* (→ `~/.local/share/FreeCAD/Mod/NodusBridge`) bzw.
  *Blender: install bridge addon* (→ `~/.config/blender/<Version>/scripts/addons/nodus_bridge`).
- Programm wird gesucht über `NODUS_FREECAD_EXE` / `NODUS_BLENDER_EXE`, `/usr/bin`, `/usr/local/bin`, Snap, Flatpak, `PATH`
  und AppImages in `~/Applications` bzw. `~/Downloads`.
- Unter Windows gibt es net48 (mit Tekla) und net8.0 (ohne Tekla).
- Prüfung ohne Bildschirm: `xvfb-run Nodus --host freecad --screenshot out.png graph.nodus` lädt, löst und speichert ein Bild des Fensters.

## Build

Voraussetzungen: .NET SDK 8 (baut auch die net48-Projekte), Windows zum Ausführen des Editors, Tekla Structures für die Tekla-Nodes.

```powershell
dotnet build Nodus.sln -c Release
dotnet test  tests/Nodus.Core.Tests
src\Nodus\bin\Release\net48\Nodus.exe --host tekla examples\portal-frame.nodus
src\Nodus\bin\Release\net48\Nodus.exe --host freecad
```

**Tekla-Version:** In `Directory.Build.props` ist `TeklaVersion` (Standard `2026.0.3`) gesetzt. An die installierte
Version anpassen oder beim Build überschreiben: `dotnet build -p:TeklaVersion=2024.0.4`.

**Tekla-DLLs werden direkt aus der Tekla-Installation referenziert und nicht ausgeliefert.**
`Nodus.Tekla` referenziert `Tekla.Structures*.dll` aus `$(TeklaBinDir)` (Standard
`C:\TeklaStructures\2026.0\bin`, falls vorhanden, sonst `C:\Program Files\Tekla Structures\2026.0\bin`; über `TeklaInstallVersion`/`TeklaBinDir` in `Directory.Build.props`
oder `-p:TeklaBinDir=...` änderbar) mit `Private=false`. Damit wird exakt die Version des installierten Tekla verwendet,
was für die Remoting-Verbindung zum offenen Modell nötig ist. Gibt es keine Installation (Build-Server), wird nur gegen
das NuGet-Paket `$(TeklaVersion)` kompiliert. Beim Build zeigt eine Meldung, welche Quelle verwendet wird.

Zur Laufzeit lädt `TeklaAssemblyResolver` die DLLs aus:
0. dem beim Build verwendeten `TeklaBinDir`
1. Umgebungsvariable `NODUS_TEKLA_BIN`
2. `nodus.settings.json` → `TeklaBinPath`
3. Ordner des laufenden `TeklaStructures.exe`
4. Registry `HKLM\SOFTWARE\Trimble\Tekla Structures`
5. `C:\Program Files\Tekla Structures\<Version>\bin` und `C:\TeklaStructures\<Version>\bin`

Bei Problemen: Menü *Solution → Tekla diagnostics* zeigt Suchordner und Ladefehler.

Ohne Tekla startet der Editor trotzdem; alle Nicht-Tekla-Nodes funktionieren, Tekla-Nodes melden „not connected".

## Datenmodell

- **DataTree**: geordnete Zweige (`DataPath` wie `{0;2}`), jeder Zweig ist eine Liste von Items (null erlaubt).
- **Zugriff je Input**: `Item` (Node wird pro Item aufgerufen), `List` (pro Zweig), `Tree` (einmal mit allem).
- **Matching** (pro Node, Kontextmenü „Matching"): *Repeat last* (letztes Item wiederholen, Standard), *Stop at shortest*, *All combinations*.
  Zweige werden in gleicher Weise gematcht; der Ausgabepfad kommt vom Input mit den meisten Zweigen.
  List-Outputs werden bei mehreren Item-Iterationen automatisch zu `{pfad;i}` aufgefächert.
- **Input-Modifier** (Rechtsklick auf Port): Collapse (alles in einen Zweig), Separate (jedes Item eigener Zweig), Compact (gemeinsamen Pfad-Anfang entfernen), Reverse.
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
| Node hinzufügen | Ribbon oben (Klick = Mitte der Ansicht, Ziehen = an Position, Suchfeld rechts), Doppelklick/Rechtsklick auf leere Fläche, Ctrl+Space |
| Seitenleiste mit Node-Baum | *Settings → Show node tree*; Ribbon über *Settings → Show node ribbon* (gespeichert in `%AppData%\Nodus\user-settings.json`) |
| Hilfe zu einem Node | Mauszeiger auf Node-Kopf, Ribbon-Button oder Port: Beschreibung, Pflicht-Inputs, Typen, Defaults |
| Verbinden | Port auf Port ziehen (Shift = zusätzlich, Ctrl = trennen) |
| Draht löschen | Draht anklicken, Entf |
| Pan / Zoom | Mittel-/Rechtsziehen oder Leertaste+Ziehen / Mausrad |
| Bearbeiten | Ctrl+C/V/D, Entf, Ctrl+Z/Y, Ctrl+A, F5 = alles neu rechnen |
| Port-Optionen | Rechtsklick: Modifier, gespeicherte Werte, trennen; Tooltip zeigt Daten |
| Node-Optionen | Rechtsklick: Umbenennen, Matching, Aktiv, Inputs +/- , Tekla-Optionen |
| Slider-Wert eintippen | Doppelklick auf den Slider; Werte außerhalb von Min/Max erweitern den Bereich, Nachkommastellen werden übernommen |
| Remote-Verbindungen sehen | Remote Sender oder Receiver markieren: gestrichelte Linien zu allen Partnern mit gleichem Namen |
| Gruppen | Nodes markieren → Ctrl+G (oder Rechtsklick → *Group selection…*); Titel ziehen = Gruppe verschieben, Doppelklick = umbenennen, Rechtsklick = Farbe, Knoten hinzufügen, auflösen |
| Variablen statt langer Drähte | Rechtsklick auf Node oder Ausgang → **Make remote connection**: ersetzt die Drähte durch einen *Remote Sender* und je einen *Remote Receiver* vor jedem Ziel. Manuell: *Params › Remote*. Der Sender übernimmt den Namen vom angeschlossenen Node (eigener Name per Eintippen; Receiver folgen der Umbenennung); gleicher Name = verbunden, Berechnungsreihenfolge automatisch. Ein Sender klappt beim Anschließen automatisch auf *Kompakt* zusammen |
| Node-Größe | Doppelklick auf den **Kopf** eines Nodes: voll ↔ kompakt (Symbol + Name, alle Ein-/Ausgänge optisch zu je einem Punkt zusammengefasst). **Alt+Doppelklick** = nur Symbol. Rechtsklick → *Size* (gilt für alle markierten). Öffnen/Bearbeiten: **Ctrl+Doppelklick**, F2 = umbenennen. Zusammengefasster Punkt: Draht darauf ziehen → passenden Port wählen; Klick darauf → Port wählen, Draht folgt der Maus bis zum nächsten Klick (Esc = abbrechen) |
| Werte direkt eingeben | *Params › Primitive/Geometry* (Number, Integer, Text, Point, Vector, Domain): Textfeld im Node, ein Wert pro Zeile, übernehmen mit Ctrl+Enter oder beim Verlassen; Boolean als Häkchen |
| Verbindung ziehen | Über einem Node werden die passenden Ports hervorgehoben: grün = passt, gelb = hängt vom Wert ab (z. B. Text → Zahl), rot/abgedunkelt = passt nicht; der gezogene Draht zeigt die Farbe des Ports unter der Maus |
| Nodes ausrichten | Mehrere Nodes wählen → Rechtsklick oder *Edit › Align*: links / mittig / rechts, oben / mittig / unten, gleichmäßig verteilen (vertikal/horizontal). Tasten: Alt+←/→/↑/↓, Alt+H, Alt+V, Alt+Shift+V/H |
| 3D-Vorschau | F9 oder *Settings → Show 3D preview*: Drahtmodell aller Punkte/Linien/Polylinien und der Tekla-Teile (auch bei „Run“ aus); links ziehen = drehen, rechts/mittel = schieben, Rad = Zoom, Doppelklick = alles zeigen; Buttons 3D/Top/Bottom/Front/Back/Left/Right; Auswahl wird orange hervorgehoben |
| Ausrichten | Beim Verschieben rasten Nodes an Kanten/Mitten anderer Nodes ein (blaue Hilfslinie); **Alt** gedrückt = frei |
| Text Box | Größe über den Griff unten rechts ziehen (wird gespeichert) |
| Darstellung | *Settings → Background color* (Voreinstellungen oder #RRGGBB), *Settings → Large node symbols* |

Pflicht-Inputs: gefüllter Port und `*`; fehlt einer, ist er rot und die Fußzeile des Nodes zeigt „Needs: …“. Optionale Inputs: hohler Port, kursiv.
Farben: Port weiß = Item, blau = Liste, orange = Baum; Draht gestrichelt = mehrere Zweige. Kopf orange/rot = Warnung/Fehler (Tooltip am Kopf).

## Vorlage Treppenturm (EN 1090-2 EXC2)

`examples/stair-tower-exc2.nodus` – zweiläufig gegenläufiger Turm, Podeste abwechselnd an beiden Enden.

- **Slider:** Höhe, Anzahl Läufe, Laufbreite, Treppenauge, Podesttiefe, Ziel-Steigung, Drehung, Pfostenabstand. Steigung/Auftritt folgen aus Höhe und Schrittmaßregel 2r + g = 630 mm; Text Box „Kontrolle“ zeigt Steigungen, Auftritt, Neigung und Hinweise (z. B. Neigung außerhalb 30–38°).
- **Teile:** Stützen (HEA200), Podestträger und Wangen (UPE200), X-Verbände in allen vier Fassaden (L70*7), Stufen und Podestbelag (PL30 als Platzhalter für Gitterrost), Handlauf 1100/1000 mm, Knieleiste, Pfosten. Profile, Material (S355J2 / S235JR), Oberfläche, Klasse und Name sind als Text änderbar.
- **EXC2:** *Set User Attribute* schreibt `USER_FIELD_1 = "EN 1090-2 EXC2"` auf alle Teile; UDA-Name und Wert an die eigene Umgebung anpassen (muss in `objects.inp` existieren).
- **Erzeugen:** Toggle „In Tekla erzeugen“ einschalten. Ausgeschaltet wird nur gerechnet.
- **Nicht enthalten:** Anschlüsse, Schweißnähte, Fußplatten/Anker, Fußleisten, Lastannahmen. Lage (Rotation/At depth) der Profile und Katalognamen (z. B. `RO42.4*3.2`) in der eigenen Umgebung prüfen.

> Die Vorlage erzeugt nur Geometrie. Sie ersetzt weder Statik noch Normprüfung (EN 1090-2, EN 1993, EN ISO 14122-3).

Geometrie-Node: *Geometry › Structures › Stair Tower Layout*; Vorlage neu erzeugen mit `python tools/gen-stair-tower.py examples/stair-tower-exc2.nodus`.

## C#-Script-Node

*Script › Code › C# Script* – eigener C#-Code (Roslyn, aktuelle Sprachversion). Ctrl+Doppelklick (oder Rechtsklick → *Edit code…*) öffnet den Editor mit Syntax-Highlighting:

- **Ports** links: Name, Typ (`object`, `double`, `int`, `bool`, `string`, `Point3`, `Vector3`, `Line3`, `Plane3`, `Polyline3`, `Interval` oder voller .NET-Name, z. B. `Tekla.Structures.Model.Beam`), Zugriff Item/List/Tree. Wires bleiben beim Ändern über den Port-Namen erhalten.
- **Code**: Inputs sind Variablen, Outputs werden zugewiesen (`result = a + b;`). `Print(...)` → Ausgang *Log*, `Warn(...)`/`Error(...)` markieren den Node. `using`-Zeilen oben erlaubt; Hilfsmethoden/-klassen unter einer Zeile `// ---- members ----`.
- **Check (F5)** kompiliert und zeigt Fehler mit Zeilennummer (Doppelklick springt hin); *OK* (Ctrl+Enter) übernimmt.
- **Sicherheit:** Scripts laufen mit vollen Rechten. Beim Öffnen einer Datei mit Scripts fragt Nodus nach; bei „Nein“ bleiben sie blockiert (Rechtsklick → *Allow this script to run*).
- **Treppenturm bearbeiten:** Ctrl+Doppelklick bzw. Rechtsklick auf *Stair Tower Layout* → *Open as editable C# script…* ersetzt den Node durch einen Script-Node mit gleichem Code, gleichen Ports, Werten und Drähten.

## Eigene Komponenten (ohne Code)

1. Nodes markieren → Rechtsklick → **Create custom node from selection…** (oder *Components* → Ctrl+Shift+G).
2. Name, Ribbon-Tab (Standard „Custom“), Gruppe, Symbol (1–3 Zeichen) und Beschreibung angeben.
3. Drähte, die die Auswahl verlassen/betreten, werden zu Ausgängen/Eingängen; die Auswahl wird durch den neuen Node ersetzt.

| Thema | Verhalten |
|---|---|
| Speicherort | `%AppData%\Nodus\Components\*.nodusc`; weitere Ordner (z. B. Firmenlaufwerk) unter *Settings → Component folders…* |
| Portabilität | Verwendete Definitionen werden in jede `.nodus`-Datei eingebettet – die Datei öffnet auch ohne Bibliothek |
| Ein Node als Vorlage | Nur **einen** Node markieren → *Create custom node…*: speichert genau diesen Node mit allen Einstellungen (Werte, Eingänge, Name) als ★-Eintrag im Tab *Custom* – kein verschachtelter Custom Node |
| Bearbeiten | Ctrl+Doppelklick auf den Node oder Rechtsklick → *Edit custom node…*; *Save & update* aktualisiert alle Instanzen der offenen Datei (Drähte bleiben über die Port-Namen erhalten) |
| Ports | Nodes *Params › Component › Component Input / Output*; Label = Port-Name, Reihenfolge = von oben nach unten; Input mit *Default*-Wert (oder Status `optional`) ist optional |
| Remote | Remote Receiver in einem Custom Node finden auch Sender in der umgebenden Datei |
| Vorschau | Im Bearbeiten-Fenster aus (keine Tekla-Objekte); *Live preview* rechnet mit den Defaults, Vorschau-Objekte werden beim Schließen gelöscht |
| Tekla-Objekte | gehören der jeweiligen Instanz (nicht der Definition); Löschen der Instanz löscht ihre Objekte |
| Auflösen | Rechtsklick → *Unpack* ersetzt die Instanz wieder durch ihren Inhalt |
| Export / Löschen | Rechtsklick auf den Button im Ribbon-Tab: *Export…* (.nodusc-Datei), *Delete from library…* (Datei in den Papierkorb), *Open containing folder*; Export auch über Rechtsklick auf den Node |
| Versionen | `revision` in der Definition; beim Laden gewinnt die neuere Revision (Bibliothek vs. eingebettet) |

## Eigene Nodes (C#)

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

## Import von .gh-Definitionen

In Nodus: *File → Import .gh file…* (Strg+I) – konvertiert die Datei und öffnet sie als neuen, ungespeicherten Graphen
(Bericht optional neben der .gh-Datei). Ein .gh-Pfad als Startargument importiert ebenfalls. Die importierten Teile-Nodes
(Beam From Line, Part Attributes, Position Settings) gibt es in allen Hosts, die Datei läuft also auch mit FreeCAD und Blender.

**Windows ohne Python:** `tools/ghimport/GhImport.App/bin/Release/net48/gh2nodus.exe` starten (wird mit der Solution gebaut). Die Exe fragt nach der
.gh-Datei, konvertiert sie, fragt nach dem Speicherort der .nodus-Datei und bietet an, den Import-Bericht daneben zu speichern.
Ohne Dialoge: `gh2nodus.exe datei.gh datei.nodus [--report bericht.md]`. Die C#-Portierung (`GhImport.Lib`) erzeugt dieselbe Datei wie das
Python-Skript (byte-gleich geprüft); Änderungen an der Abbildung in beiden nachziehen.

`python3 tools/ghimport/gh2nodus.py datei.gh datei.nodus --report bericht.md` liest das Binärformat mit eigenem Parser und baut daraus einen Nodus-Graphen:
Cluster werden eingebettete Custom Nodes, Remote-Sender/-Empfänger, Gruppen, Panels, Slider, Wertelisten und Pfad-Mapper werden übernommen,
Ein-/Ausgangs-Modifikatoren werden zu Port-Modifikatoren bzw. eingefügten Nodes. Funktionen ohne Nodus-Gegenstück werden
`Placeholder`-Nodes (Ports und Drähte bleiben, Warnung „not available“). Tekla-Träger werden `Beam From Line` mit **Run = an** (Standard, wie im Original) – die Träger entstehen
im offenen Modell, sobald der Graph rechnet. Das Werkzeug ist nicht Teil der Anwendung; Kundendateien und erzeugte Graphen gehören nicht ins Repository.

## Rechtliches / Abgrenzung

- Eigene Implementierung; kein Code, keine Namen, Icons oder UI-Elemente aus Grasshopper/McNeel oder Trimble-Produkten.
  Funktionsumfang orientiert sich an üblichen Visual-Programming- und Tekla-API-Workflows.
- Tekla Open API: Referenz auf die DLLs der lokalen Installation (NuGet nur als Compile-Fallback), keine Weitergabe der DLLs. Nutzung zur Laufzeit erfordert
  eine lizenzierte Tekla-Structures-Installation.
- Verwendete Bibliotheken: System.Text.Json (MIT), Microsoft.NETFramework.ReferenceAssemblies (MIT, nur Build),
  xUnit (Apache-2.0, nur Tests).
- Tekla, Tekla Structures und Trimble sind Marken der Trimble Inc.; Grasshopper und Rhino sind Marken von Robert McNeel &
  Associates; FreeCAD und Blender sind Marken ihrer jeweiligen Inhaber. Die Namen werden nur beschreibend verwendet
  (Kompatibilität, Import). Nodus ist ein unabhängiges Projekt ohne Verbindung zu diesen Unternehmen und wird von ihnen
  weder unterstützt noch gebilligt.

## Stand / offene Punkte

- Kern, Standard-Nodes, Serialisierung: getestet (31 Tests).
- Tekla- und Editor-Code kompiliert gegen Tekla Open API 2026, ist aber **noch nicht gegen ein laufendes Tekla getestet**.
- Noch nicht enthalten: Bewehrung (Rebar), Polygon-Schnitte, 3D-Vorschau im Editor, Zeichnungs-Linien/Symbole,
  Undo für Slider-Bewegungen, Gruppen/Cluster.

## Lizenz

Copyright (c) 2026 Lukas Wieser.

Nodus steht unter der [Mozilla Public License 2.0](LICENSE) (SPDX: `MPL-2.0`). Kurz: Nodus darf frei genutzt, verändert
und weitergegeben werden, auch kommerziell. Geänderte Nodus-Dateien müssen bei Weitergabe unter der MPL-2.0 offen
bleiben; eigene Dateien, Node-Bibliotheken und Plugins, die Nodus nur verwenden, dürfen unter beliebiger Lizenz stehen,
auch proprietär. Die MPL-2.0 ist mit GPL/LGPL kompatibel (Abschnitt 3.3, z. B. für das Blender-Addon).

Beiträge sind willkommen, siehe [CONTRIBUTING.md](CONTRIBUTING.md). Vor dem ersten Merge ist die
[Contributor License Agreement](CLA.md) zu unterzeichnen (Lizenz an den Maintainer inkl. Recht zur Umlizenzierung,
keine Übertragung des Urheberrechts).
