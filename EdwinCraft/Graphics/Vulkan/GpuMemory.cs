using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics.Vulkan;

/// <summary>One piece of graphics memory; <see cref="Mapped"/> is null unless the processor can write to it.</summary>
public readonly unsafe record struct GpuAllocation(DeviceMemory Memory, ulong Offset, nint Mapped, GpuMemory.Block? Block, ulong Size, GpuMemory.Use Use)
{
    public void* Pointer => (void*)Mapped;
}

/// <summary>
/// Hands out graphics memory. Drivers allow only some thousand allocations and make them slowly, so small resources
/// share blocks of <see cref="BlockBytes"/>; large ones get memory of their own. Main thread only.
/// </summary>
public sealed unsafe class GpuMemory(VulkanDevice device) : IDisposable
{
    private const ulong BlockBytes = 64 << 20;
    /// <summary>Blocks are split into units of this size.</summary>
    private const ulong UnitBytes = 4 << 10;
    private const ulong DedicatedBytes = 16 << 20;

    public sealed class Block
    {
        internal DeviceMemory Memory;
        internal nint Mapped;
        internal (uint Type, bool Image) Pool;
        internal readonly bool[] Used = new bool[BlockBytes / UnitBytes];
        internal int UsedUnits;
        /// <summary>Since the last <see cref="Free"/> there was no gap for this many units, so there is none for more either.</summary>
        internal int NoGap = int.MaxValue;
    }

    /// <summary>What one part of the game holds of one kind of thing.</summary>
    public sealed class Use(string owner, string what, bool onCard)
    {
        /// <summary>The class that made it.</summary>
        public string Owner => owner;
        public string What => what;
        /// <summary>In the card's own memory; otherwise in the computer's, where the processor reaches it.</summary>
        public bool OnCard => onCard;
        public ulong Bytes { get; internal set; }
        public int Count { get; internal set; }
    }

    private readonly List<Block> _blocks = [];
    private readonly Dictionary<(string File, string What, uint Type), Use> _uses = [];
    private readonly PhysicalDeviceMemoryProperties _properties = device.Vk.GetPhysicalDeviceMemoryProperties(device.PhysicalDevice);

    /// <summary>Bytes taken from the driver, including unused parts of shared blocks.</summary>
    public ulong ReservedBytes { get; private set; }

    /// <summary>Everything handed out, by who made it.</summary>
    public IEnumerable<Use> Uses => _uses.Values;

    /// <summary>Bytes of shared blocks that nobody has.</summary>
    /// <param name="onCard">See <see cref="Use.OnCard"/>.</param>
    public ulong FreeInBlocks(bool onCard) => (ulong)_blocks.Where(b => IsOnCard(b.Pool.Type) == onCard).Sum(b => (long)BlockBytes - (long)b.UsedUnits * (long)UnitBytes);

    private bool IsOnCard(uint type) => _properties.MemoryTypes[(int)type].PropertyFlags.HasFlag(MemoryPropertyFlags.DeviceLocalBit);

    /// <param name="madeIn">Source file that asked, and <paramref name="what"/> it is for; see <see cref="Uses"/>.</param>
    /// <param name="image">Buffers and images never share a block, so their required distance never matters.</param>
    public GpuAllocation Allocate(MemoryRequirements needs, MemoryPropertyFlags required, bool image, string madeIn, string what, MemoryPropertyFlags preferred = 0)
    {
        uint type = FindType(needs.MemoryTypeBits, required | preferred) ?? FindType(needs.MemoryTypeBits, required)
            ?? throw new InvalidOperationException($"No graphics memory with {required}.");
        if (!_uses.TryGetValue((madeIn, what, type), out var use))
        {
            string owner = madeIn[(madeIn.LastIndexOfAny(['/', '\\']) + 1)..].Replace(".cs", "");
            _uses[(madeIn, what, type)] = use = new(owner, what, IsOnCard(type));
        }
        use.Count++;
        if (needs.Size >= DedicatedBytes)
        {
            var (memory, pointer) = Reserve(needs.Size, type);
            use.Bytes += needs.Size;
            return new(memory, 0, pointer, null, needs.Size, use);
        }

        int units = (int)((needs.Size + UnitBytes - 1) / UnitBytes), step = (int)Math.Max(1, needs.Alignment / UnitBytes);
        foreach (var block in _blocks)
            if (block.Pool == (type, image) && FindGap(block, units, step) is >= 0 and var start) return Take(block, start);
        var (blockMemory, blockPointer) = Reserve(BlockBytes, type);
        var added = new Block { Memory = blockMemory, Mapped = blockPointer, Pool = (type, image) };
        _blocks.Add(added);
        return Take(added, 0);

        GpuAllocation Take(Block block, int first)
        {
            block.Used.AsSpan(first, units).Fill(true);
            block.UsedUnits += units;
            ulong offset = (ulong)first * UnitBytes;
            use.Bytes += (ulong)units * UnitBytes;
            return new(block.Memory, offset, block.Mapped == 0 ? 0 : block.Mapped + (nint)offset, block, (ulong)units * UnitBytes, use);
        }
    }

