# Umbauplan: Cubic-Chunk-Octree mit GPU-gesteuerter LOD-Auswahl (Voxy-Stil)

Status (2026-12-16): Phase 0, 1, 1b, 3, 4, 5 und 6 sind gebaut (Messwerte in `benchmark-history.md`). Die Ringe sind
entfernt, die Sichtweite reicht bis 8.192 Blöcke. LOD1-3 sind Blöcke, glatt wird es ab LOD4 (E, 2026-12-16). Von
Phase 2 ist der erste Schritt gebaut: Die Blockstufen mippen bearbeitete LOD0-Chunks aus dem `ChunkStore`
(`LodMipper`), LOD4 ersetzt die Dichte dort durch den Anteil fester Blöcke.
Offen sind Edits über LOD4 hinaus (Mipping von Stufe zu Stufe) und der LOD-Disk-Cache.

Abweichungen vom Plan:

- Phase 3 und 5 kamen vor Phase 1: Die Messung zeigte, dass die CPU-Schleife über alle Chunks rund viermal so viel
  kostete wie die GPU.
- Die Traversierung heißt `lod.comp`, `LodSelector` heißt `LodTree`, `LodResidency` heißt `LodStreamer`. `cull.comp`
  liest danach die LOD0-Zellen und die Liste der gewählten fernen Knoten.
- Entladen wird nach derselben Entfernungsregel wie beim Verfeinern (mit 25 % Reserve) statt nach `lastUsed` von der
  GPU. Das braucht keinen weiteren Rückkanal, und Eltern überleben ihre Kinder immer.
- LOD0 fordert die GPU nicht an (Abschnitt 2.5): Physik und Bauen brauchen die Blöcke um den Spieler immer.
- `Lod1Distance` bleibt als Detailregler, weil "Entfernung in eigenen Chunks" dasselbe ist wie ein fester Winkel pro
  Zelle. `LodLevels` ist durch `ViewDistance` ersetzt, die Zahl der Level ergibt sich daraus.
- Ferne Chunks vermaschen sich ohne Nachbarn (eigene Randzellen), und einheitliche Knoten werden nicht verfeinert.
- Nähte (Phase 6): Skirts nur auf der gröberen Seite, weil die Kamera immer auf der feineren steht. Glatte Skirts
  hängen schräg (eine Zelle nach innen und eine nach außen), damit sie auch die Lücke von oben schließen. Sie liegen
  am Ende des Meshes, und die GPU zeichnet sie nur an Seiten, hinter denen eine feinere Stufe liegt (`lod.comp`
  markiert Seiten mit verfeinertem Nachbarn, `cull.comp` schneidet ab, `shader.vert` prüft die Seite je Skirt); immer gezeichnet kosteten sie rund 46 % mehr Dreiecke. `Lod0Mesher` bekommt keine Skirts.
- Glatte Meshes (ab LOD4) sind nach der Hauptachse ihrer Normalen gruppiert (2.3). Übersprungen wird eine Gruppe nur,
  wenn jede Normale im 54,7°-Kegel um ihre Achse von jedem Punkt des Meshes (-1..16 Zellen) weg zeigt
  (`FaceGroups.SmoothVisibleMask`, gleiche Rechnung in `cull.comp`). Gemessen über 2.400 glatte Knoten LOD2-5 in ihren
  Verfeinerungsringen: rund 9,5 % weniger glatte Dreiecke vor dem Frustum-Test (Kamera 80 oder 300 Blöcke hoch).

Änderungen 2026-12-13 (E): flaches Node-Array ohne Zeiger (2.2), Faces nach Richtung sortiert mit Offsets und
Richtungs-Culling (2.3), Frustum- und Hi-Z-Culling beide auf der GPU (2.4), Bitmasken-Meshing gemessen (2.11).

Ziel: Die CPU liefert nur noch Daten (generieren, mippen, laden, hochladen). Welche Knoten gezeichnet werden,
entscheidet ein Compute-Shader auf der GPU pro Frame, nach Bildschirmfehler (Screen-Space Error), Frustum und
später Hi-Z-Verdeckung. Fehlende Knoten meldet die GPU über einen Request-Buffer zurück.

---

## 1. Ist-Stand: Wir sind näher dran als gedacht

Wichtig vorweg, weil es den Umfang stark verkleinert: **Die Chunks sind schon kubisch, und die LOD-Ringe sind
schon ein impliziter Octree.**

| Baustein | Wo | Stand |
|---|---|---|
| Kubische Chunks 16³ mit echter Y-Achse | `ChunkData` (16×16×16, `x*256+y*16+z`), `ChunkCoord(X,Y,Z,LodLevel)` | vorhanden |
| Knotenschlüssel (Level, x, y, z) | `ChunkCoord`, kanonisch modulo Weltumfang (`WorldWrap.Chunk(x, lod)`) | vorhanden |
| Eltern/Kinder | `LodRing.ParentOf`, `LodRing.Children` (2×2×2, Reihenfolge dx*4+dy*2+dz) | vorhanden |
| Kein Doppelzeichnen zwischen Levels | `LodRing.ResidentChildMask` + `ChunkTransform.HiddenOctants` im Shader | vorhanden, aber CPU pro Frame |
| Ein großer Geometrie-Speicher mit Allocator | `MeshPageAllocator` (128-MB-Slabs, 512-Face-Pages, Runs), `GlMeshSlab` | vorhanden |
| Knotentabelle als SSBO | `GlChunkMeshFactory.ChunkTransform` (32 Byte, binding 1, `gl_BaseInstance` = Slot), 2 Felder `Reserved1/2` frei | vorhanden |
| Indirect Draw | `ChunkCommandList` → `glMultiDrawArraysIndirect` pro Slab (nicht indiziert) | vorhanden, Befehle von der CPU |
| Kamera-relativ, Wrap im Shader | `shader.vert` (`uCameraBlock`, `uWrapPeriod`, `uWrapCenter`) | vorhanden |
| Glatte Fernterrain-Meshes | `SurfaceNets`, `ChunkData.SmoothTriangles`, Flag-Bit 0 | vorhanden (ab LOD4) |
| OpenGL 4.6 Core (Compute, `*IndirectCount`) | `WindowSetup` | vorhanden |

