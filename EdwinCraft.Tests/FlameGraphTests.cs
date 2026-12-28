using EdwinCraft.FlameGraphs;

namespace EdwinCraft.Tests;

/// <summary>What <c>tools/FlameGraphs</c> makes of a recording.</summary>
public sealed class FlameGraphTests
{
    [Fact]
    public void KeepsTheWholeWhenSmallBoxesAreMerged()
    {
        var root = new Flame("all");
        root.Child("large").Add(90);
        root.Child("a").Add(1);
        root.Child("b").Child("c").Add(2);
        var merged = root.Without(5);
        Assert.Equal(93, merged.Total);
        Assert.Equal(["large", "2 kleinere"], merged.Children.Select(c => c.Name));
        Assert.Equal("all;large 90\nall;b;c 2\nall;a 1\n", root.Folded());
    }

    [Theory]
    [InlineData("EdwinCraft.Graphics.Renderer.Render(int32)", "Renderer.Render")]
    [InlineData("EdwinCraft.Graphics.Renderer..ctor(class Foo.Bar)", "new Renderer")]
    [InlineData("System.Collections.Generic.List`1[System.__Canon].Add(!0)", "List.Add")]
    [InlineData("EdwinCraft.Systems.Trees+<>c__DisplayClass12_0.<StartBuild>b__0()", "Trees.StartBuild (Lambda)")]
    [InlineData("EdwinCraft.Gpu.<Record>g__Step|7_1(int32)", "Gpu.Record (Step)")]
    public void ShortensNamesOfMethods(string full, string expected) => Assert.EndsWith(expected, CallStacks.Short(full));

    [Fact]
    public void LeavesOutWaitingThreads()
    {
        const string main = "EdwinCraft.Program.Main(class System.String[])", worker = "EdwinCraft.Core.Jobs.JobScheduler.WorkerLoop()";
        var (cpu, waited) = Capture.CpuFlame(new()
        {
            [1] = [([main, "EdwinCraft.Game.Render()"], false), ([main, "EdwinCraft.Graphics.Vulkan.Gpu.WaitFor(class Slot)"], true)],
            [2] = [([worker], true), ([worker, "EdwinCraft.Mesher.Mesh()"], true)]
        }, seconds: 2);
        Assert.Equal(0.5, waited);
        Assert.Equal(2000, cpu.Total);
        Assert.Equal(["Haupt-Thread", "Threads: JobScheduler.WorkerLoop"], cpu.Children.Select(c => c.Name).Order());
    }

    [Fact]
    public void GivesEachPartOfTheFrameOnlyItsOwnTime()
    {
        var gpu = Capture.GpuFlame(new() { ["Frame"] = 10_000_000, ["Frame/Terrain"] = 6_000_000, ["Frame/Terrain/Cull"] = 2_000_000 }, frames: 2);
        Assert.Equal((2000, 5000), (gpu.Self, gpu.Total));
        var terrain = Assert.Single(gpu.Children);
        Assert.Equal((2000, 3000), (terrain.Self, terrain.Total));
    }

    [Fact]
    public void CountsEachObjectOnceAtItsNearestOwner()
    {
        var heap = new HeapGraph();
        heap.AddType(1, "EdwinCraft.World", false, []);
        heap.AddType(2, "System.Collections.Generic.List`1", false, [3]);
        heap.AddType(3, "EdwinCraft.Chunk", false, []);
        heap.AddType(4, "", true, [3]);
        // World -> List, Chunk; List -> Chunk[]; Chunk[] -> Chunk; and one object nobody points to.
        heap.AddObject(100, 10, 1, 2); heap.AddObject(200, 20, 2, 1); heap.AddObject(300, 30, 3, 0);
        heap.AddObject(400, 40, 4, 1); heap.AddObject(500, 50, 3, 0);
        foreach (ulong target in new ulong[] { 200, 300, 400, 300 }) heap.AddEdge(target);
        heap.AddRoot(100, "root");
        var flame = heap.Build("heap");
        Assert.Equal(150, flame.Total);
        Assert.Contains("heap;root;EdwinCraft.World;EdwinCraft.Chunk 30\n", flame.Folded());
        Assert.Contains("heap;root;EdwinCraft.World;System.Collections.Generic.List<Chunk>;EdwinCraft.Chunk[] 40\n", flame.Folded());
        Assert.Contains("heap;Ohne bekannten Besitzer;EdwinCraft.Chunk 50\n", flame.Folded());
    }

    [Fact]
    public void ShowsWhatTheDriverTakesBesideTheGame()
    {
        (string, long, int)[] uses = [("Card/Trees/Buffer", 60, 3), ("Shared/Uploads/Buffer", 7, 1)];
        var (card, shared) = MemoryFlames.Card(uses, cardHasMemory: true, processOnCard: 100);
        Assert.Equal((100, 7), (card.Total, shared.Total));
        // Without memory of its own everything in use lies in the computer's.
        uses = [.. uses, ("Card/Free in shared blocks", 500, 1)];
        Assert.Equal(67, MemoryFlames.Card(uses, cardHasMemory: false, processOnCard: 100).Shared.Total);
    }

    [Fact]
    public void FillsTheMemoryOfTheProcessExactly()
    {
        var live = new Flame("live");
        live.Add(30);
        var shared = new Flame("shared");
        shared.Add(10);
        var files = NativeMemory.Parse(
        [
            "7f00-7f10 r-xp 00000000 08:01 1234 /usr/lib/libc.so.6", "Rss: 1 kB", "7f20-7f30 rw-p 00000000 00:00 0", "Rss: 9 kB"
        ], []);
        Assert.Equal(1024, Assert.Single(files).Value);
        var ram = MemoryFlames.Process(5000, 50, live, shared, new(files));
        Assert.Equal(5000, ram.Total);
        Assert.Contains(ram.Children, c => c.Name == "shared");
        // More was asked for than the process has: that is not shown as if it were there.
        shared.Add(100_000);
        ram = MemoryFlames.Process(5000, 50, live, shared, new(files));
        Assert.Equal(5000, ram.Total);
        Assert.DoesNotContain(ram.Children, c => c.Name == "shared");
    }
}
