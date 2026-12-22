using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;
using EdwinCraft.Graphics.Vulkan;
using Egui;
using Egui.Epaint;
using Egui.Silk.NET;
using Silk.NET.Input;
using Silk.NET.Vulkan;
using Silk.NET.Windowing;

namespace EdwinCraft.Graphics.UI;

/// <summary>
/// Draws what Egui produces. The package collects the input and only knows how to draw with OpenGL, so this is its
/// drawing half for Vulkan: textures that Egui changes piece by piece, and triangles cut off at a rectangle each.
/// </summary>
public sealed class EguiPainter : SilkIntegration
{
    // Egui's vertex: position in points, texture coordinate, color multiplied by its alpha.
    private static readonly DrawState State = DrawState.Overlay with
    {
        Blend = Blend.Premultiplied,
        Vertices = new VertexLayout((uint)Marshal.SizeOf<Vertex>(), new(0, Format.R32G32Sfloat, 0), new(1, Format.R32G32Sfloat, 8), new(2, Format.R8G8B8A8Unorm, 16))
    };

    private readonly Gpu _gpu;
    private readonly Vulkan.Shader _shader;
    private readonly Dictionary<TextureId, GpuTexture> _textures = [];

    public EguiPainter(Gpu gpu, Context context, IWindow window, IInputContext input) : base(context, window, input)
    {
        _gpu = gpu;
        _shader = new Vulkan.Shader(gpu, Vulkan.Shader.PathOf("ui.vert"), Vulkan.Shader.PathOf("ui.frag"));
    }

    protected override void DrawOutput(in FullOutput output)
    {
        foreach (var (id, changes) in output.TexturesDelta.Set)
            foreach (var change in changes)
                Update(id, change);

        var (width, height) = (_gpu.Target.Width, _gpu.Target.Height);
        float scale = output.PixelsPerPoint;
        _shader.SetUniform("uScreenSize", new Vector2(width, height) / scale);
        foreach (var clipped in EguiContext.Tessellate([.. output.Shapes], scale))
        {
            if (clipped.Primitive.Inner is not Primitive.Mesh { Value: var mesh }) continue;
            int left = Pixel(clipped.ClipRect.Min.X, 0, width), right = Pixel(clipped.ClipRect.Max.X, left, width);
            int top = Pixel(clipped.ClipRect.Min.Y, 0, height), bottom = Pixel(clipped.ClipRect.Max.Y, top, height);
            if (left == right || top == bottom || mesh.Indices.Length == 0) continue;
            _gpu.SetClip(left, top, (uint)(right - left), (uint)(bottom - top));
            _shader.SetTexture("uTexture", _textures[mesh.TextureId]);
            _gpu.DrawIndexed(_shader, State, _gpu.Upload(mesh.Vertices.AsSpan()), _gpu.Upload(mesh.Indices.AsSpan()), mesh.Indices.Length);
        }
        _gpu.SetClip(0, 0, width, height);

        foreach (var id in output.TexturesDelta.Free)
            if (_textures.Remove(id, out var texture)) texture.Dispose();

        int Pixel(float point, int least, uint most) => Math.Clamp((int)MathF.Round(point * scale), least, (int)most);
    }

    private void Update(TextureId id, ImageDelta change)
    {
        if (change.Image.Inner is not ImageData.Color { Value: var image }) return;
        var (width, height) = ((uint)image.Size[0], (uint)image.Size[1]);
        if (change.Pos is { } corner)
        {
            _textures[id].Write<Color32>([.. image.Pixels], area: ((int)corner[0], (int)corner[1], width, height));
        }
        else
        {
            if (_textures.Remove(id, out var old)) old.Dispose();
            var options = change.Options;
            _textures[id] = new GpuTexture(_gpu, Format.R8G8B8A8Unorm, width, height, new Sampling(ToVulkan(options.Magnification), ToVulkan(options.Minification),
                options.MipmapMode == TextureFilter.Linear ? SamplerMipmapMode.Linear : SamplerMipmapMode.Nearest, options.WrapMode switch
                {
                    TextureWrapMode.ClampToEdge => SamplerAddressMode.ClampToEdge,
                    TextureWrapMode.MirroredRepeat => SamplerAddressMode.MirroredRepeat,
                    _ => SamplerAddressMode.Repeat
                }), mips: options.MipmapMode != null ? GpuTexture.MipsFor(width, height) : 1);
            _textures[id].Write<Color32>([.. image.Pixels]);
        }
        _textures[id].GenerateMips();
    }

    private static Filter ToVulkan(TextureFilter filter) => filter == TextureFilter.Linear ? Filter.Linear : Filter.Nearest;

    public override void Dispose()
    {
        foreach (var texture in _textures.Values) texture.Dispose();
        _textures.Clear();
        _shader.Dispose();
        base.Dispose();
    }
}