Was **fehlt** (das ist der eigentliche Umbau):

1. **Auswahl:** `LodRingRequestor` + `LodRing.Calculate` wählen feste Ellipsoid-Ringe pro Level
   (`Lod1Distance`, `NestedRadius`), unabhängig von Blickrichtung und Bildschirmgröße.
2. **Pro-Frame-Arbeit auf der CPU:** `Renderer.Render()` läuft über *alle* residenten Chunks
   (`GetRenderSnapshot`), macht Frustum-Test, `ResidentChildMask` (8 Dictionary-Lookups pro Fernchunk),
   sortiert (`ChunkDrawList.Sort`) und baut die Indirect-Befehle.
3. **LOD-Daten kommen nicht aus den Kindern:** `TerrainGenerator.GenerateChunk/GenerateSmoothChunk` samplen das
   Rauschen mit Schrittweite 2^L. Edits, Bäume, Erze und Strukturen fehlen in der Ferne. Nichts davon wird gespeichert.
4. **Kein Rückkanal:** Die GPU kann nicht sagen, welche Knoten ihr fehlen.
5. **Keine Hi-Z-Verdeckung.**
6. **Nähte:** Zwischen Levels gibt es nur das Oktanten-Ausblenden, keine Skirts/Stitching. Bei glatten Levels
   entstehen Spalten, wo zwei Levels unterschiedlich hoch sampeln.
7. **Tiefe:** `MaxLodLevels = 4`. Mit einem Octree und Bildschirmfehler-Auswahl kostet jedes weitere Level fast
   nichts, 6 bis 8 Levels werden realistisch.

---

## 2. Zielarchitektur

```
            ┌──────────── CPU ─────────────┐                 ┌────────────── GPU ───────────────┐
 Generator ─┤ LodBuilder (mip 8 Kinder→1)  │                 │ NodeTable SSBO (stabile IDs)     │
 Edits     ─┤ LodStore (Disk-Cache)        │── Upload ──────►│ Geometrie-Slabs (wie bisher)     │
 Netzwerk  ─┤ LodResidency (Requests, LRU) │                 │                                  │
            │                              │◄── Readback ────│ Request-Buffer, Used-Stamps      │
            └──────────────────────────────┘   (1-3 Frames)  │                                  │
                                                             │ Compute: Traversal je Level      │
                                                             │  → Frustum, SSE, (Hi-Z)          │
                                                             │  → HiddenOctants der Eltern      │
                                                             │  → Draw-Befehle + Count je Slab  │
                                                             │ glMultiDrawArraysIndirectCount   │
                                                             └──────────────────────────────────┘
```

### 2.1 Knoten

- Schlüssel bleibt `ChunkCoord` (Level, x, y, z). Jeder Knoten deckt 16·2^L Blöcke pro Achse mit 16³ Zellen ab,
  wie heute. LOD0 = echte Blockdaten, Gameplay und Kollision bleiben nur dort.
- Es gibt keine einzelne Wurzel: Die oberste Stufe (`TopLevel`, z. B. 7) ist ein Gitter von Wurzelknoten um den
  Spieler. Auf einer Planetenwelt muss `WorldWrap.PeriodChunks` durch 2^TopLevel teilbar sein (heute schon die
  Regel in `RingsFor`, nur strenger). Bei MapSize 100 (Periode 200 Chunks = 3.200 Blöcke) ist bei Level 3 Schluss;
  für tiefere Levels muss die Periode auf ein Vielfaches gerundet werden (siehe Risiken).
- Zustand pro Knoten (CPU): `Missing → Requested → DataReady → Meshed → Resident`, dazu `Empty` (nur Luft) und
  `Full` (komplett verdeckt, z. B. tief im Fels). `Empty`/`Full` haben kein Mesh, belegen aber einen Tabelleneintrag,
  damit die Traversierung weiß, dass dort nichts fehlt.

### 2.2 Knotentabelle auf der GPU: flaches Node-Array ohne Zeiger

