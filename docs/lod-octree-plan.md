# Umbauplan: Cubic-Chunk-Octree mit GPU-gesteuerter LOD-Auswahl (Voxy-Stil)

Status: Plan, noch nicht umgesetzt (2026-12-11, Stand `main` 4ba16c7). Nichts in diesem Dokument ist gebaut.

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
| Glatte Fernterrain-Meshes | `SurfaceNets`, `ChunkData.SmoothTriangles`, Flag-Bit 0 | vorhanden (ab LOD2) |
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

### 2.2 Knotentabelle auf der GPU

Neue Struktur `LodNode` (std430, 32 Byte, damit sie den heutigen `ChunkTransform` ersetzt):

```
ivec3 origin;       // ganze Blöcke, wie heute (kamera-relativ exakt)
uint  levelFlags;   // Level (4 Bit), Smooth, Empty, Full, HasMesh, ChildrenComplete
uint  childBase;    // Index des ersten von 8 Kindern (Kinder liegen als 8er-Block zusammen), ~0 = keine
uint  meshRun;      // Index in die MeshRun-Tabelle (Slab, erste Page, Anzahl Records), ~0 = kein Mesh
uint  hiddenOctants;// schreibt jetzt der Compute-Shader, nicht mehr die CPU
uint  lastUsed;     // Frame-Nummer, schreibt der Compute-Shader (für LRU)
```

- **Stabile IDs:** Der Slot-Allocator in `GlChunkMeshFactory` (`_freeSlots`) wird zu einem `NodeSlotAllocator`,
  der Kinder immer als zusammenhängenden 8er-Block vergibt. Ein Slot ändert sich nie, solange der Knoten lebt,
  damit muss beim Bewegen nichts umsortiert werden.
- **MeshRun-Tabelle:** Ein Mesh kann heute über mehrere Runs in mehreren Slabs liegen (`Allocation.Runs`). Die
  Tabelle hält diese Runs; ein Knoten zeigt auf seinen ersten Run plus Anzahl. Einfacher wäre "ein Mesh = ein Run",
  das kostet aber Verschnitt. Empfehlung: Runs behalten.
- Upload: Änderungen an der Tabelle laufen über den vorhandenen `StagingRing`/`GlStagingBuffer`
  (`CopyTo` ins Tabellen-SSBO), nie per `BufferSubData` mitten im Frame.

### 2.3 Traversierung im Compute-Shader

