namespace EdwinCraft.Graphics.Vulkan;

/// <summary>
/// Memory the processor writes and the card reads during one frame: uniforms, vertices made on the processor and
/// everything on its way into buffers and textures. Handed out one piece after the other and reused as a whole once
/// the frame is finished. Main thread only.
/// </summary>
internal sealed unsafe class UploadArena(Gpu gpu) : IDisposable
{
    private const ulong BlockBytes = 16 << 20;
    /// <summary>Vulkan never asks for more than this for uniform and storage buffers.</summary>
    private const ulong Alignment = 256;
    /// <summary>Blocks kept for the next frame; a loading world needs more for a moment.</summary>
    private const int KeptBlocks = 4;

    private readonly List<GpuBuffer> _blocks = [];
    private int _block;
    private ulong _used;

    public BufferSlice Allocate(ulong size, out byte* pointer)
    {
        while (_block < _blocks.Count && _used + size > _blocks[_block].Size)
        {
            _block++;
            _used = 0;
        }
        if (_block == _blocks.Count) _blocks.Add(GpuBuffer.ForUploads(gpu, Math.Max(size, BlockBytes)));
        var block = _blocks[_block];
        ulong start = _used;
        _used = (_used + size + Alignment - 1) & ~(Alignment - 1);
        pointer = block.Pointer + start;
        return new BufferSlice(block.Handle, start, size, gpu.Frame);
    }

    /// <summary>Starts over. The frame that used the memory must be finished.</summary>
    public void Reset()
    {
        for (int i = _blocks.Count - 1; i >= 0; i--)
        {
            if (i < KeptBlocks && _blocks[i].Size == BlockBytes) continue;
            _blocks[i].Dispose();
            _blocks.RemoveAt(i);
        }
        _block = 0;
        _used = 0;
    }

    public void Dispose()
    {
        foreach (var block in _blocks) block.Dispose();
        _blocks.Clear();
    }
}