(Überarbeitet 2026-12-13 nach E's Vorgabe: kein `childBase`-Zeiger, keine 8er-Kinderblöcke.)

Der Baum wird nicht über Zeiger, sondern über **Adressrechnung** in einem flachen Array abgebildet:

- Pro Level gibt es einen festen Bereich im Array: ein **toroidales 3D-Gitter** der Größe `Nx × Ny × Nz` um die
  Kamera (wie eine Clipmap). Der Index eines Knotens ist reine Rechnung:

  ```
  index(L, x, y, z) = levelBase[L] + ((x mod Nx) * Ny + (y mod Ny)) * Nz + (z mod Nz)
  ```

  Kinder von (L, x, y, z) sind (L-1, 2x+dx, 2y+dy, 2z+dz), Eltern (L+1, x>>1, y>>1, z>>1). Kein Eintrag speichert
  einen Zeiger.
- Weil der Bildschirmfehler die Verfeinerung begrenzt, braucht jedes Level nur eine feste Zahl Knoten um die
  Kamera (in Knoten seines eigenen Levels gemessen ist der Radius auf allen Levels gleich). Beispiel: 32 × 16 × 32
  pro Level = 16.384 Einträge × 32 Byte = 512 KB, bei 8 Levels 4 MB. LOD0 bekommt ein eigenes, größeres Gitter
  passend zur Render-Distanz.
- Jeder Eintrag trägt seinen **Schlüssel** (gepackte Koordinate). Die Traversierung prüft `entry.key == erwartet`.
  Passt er nicht (Slot gehört noch einem alten Knoten oder ist leer), gilt das Kind als fehlend → Request.
  Bewegt sich die Kamera, überschreibt die CPU nur die Slots, die am Rand frei werden; nichts wird umsortiert.
- Planetenwelt: Die Schlüssel sind schon kanonisch (`ChunkCoord`). Ist die Periode eines Levels in Knoten kleiner
  als `Nx`/`Nz`, wird für dieses Level die Periode selbst als Gittergröße genommen, dann gibt es keine Kollision.

Eintrag `LodNode` (std430, 32 Byte, ersetzt den heutigen `ChunkTransform`, `gl_BaseInstance` = Array-Index).
Der Origin wird nicht mehr gespeichert, sondern aus dem Schlüssel berechnet (Koordinate × 16 × 2^L; die Wrap-Kopie
wählt der Shader ohnehin selbst):

```
uint key;          // gepackt: Level (4 Bit) + kanonische x/y/z, zur Gültigkeitsprüfung
uint flags;        // Smooth, Empty, Full, HasMesh, Refined im Vorframe (Hysterese), Sichtbar im Vorframe (Hi-Z)
uint meshRun;      // Index in die MeshRun-Tabelle, ~0 = kein Mesh
uint runCount;     // Anzahl Runs (untere 8 Bit), Rest frei
uint dirCounts[3]; // Faces je Richtung, 16 Bit pro Richtung (top|bottom, +Z|-Z, -X|+X), max. 2.048 je Richtung
uint reserved;
```

Die Start-Offsets der 6 Richtungsgruppen ergeben sich als Präfixsumme der Zähler. `hiddenOctants`, `lastUsed`
und das Sichtbarkeitsbit stehen in einem zweiten, parallelen Array (`NodeFrameState`, 8 Byte pro Knoten), das nur
der Compute-Shader schreibt. So bleibt die Haupttabelle für den Shader read-only, und die CPU liest für die LRU nur
das kleine Array zurück.

- **MeshRun-Tabelle:** Ein Mesh kann über mehrere Runs in mehreren Slabs liegen (`Allocation.Runs`). Die Tabelle
  hält diese Runs; der Knoten zeigt auf den ersten Run plus Anzahl. Empfehlung: Runs behalten.
- Upload: Änderungen an der Tabelle laufen über den vorhandenen `StagingRing`/`GlStagingBuffer`
  (`CopyTo` ins Tabellen-SSBO), nie per `BufferSubData` mitten im Frame.

### 2.3 Faces nach Richtung sortiert, Richtungen pro Knoten überspringen

(Neu 2026-12-13 nach E's Vorgabe.)

- Der CPU-Mesher speichert die Faces eines Chunks **nach Richtung gruppiert** (top, bottom, +Z, -Z, -X, +X) und
  merkt sich die Start-Offsets der 6 Gruppen. Der Prototyp `BitmaskLod0Mesher` (Abschnitt 2.10) macht das schon:
  Er erzeugt die Faces ohnehin Richtung für Richtung, die Sortierung kostet also nichts.
- Beim Zeichnen werden Gruppen übersprungen, die von der Kamera weg zeigen. Für einen Knoten mit AABB
  `[min, max]` und Zellgröße `s = 2^L` gilt konservativ:
  - `+X` überspringen, wenn `kamera.x <= min.x + s` (jede +X-Fläche liegt bei x ≥ min.x + s und zeigt weg),
  - `-X` überspringen, wenn `kamera.x >= max.x - s`, entsprechend für Y und Z.
  Steht die Kamera seitlich von einem Chunk, fallen so 3 von 6 Gruppen weg, im Mittel rund die Hälfte der Faces.
  Das spart echte Vertex-Shader-Arbeit, weil das heutige Backface-Culling erst nach dem Vertex-Shader greift.
- Die Wrap-Kopie (nächste Kopie zur Kamera) wird vor dem Test gewählt, sonst stimmt die Seite nicht.
- Kosten: Statt eines Draw-Befehls pro Run gibt es bis zu 3 pro Run (eine pro sichtbarer Gruppe). Weil die Befehle
  auf der GPU entstehen (2.4) und `MultiDrawArraysIndirectCount` sie in einem Aufruf abarbeitet, ist das billig.
  Eine Gruppe kann über eine Page-Grenze laufen; der Compute-Shader schneidet `[gruppenStart, gruppenEnde)` mit den
  Runs des Meshes.
- Das Oktanten-Ausblenden (`hiddenOctants`) bleibt im Vertex-Shader unverändert.
- Glatte Knoten (Surface Nets): Dreiecke haben keine feste Richtung. Sie werden beim Meshen nach dominanter
  Normalenachse in dieselben 6 Gruppen einsortiert. Übersprungen wird eine Gruppe dort nur, wenn die Kamera
  deutlich hinter der Ebene liegt (Normalenkegel bis 55° → Test mit Abstand statt `s`). Im Zweifel werden glatte
  Gruppen gezeichnet; das ist korrekt, nur weniger Ersparnis.

### 2.4 Traversierung, Frustum- und Hi-Z-Culling im Compute-Shader

Pro Frame, mit der **Spielerkamera** (nicht der F1-Debugkamera, siehe Projektregel aus PR #145). Frustum- und
Hi-Z-Occlusion-Culling laufen beide auf der GPU, die CPU macht pro Frame nichts mehr pro Knoten.

1. Startliste = die Wurzelknoten im Gitter des obersten Levels (Indizes berechnet, nicht gespeichert).
2. Ein Dispatch pro Level, von oben nach unten, Ping-Pong zwischen zwei Index-Queues mit Atomic-Counter,
   `glDispatchComputeIndirect` mit der Größe der vorherigen Queue. Bei 8 Levels sind das 8 kleine Dispatches.
3. Pro Knoten:
   - Schlüssel prüfen (`key == erwartet`), sonst gilt er als fehlend.
   - Wrap: nächste Kopie zur Kamera wählen (gleiche Rechnung wie `shader.vert`, `uWrapPeriod/uWrapCenter`).
   - **Frustum-Test** gegen die AABB (gleiche Ebenen wie `Frustum.cs`).
   - **Hi-Z-Test:** AABB auf den Bildschirm projizieren, Mip-Stufe der Tiefenpyramide wählen, in der das Rechteck
     höchstens 2×2 Texel abdeckt, die maximale Tiefe dort mit der nächsten Tiefe der AABB vergleichen. Verdeckt →
     weder zeichnen noch verfeinern (die Kinder sind auch verdeckt).
   - Bildschirmfehler: `sse = (zellgröße 2^L) / distanz * projektionsfaktor`. Ist `sse <= Schwelle` oder fehlen
     Kinder → **zeichnen**. Sonst → **verfeinern**.
   - Verfeinern pro Oktant: Kind vorhanden → Kind in die nächste Queue, Bit in `hiddenOctants` setzen. Kind fehlt →
     Elternknoten zeichnet diesen Oktanten selbst **und** Kind-Schlüssel in den Request-Buffer. Keine Löcher, kein
     Doppelzeichnen.
   - Zeichnen: Richtungsgruppen nach 2.3 auswählen, pro sichtbarer Gruppe und Run einen
     `DrawArraysIndirectCommand` in den Bereich seines Slabs schreiben (`atomicAdd` auf den Count),
     `baseInstance` = Knotenindex, `lastUsed = frame`.
4. Danach pro Slab `glMultiDrawArraysIndirectCount` (GL 4.6 Core, nicht indiziert wie heute). Die Umrechnung
   Records → Vertices (6 pro Face, 1,5 pro Smooth-Record) macht der Compute-Shader wie heute `ChunkCommandList.Add`.
5. **Zweiphasiges Hi-Z** (gegen Aufploppen bei schnellen Drehungen):
   a) Knoten, die im Vorframe sichtbar waren (Bit in `NodeFrameState`), nur mit Frustum testen und zeichnen.
   b) Tiefenpyramide aus diesem Tiefenbuffer bauen (Compute, Max-Reduktion pro Mip).
   c) Traversierung für alle übrigen Knoten mit Frustum + Hi-Z, Neu-Sichtbare nachzeichnen, Sichtbarkeitsbits für
      den nächsten Frame schreiben.
   Bei MSAA wird die Tiefe vorher aufgelöst; im PS1-Look (Retro-FBO) die Tiefe dieses FBOs.
