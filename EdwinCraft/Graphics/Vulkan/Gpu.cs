using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Numerics;
using EdwinCraft.Diagnostics;
using Silk.NET.Core.Contexts;
using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace EdwinCraft.Graphics.Vulkan;

/// <summary>
/// The graphics card as the game uses it: uploads, compute and draws are recorded in the order they are called and
/// sent off once per frame. Kept simple on purpose:
/// <list type="bullet">
/// <item>The card works on one frame while the next is recorded. Recording waits for the frame before the last, and only
/// then is what that one used freed or written again (<see cref="FrameSlot"/>). On the card the frames follow each other.</item>
/// <item>Every change between copying, computing and drawing waits for everything before it (one coarse barrier), and so
/// does each copy and dispatch. Nothing has to declare what it reads or writes.</item>
/// <item>The game draws into <see cref="Screen"/>; <see cref="EndFrame"/> copies that to the window.</item>
/// </list>
/// Recording starts by itself with the first call, also outside of <see cref="BeginFrame"/>. Main thread only.
/// </summary>
public sealed unsafe class Gpu : IDisposable
{
    /// <summary>What a frame needs for itself until the card is done with it.</summary>
    private sealed class FrameSlot
    {
        public CommandPool Pool;
        public CommandBuffer Commands;
        public Fence Fence;
        public UploadArena Uploads = null!;
        /// <summary>What to do once the card is done.</summary>
        public List<Action> After = [];
        public long Frame;
        public bool Submitted;
    }

    /// <summary>Frames that are recorded or on the card at the same time.</summary>
    internal const int FramesInFlight = 2;
    private readonly FrameSlot[] _slots;
    // Of the frame being recorded, or of the last one.
    private FrameSlot _slot;
    private readonly Swapchain? _swapchain;
    private readonly Dictionary<Sampling, Sampler> _samplers = [];
    private List<Action> _running = [];
    private bool _recording, _rendering;
    private RenderTarget? _target;
    private Vector4? _clearColor;
    private float? _clearDepth;
    private Viewport _viewport;
    private Rect2D _scissor;
    private bool _areaChanged;

    public VulkanDevice Device { get; }
    public GpuMemory Memory { get; }
    /// <summary>Picture the size of the window, without depth; valid from the first <see cref="BeginFrame"/> on.</summary>
    public RenderTarget Screen { get; private set; } = null!;
    /// <summary>Samples per pixel asked for in pictures of the world; see <see cref="UsableSamples"/> for what the card can.</summary>
    public int Samples { get; set; } = 1;
    /// <summary>Where draws go now.</summary>
    public RenderTarget Target => _target ?? throw new InvalidOperationException("No target to draw into.");
    /// <summary>Number of the frame being recorded, or of the last one.</summary>
    public long Frame { get; private set; }
    /// <summary>Number of the newest frame the card has finished.</summary>
    public long FinishedFrame { get; private set; }

    /// <summary>Clock ticks spent waiting for the card or the screen since the start.</summary>
    public long WaitedTicks { get; private set; }

    /// <summary>Textures by the sampler's name for shaders that were not given one of their own.</summary>
    public Dictionary<string, GpuTexture> SharedTextures { get; } = new(StringComparer.Ordinal);

    // For flame graphs; both rest until a profiler listens.
    private readonly ProfileEvents _profile = new();
    private readonly GpuScopes _scopes;
    private long _nextMemoryReport;

    /// <summary>What shaders can send rays at; null on a card without ray tracing.</summary>
    public RayScene? Rays { get; }

    public bool VSync
    {
        get => _swapchain?.VSync ?? false;
        set { if (_swapchain != null) _swapchain.VSync = value; }
    }

    private Vk Vk => Device.Vk;

    /// <param name="window">The window to show pictures in; null to only draw into textures.</param>
    public Gpu(IVkSurface? window)
    {
        Device = new VulkanDevice(window);
        Memory = new GpuMemory(Device);
        _scopes = new(() => new TimeStamps(this, GpuScopes.Slots), _profile.GpuPart, () => _profile.GpuFrame(FinishedFrame));
        _slots = [.. Enumerable.Range(0, FramesInFlight).Select(_ => CreateSlot())];
        _slot = _slots[0];
        if (window != null) _swapchain = new Swapchain(Device);
        if (Device.HasRayQueries) Rays = new RayScene(this);
    }

