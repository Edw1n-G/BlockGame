using System.Diagnostics;
using System.Diagnostics.Tracing;
using Microsoft.Diagnostics.NETCore.Client;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.EventPipe;
using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Clr;

namespace EdwinCraft.FlameGraphs;

/// <summary>Everything the page shows.</summary>
internal sealed record Recording(string Machine, string Card, bool CardHasMemory, double Seconds, int Frames, double CpuSeconds,
    double MainWaitShare, Flame Cpu, Flame Ram, Flame Allocations, Flame Gpu, Flame Vram);

/// <summary>
/// Records a running game from outside, through the runtime's diagnostics port: samples of all call stacks, allocations and the
/// game's own events (<c>ProfileEvents</c>), then one picture of the heap. The game need not be started in a special way.
/// </summary>
internal static class Capture
{
    private const string GameEvents = "EdwinCraft-Profile";

    public static Recording Run(int processId, double seconds, string folder)
    {
        using var process = Process.GetProcessById(processId);
        var client = new DiagnosticsClient(processId);
        string trace = Path.Combine(folder, "recording.nettrace");
        TimeSpan cpuBefore = process.TotalProcessorTime;
        var clock = Stopwatch.StartNew();
        EventPipeProvider[] providers =
        [
            new("Microsoft-DotNETCore-SampleProfiler", EventLevel.Informational),
            new("Microsoft-Windows-DotNETRuntime", EventLevel.Verbose, (long)(ClrTraceEventParser.Keywords.GC | ClrTraceEventParser.Keywords.Jit | ClrTraceEventParser.Keywords.Loader)),
            new(GameEvents, EventLevel.Informational, 3)
        ];
        using (var session = client.StartEventPipeSession(providers, requestRundown: true, circularBufferMB: 512))
        using (var file = File.Create(trace))
        {
            var copy = session.EventStream.CopyToAsync(file);
            Thread.Sleep(TimeSpan.FromSeconds(seconds));
            process.Refresh();
            (cpuBefore, seconds) = (process.TotalProcessorTime - cpuBefore, clock.Elapsed.TotalSeconds);
            // The runtime lists all methods at the end, which the copy must keep reading meanwhile.
            session.Stop();
            copy.Wait();
        }
        // Before the heap is read, which adds garbage of its own.
        var native = NativeMemory.Read(processId);
        Console.WriteLine("Lebende Objekte werden gezählt (das Spiel steht kurz) ...");
        var heap = ReadHeap(client);
        Console.WriteLine($"  {heap.Count:N0} Objekte. Auswertung ...");
        return Evaluate(trace, seconds, cpuBefore.TotalSeconds, heap.Build("Lebende .NET-Objekte"), native);
    }

    private static HeapGraph ReadHeap(DiagnosticsClient client)
    {
        // The runtime describes each type only once until a session ends; an empty one makes it start over.
        using (var flush = client.StartEventPipeSession([new EventPipeProvider("Microsoft-DotNETCore-SampleProfiler", EventLevel.Informational)], requestRundown: false))
        {
            var drain = flush.EventStream.CopyToAsync(Stream.Null);
            flush.Stop();
            drain.Wait();
        }
        var heap = new HeapGraph();
        var keywords = ClrTraceEventParser.Keywords.GCHeapSnapshot;
        using var session = client.StartEventPipeSession([new EventPipeProvider("Microsoft-Windows-DotNETRuntime", EventLevel.Verbose, (long)keywords)], requestRundown: false, circularBufferMB: 1024);
        using var source = new EventPipeEventSource(session.EventStream);
        int? collection = null;
        source.Clr.GCStart += e => { if (e.Reason == GCReason.Induced) collection ??= e.Count; };
        source.Clr.GCStop += e => { if (e.Count == collection) Task.Run(session.Stop); };
        source.Clr.TypeBulkType += e =>
        {
            for (int i = 0; i < e.Count; i++)
            {
                var type = e.Values(i);
                ulong[] arguments = [.. Enumerable.Range(0, type.TypeParameterCount).Select(p => (ulong)type.TypeParameterID(p))];
                heap.AddType(type.TypeID, type.TypeName, (type.Flags & TypeFlags.Array) != 0, arguments);
            }
        };
        source.Clr.GCBulkNode += e =>
        {
            for (int i = 0; i < e.Count; i++)
            {
                var node = e.Values(i);
                heap.AddObject(node.Address, (long)node.Size, node.TypeID, (int)node.EdgeCount);
            }
        };
        source.Clr.GCBulkEdge += e => { for (int i = 0; i < e.Count; i++) heap.AddEdge(e.Values(i).Target); };
        source.Clr.GCBulkRootEdge += e =>
        {
            for (int i = 0; i < e.Count; i++)
            {
                var edge = e.Values(i);
                string name = edge.GCRootKind switch { GCRootKind.Stack => "Von laufenden Methoden", GCRootKind.Finalizer => "Wartet auf Aufräumen", _ => "Von der Laufzeit (Handles, statische Felder)" };
                heap.AddRoot(edge.RootedNodeAddress, name);
            }
        };
        source.Clr.GCBulkRootStaticVar += e =>
        {
            for (int i = 0; i < e.Count; i++) heap.AddRoot(e.Values(i).ObjectID, "Statische Felder");
        };
        source.Process();
        return heap;
    }