6. Hysterese gegen Flackern: Verfeinern ab `sse > T`, zurück erst bei `sse < T * 0,8` (Bit „Refined im Vorframe“).

Reihenfolge: Die CPU sortiert heute front-to-back (`ChunkDrawList.Sort`) für Early-Z. Auf der GPU gibt es keine
Sortierung; Phase a) zeichnet die Verdecker zuerst, und Hi-Z verwirft den Rest, das ersetzt die Sortierung.
Wasser wird gedithert im selben Pass gezeichnet, das bleibt unproblematisch.

### 2.5 Rückkanal (Streaming)

- `RequestBuffer`: Counter + bis zu 4.096 Einträge `{ChunkCoord gepackt, Priorität (SSE)}`. Doppelte Einträge
  sind erlaubt, die CPU dedupliziert.
- Readback über einen persistent gemappten Buffer mit Fence, 2 bis 3 Frames Versatz (nie `glGetBufferSubData`
  blockierend).
- `LodResidency` (neu, CPU) sortiert nach Priorität und stellt Jobs in die vorhandene Background-Queue
  (`ChunkProvider.RequestChunkInBackground`, `FarPendingMeshRequests`, `FarUploadQueue` bleiben).
- Auslagerung: `lastUsed` wird alle ~0,5 s gelesen (nur die Slots, die die CPU als resident kennt). Knoten, die
  N Frames nicht benutzt wurden, kommen in eine LRU; ausgelagert wird nur unter Speicherdruck
  (`MeshPageAllocator.CanAllocate`, `MeshSlabBudget`) und nie ein Elternknoten, dessen Kinder noch gezeichnet werden.
- LOD0 bleibt zusätzlich vom `ChunkRequestor` (Ellipsoid um den Spieler) gesteuert, weil Kollision, Edits und
  Gameplay Blockdaten brauchen, egal wohin die Kamera schaut. LOD0-Knoten sind trotzdem Blätter im Baum und werden
  über denselben GPU-Pfad gezeichnet.

### 2.6 LOD-Daten aus den Kindern (Mipping)

Heute: Rauschen mit Schrittweite. Ziel: Ein Level-L-Knoten wird aus seinen 8 Kindern heruntergerechnet, sobald
die Kinder Daten haben. Damit sieht man Edits, Bäume und Strukturen auch in der Ferne.

- **Pro Zelle zwei Werte:** Block-ID (`ushort`, wie heute) und Belegungsanteil (`byte` 0..255 = Anteil fester
  Zellen unter ihr).
  - Block-ID: häufigster nicht-Luft-Block der 2×2×2 Kindzellen, bevorzugt sichtbare Oberflächenblöcke
    (Gras schlägt Stein, wenn darüber Luft ist). So bleibt die Farbe der Landschaft erhalten.
  - Belegung: Mittelwert der Kinder. Der glatte Mesher (`SurfaceNets`) läuft dann auf `0,5 - belegung` statt auf der
    Dichte. Damit bleibt die glatte Optik von PR #177, berücksichtigt aber Edits und Bäume.
