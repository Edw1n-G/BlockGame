using System.Runtime.CompilerServices;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics.Vulkan;

/// <summary>What a texture looks like between and beside its texels.</summary>
/// <param name="Magnify">Filter when a texel covers several pixels.</param>
/// <param name="Minify">Filter within a mip level when a pixel covers several texels.</param>
/// <param name="Mips">How levels are chosen: the nearest one, or a blend of two.</param>
public readonly record struct Sampling(Filter Magnify, Filter Minify, SamplerMipmapMode Mips = SamplerMipmapMode.Nearest,
    SamplerAddressMode Wrap = SamplerAddressMode.ClampToEdge, float Anisotropy = 1)
{
    public static readonly Sampling Nearest = new(Filter.Nearest, Filter.Nearest);
    public static readonly Sampling Linear = new(Filter.Linear, Filter.Linear);
}

/// <summary>
/// A texture, 2D, array or 3D. It stays in one layout (GENERAL) for its whole life, so nothing has to track which
/// layout it is in. Row 0 is the first one uploaded, or the top one of a picture drawn by the game. Main thread only.
/// </summary>
public sealed unsafe class GpuTexture : IDisposable
{
    public const Format DepthFormat = Format.D32Sfloat;

    private readonly Gpu _gpu;
    private readonly Dictionary<(uint Mip, uint Layer), ImageView> _views = [];
    private GpuAllocation _allocation;
    private ImageAspectFlags Aspect => Format == DepthFormat ? ImageAspectFlags.DepthBit : ImageAspectFlags.ColorBit;

    public Image Handle { get; private set; }
    /// <summary>All levels and layers, as shaders sample them.</summary>
    public ImageView View { get; private set; }
    public Sampler Sampler { get; }
    public Format Format { get; }
    public uint Width { get; }
    public uint Height { get; }
    public uint Depth { get; }
    public uint Layers { get; }
    public uint Mips { get; }
    /// <summary>Colors or depths per pixel, for smooth edges; see <see cref="RenderTarget"/>.</summary>
    public uint Samples { get; }

    /// <param name="layers">Number of pictures in an array; null for a plain texture.</param>
    /// <param name="depth">Number of slices of a 3D texture; null for a plain texture.</param>
    /// <param name="usage">What it is used for beside sampling and copying.</param>
    /// <param name="madeIn">Filled in by the compiler; names the owner in <see cref="GpuMemory.Uses"/>.</param>
    public GpuTexture(Gpu gpu, Format format, uint width, uint height, Sampling sampling, uint mips = 1, uint? layers = null,
        uint? depth = null, ImageUsageFlags usage = 0, uint samples = 1, [CallerFilePath] string madeIn = "")
    {
        _gpu = gpu;
        (Format, Width, Height, Mips) = (format, width, height, mips);
        (Layers, Depth, Samples) = (layers ?? 1, depth ?? 1, samples);
        var (vk, device) = (gpu.Device.Vk, gpu.Device.Device);
        var info = new ImageCreateInfo
        {
            SType = StructureType.ImageCreateInfo, ImageType = depth != null ? ImageType.Type3D : ImageType.Type2D, Format = format,
            Extent = new(width, height, Depth), MipLevels = mips, ArrayLayers = Layers, Samples = (SampleCountFlags)samples,
            Tiling = ImageTiling.Optimal, InitialLayout = ImageLayout.Undefined,
            Usage = usage | ImageUsageFlags.SampledBit | ImageUsageFlags.TransferSrcBit | ImageUsageFlags.TransferDstBit
        };
        Image handle;
        VulkanDevice.Check(vk.CreateImage(device, &info, null, &handle));
        Handle = handle;
        _allocation = gpu.Memory.Allocate(vk.GetImageMemoryRequirements(device, handle), MemoryPropertyFlags.DeviceLocalBit, image: true, madeIn, Describe());
        VulkanDevice.Check(vk.BindImageMemory(device, handle, _allocation.Memory, _allocation.Offset));
        var viewType = depth != null ? ImageViewType.Type3D : layers != null ? ImageViewType.Type2DArray : ImageViewType.Type2D;
        View = CreateView(viewType, 0, mips, 0, Layers);
        Sampler = gpu.GetSampler(sampling);
        gpu.PrepareTexture(this);
    }

    private string Describe() =>
        $"{(Format == DepthFormat ? "Depth" : "Texture")} {Width}x{Height}{(Depth > 1 ? $"x{Depth}" : "")} {Format}{(Layers > 1 ? $", {Layers} layers" : "")}{(Samples > 1 ? $", {Samples} samples" : "")}";

    internal ImageSubresourceRange Everything => new(Aspect, 0, Mips, 0, Layers);
    internal ImageSubresourceLayers Level(uint mip, uint firstLayer, uint layers) => new(Aspect, mip, firstLayer, layers);

    /// <summary>One level of one layer, to draw or write into.</summary>
    public ImageView Part(uint mip, uint layer = 0)
    {
        if (_views.TryGetValue((mip, layer), out var view)) return view;
        return _views[(mip, layer)] = CreateView(ImageViewType.Type2D, mip, 1, layer, 1);
    }

    private ImageView CreateView(ImageViewType type, uint mip, uint mips, uint layer, uint layers)
    {
        var info = new ImageViewCreateInfo
        {
            SType = StructureType.ImageViewCreateInfo, Image = Handle, ViewType = type, Format = Format,
            SubresourceRange = new(Aspect, mip, mips, layer, layers)
        };
        ImageView view;
        VulkanDevice.Check(_gpu.Device.Vk.CreateImageView(_gpu.Device.Device, &info, null, &view));
        return view;
    }

