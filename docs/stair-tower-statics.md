# Treppenturm EXC2 – statische Vorbemessung und Profiloptimierung

Vorlage: `examples/stair-tower-frame-exc2.prmtrs` (Node *Stair Tower Frame*), Rechnung: `tools/stair-tower-statics.py`
(läuft mit dem Python von FreeCAD 26.3: `python tools/stair-tower-statics.py geom.json statics.json 5`; `geom.json`
sind die Ausgänge des Frame-Nodes). Stand 2026-12-07.

> **Vorbemessung, keine prüffähige Statik.** Annahmen und Vereinfachungen siehe unten. Für die Ausführung ist eine
> Statik durch einen befugten Tragwerksplaner nötig (Standort, Fundamente, Anker, Schweißnähte, Knotenbleche).

## Geometrie (Standardwerte der Vorlage)

| | |
|---|---|
| Grundriss Stützenachsen | 5760 × 2510 mm, 8 Stützen |
| Höhe oberstes Podest | 9000 mm, 4 Läufe à 2250 mm |
| Läufe | 12 × 187,5 mm, Auftritt 255 mm, 36,3°, 2r+g = 630 mm, lichte Breite 800 mm |
| Podeste | 1200 mm tief, Gitterrost 30 mm |
| Aussteifung | Kreuzverbände an den Stirnseiten und in den Endfeldern der Längsseiten, je Ringebene; **neu:** ein Horizontalverband (Diagonale) unter jedem Podestring |

## Lastannahmen (Außenbereich, Österreich)

| Last | Wert | Grundlage |
|---|---|---|
| Eigengewicht Stahl | aus Profilen | EN 1991-1-1 |
| Gitterroste/Stufen | 0,30 kN/m² | Herstellerwerte 30×3 inkl. Befestigung |
| Geländer | 0,25 kN/m | |
| Nutzlast Treppen/Podeste | 5,0 kN/m² | Kategorie C3, ÖNORM B 1991-1-1 |
| Horizontallast Handlauf | 0,5 kN/m | ÖNORM B 1991-1-1 |
| Schnee | s_k = 2,0 kN/m², μ₁ = 0,8 → 1,6 kN/m² (nur oberstes Podest und oberster Lauf) | **Annahme** ÖNORM B 1991-1-3, Zone 2, bis ca. 600 m Seehöhe |
| Wind | v_b,0 = 27 m/s, Geländekategorie II, q_p(8,9 m) = 0,93 kN/m² | **Annahme** ÖNORM B 1991-1-4 |
| Kraftbeiwerte | c_f = 2,0 (kantige Profile), 1,2 (Rohre), Abschattung ψ_s = 0,5 für die Lee-Hälfte | EN 1991-1-4, 7.7 / 7.4.2 |

Kombinationen nach EN 1990 Gl. 6.10 (ÖNORM B 1990-1): γ_G = 1,35 / 1,0, γ_Q = 1,5, ψ₀ = 0,7 (Nutzlast), 0,5 (Schnee),
0,6 (Wind); 9 Kombinationen (Leiteinwirkung Nutzlast, Schnee, Wind ±X/±Y, abhebend mit G günstig).

## Rechenmodell

- Räumliches Stabwerk (eigener Matrizen-Löser, numpy): Stützen durchlaufend, Fuß gelenkig; Podest- und Randträger
  gelenkig angeschlossen (Stirnplatten, Fahnenbleche); Verbände als Zugdiagonalen (gedrückte Diagonale fällt aus),
  Horizontalverbände für Zug und Druck.
- Lasten der Roste, Wangen und Geländer über die Träger in die Stützen, Exzentrizität am Stützenflansch (h/2 + 15 mm).
- Wind auf alle Bauteile (Stützen, Träger, Wangen, Verbände, Geländer, Roste), gebündelt auf die nächsten Knoten.
- Nachweise EN 1993-1-1 / -1-8: Stützen N + M (Biegeknicken, Kurven b/c), Träger und Wangen als Einfeldträger
  (M, V, Biegedrillknicken mit M_cr, Durchbiegung L/300, Eigenfrequenz ≥ 5 Hz), Verbände (Nettoquerschnitt, einseitig
  angeschlossener Winkel, λ ≤ 300), Pfosten als Kragarm, Schrauben M16 8.8 (Abscheren, Lochleibung).
- Werkstoffe: Stützen, Träger, Wangen S355J2; Verbände, Geländer S235JR; feuerverzinkt.