- **Zwei Herkünfte pro Knoten:**
  - *gemippt*: Kinder hatten echte Daten (Gegend wurde besucht/generiert).
  - *synthetisch*: direkt aus dem Generator mit Schrittweite, also der heutige Code, als Fallback für Gegenden,
    die nie auf LOD0 generiert wurden. Ein Knoten kann von synthetisch auf gemippt wechseln, wenn später Kinder
    entstehen. Optional (Einstellung) generiert ein Hintergrund-Job LOD0 nur zum Mippen, ohne Mesh, um auch
    unbesuchte Gegenden mit Bäumen zu füllen. Das ist teuer (8^L LOD0-Chunks pro Knoten) und nur mit Disk-Cache
    sinnvoll.
- **Edits nach oben propagieren:** `ChunkData.SetBlock` markiert den Chunk; ein `LodDirtyTracker` markiert alle
  Vorfahren, entprellt (z. B. 1 s), und baut sie neu. Pro Level nur die eine betroffene Zelle neu zu mippen reicht,
  das Remeshing betrifft dann den Knoten und seine 26 Nachbarn auf dem Level (wie heute bei LOD0).
- **Rand für das Meshing:** Gemippte Knoten brauchen wie LOD0 die Nachbarn zum Meshen (blocky: Face-Culling,
  smooth: 1 Zelle Rand für 18³ Samples). Die heutigen glatten Chunks meshen ohne Nachbarn, weil sie den Rand selbst
  aus dem Rauschen samplen. Für synthetische Knoten bleibt das so.

### 2.7 Disk-Cache

- `LodStore` neben `ChunkStore` im Weltordner (`world-<seed>-<hash>/lod/`). Der Hash des Weltgraphen steckt schon im
  Ordnernamen, ein geänderter Graph invalidiert damit automatisch.
- Regionsdateien: ein File pro Level und 8×8×8 Knoten, Einträge komprimiert (eingebautes `ZLibStream`/`Brotli`,
  keine neue Abhängigkeit; LZ4/ZSTD erst, wenn messbar nötig). Palette nach Blocknamen wie `ChunkStore`, damit sich
  verschiebende Block-IDs nichts kaputt machen.
