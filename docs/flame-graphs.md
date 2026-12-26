# Flame graphs

`flame.ps1` records the running game and opens a page that shows where CPU time, memory, GPU time and graphics memory go.

1. Start the game as always (a Release build) and load a world. Keep the frame rate cap or VSync on.
2. Run `./flame.ps1` in the repository folder, on Linux `dotnet run -c Release --project tools/FlameGraphs`.
3. Press Enter there, go back to the game and play until the 20 seconds are over. The game then stops for a moment while its objects are counted.

The page and one text file per graph (`*.folded`, which speedscope.app and other programs read) are in
`artifacts/flame-graphs/<time>`, with the raw recording `recording.nettrace` (PerfView, Visual Studio).

| Option | Meaning |
|---|---|
| `--seconds 20` | Length of the recording, 1 to 300 |
| `--now` | Start at once instead of waiting for Enter |
| `--note "text"` | Shown on the page, such as the settings used |
| `--output folder` | Another folder |
| `--pid N` | Which game, when several run |
| `--no-browser` | Do not open the page |

## What the graphs show

- **CPU**: samples of the call stacks of all .NET threads, about 1,000 per second. Waiting is left out: by the name of
  the method that waits (`CallStacks.Waits`). A new kind of waiting shows up as `nativer Code` and belongs in that list.
  Threads of the driver are not seen; the CPU time of the whole program, from the system, is at the top of the page.
- **RAM**: every live object, below its nearest owner. Beside it the garbage collector's free space, what the game holds
  for the card, and on Linux the libraries by file. On Windows the libraries are part of the rest.
- **RAM: Anforderungen**: who asks for new objects. One sample for each 100 KB.
- **GPU**: time stamps around the parts of a frame (`Gpu.Measure`), averaged over all frames. On the box of a frame's
  part what remains without a part of its own.
- **VRAM**: every buffer and texture by the source file that made it (`GpuMemory.Uses`). What the driver counts beyond
  that is a box of its own.

## In the code

`ProfileEvents` sends the GPU times and the memory list, only while a recording runs. To measure another part of the frame:
`using (_gpu.Measure("Name")) ...`; parts may lie in each other. `Gpu.MemoryParts` splits up the memory of one class.
Memory needs nothing: the compiler fills in who asked. A helper that makes buffers for others passes `madeIn` on.

Recording costs time itself, mostly the call stacks. Compare parts of one recording, or recordings with each other; for
exact times use [benchmarking.md](benchmarking.md).