    private FrameSlot CreateSlot()
    {
        var slot = new FrameSlot { Uploads = new UploadArena(this) };
        var poolInfo = new CommandPoolCreateInfo { SType = StructureType.CommandPoolCreateInfo, QueueFamilyIndex = Device.QueueFamily };
        VulkanDevice.Check(Vk.CreateCommandPool(Device.Device, &poolInfo, null, out slot.Pool));
        var commandInfo = new CommandBufferAllocateInfo
        {
            SType = StructureType.CommandBufferAllocateInfo, CommandPool = slot.Pool, Level = CommandBufferLevel.Primary, CommandBufferCount = 1
        };
        VulkanDevice.Check(Vk.AllocateCommandBuffers(Device.Device, &commandInfo, out slot.Commands));
        var fenceInfo = new FenceCreateInfo { SType = StructureType.FenceCreateInfo };
        VulkanDevice.Check(Vk.CreateFence(Device.Device, &fenceInfo, null, out slot.Fence));
        return slot;
    }

    // ---- Frames ----

    /// <summary>Starts drawing a picture of the given size into <see cref="Screen"/>.</summary>
    public void BeginFrame(int width, int height)
    {
        var size = ((uint)Math.Max(1, width), (uint)Math.Max(1, height));
        if (Screen == null || (Screen.Width, Screen.Height) != size)
        {
            _target = null;
            Screen?.DisposeTextures();
            Screen = new RenderTarget(new GpuTexture(this, Format.R8G8B8A8Unorm, size.Item1, size.Item2, Sampling.Nearest, usage: ImageUsageFlags.ColorAttachmentBit), null);
        }
        _scopes.BeginFrame("Frame", wanted: _profile.IsEnabled(EventLevel.Informational, ProfileEvents.Keywords.Gpu));
        SetTarget(Screen);
    }

    /// <summary>
    /// Measures what is recorded until the result is disposed, as a part of the part around it, when a flame graph is
    /// being recorded. The rest of the time it costs nothing.
    /// </summary>
    internal GpuScopes.Part Measure(string name) => _scopes.Begin(name);

    /// <summary>Splits up the memory of a class in the flame graph, by its name: parts and their bytes.</summary>
    internal Dictionary<string, Func<IEnumerable<(string Part, long Bytes)>>> MemoryParts { get; } = new(StringComparer.Ordinal);

    private void ReportMemory()
    {
        if (!_profile.IsEnabled(EventLevel.Informational, ProfileEvents.Keywords.Memory) || Stopwatch.GetTimestamp() < _nextMemoryReport) return;
        _nextMemoryReport = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
        foreach (var use in Memory.Uses)
        {
            if (use.Bytes == 0) continue;
            string path = $"{(use.OnCard ? "Card" : "Shared")}/{use.Owner}/{use.What}";
            long rest = (long)use.Bytes;
            if (use.OnCard && MemoryParts.TryGetValue(use.Owner, out var parts))
                foreach (var (part, bytes) in parts())
                {
                    if (bytes <= 0) continue;
                    _profile.GpuMemory($"{path}/{part}", bytes, 1);
                    rest -= bytes;
                }
            if (rest > 0) _profile.GpuMemory(path, rest, use.Count);
        }
        _profile.GpuMemory("Card/Free in shared blocks", (long)Memory.FreeInBlocks(onCard: true), 1);
        _profile.GpuMemory("Shared/Free in shared blocks", (long)Memory.FreeInBlocks(onCard: false), 1);
        _profile.ProcessMemory(Environment.WorkingSet, GC.GetGCMemoryInfo(GCKind.Any).TotalCommittedBytes);
        _profile.GpuMemoryDone(Device.Description, Device.HasOwnMemory, (long)(Memory.ProcessBytes() ?? 0));
    }

    /// <summary>The most samples per pixel the card has that are no more than asked for.</summary>
    public uint UsableSamples(int wanted)
    {
        var limits = Device.Properties.Limits;
        var usable = limits.FramebufferColorSampleCounts & limits.FramebufferDepthSampleCounts
            & limits.SampledImageColorSampleCounts & limits.SampledImageDepthSampleCounts;
        uint samples = 8;
        while (samples > 1 && (samples > wanted || ((uint)usable & samples) == 0)) samples /= 2;
        return samples;
    }