- Versionsfeld im `world.json` (`WorldManifest`, PR #151): `lodFormat`. Bei anderer Version wird der Cache verworfen.
- Gespeichert werden Daten (Blöcke + Belegung), keine Meshes. Meshes sind schnell gebaut und hängen am Shaderformat.

### 2.8 Nähte zwischen Levels

Durch das Oktanten-Prinzip überlappen sich Levels nie, aber an der Grenze zwischen fein und grob passt die
Geometrie nicht exakt.

- **Blocky Levels (LOD0/LOD1):** Spalten sind selten und klein. Lösung: Skirts, also an den 6 Chunk-Außenseiten
  die Seitenflächen von Zellen mit fester Füllung immer erzeugen, wenn der Nachbar ein anderes Level haben *könnte*
  (am Chunkrand ohne Face-Culling gegen den Nachbarn). Kostet ein paar Prozent Faces.
- **Glatte Levels:** Skirts pro Randkante des Surface-Nets-Meshes: Randvertex um 1 bis 2 Zellen entlang der
  negativen Normalen (oder nach unten) verschieben und als Streifen schließen. Einfach, robust, im Dunst kaum
  sichtbar. Transvoxel passt zu Marching Cubes, nicht zu Surface Nets; das Gegenstück wäre Naht-Stitching mit
  Nachbardaten des anderen Levels. Empfehlung: erst Skirts, Stitching nur, wenn es in E's Screenshots stört.
- Skirts werden beim Meshen gebaut, nicht im Shader. Der Shader blendet sie für Oktanten aus, die ein Kind zeichnet
  (Skirt-Records bekommen ihren Oktanten wie normale Faces).

### 2.9 Planetenwelt (Wrap-around)

- Schlüssel bleiben kanonisch (`ChunkCoord`-Konstruktor), Eltern via `ParentOf` re-kanonisieren auf ihrem Level.
- Der Compute-Shader wählt pro Knoten die nächste Kopie wie `shader.vert`. Der Abstand für SSE und Frustum muss mit
  dieser Kopie gerechnet werden.
- Bedingung: Periode in Chunks durch 2^TopLevel teilbar. Heute fällt `RingsFor` Levels weg, die nicht passen.
  Beim Octree besser: Periode beim Anlegen der Welt auf ein Vielfaches von 2^TopLevel runden
  (`WorldWrap.PeriodForMapSize`), sonst gibt es auf kleinen Planeten keine hohen Levels.
- Die Blend-Zone (letzte 16 Chunks vor der Grenze, `WorldWrap.BlendWeight`) betrifft nur den Generator und gilt für
  gemippte Daten automatisch, weil die aus LOD0 kommen.

### 2.10 Mehrspieler

- Clients generieren Terrain selbst aus dem Seed, der Server schickt nur Edits (`ServerBlocks`, Late-Joiner bekommen
  alle Edits). Das passt gut: Jeder Client mippt lokal.
- Neu nötig: Edits weit weg vom Spieler (andere Spieler) müssen die LOD-Vorfahren markieren, obwohl LOD0 dort nicht
  geladen ist. `LodDirtyTracker` nimmt dafür auch Weltkoordinaten von `NetworkClient` an; der Neubau generiert den
  LOD0-Chunk dann kurz ohne Mesh, wendet die Edits an und mippt.
- Der dedizierte Server (`EdwinCraft.Server`) braucht keine LODs. Die LOD-Klassen gehören deshalb in Core (Daten,
  Mippen, Store), der GPU-Teil in `EdwinCraft/Graphics`.
- Wenn später Chunk-Transfers kommen (networking-plan, `ClientChunks`), können gemippte Knoten genauso übertragen
  werden; das ist kein Teil dieses Plans.

### 2.11 Bitmasken-Meshing (gemessen 2026-12-13)

(Nachtrag 2026-12-15: übernommen. `Lod0Mesher` und `CoarseLodMesher` arbeiten jetzt mit Bitmasken, der Prototyp ist
entfernt. Auf E's Ryzen 9 7900X: gefrorenes Terrain 15,8 → 5,1 µs.)

E's Frage: Wäre Chunk-Meshing mit Bitmasken schneller? **Ja, deutlich.** Prototyp `BitmaskLod0Mesher`
(`EdwinCraft.Core/Terrain/Meshing/BitmaskLod0Mesher.cs`, noch nicht im Spiel benutzt):

- Pro (x, y)-Zeile des Chunks plus 1 Zelle Rand (18 × 18 Zeilen) drei 18-Bit-Masken entlang z: Luft, AO-Verdecker,
  durchsichtig. Weil die 16 Blöcke einer Zeile im Speicher hintereinander liegen (`x*256 + y*16 + z`), liefert ein
  einziger 16-Lane-Vektorvergleich die Luftbits einer ganzen Zeile.
- Sichtbare Faces einer Richtung sind dann eine Bitoperation pro Zeile, z. B. +Y: `~luft[x,y] & luft[x,y+1]`,
  +Z: `~luft & (luft >> 1)`. Gesetzte Bits werden mit Trailing-Zero-Count abgelaufen.
- AO liest die Verdecker-Bits statt der Block-Arrays, also keine Verzweigung mehr in Nachbarchunks.
- Glas/Wasser (durchsichtig, Faces nur zu einer anderen Sorte) und Laternenlicht werden unterstützt.
- Die Faces kommen **nach Richtung gruppiert** mit Offsets heraus (`DirectionStart`), wie in 2.3 gebraucht.
- Test `BitmaskMeshingTests`: exakt dieselben Faces (gleiche Records inkl. AO, Licht, Textur) wie `Lod0Mesher`, auf
  zufälligem Gelände mit und ohne Glas, Wasser und Laternen. Alle 1.134 Tests grün.

Messung mit der vorhandenen Benchmark-Suite (`mesh/*` gegen die neue Familie `mesh-bitmask/*`, gleiche Fixtures,
BenchmarkDotNet Measure-Job, Cloud-Container Xeon 2,3 GHz, also nur als Verhältnis aussagekräftig):

| Fixture | `Lod0Mesher` | `BitmaskLod0Mesher` | Faktor |
|---|---:|---:|---:|
| frozen-terrain (echtes Gelände) | 20,6 µs | 7,8 µs | **2,6×** |
| occluded-solid (voll, Nachbarn voll) | 16,5 µs | 5,2 µs | 3,2× |
| exposed-solid | 71,8 µs | 33,9 µs | 2,1× |
| floor | 41,8 µs | 23,6 µs | 1,8× |
| checkerboard (Worst Case) | 290,5 µs | 173,8 µs | 1,7× |
| allocated-air / null-air | 2,3 µs / 0,11 µs | 2,5 µs / 0,13 µs | gleich |

Wo noch Luft ist: Bei vielen Faces dominiert jetzt die Arbeit pro Face (AO-Bits, Textur-Lookup, `List.Add`). AO
ließe sich auch zeilenweise mit Bitoperationen rechnen, und die Faces könnten direkt in einen Span geschrieben
werden. Greedy Meshing (Flächen zusammenfassen) ginge mit denselben Masken, passt aber nicht zum heutigen Format
(1 Face = 1 Block, AO pro Ecke, Textur pro Block) und ist deshalb nicht Teil des Plans.

Empfehlung: `BitmaskLod0Mesher` als Ersatz für `Lod0Mesher` übernehmen (eigener PR, Phase 1b), danach dieselbe Technik
für `CoarseLodMesher` (gleiches Datenformat, ohne AO, also noch einfacher).

---

## 3. Phasen

Jede Phase ist ein eigener PR, lauffähig und messbar. Bis Phase 4 fertig ist, bleibt der alte Ring-Pfad per
Einstellung `LodMode = Rings | Octree` (Standard `Rings`) erhalten, damit A/B-Vergleiche auf E's GPU möglich sind.

### Phase 0: Messen und Vorbereiten

- GPU-Zeitmessung für den Terrain-Pass (`GL_TIME_ELAPSED`-Queries, doppelt gepuffert) und CPU-Zeit von
  `Renderer.Render` getrennt nach Upload, Culling/Liste, Draw. Anzeige im Overlay.
- Frame-Benchmark-Workload "Fernflug" (hoch fliegen, weit schauen) in `EdwinCraft.Benchmarks`, damit es eine Basis gibt.
- Dateien: `EdwinCraft/Graphics/Renderer.cs`, `EdwinCraft/Diagnostics/*`, `EdwinCraft.Benchmarks/Workloads/*`,
  `docs/benchmarking.md`.
- Hinweis: Im Cloud-Container gibt es nur llvmpipe; aussagekräftige Zahlen kommen nur von E's PC.

### Phase 1: Octree-Modell und Bildschirmfehler-Auswahl auf der CPU

Ziel: Die Ringe durch eine echte Octree-Auswahl ersetzen, noch ohne GPU-Traversierung. Das ist der Teil, an dem
sich die Logik (Nesting, Wrap, Hysterese, Residenz) testen lässt, ohne mit Shadern zu debuggen.

- Neu (Core): `Terrain/Lod/LodNode.cs` (Zustand, Flags), `Terrain/Lod/LodTree.cs` (Knoten nach `ChunkCoord`,
  Kinder, Wurzelgitter), `Terrain/Lod/LodSelector.cs` (SSE-Traversierung auf der CPU, gibt Draw-Liste +
  Hidden-Masks + Requests zurück, exakt die Logik, die später in den Shader wandert).
- Ersetzt: `LodRingRequestor` → `LodResidency` (fordert an, was der Selector anfragt; entlädt per LRU statt per
  "Ring verlassen"). `LodRing.Calculate`, `NestedRadius`, `CoveredByInner` fallen im Octree-Modus weg;
  `ParentOf`, `Children`, `ResidentChildMask` bleiben (in `LodTree` verschoben).
- `Renderer.Render`: im Octree-Modus kommt die Draw-Liste vom Selector statt aus `GetRenderSnapshot` + Frustum +
  `ResidentChildren`.
- Einstellungen: `Lod1Distance` wird zu `LodDetail` (Pixel-Fehler-Schwelle), `LodLevels`/`MaxLodLevels` auf 6–8.
  Nebel/Far-Plane (`OuterEdgeBlocks`, `FarPlaneFor`) aus der Größe des Wurzelgitters ableiten.
- Tests: `LodRingTests` → `LodSelectorTests` (nie Überlappung, nie Loch bei fehlenden Kindern, Wrap über die Grenze,
  Hysterese), Benchmark `RequestorBenchmarks` anpassen.

### Phase 1b: Bitmasken-Mesher und Faces nach Richtung (gebaut, bis auf `SurfaceNets`)

- `BitmaskLod0Mesher` ersetzt `Lod0Mesher` (Prototyp und Test sind fertig, siehe 2.11), danach dieselbe Technik in
  `CoarseLodMesher`. `SurfaceNets` sortiert Dreiecke nach dominanter Normalenachse in die 6 Gruppen.
- `BaseMesher` bekommt `DirectionStart` für alle Mesher, `GlChunkMesh` speichert die 6 Zähler.
- Schon im heutigen CPU-Renderer nutzbar: `ChunkCommandList.Add` erzeugt pro sichtbarer Richtungsgruppe einen Befehl
  statt einem pro Run (Test aus 2.3). So lässt sich der Gewinn auf E's GPU messen, bevor der Compute-Pfad existiert.
- `MeshSnapshotTests` (Golden-Geometrie) prüfen die Face-Menge sortiert, weil sich nur die Reihenfolge ändert.

### Phase 2: LOD-Daten aus Kindern und Disk-Cache

- Neu (Core): `Terrain/Lod/LodMipper.cs` (8 × 16³ → 16³, Block-ID + Belegung), `Terrain/Lod/LodDirtyTracker.cs`,
  `Terrain/Persistence/LodStore.cs`.
- Geändert: `ChunkData` (optionales `byte[] Occupancy`, Herkunft synthetisch/gemippt), `ChunkLoadOrGenerateJob`
  (Reihenfolge: LodStore → mippen, wenn Kinder da → Generator), `TerrainGenerator.GenerateSmoothChunk` (bleibt als
  synthetischer Fallback), `SurfaceNets` (Eingabe Belegung statt Dichte, Rand aus Nachbarn), `SmoothLodMesher`
  (braucht jetzt Nachbarn für gemippte Knoten), `CoarseLodMesher` (unverändert bis auf Skirts in Phase 6),
  `WorldManifest` (`lodFormat`), `ChunkProvider.SaveEditedChunks`/`DetachStore` (LOD-Store mitspeichern).
- Mehrspieler: `NetworkClient` meldet empfangene Edits an `LodDirtyTracker`.
- Tests: Mipping deterministisch, Edit unten → Vorfahren ändern sich, Store-Roundtrip, Palette bei verschobenen IDs.

### Phase 3: Flaches Node-Array und GPU-Frustum-Culling (gebaut)

Die CPU entscheidet noch, *welche* Knoten in Frage kommen (Phase-1-Selector), schreibt sie aber schon in das flache
Node-Array (2.2). Die Pro-Frame-Schleife über alle Chunks fällt weg:

- Neu: `EdwinCraft.Core/Terrain/Lod/LodGrid.cs` (toroidale Indexrechnung pro Level, testbar ohne GL),
  `EdwinCraft/Graphics/Shader/cull.comp` (Frustum je Knoten, Wrap-Kopie, Richtungsgruppen, schreibt Befehle + Count je Slab),
  `EdwinCraft/Graphics/Chunks/GlLodCuller.cs`.
- Geändert: `GlChunkMeshFactory` (`ChunkTransform` → `LodNode`, MeshRun-Tabelle, Befehlsbuffer pro Slab mit
  Count), `GlMeshSlab.Draw` → `MultiDrawArraysIndirectCount`, `ChunkCommandList` entfällt im Octree-Modus,
  `ChunkDrawList` (Sortierung) entfällt, `FrameCoverage` (Benchmark-Zählung lief über die CPU-Schleife) braucht
  einen GPU-Zähler oder läuft nur im Ring-Modus, `ShaderManager` (Compute-Programme laden, Shader-Glob aus PR #163).
- Debug: F9-Wireframe und F10-Chunkgrenzen weiter funktionsfähig; neue Debug-Ansicht "Level einfärben".

### Phase 4: Volle GPU-Traversierung mit Request-Buffer

- Neu: `lod_traverse.comp` (Level-Dispatches, Queues, SSE, Hidden-Octants, Requests, `lastUsed`),
  `GlLodTraversal.cs`, `GlReadbackRing.cs` (persistent gemappt, Fences).
- Geändert: `LodResidency` liest Requests und `lastUsed` statt den CPU-Selector zu fragen. Der CPU-Selector bleibt
  als Referenz für Tests und als Fallback (Einstellung), falls ein Treiber Probleme macht.
- `GlChunkMeshFactory.SetHiddenOctants` entfällt (schreibt der Shader in `NodeFrameState`).
- Test: CPU-Selector und GPU-Traversierung auf derselben Szene vergleichen (Readback der Draw-Liste in einem
  Debug-Modus), auch im Container mit llvmpipe möglich.

### Phase 5: Hi-Z-Occlusion-Culling auf der GPU (gebaut)

- Zweiphasig wie in 2.4 Punkt 5 beschrieben: Vorframe-Sichtbare zeichnen, Tiefenpyramide bauen (Compute,
  Max-Reduktion pro Mip), Rest gegen die Pyramide testen und nachzeichnen.
- Dateien: `hiz_build.comp`, `GlHiZ.cs`, Erweiterung von `lod_traverse.comp`, `Renderer.cs`, `Passes/*`.
- Kann auch schon nach Phase 3 kommen (dann im Culling-Shader statt in der Traversierung).

### Phase 6: Nähte

- Skirts für blocky (`CoarseLodMesher`, optional `Lod0Mesher` am Rand zu LOD1) und glatte Meshes (`SurfaceNets`).
- Prüfen mit Screenshots aus der F1-Debugkamera an Levelgrenzen (Wireframe an).

### Phase 7: Aufräumen

- Ring-Modus entfernen, sobald E den Octree-Modus auf seinem PC für gut befindet: `LodRing` (bis auf Hilfen),
  `LodRingRequestor`, `ChunkDrawList`, `ChunkCommandList`, Einstellung `Lod1Distance`, zugehörige Tests.
- Doku: `Documentation.md`, `AGENTS.md`, diese Datei auf "umgesetzt" setzen.

---

## 4. Risiken und offene Fragen

| Risiko | Wirkung | Gegenmaßnahme |
|---|---|---|
| Readback-Latenz (2–3 Frames) | Kinder kommen leicht verzögert, kurz grobe Darstellung | ist so gewollt (Eltern zeichnen), Priorität nach SSE |
| Treiber-Unterschiede bei Compute/`IndirectCount` | Fehler nur auf bestimmten GPUs | CPU-Selector als Fallback-Einstellung behalten |
| Kein echtes GPU-Testen im Container (llvmpipe) | Performance nur auf E's PC messbar | Korrektheit im Container (Readback-Vergleich), Zahlen von E |
| Kleine Planeten (Periode nicht durch 2^TopLevel teilbar) | wenige Levels | Periode beim Weltanlegen runden; ändert bestehende Welten → nur für neue Welten oder per `world.json`-Version |
| Mipping-Kosten für unbesuchte Gegenden | Bäume fehlen dort in der Ferne | synthetischer Fallback, optionaler Hintergrund-Generator mit Cache |
| Toroidales Gitter pro Level zu klein (Kamera springt, z. B. Teleport) | Slots werden überschrieben, kurz grobe Darstellung | Gittergröße aus SSE-Schwelle ableiten, bei Teleport Level-Bereiche neu füllen |
| Speicher des Node-Arrays bei 8 Levels | ca. 4 MB plus LOD0-Gitter | unkritisch; `Empty`/`Full`-Knoten haben kein Mesh |
| Mehr Draw-Befehle durch Richtungsgruppen | bis 3× so viele Befehle | GPU-erzeugt und per `IndirectCount` in einem Aufruf, Messung in Phase 1b |
| Front-to-back-Sortierung fällt weg (AGENTS.md verlangt sie heute pro Slab) | mehr Overdraw | Hi-Z (Phase 5), grob→fein-Reihenfolge; Regel in AGENTS.md für den Octree-Modus anpassen, wenn E zustimmt |
| Debugkamera F1 | darf Auswahl nicht beeinflussen | Traversierung immer mit Spielerkamera-Uniforms, Zeichnen mit View-Kamera |
| Smooth-Mesher braucht Nachbarn | langsamerer Aufbau als heute | synthetische Knoten bleiben nachbarlos; nur gemippte warten |
| `ChunkCoord` 16 Bit pro Achse | Ende bei ±524.288 Blöcken | reicht (MapSize max 500 Chunks), erst bei größeren Welten anfassen |
| Mehrspieler-Edits weit weg | LOD veraltet | `LodDirtyTracker` nimmt Netzwerk-Edits an |

Offene Fragen an E:

1. Sollen unbesuchte Gegenden in der Ferne Bäume zeigen (teurer Hintergrund-Generator) oder reicht der
   synthetische Fallback ohne Bäume, bis man dort war?
2. Wie weit soll man maximal sehen (bestimmt `TopLevel`, z. B. Level 7 = 2.048 Blöcke pro Knoten)?
3. Ab welchem Level glatt statt blocky? Entschieden (E, 2026-12-16): Blöcke bis LOD3, glatt ab LOD4.
4. Darf eine neue Welt eine leicht größere Planetenperiode bekommen, damit alle Levels passen?

---

## 5. Empfohlene Reihenfolge und Aufwand (grob)

1. Phase 1b (Bitmasken-Mesher + Richtungsgruppen): klein, sofort messbar, unabhängig vom Rest. 1–2 PRs.
2. Phase 0 + 1 zusammen (CPU-Octree, SSE): größter Logik-Umbau, gut testbar. Ca. 2 PRs.
3. Phase 2 (Mipping + Store): bringt den sichtbarsten Gewinn (Edits und Bäume in der Ferne). Ca. 2 PRs.
4. Phase 3 (flaches Node-Array + GPU-Frustum-Culling): entlastet die CPU spürbar, geringes Risiko. 1 PR.
5. Phase 4 (GPU-Traversierung): der eigentliche Voxy-Schritt, baut auf 1 und 3 auf. 1–2 PRs.
6. Phase 6 (Skirts) kann jederzeit nach Phase 1 eingeschoben werden, wenn die Spalten stören.
7. Phase 5 (Hi-Z) direkt nach Phase 3 oder 4, sobald die GPU-Befehle stehen.
