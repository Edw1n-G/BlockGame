using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>What a mesh is for, most important first; see <see cref="MeshPageAllocator.CanAllocate"/>.</summary>
public enum MeshUse
{
    /// <summary>A chunk the player has just changed.</summary>
    Edit,
    /// <summary>Full-detail terrain around the player.</summary>
    Near,
    /// <summary>Far terrain (LOD 1 and up). A coarser parent is drawn while it waits.</summary>
    Far
}

/// <summary>Main-thread page ownership, independent of graphics APIs. Slab IDs remain stable until retirement.</summary>
public sealed class MeshPageAllocator
{
    public const int SlabBytes = 16 * 1024 * 1024;
    public const int PageFaces = 64;
    public const double EmptySlabSeconds = 3;
    /// <summary>
    /// Room far terrain leaves to near terrain, at most half of the budget. Far terrain takes all it gets, so without this
    /// a small budget (GPUs that report little free memory) is full before the ground around the player is uploaded.
    /// </summary>
    public const int NearReserveBytes = 128 * 1024 * 1024;
    /// <summary>Room streaming leaves to edited chunks, at most 1/16 of the budget. An edit needs it for one frame only,
    /// until the chunk's old mesh is freed.</summary>
    public const int EditReserveBytes = 8 * 1024 * 1024;
    private readonly Dictionary<int, Slab> _slabs = new();
    private int _nextSlab;
    public int FacesPerPage { get; }
    public int BytesPerSlab { get; }
    public int PagesPerSlab { get; }
    private int PageBytes => FacesPerPage * 8;
    private int _maxSlabs;
    public int MaxSlabs
    {
        get => _maxSlabs;
        set => _maxSlabs = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }
    public int SlabCount => _slabs.Count;
    public int UsedPages { get; private set; }
    /// <summary>Pages held by far terrain, part of <see cref="UsedPages"/>.</summary>
    public int FarPages { get; private set; }
    public long UsedFaces { get; private set; }
    public long ReservedBytes => (long)SlabCount * BytesPerSlab;
    public long PaddingBytes => (long)UsedPages * FacesPerPage * 8 - UsedFaces * 8;
    public IEnumerable<int> SlabIds => _slabs.Keys;

    /// <summary>A mesh is split into this many runs at most before the storage grows, as each may need draw commands of its own.</summary>
    private const int MostRuns = 4;

    private sealed class Slab(int pages)
    {
        public readonly FreeRanges Pages = new(pages);
        public double? EmptySince;
    }

    public readonly record struct Run(int SlabId, int FirstPage, int PageCount, int UsedFaces);

    public sealed class Allocation
    {
        internal readonly MeshPageAllocator Owner;
        internal bool Freed;
        private readonly Run[] _runs;
        public ReadOnlySpan<Run> Runs => _runs;
        public int FaceCount { get; }
        internal readonly bool Far;
        internal Allocation(MeshPageAllocator owner, Run[] runs, int faces, bool far)
        { Owner = owner; _runs = runs; FaceCount = faces; Far = far; }
    }

    public MeshPageAllocator(int slabBytes = SlabBytes, int pageFaces = PageFaces, int maxSlabs = 0)
    {
        if (pageFaces <= 0 || pageFaces > int.MaxValue / 8 || slabBytes <= 0 || slabBytes % (pageFaces * 8) != 0)
            throw new ArgumentOutOfRangeException(nameof(pageFaces));
        if (maxSlabs < 0) throw new ArgumentOutOfRangeException(nameof(maxSlabs));
        BytesPerSlab = slabBytes; FacesPerPage = pageFaces;
        PagesPerSlab = slabBytes / (pageFaces * 8); MaxSlabs = maxSlabs;
    }