Pro Frame, mit der **Spielerkamera** (nicht der F1-Debugkamera, siehe Projektregel aus PR #145):

1. Startliste = alle residenten Wurzelknoten (CPU schreibt sie bei Bewegung, das sind wenige Hundert).
2. Ein Dispatch pro Level, von oben nach unten, Ping-Pong zwischen zwei Queues mit Atomic-Counter,
   `glDispatchComputeIndirect` mit der Größe der vorherigen Queue. Bei 8 Levels sind das 8 kleine Dispatches.
3. Pro Knoten:
   - Wrap: nächste Kopie zur Kamera wählen (gleiche Rechnung wie `shader.vert`, `uWrapPeriod/uWrapCenter`).
   - Frustum-Test gegen die AABB (gleiche Ebenen wie `Frustum.cs`).
   - Optional Hi-Z-Test (Phase 5).
   - Bildschirmfehler: `sse = (zellgröße 2^L) / distanz * projektionsfaktor`. Ist `sse <= Schwelle` oder hat der
     Knoten keine vollständigen Kinder → **zeichnen**. Sonst → **verfeinern**.
   - Verfeinern pro Oktant: Kind resident → Kind in die nächste Queue, Bit in `hiddenOctants` des Elternknotens
     setzen. Kind fehlt → Elternknoten zeichnet diesen Oktanten selbst (Bit bleibt 0) **und** Kind-Key in den
     Request-Buffer schreiben. Das ist genau unser heutiges Oktanten-Ausblenden, nur auf der GPU: keine Löcher,
     kein Doppelzeichnen.
   - Zeichnen: Für jeden Run des Meshes einen `DrawArraysIndirectCommand` in den Befehlsbereich seines Slabs
     schreiben (`atomicAdd` auf den Count des Slabs), `baseInstance` = Knoten-Slot. `lastUsed = frame`.
4. Danach pro Slab `glMultiDrawArraysIndirectCount` (GL 4.6 Core, nicht-indizierte Variante, weil wir heute
   schon ohne Indexbuffer zeichnen). Die Records-zu-Vertices-Umrechnung (6 pro Face, 1,5 pro Smooth-Record) macht
   der Compute-Shader genau wie heute `ChunkCommandList.Add`.
5. Hysterese gegen Flackern: Verfeinern ab `sse > T`, zurück erst bei `sse < T * 0,8`. Dafür braucht der Shader
   das Ergebnis des Vorframes (1 Bit pro Knoten in `levelFlags`).

Reihenfolge: Die CPU sortiert heute front-to-back (`ChunkDrawList.Sort`) für Early-Z. Auf der GPU gibt es keine
Sortierung; die Traversierung von grob nach fein plus Hi-Z ersetzt das zum großen Teil. Wasser wird heute
gedithert im selben Pass gezeichnet, das bleibt unproblematisch.

### 2.4 Rückkanal (Streaming)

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

### 2.5 LOD-Daten aus den Kindern (Mipping)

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

### 2.6 Disk-Cache

- `LodStore` neben `ChunkStore` im Weltordner (`world-<seed>-<hash>/lod/`). Der Hash des Weltgraphen steckt schon im
  Ordnernamen, ein geänderter Graph invalidiert damit automatisch.
- Regionsdateien: ein File pro Level und 8×8×8 Knoten, Einträge komprimiert (eingebautes `ZLibStream`/`Brotli`,
  keine neue Abhängigkeit; LZ4/ZSTD erst, wenn messbar nötig). Palette nach Blocknamen wie `ChunkStore`, damit sich
  verschiebende Block-IDs nichts kaputt machen.
- Versionsfeld im `world.json` (`WorldManifest`, PR #151): `lodFormat`. Bei anderer Version wird der Cache verworfen.
- Gespeichert werden Daten (Blöcke + Belegung), keine Meshes. Meshes sind schnell gebaut und hängen am Shaderformat.

### 2.7 Nähte zwischen Levels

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

### 2.8 Planetenwelt (Wrap-around)

- Schlüssel bleiben kanonisch (`ChunkCoord`-Konstruktor), Eltern via `ParentOf` re-kanonisieren auf ihrem Level.
- Der Compute-Shader wählt pro Knoten die nächste Kopie wie `shader.vert`. Der Abstand für SSE und Frustum muss mit
  dieser Kopie gerechnet werden.
- Bedingung: Periode in Chunks durch 2^TopLevel teilbar. Heute fällt `RingsFor` Levels weg, die nicht passen.
  Beim Octree besser: Periode beim Anlegen der Welt auf ein Vielfaches von 2^TopLevel runden
  (`WorldWrap.PeriodForMapSize`), sonst gibt es auf kleinen Planeten keine hohen Levels.
- Die Blend-Zone (letzte 16 Chunks vor der Grenze, `WorldWrap.BlendWeight`) betrifft nur den Generator und gilt für
  gemippte Daten automatisch, weil die aus LOD0 kommen.

### 2.9 Mehrspieler

- Clients generieren Terrain selbst aus dem Seed, der Server schickt nur Edits (`ServerBlocks`, Late-Joiner bekommen
  alle Edits). Das passt gut: Jeder Client mippt lokal.
- Neu nötig: Edits weit weg vom Spieler (andere Spieler) müssen die LOD-Vorfahren markieren, obwohl LOD0 dort nicht
  geladen ist. `LodDirtyTracker` nimmt dafür auch Weltkoordinaten von `NetworkClient` an; der Neubau generiert den
  LOD0-Chunk dann kurz ohne Mesh, wendet die Edits an und mippt.
- Der dedizierte Server (`EdwinCraft.Server`) braucht keine LODs. Die LOD-Klassen gehören deshalb in Core (Daten,
  Mippen, Store), der GPU-Teil in `EdwinCraft/Graphics`.
- Wenn später Chunk-Transfers kommen (networking-plan, `ClientChunks`), können gemippte Knoten genauso übertragen
  werden; das ist kein Teil dieses Plans.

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

### Phase 3: GPU-Culling (Zwischenschritt mit großem Gewinn bei kleinem Risiko)

Die CPU entscheidet noch, *welche* Knoten in Frage kommen (Phase-1-Selector), aber die Pro-Frame-Schleife über alle
Chunks fällt weg:

- Neu: `EdwinCraft/Graphics/Shader/cull.comp` (Frustum je Knoten, Wrap-Kopie, schreibt Befehle + Count je Slab),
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
- `GlChunkMeshFactory.SetHiddenOctants` entfällt (schreibt der Shader).
- Test: CPU-Selector und GPU-Traversierung auf derselben Szene vergleichen (Readback der Draw-Liste in einem
  Debug-Modus), auch im Container mit llvmpipe möglich.

### Phase 5: Hi-Z-Verdeckung

- Tiefenpyramide aus dem Tiefenbuffer (Compute, Max-Reduktion pro Mip).
- Zweiphasig wie bei Voxy/Nanite: (a) Knoten zeichnen, die im Vorframe sichtbar waren, (b) Pyramide bauen,
  (c) restliche Knoten gegen die Pyramide testen und nachzeichnen. Vermeidet Aufploppen bei schnellen Drehungen.
- Einschränkung: Bei MSAA braucht es einen aufgelösten Tiefenbuffer; im PS1-Look (Retro-FBO) die Tiefe dieses FBOs.
- Dateien: `hiz_build.comp`, `GlHiZ.cs`, `Renderer.cs`, `Passes/*`.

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
| Speicher der Knotentabelle bei 8 Levels | mehr Slots | `Empty`/`Full`-Knoten ohne Mesh, Tabelle wächst bei Bedarf (wie `_transforms` heute) |
| Front-to-back-Sortierung fällt weg (AGENTS.md verlangt sie heute pro Slab) | mehr Overdraw | Hi-Z (Phase 5), grob→fein-Reihenfolge; Regel in AGENTS.md für den Octree-Modus anpassen, wenn E zustimmt |
| Debugkamera F1 | darf Auswahl nicht beeinflussen | Traversierung immer mit Spielerkamera-Uniforms, Zeichnen mit View-Kamera |
| Smooth-Mesher braucht Nachbarn | langsamerer Aufbau als heute | synthetische Knoten bleiben nachbarlos; nur gemippte warten |
| `ChunkCoord` 16 Bit pro Achse | Ende bei ±524.288 Blöcken | reicht (MapSize max 500 Chunks), erst bei größeren Welten anfassen |
| Mehrspieler-Edits weit weg | LOD veraltet | `LodDirtyTracker` nimmt Netzwerk-Edits an |

Offene Fragen an E:

1. Sollen unbesuchte Gegenden in der Ferne Bäume zeigen (teurer Hintergrund-Generator) oder reicht der
   synthetische Fallback ohne Bäume, bis man dort war?
2. Wie weit soll man maximal sehen (bestimmt `TopLevel`, z. B. Level 7 = 2.048 Blöcke pro Knoten)?
3. Ab welchem Level glatt statt blocky (heute ab LOD2)? Mit Mipping wäre auch "blocky bis LOD3" machbar.
4. Darf eine neue Welt eine leicht größere Planetenperiode bekommen, damit alle Levels passen?

---

## 5. Empfohlene Reihenfolge und Aufwand (grob)

1. Phase 0 + 1 zusammen (CPU-Octree, SSE): größter Logik-Umbau, gut testbar. Ca. 2 PRs.
2. Phase 2 (Mipping + Store): bringt den sichtbarsten Gewinn (Edits und Bäume in der Ferne). Ca. 2 PRs.
3. Phase 3 (GPU-Culling): entlastet die CPU spürbar, geringes Risiko. 1 PR.
4. Phase 4 (GPU-Traversierung): der eigentliche Voxy-Schritt, baut auf 1 und 3 auf. 1–2 PRs.
5. Phase 6 (Skirts) kann jederzeit nach Phase 1 eingeschoben werden, wenn die Spalten stören.
6. Phase 5 (Hi-Z) zuletzt, weil der Nutzen erst mit weiter Sicht und vielen Levels groß wird.
