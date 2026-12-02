namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Main-thread page ownership, independent of graphics APIs. Slab IDs remain stable until retirement.</summary>
public sealed class MeshPageAllocator
{
    public const int SlabBytes = 128 * 1024 * 1024;
    public const int PageFaces = 512;
    public const double EmptySlabSeconds = 3;
    private readonly Dictionary<int, Slab> _slabs = new();
    private int _nextSlab;
    public int FacesPerPage { get; }
    public int BytesPerSlab { get; }
    public int PagesPerSlab { get; }
    private int _maxSlabs;
    public int MaxSlabs
    {
        get => _maxSlabs;
        set => _maxSlabs = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }
    public int SlabCount => _slabs.Count;
    public int UsedPages { get; private set; }
    public long UsedFaces { get; private set; }
    public long ReservedBytes => (long)SlabCount * BytesPerSlab;
    public long PaddingBytes => (long)UsedPages * FacesPerPage * 8 - UsedFaces * 8;
    public IEnumerable<int> SlabIds => _slabs.Keys;

    private sealed class Slab(int pages)
    {
        public readonly Stack<int> Free = new(Enumerable.Range(0, pages).Reverse());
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
        internal Allocation(MeshPageAllocator owner, Run[] runs, int faces)
        { Owner = owner; _runs = runs; FaceCount = faces; }
    }

    public MeshPageAllocator(int slabBytes = SlabBytes, int pageFaces = PageFaces, int maxSlabs = 0)
    {
        if (pageFaces <= 0 || pageFaces > int.MaxValue / 8 || slabBytes <= 0 || slabBytes % (pageFaces * 8) != 0)
            throw new ArgumentOutOfRangeException(nameof(pageFaces));
        if (maxSlabs < 0) throw new ArgumentOutOfRangeException(nameof(maxSlabs));
        BytesPerSlab = slabBytes; FacesPerPage = pageFaces;
        PagesPerSlab = slabBytes / (pageFaces * 8); MaxSlabs = maxSlabs;
    }

    /// <summary>Failure leaves ownership unchanged. Fill the fullest available slab first, including fragmented free pages.</summary>
    public bool TryAllocate(int faces, out Allocation? allocation)
    {
        if (faces <= 0) throw new ArgumentOutOfRangeException(nameof(faces));
        allocation = null;
        int pages = checked((int)(((long)faces + FacesPerPage - 1) / FacesPerPage));
        if (!CanAllocate(faces)) return false;
        var runs = new List<Run>();
        int remaining = faces;
        while (remaining > 0)
        {
            int id = -1, fewest = int.MaxValue;
            foreach (var pair in _slabs)
                if (pair.Value.Free.Count > 0 && pair.Value.Free.Count < fewest)
                { id = pair.Key; fewest = pair.Value.Free.Count; }
            if (id < 0) { id = _nextSlab++; _slabs.Add(id, new(PagesPerSlab)); }
            var slab = _slabs[id];
            slab.EmptySince = null;
            while (remaining > 0 && slab.Free.TryPop(out int page))
            {
                int used = Math.Min(remaining, FacesPerPage);
                if (runs.Count > 0 && runs[^1] is var last && last.SlabId == id && last.FirstPage + last.PageCount == page)
                    runs[^1] = last with { PageCount = last.PageCount + 1, UsedFaces = last.UsedFaces + used };
                else runs.Add(new(id, page, 1, used));
                remaining -= used;
            }
        }
        UsedPages += pages; UsedFaces += faces;
        allocation = new(this, runs.ToArray(), faces);
        return true;
    }

    public bool CanAllocate(int faces)
    {
        if (faces < 0) throw new ArgumentOutOfRangeException(nameof(faces));
        long available = (long)Math.Max(0, MaxSlabs - SlabCount) * PagesPerSlab;
        foreach (var slab in _slabs.Values) available += slab.Free.Count;
        return ((long)faces + FacesPerPage - 1) / FacesPerPage <= available;
    }

    public void Free(Allocation allocation, double nowSeconds)
    {
        if (allocation.Owner != this || allocation.Freed) throw new InvalidOperationException("Invalid or already freed allocation.");
        foreach (var run in allocation.Runs)
        {
            var slab = _slabs[run.SlabId];
            // Reverse push preserves ascending runs on the next allocation.
            for (int p = run.FirstPage + run.PageCount - 1; p >= run.FirstPage; p--) slab.Free.Push(p);
            UsedPages -= run.PageCount;
            if (slab.Free.Count == PagesPerSlab) slab.EmptySince = nowSeconds;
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