    /// <summary>
    /// Failure leaves ownership unchanged. Goes in one piece into the fullest slab where it fits, else in a few pieces into
    /// one slab, else into a new slab, and only when there may be none, wherever pages are free.
    /// </summary>
    /// <remarks>Only checks the space itself; ask <see cref="CanAllocate"/> first to keep the reserves.</remarks>
    public bool TryAllocate(int faces, out Allocation? allocation, bool far = false)
    {
        if (faces <= 0) throw new ArgumentOutOfRangeException(nameof(faces));
        allocation = null;
        int pages = checked((int)(((long)faces + FacesPerPage - 1) / FacesPerPage));
        if (!CanAllocate(faces)) return false;
        var runs = new List<Run>();
        int remaining = faces;
        while (remaining > 0)
        {
            int left = (remaining + FacesPerPage - 1) / FacesPerPage;
            int id = runs.Count > 0 && _slabs[runs[^1].SlabId].Pages.Count > 0 ? runs[^1].SlabId
                : Fullest(s => s.Pages.Longest >= left) ?? Fullest(s => s.Pages.Fits(left, MostRuns)) ?? (SlabCount < MaxSlabs ? Grow() : Fullest(s => s.Pages.Count > 0)!.Value);
            var slab = _slabs[id];
            slab.EmptySince = null;
            // In one piece where that leaves the smallest rest, or else the longest piece there is.
            int taken = Math.Min(left, slab.Pages.Longest), first = slab.Pages.Take(taken);
            int used = Math.Min(remaining, taken * FacesPerPage);
            runs.Add(new(id, first, taken, used));
            remaining -= used;
        }
        UsedPages += pages; UsedFaces += faces;
        if (far) FarPages += pages;
        allocation = new(this, runs.ToArray(), faces, far);
        return true;
    }

    private int? Fullest(Func<Slab, bool> suits)
    {
        int? best = null;
        int fewest = int.MaxValue;
        foreach (var (id, slab) in _slabs) if (slab.Pages.Count < fewest && suits(slab)) (best, fewest) = (id, slab.Pages.Count);
        return best;
    }

    private int Grow()
    {
        _slabs.Add(_nextSlab, new(PagesPerSlab));
        return _nextSlab++;
    }

    /// <summary>
    /// Whether a mesh fits now without touching the room kept for more important ones (<see cref="NearReserveBytes"/>,
    /// <see cref="EditReserveBytes"/>).
    /// </summary>
    public bool CanAllocate(int faces, MeshUse use = MeshUse.Edit)
    {
        if (faces < 0) throw new ArgumentOutOfRangeException(nameof(faces));
        long available = (long)Math.Max(0, MaxSlabs - SlabCount) * PagesPerSlab;
        foreach (var slab in _slabs.Values) available += slab.Pages.Count;
        long pages = ((long)faces + FacesPerPage - 1) / FacesPerPage;
        // Empty meshes need no page.
        if (pages == 0) return true;
        long capacity = (long)Math.Max(MaxSlabs, SlabCount) * PagesPerSlab;
        if (use != MeshUse.Edit) available -= Math.Min(EditReserveBytes / PageBytes, capacity / 16);
        return pages <= available
            && (use != MeshUse.Far || FarPages + pages <= capacity - Math.Min(NearReserveBytes / PageBytes, capacity / 2));
    }

    public void Free(Allocation allocation, double nowSeconds)
    {
        if (allocation.Owner != this || allocation.Freed) throw new InvalidOperationException("Invalid or already freed allocation.");
        foreach (var run in allocation.Runs)
        {
            var slab = _slabs[run.SlabId];
            slab.Pages.Give(run.FirstPage, run.PageCount);
            UsedPages -= run.PageCount;
            if (allocation.Far) FarPages -= run.PageCount;
            if (slab.Pages.Count == PagesPerSlab) slab.EmptySince = nowSeconds;
        }
        UsedFaces -= allocation.FaceCount;
        allocation.Freed = true;
    }

    /// <summary>Live slabs survive budget reductions; only future growth is limited.</summary>
    public int[] RetireEmpty(double nowSeconds, double delaySeconds = EmptySlabSeconds)
    {
        var retired = _slabs.Where(p => p.Value.EmptySince is { } since && nowSeconds - since >= delaySeconds)
            .Select(p => p.Key).ToArray();
        foreach (int id in retired) _slabs.Remove(id);
        return retired;
    }
}