    private static Recording Evaluate(string trace, double seconds, double cpuSeconds, Flame liveObjects, NativeMemory native)
    {
        var allocations = new Flame("Neu angeforderter Speicher", Kind.Runtime);
        var threads = new Dictionary<int, List<(string[] Stack, bool Native)>>();
        var gpuParts = new Dictionary<string, long>(StringComparer.Ordinal);
        var memory = new List<(string Path, long Bytes, int Count)>();
        var lastMemory = memory;
        string card = "?";
        bool cardHasMemory = false, memoryDone = false;
        long processOnCard = 0, workingSet = 0, managed = 0;
        int frames = 0;

        string etlx = TraceLog.CreateFromEventPipeDataFile(trace);
        using (var log = new TraceLog(etlx))
        {
            foreach (var data in log.Events)
            {
                if (data is ClrThreadSampleTraceData sample)
                {
                    if (StackOf(data) is not { Length: > 0 } stack) continue;
                    if (!threads.TryGetValue(data.ThreadID, out var samples)) threads[data.ThreadID] = samples = [];
                    samples.Add((stack, sample.Type == ClrThreadSampleType.External));
                }
                else if (data is GCAllocationTickTraceData tick)
                {
                    var place = allocations;
                    foreach (string method in StackOf(data) ?? []) place = place.Child(CallStacks.Short(method), CallStacks.KindOf(method), method);
                    place.Child(tick.TypeName, Kind.Data).Add(tick.AllocationAmount64);
                }
                else if (data.ProviderName == GameEvents)
                {
                    switch ((int)data.ID)
                    {
                        case 1:
                            string part = (string)data.PayloadByName("path");
                            gpuParts[part] = gpuParts.GetValueOrDefault(part) + (long)data.PayloadByName("nanoseconds");
                            break;
                        case 2: frames++; break;
                        case 3:
                            if (memoryDone) (memory, memoryDone) = ([], false);
                            memory.Add(((string)data.PayloadByName("path"), (long)data.PayloadByName("bytes"), (int)data.PayloadByName("count")));
                            break;
                        case 4:
                            (card, cardHasMemory, processOnCard) = ((string)data.PayloadByName("card"), (bool)data.PayloadByName("ownMemory"), (long)data.PayloadByName("processBytes"));
                            // Only complete moments count; the last one stays.
                            (lastMemory, memoryDone) = (memory, true);
                            break;
                        case 5: (workingSet, managed) = ((long)data.PayloadByName("workingSet"), (long)data.PayloadByName("managedBytes")); break;
                    }
                }
            }
        }
        File.Delete(etlx);

        var (cpu, mainWait) = CpuFlame(threads, seconds);
        var (vram, shared) = MemoryFlames.Card(lastMemory, cardHasMemory, processOnCard);
        var ram = MemoryFlames.Process(workingSet, managed, liveObjects, shared, native);
        string machine = $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription}, {Environment.ProcessorCount} Threads";
        return new(machine, card, cardHasMemory, seconds, frames, cpuSeconds, mainWait, cpu, ram, allocations, GpuFlame(gpuParts, frames), vram);
    }

    /// <summary>Full names, outermost first.</summary>
    private static string[]? StackOf(TraceEvent data)
    {
        var methods = new List<string>();
        for (var at = data.CallStack(); at != null; at = at.Caller)
            if (at.CodeAddress.FullMethodName is { Length: > 0 } name) methods.Add(name);
        methods.Reverse();
        return [.. methods];
    }

    internal static (Flame Cpu, double MainWaitShare) CpuFlame(Dictionary<int, List<(string[] Stack, bool Native)>> threads, double seconds)
    {
        var root = new Flame("CPU-Zeit", Kind.Runtime);
        // Every thread is looked at each time, so the thread with the most samples was there all along.
        double milliseconds = seconds * 1000 / Math.Max(1, threads.Values.Select(t => t.Count).DefaultIfEmpty().Max());
        double mainWait = 0;
        foreach (var samples in threads.Values)
        {
            string name = ThreadName(samples[0].Stack);
            int waits = 0;
            foreach (var (stack, native) in samples)
            {
                if (CallStacks.IsWaiting(stack, native)) { waits++; continue; }
                var place = root.Child(name, Kind.Runtime);
                foreach (string method in stack) place = place.Child(CallStacks.Short(method), CallStacks.KindOf(method), method);
                if (native) place = place.Child("nativer Code", Kind.Native, "Treiber, Betriebssystem oder Bibliothek, von hier aufgerufen");
                place.Add(milliseconds);
            }
            if (name == MainThread) mainWait = (double)waits / samples.Count;
        }
        return (root, mainWait);
    }

    private const string MainThread = "Haupt-Thread";

    private static string ThreadName(string[] stack) =>
        stack[0].StartsWith("EdwinCraft.Program.Main", StringComparison.Ordinal) ? MainThread
        : stack.FirstOrDefault(m => m.StartsWith("EdwinCraft.", StringComparison.Ordinal)) is { } own ? $"Threads: {CallStacks.Short(own)}"
        : "Threads der Laufzeit";

    /// <summary>Microseconds per frame from times that include the parts inside.</summary>
    internal static Flame GpuFlame(Dictionary<string, long> parts, int frames)
    {
        var root = new Flame("Ein Bild", Kind.Graphics);
        foreach (var (path, nanoseconds) in parts)
        {
            long inside = parts.Where(p => p.Key.StartsWith(path + "/", StringComparison.Ordinal) && p.Key.IndexOf('/', path.Length + 1) < 0).Sum(p => p.Value);
            var place = root;
            foreach (string name in path.Split('/').Skip(1)) place = place.Child(name);
            place.Add(Math.Max(0, nanoseconds - inside) / 1000d / Math.Max(1, frames));
        }
        return root;
    }
}