    public void Free(GpuAllocation allocation)
    {
        allocation.Use.Bytes -= allocation.Size;
        allocation.Use.Count--;
        if (allocation.Block is not { } block)
        {
            Release(allocation.Memory, allocation.Size);
            return;
        }
        int units = (int)(allocation.Size / UnitBytes);
        block.Used.AsSpan((int)(allocation.Offset / UnitBytes), units).Clear();
        block.UsedUnits -= units;
        block.NoGap = int.MaxValue;
        if (block.UsedUnits > 0) return;
        _blocks.Remove(block);
        Release(block.Memory, BlockBytes);
    }

    /// <summary>First free place for that many units at a multiple of <paramref name="step"/>; -1 without one.</summary>
    private static int FindGap(Block block, int units, int step)
    {
        if (block.Used.Length - block.UsedUnits < units || units >= block.NoGap) return -1;
        for (int start = 0; start + units <= block.Used.Length;)
        {
            int used = block.Used.AsSpan(start, units).LastIndexOf(true);
            if (used < 0) return start;
            start = (start + used + step) / step * step;
        }
        if (step == 1) block.NoGap = units;
        return -1;
    }

    private uint? FindType(uint allowed, MemoryPropertyFlags flags)
    {
        for (int i = 0; i < _properties.MemoryTypeCount; i++)
            if ((allowed >> i & 1) != 0 && (_properties.MemoryTypes[i].PropertyFlags & flags) == flags) return (uint)i;
        return null;
    }

    private (DeviceMemory, nint) Reserve(ulong size, uint type)
    {
        // Rays reach the triangles by the address of their buffer.
        var addresses = new MemoryAllocateFlagsInfo { SType = StructureType.MemoryAllocateFlagsInfo, Flags = MemoryAllocateFlags.DeviceAddressBit };
        var info = new MemoryAllocateInfo
        {
            SType = StructureType.MemoryAllocateInfo, PNext = device.HasRayQueries ? &addresses : null, AllocationSize = size, MemoryTypeIndex = type
        };
        DeviceMemory memory;
        VulkanDevice.Check(device.Vk.AllocateMemory(device.Device, &info, null, &memory));
        ReservedBytes += size;
        void* pointer = null;
        // By what the memory can do, not by what was asked for: a later request may share the block and need to be mapped.
        if (_properties.MemoryTypes[(int)type].PropertyFlags.HasFlag(MemoryPropertyFlags.HostVisibleBit)) VulkanDevice.Check(device.Vk.MapMemory(device.Device, memory, 0, Vk.WholeSize, 0, &pointer));
        return (memory, (nint)pointer);
    }

    private void Release(DeviceMemory memory, ulong size)
    {
        device.Vk.FreeMemory(device.Device, memory, null);
        ReservedBytes -= size;
    }

    /// <summary>
    /// Bytes the card's own memory still has room for by the driver's estimate, over all programs; null when the
    /// driver does not say.
    /// </summary>
    public ulong? AvailableBytes() => ReadBudget()?.Available;

    /// <summary>
    /// What this program takes of the card's own memory by the driver's count, with what the driver needs for itself;
    /// null when it does not say.
    /// </summary>
    public ulong? ProcessBytes() => ReadBudget()?.Used;

    private (ulong Available, ulong Used)? ReadBudget()
    {
        if (!device.HasMemoryBudget) return null;
        var budget = new PhysicalDeviceMemoryBudgetPropertiesEXT { SType = StructureType.PhysicalDeviceMemoryBudgetPropertiesExt };
        var properties = new PhysicalDeviceMemoryProperties2 { SType = StructureType.PhysicalDeviceMemoryProperties2, PNext = &budget };
        device.Vk.GetPhysicalDeviceMemoryProperties2(device.PhysicalDevice, &properties);
        ulong available = 0, usedInAll = 0;
        for (int i = 0; i < properties.MemoryProperties.MemoryHeapCount; i++)
        {
            if (!properties.MemoryProperties.MemoryHeaps[i].Flags.HasFlag(MemoryHeapFlags.DeviceLocalBit)) continue;
            ulong total = budget.HeapBudget[i], used = budget.HeapUsage[i];
            available = Math.Max(available, total > used ? total - used : 0);
            usedInAll += used;
        }
        return (available, usedInAll);
    }

    public void Dispose()
    {
        foreach (var block in _blocks) Release(block.Memory, BlockBytes);
        _blocks.Clear();
    }
}