    /// <summary>Sends the frame off and shows its picture in the window.</summary>
    public void EndFrame()
    {
        ReportMemory();
        FinishDrawing();
        Record(); // Also when nothing was drawn: the frame whose semaphore is used again must be done.
        long start = Stopwatch.GetTimestamp();
        bool show = _swapchain?.Acquire(new(Screen.Width, Screen.Height), (int)(Frame % FramesInFlight)) == true;
        WaitedTicks += Stopwatch.GetTimestamp() - start;
        if (!show)
        {
            _scopes.EndFrame();
            Submit(show: false);
            return;
        }
        var commands = Record();
        var toWindow = _scopes.Begin("Copy to window");
        Barrier();
        SwapchainBarrier(ImageLayout.Undefined, ImageLayout.TransferDstOptimal);
        var region = new ImageBlit { SrcSubresource = Screen.Color.Level(0, 0, 1), DstSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1) };
        region.SrcOffsets[1] = new((int)Screen.Width, (int)Screen.Height, 1);
        region.DstOffsets[1] = new((int)_swapchain!.Size.Width, (int)_swapchain!.Size.Height, 1);
        Vk.CmdBlitImage(commands, Screen.Color.Handle, ImageLayout.General, _swapchain.Image, ImageLayout.TransferDstOptimal, 1, &region, Filter.Nearest);
        SwapchainBarrier(ImageLayout.TransferDstOptimal, ImageLayout.PresentSrcKhr);
        toWindow.Dispose();
        _scopes.EndFrame();
        Submit(show: true);
        start = Stopwatch.GetTimestamp();
        _swapchain.Present();
        WaitedTicks += Stopwatch.GetTimestamp() - start;
    }

    /// <summary>Sends off everything recorded and waits until the card has done it.</summary>
    public void Finish()
    {
        FinishDrawing();
        if (_recording) Submit(show: false);
        foreach (var slot in _slots) WaitFor(slot);
    }

    /// <summary>Runs <paramref name="action"/> once the card has finished what is recorded so far: the place to free things.</summary>
    public void AfterFrame(Action action) => _slot.After.Add(action);

    /// <summary>The command buffer, started if this is the first use since the last frame was sent off.</summary>
    internal CommandBuffer Record()
    {
        if (_recording) return _slot.Commands;
        _slot = _slots[(Frame + 1) % FramesInFlight];
        WaitFor(_slot);
        (_running, _slot.After) = (_slot.After, _running);
        foreach (var action in _running) action();
        _running.Clear();
        _slot.Uploads.Reset();
        VulkanDevice.Check(Vk.ResetCommandPool(Device.Device, _slot.Pool, 0));
        var info = new CommandBufferBeginInfo { SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit };
        VulkanDevice.Check(Vk.BeginCommandBuffer(_slot.Commands, &info));
        _recording = _areaChanged = true;
        _slot.Frame = ++Frame;
        return _slot.Commands;
    }

    private void WaitFor(FrameSlot slot)
    {
        if (!slot.Submitted) return;
        var fence = slot.Fence;
        long start = Stopwatch.GetTimestamp();
        VulkanDevice.Check(Vk.WaitForFences(Device.Device, 1, &fence, true, ulong.MaxValue));
        WaitedTicks += Stopwatch.GetTimestamp() - start;
        VulkanDevice.Check(Vk.ResetFences(Device.Device, 1, &fence));
        slot.Submitted = false;
        FinishedFrame = Math.Max(FinishedFrame, slot.Frame);
    }

    private void Submit(bool show)
    {
        var commands = Record();
        // Makes everything written visible to the processor, for buffers it reads back.
        Barrier(AccessFlags2.HostReadBit, PipelineStageFlags2.HostBit);
        VulkanDevice.Check(Vk.EndCommandBuffer(commands));
        var commandInfo = new CommandBufferSubmitInfo { SType = StructureType.CommandBufferSubmitInfo, CommandBuffer = commands };
        var info = new SubmitInfo2 { SType = StructureType.SubmitInfo2, CommandBufferInfoCount = 1, PCommandBufferInfos = &commandInfo };
        SemaphoreSubmitInfo wait, signal;
        if (show)
        {
            wait = new() { SType = StructureType.SemaphoreSubmitInfo, Semaphore = _swapchain!.Acquired, StageMask = PipelineStageFlags2.AllCommandsBit };
            signal = new() { SType = StructureType.SemaphoreSubmitInfo, Semaphore = _swapchain.Finished, StageMask = PipelineStageFlags2.AllCommandsBit };
            info.WaitSemaphoreInfoCount = info.SignalSemaphoreInfoCount = 1;
            info.PWaitSemaphoreInfos = &wait;
            info.PSignalSemaphoreInfos = &signal;
        }
        VulkanDevice.Check(Vk.QueueSubmit2(Device.Queue, 1, &info, _slot.Fence));
        _recording = false;
        _slot.Submitted = true;
    }

    // ---- Uploads, copies and compute ----

    /// <summary>Data the card can read until the frame is sent off, for uniforms, vertices, commands or as a source of copies.</summary>
    public BufferSlice Upload<T>(ReadOnlySpan<T> data) where T : unmanaged
    {
        Record();
        ulong size = (ulong)data.Length * (ulong)sizeof(T);
        var slice = _slot.Uploads.Allocate(Math.Max(size, 4), out byte* pointer);
        data.CopyTo(new Span<T>(pointer, data.Length));
        return slice;
    }

    /// <summary>The command buffer, ready for a copy or the build of an acceleration structure that sees everything done before.</summary>
    internal CommandBuffer BeginCopy()
    {
        var commands = Record();
        EndRendering();
        Barrier();
        return commands;
    }

    /// <summary>Copies all of <paramref name="source"/> to the start of <paramref name="target"/>.</summary>
    public void Copy(BufferSlice source, BufferSlice target)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(source.Size, target.Size);
        CheckAge(source);
        var region = new BufferCopy(source.Offset, target.Offset, source.Size);
        Vk.CmdCopyBuffer(BeginCopy(), source.Buffer, target.Buffer, 1, &region);
    }

    /// <summary>Copies several parts at once; their targets must not overlap.</summary>
    public void Copy(Buffer source, Buffer target, ReadOnlySpan<BufferCopy> regions)
    {
        if (regions.IsEmpty) return;
        fixed (BufferCopy* data = regions) Vk.CmdCopyBuffer(BeginCopy(), source, target, (uint)regions.Length, data);
    }

    /// <summary>Fills a buffer with one repeated number.</summary>
    public void Fill(BufferSlice target, uint value = 0) => Vk.CmdFillBuffer(BeginCopy(), target.Buffer, target.Offset, target.Size, value);

    public void Dispatch(Shader shader, uint x, uint y = 1, uint z = 1) => Vk.CmdDispatch(BeginCompute(shader), x, y, z);

    /// <summary>Runs a compute shader with the group counts found in a buffer.</summary>
    public void DispatchIndirect(Shader shader, BufferSlice groups) => Vk.CmdDispatchIndirect(BeginCompute(shader), groups.Buffer, groups.Offset);

    private CommandBuffer BeginCompute(Shader shader)
    {
        var commands = Record();
        FinishDrawing();
        Barrier();
        shader.BindCompute(commands);
        return commands;
    }

    /// <summary>Gives a new texture its layout.</summary>
    internal void PrepareTexture(GpuTexture texture)
    {
        var commands = Record();
        EndRendering();
        ImageBarrier(commands, texture.Handle, ImageLayout.Undefined, ImageLayout.General, texture.Everything);
    }

    // ---- Drawing ----

    /// <summary>Draws into <paramref name="target"/> from now on, all of it. Null ends drawing until the next frame begins.</summary>
    public void SetTarget(RenderTarget? target)
    {
        if (_target == target) return;
        if (_target != null) FinishDrawing();
        _target = target;
        if (target != null) SetArea(0, 0, target.Width, target.Height);
    }

    /// <summary>
    /// Restricts drawing to a rectangle, counted from the top left. The picture is scaled into it.
    /// </summary>
    /// <param name="nearDepth">Depth written for the near plane (1 in the depth buffer's own terms).</param>
    /// <param name="farDepth">Depth written for the far plane (0).</param>
    public void SetArea(int x, int y, uint width, uint height, float farDepth = 0, float nearDepth = 1)
    {
        // A negative height puts +y at the top, as the game's matrices and the winding of its triangles expect.
        _viewport = new(x, y + (int)height, width, -(float)height, farDepth, nearDepth);
        SetClip(x, y, width, height);
    }

    /// <summary>Leaves out everything outside a rectangle, counted from the top left. <see cref="SetArea"/> resets it.</summary>
    public void SetClip(int x, int y, uint width, uint height)
    {
        _scissor = new(new(x, y), new(width, height));
        _areaChanged = true;
    }

    /// <summary>Fills the target's color and depth (0 is far away); null keeps what is there.</summary>
    public void Clear(Vector4? color, float? depth = 0)
    {
        EndRendering();
        _clearColor = color ?? _clearColor;
        _clearDepth = Target.Depth == null ? null : depth ?? _clearDepth;
    }

    public void Draw(Shader shader, in DrawState state, int vertices, int instances = 1, int firstVertex = 0, int firstInstance = 0)
    {
        if (vertices > 0 && instances > 0)
            Vk.CmdDraw(BeginDraw(shader, state), (uint)vertices, (uint)instances, (uint)firstVertex, (uint)firstInstance);
    }

    /// <summary>Draws with vertices from a buffer laid out like <see cref="DrawState.Vertices"/>.</summary>
    public void Draw(Shader shader, in DrawState state, BufferSlice vertices, int count, int first = 0)
    {
        if (count <= 0) return;
        var commands = BeginDraw(shader, state);
        BindVertices(commands, vertices);
        Vk.CmdDraw(commands, (uint)count, 1, (uint)first, 0);
    }

    /// <summary>Draws triangles whose corners are named by 32-bit indices.</summary>
    public void DrawIndexed(Shader shader, in DrawState state, BufferSlice vertices, BufferSlice indices, int count, int first = 0)
    {
        if (count <= 0) return;
        var commands = BeginDraw(shader, state);
        BindVertices(commands, vertices);
        BindIndices(commands, indices);
        Vk.CmdDrawIndexed(commands, (uint)count, 1, (uint)first, 0, 0);
    }

    /// <summary>Draws indexed triangles by commands (<see cref="DrawIndexedIndirectCommand"/>) in a buffer; without vertices, the shader makes them.</summary>
    public void DrawIndexedIndirect(Shader shader, in DrawState state, BufferSlice? vertices, BufferSlice indices, BufferSlice draws, int count = 1)
    {
        CheckAge(draws);
        var commands = BeginDraw(shader, state);
        if (vertices is { } corners) BindVertices(commands, corners);
        BindIndices(commands, indices);
        DrawIndirectCount(commands, draws, Upload<uint>([(uint)count]), count, indexed: true);
    }

    /// <summary>Draws by commands (<see cref="DrawIndirectCommand"/>) in a buffer.</summary>
    public void DrawIndirect(Shader shader, in DrawState state, BufferSlice draws, int count = 1)
    {
        CheckAge(draws);
        DrawIndirectCount(BeginDraw(shader, state), draws, Upload<uint>([(uint)count]), count, indexed: false);
    }

    /// <summary>The same, with vertices from a buffer laid out like <see cref="DrawState.Vertices"/>.</summary>
    public void DrawIndirect(Shader shader, in DrawState state, BufferSlice vertices, BufferSlice draws, int count = 1)
    {
        CheckAge(draws);
        var commands = BeginDraw(shader, state);
        BindVertices(commands, vertices);
        DrawIndirectCount(commands, draws, Upload<uint>([(uint)count]), count, indexed: false);
    }

    /// <summary>Draws by commands in a buffer, with the number of commands in a buffer too.</summary>
    public void DrawIndirectCount(Shader shader, in DrawState state, BufferSlice draws, BufferSlice count, int most) =>
        DrawIndirectCount(BeginDraw(shader, state), draws, count, most, indexed: false);

    // Also where the program knows the count: Mesa's software driver, which the tests without a graphics card run on, takes
    // the count of the last draw that read one from a buffer for every indirect draw after it.
    private void DrawIndirectCount(CommandBuffer commands, BufferSlice draws, BufferSlice count, int most, bool indexed)
    {
        if (indexed) Vk.CmdDrawIndexedIndirectCount(commands, draws.Buffer, draws.Offset, count.Buffer, count.Offset, (uint)most, (uint)sizeof(DrawIndexedIndirectCommand));
        else Vk.CmdDrawIndirectCount(commands, draws.Buffer, draws.Offset, count.Buffer, count.Offset, (uint)most, (uint)sizeof(DrawIndirectCommand));
    }

    private void BindVertices(CommandBuffer commands, BufferSlice vertices)
    {
        CheckAge(vertices);
        var (buffer, offset) = (vertices.Buffer, vertices.Offset);
        Vk.CmdBindVertexBuffers(commands, 0, 1, &buffer, &offset);
    }

    private void BindIndices(CommandBuffer commands, BufferSlice indices)
    {
        CheckAge(indices);
        Vk.CmdBindIndexBuffer(commands, indices.Buffer, indices.Offset, IndexType.Uint32);
    }

    private CommandBuffer BeginDraw(Shader shader, in DrawState state)
    {
        var commands = BeginRendering();
        if (_areaChanged)
        {
            var (viewport, scissor) = (_viewport, _scissor);
            Vk.CmdSetViewport(commands, 0, 1, &viewport);
            Vk.CmdSetScissor(commands, 0, 1, &scissor);
            _areaChanged = false;
        }
        shader.BindDraw(commands, state, Target);
        return commands;
    }

    private CommandBuffer BeginRendering()
    {
        var commands = Record();
        if (_rendering) return commands;
        // Samples are cleared on their own: the validation layer takes a clear and a resolve in one go for a conflict.
        if (Target.Samples > 1 && (_clearColor != null || _clearDepth != null))
        {
            BeginRendering(commands, resolve: false);
            EndRendering();
        }
        BeginRendering(commands, resolve: Target.Samples > 1);
        return commands;
    }

    private void BeginRendering(CommandBuffer commands, bool resolve)
    {
        Barrier();
        var target = Target;
        var color = new RenderingAttachmentInfo
        {
            SType = StructureType.RenderingAttachmentInfo, ImageView = target.ColorView, ImageLayout = ImageLayout.General,
            LoadOp = _clearColor != null ? AttachmentLoadOp.Clear : AttachmentLoadOp.Load, StoreOp = AttachmentStoreOp.Store
        };
        if (_clearColor is { } c) color.ClearValue.Color = new(c.X, c.Y, c.Z, c.W);
        var depth = new RenderingAttachmentInfo
        {
            SType = StructureType.RenderingAttachmentInfo, ImageView = target.DepthView, ImageLayout = ImageLayout.General,
            LoadOp = _clearDepth != null ? AttachmentLoadOp.Clear : AttachmentLoadOp.Load, StoreOp = AttachmentStoreOp.Store
        };
        if (_clearDepth is { } d) depth.ClearValue.DepthStencil = new(d);
        if (target.ColorSamplesView is { } colorSamples)
        {
            color.ImageView = colorSamples;
            if (resolve) (color.ResolveMode, color.ResolveImageView, color.ResolveImageLayout) = (ResolveModeFlags.AverageBit, target.ColorView, ImageLayout.General);
        }
        if (target.DepthSamplesView is { } depthSamples)
        {
            depth.ImageView = depthSamples;
            if (resolve) (depth.ResolveMode, depth.ResolveImageView, depth.ResolveImageLayout) = (Device.DepthResolve, target.DepthView, ImageLayout.General);
        }
        var info = new RenderingInfo
        {
            SType = StructureType.RenderingInfo, RenderArea = new(new(0, 0), new(target.Width, target.Height)), LayerCount = 1,
            ColorAttachmentCount = 1, PColorAttachments = &color, PDepthAttachment = target.Depth != null ? &depth : null
        };
        Vk.CmdBeginRendering(commands, &info);
        (_clearColor, _clearDepth) = (null, null);
        _rendering = true;
    }

    private void EndRendering()
    {
        if (!_rendering) return;
        Vk.CmdEndRendering(_slot.Commands);
        _rendering = false;
    }

    /// <summary>Ends drawing with everything in the target, also a clear that no draw has followed yet.</summary>
    private void FinishDrawing()
    {
        if (_clearColor != null || _clearDepth != null) BeginRendering();
        EndRendering();
    }

    // ---- Reading back ----

    /// <summary>
    /// The picture in <paramref name="target"/> as rows of red, green, blue and alpha from the top. Waits for the card,
    /// so only for screenshots.
    /// </summary>
    public byte[] ReadPixels(RenderTarget target)
    {
        FinishDrawing();
        ulong size = (ulong)target.Width * target.Height * 4;
        using var buffer = GpuBuffer.ForReading(this, size);
        var region = new BufferImageCopy { ImageSubresource = target.Color.Level(0, 0, 1), ImageExtent = new(target.Width, target.Height, 1) };
        Vk.CmdCopyImageToBuffer(BeginCopy(), target.Color.Handle, ImageLayout.General, buffer.Handle, 1, &region);
        Finish();
        return buffer.Read<byte>((int)size).ToArray();
    }

    /// <summary>Throws when a slice of an earlier frame is used: its memory holds something else by now.</summary>
    internal void CheckAge(BufferSlice slice)
    {
        if (slice.Frame != 0 && slice.Frame != Frame)
            throw new InvalidOperationException($"Data uploaded in frame {slice.Frame} is used in frame {Frame}.");
    }

    // ---- Barriers and samplers ----

    /// <summary>Everything after this waits for everything before it and sees what it wrote.</summary>
    private void Barrier(AccessFlags2 access = AccessFlags2.MemoryReadBit | AccessFlags2.MemoryWriteBit, PipelineStageFlags2 stages = PipelineStageFlags2.AllCommandsBit)
    {
        var barrier = new MemoryBarrier2
        {
            SType = StructureType.MemoryBarrier2, SrcStageMask = PipelineStageFlags2.AllCommandsBit, SrcAccessMask = AccessFlags2.MemoryWriteBit,
            DstStageMask = stages, DstAccessMask = access
        };
        var info = new DependencyInfo { SType = StructureType.DependencyInfo, MemoryBarrierCount = 1, PMemoryBarriers = &barrier };
        Vk.CmdPipelineBarrier2(_slot.Commands, &info);
    }

    private void SwapchainBarrier(ImageLayout from, ImageLayout to) =>
        ImageBarrier(_slot.Commands, _swapchain!.Image, from, to, new(ImageAspectFlags.ColorBit, 0, 1, 0, 1));

    private void ImageBarrier(CommandBuffer commands, Image image, ImageLayout from, ImageLayout to, ImageSubresourceRange range)
    {
        const AccessFlags2 all = AccessFlags2.MemoryReadBit | AccessFlags2.MemoryWriteBit;
        var barrier = new ImageMemoryBarrier2
        {
            SType = StructureType.ImageMemoryBarrier2, Image = image, OldLayout = from, NewLayout = to, SubresourceRange = range,
            SrcStageMask = PipelineStageFlags2.AllCommandsBit, SrcAccessMask = all, DstStageMask = PipelineStageFlags2.AllCommandsBit, DstAccessMask = all,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored
        };
        var info = new DependencyInfo { SType = StructureType.DependencyInfo, ImageMemoryBarrierCount = 1, PImageMemoryBarriers = &barrier };
        Vk.CmdPipelineBarrier2(commands, &info);
    }

    internal Sampler GetSampler(Sampling sampling)
    {
        if (_samplers.TryGetValue(sampling, out var sampler)) return sampler;
        float anisotropy = Math.Min(sampling.Anisotropy, Device.Properties.Limits.MaxSamplerAnisotropy);
        var info = new SamplerCreateInfo
        {
            SType = StructureType.SamplerCreateInfo, MagFilter = sampling.Magnify, MinFilter = sampling.Minify, MipmapMode = sampling.Mips,
            AddressModeU = sampling.Wrap, AddressModeV = sampling.Wrap, AddressModeW = sampling.Wrap,
            AnisotropyEnable = anisotropy > 1, MaxAnisotropy = anisotropy, MaxLod = Vk.LodClampNone
        };
        VulkanDevice.Check(Vk.CreateSampler(Device.Device, &info, null, &sampler));
        return _samplers[sampling] = sampler;
    }

    /// <summary>Waits for the card and frees everything, including what was disposed since the last frame.</summary>
    public void Dispose()
    {
        Vk.DeviceWaitIdle(Device.Device);
        _target = null;
        Screen?.DisposeTextures();
        Rays?.Dispose();
        _scopes.Dispose();
        _profile.Dispose();
        foreach (var slot in _slots) slot.Uploads.Dispose();
        while (_slots.FirstOrDefault(s => s.After.Count > 0) is { } slot)
        {
            (_running, slot.After) = (slot.After, []);
            foreach (var action in _running) action();
        }
        foreach (var sampler in _samplers.Values) Vk.DestroySampler(Device.Device, sampler, null);
        _swapchain?.Dispose();
        foreach (var slot in _slots)
        {
            Vk.DestroyFence(Device.Device, slot.Fence, null);
            Vk.DestroyCommandPool(Device.Device, slot.Pool, null);
        }
        Memory.Dispose();
        Device.Dispose();
    }
}