**Konstruktive Regeln der Optimierung** (gelten zusätzlich zur Tragfähigkeit):
1. Stirnplatte des Podestträgers (Trägerbreite + 110 mm) passt auf den Stützenflansch.
2. Wange mindestens (Steigung + 50 mm) · cos α tief, damit die Stufen samt Seitenblech im Wangensteg sitzen
   (hier ≥ 192 mm), Podestträger mindestens so hoch wie die Wange (Wangenstirnplatte auf dem Trägersteg).
3. Verbände λ ≤ 300.

## Iterationen

Optimierung: je Bauteilgruppe das leichteste Profil aus der Kandidatenliste mit Ausnutzung ≤ 0,95 und erfüllten
konstruktiven Regeln, danach neu rechnen (Schnittgrößen ändern sich mit dem Eigengewicht und den Steifigkeiten).

| Lauf | Iteration | Stützen | Träger | Wangen | Verbände | Pfosten | Stahl | Bemerkung |
|---|---|---|---|---|---|---|---|---|
| A | 1 | HEA200 | UPE200 | UPE200 | L70×7 | RO42,4×3,2 | – | Modell kinematisch in Y (Innenstützen ohne Halt) → Horizontalverbände ergänzt |
| B | 1 | HEA200 | UPE200 | UPE200 | L70×7 | RO42,4×3,2 | 5812 kg | Pfosten 1,07 > 1 |
| B | 2 | HEA200 | UPE140 | UPE160 | L60×6 | RO48,3×3,2 | 4966 kg | |
| B | 3–5 | HEA180 | UPE160 | UPE160 | L60×6 | RO48,3×3,2 | 4617 kg | verworfen: Stufen ragen unter die Wange, Wangenlasten nicht auf die Podestträger übertragen |
| C | 1 | HEA200 | UPE200 | UPE200 | L70×7 | RO42,4×3,2 | 5883 kg | Wangen mit horizontalem Stück + Gehrung, Regel 2 |
| C | 2–5 | **HEA200** | **UPE200** | **UPE200** | **L60×6** | **RO48,3×3,2** | 5619 kg | konvergiert |

## Ergebnis (Lauf C, Iteration 5)

| Gruppe | Profil | Ausnutzung | maßgebend |
|---|---|---|---|
| Stützen | HEA200 S355J2 | 0,12 | N = 164 kN, L_cr = 2,1 m (ULS3, Wind X führend) |
| Podestträger | UPE200 S355J2 | 0,34 | M = 14,4 kNm, V = 29 kN (Nutzlast führend) |
| Randträger | UPE200 S355J2 | < 0,01 | Eigengewicht, Geländer |
| Wangen | UPE200 S355J2 | 0,22 | M = 6,3 kNm, L = 3,96 m |
| Verbände | L60×6 S235JR | 0,35 | N = 57 kN Zug, λ = 207 (vertikal); Horizontalverband λ = 288 |
| Pfosten | RO48,3×3,2 S235JR | 0,81 | M = 1,24 kNm (0,5 kN/m, Pfostenabstand 1,5 m) |
| Schrauben Verband | 2 × M16 8.8 | 0,74 | Lochleibung im 6-mm-Schenkel |
| Schrauben Podestträger | 6 × M16 8.8 | 0,13 | |
| Schrauben Wangen | 2 × M16 8.8 | 0,10 | |

Gebrauchstauglichkeit: Durchbiegung Wangen L/3100, Podestträger L/7000; Eigenfrequenz Wangen 28 Hz, Podestträger
55 Hz; Kopfauslenkung (charakteristisch) 7 mm = H/1300.

Auflager (Bemessungswerte): Druck max. 164 kN, **Zug (Abheben) max. 76 kN** bei Wind mit G günstig → Anker und
Fundamente auf Abheben bemessen.

**Fazit:** Festigkeit ist nicht maßgebend. Stützen, Träger und Wangen bestimmen die Anschlüsse
(Stufenanschluss → Wange UPE200 → Podestträger UPE200 → Stützenflansch HEA200). Eingespart wurden die Verbände
(L70×7 → L60×6); die Pfosten mussten auf RO48,3×3,2 verstärkt werden. Diese Profile sind in der Vorlage eingetragen.

## Nicht nachgewiesen / offen

- Schweißnähte (Stirnplatten, Fahnenbleche, Gehrung der Wangen), Knotenbleche der Verbände (nicht modelliert).
- Stufen- und Gitterrostnachweis (Einzellast 2 kN), Rost-Befestigung.
- Fußplatten, Anker, Fundamente; Baugrund.
- Ermüdung, Schwingungen durch Personen über die Frequenzgrenze hinaus, Eis, Anprall.
- Schneeverwehung und Windlast standortgenau (Zone, Seehöhe, Geländekategorie) prüfen.