    /// <summary>Replaces a rectangle of the top level (the whole one by default) of one layer.</summary>
    public void Write<T>(ReadOnlySpan<T> texels, uint layer = 0, (int X, int Y, uint Width, uint Height)? area = null) where T : unmanaged
    {
        var (x, y, width, height) = area ?? (0, 0, Width, Height);
        var source = _gpu.Upload(texels);
        var region = new BufferImageCopy
        {
            BufferOffset = source.Offset, ImageSubresource = Level(0, layer, 1), ImageOffset = new(x, y, 0), ImageExtent = new(width, height, 1)
        };
        _gpu.Device.Vk.CmdCopyBufferToImage(_gpu.BeginCopy(), source.Buffer, Handle, ImageLayout.General, 1, &region);
    }

    /// <summary>Replaces some slices of a 3D texture.</summary>
    public void WriteSlices<T>(ReadOnlySpan<T> texels, int first, int count) where T : unmanaged
    {
        var source = _gpu.Upload(texels);
        var region = new BufferImageCopy
        {
            BufferOffset = source.Offset, ImageSubresource = Level(0, 0, 1), ImageOffset = new(0, 0, first), ImageExtent = new(Width, Height, (uint)count)
        };
        _gpu.Device.Vk.CmdCopyBufferToImage(_gpu.BeginCopy(), source.Buffer, Handle, ImageLayout.General, 1, &region);
    }

    /// <summary>Fills every smaller level with the average of the one above it.</summary>
    public void GenerateMips()
    {
        for (uint mip = 1; mip < Mips; mip++)
        {
            var region = new ImageBlit { SrcSubresource = Level(mip - 1, 0, Layers), DstSubresource = Level(mip, 0, Layers) };
            region.SrcOffsets[1] = Corner(mip - 1);
            region.DstOffsets[1] = Corner(mip);
            _gpu.Device.Vk.CmdBlitImage(_gpu.BeginCopy(), Handle, ImageLayout.General, Handle, ImageLayout.General, 1, &region, Filter.Linear);
        }

        Offset3D Corner(uint mip) => new((int)Math.Max(1, Width >> (int)mip), (int)Math.Max(1, Height >> (int)mip), 1);
    }

    /// <summary>Levels from the full size down to one texel.</summary>
    public static uint MipsFor(uint width, uint height) => (uint)System.Numerics.BitOperations.Log2(Math.Max(width, height)) + 1;

    public void Dispose()
    {
        if (Handle.Handle == 0) return;
        ImageView[] views = [View, .. _views.Values];
        var (handle, allocation) = (Handle, _allocation);
        Handle = default;
        View = default;
        _views.Clear();
        _gpu.AfterFrame(() =>
        {
            foreach (var view in views) _gpu.Device.Vk.DestroyImageView(_gpu.Device.Device, view, null);
            _gpu.Device.Vk.DestroyImage(_gpu.Device.Device, handle, null);
            _gpu.Memory.Free(allocation);
        });
    }
}

/// <summary>
/// A picture and its depth, to draw into. With several samples per pixel, draws go into a second pair of textures that
/// keeps them all, and each time drawing ends the card blends them into <see cref="Color"/> and takes the farthest for
/// <see cref="Depth"/>. So whoever reads a target need not know about the samples.
/// </summary>
public sealed class RenderTarget(GpuTexture color, GpuTexture? depth, uint mip = 0, uint layer = 0)
{
    private GpuTexture? _colorSamples, _depthSamples;

    public uint Samples => _colorSamples?.Samples ?? 1;
    internal ImageView? ColorSamplesView => _colorSamples?.View;
    internal ImageView? DepthSamplesView => _depthSamples?.View;
    public GpuTexture Color { get; } = color;
    public GpuTexture? Depth { get; } = depth;
    public ImageView ColorView { get; } = color.Part(mip, layer);
    public ImageView DepthView { get; } = depth?.Part(0) ?? default;
    public uint Width { get; } = Math.Max(1, color.Width >> (int)mip);
    public uint Height { get; } = Math.Max(1, color.Height >> (int)mip);

    /// <summary>A target with a picture and a depth buffer of its own.</summary>
    /// <param name="samples">Samples per pixel, one of <see cref="Gpu.UsableSamples"/>.</param>
    public static RenderTarget Create(Gpu gpu, uint width, uint height, Sampling sampling, uint samples = 1, Format format = Format.R8G8B8A8Unorm, [CallerFilePath] string madeIn = "")
    {
        var target = new RenderTarget(ColorTexture(1), DepthTexture(1));
        if (samples > 1) (target._colorSamples, target._depthSamples) = (ColorTexture(samples), DepthTexture(samples));
        return target;

        GpuTexture ColorTexture(uint count) => new(gpu, format, width, height, sampling, usage: ImageUsageFlags.ColorAttachmentBit, samples: count, madeIn: madeIn);
        GpuTexture DepthTexture(uint count) => new(gpu, GpuTexture.DepthFormat, width, height, Sampling.Nearest, usage: ImageUsageFlags.DepthStencilAttachmentBit, samples: count, madeIn: madeIn);
    }

    /// <summary>Frees all textures.</summary>
    public void DisposeTextures()
    {
        _colorSamples?.Dispose();
        _depthSamples?.Dispose();
        Color.Dispose();
        Depth?.Dispose();
    }
}
