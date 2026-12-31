using EdwinCraft.Core.Blocks;
using EdwinCraft.Graphics;

namespace EdwinCraft.Tests;

public class GrassRendererTests
{
    private const int PerBlade = 15; // indices of a near blade

    [Fact]
    public void TrianglesStartWithACornerThatTheShaderLights()
    {
        uint[] indices = GrassRenderer.Indices();
        const int near = GrassRenderer.NearBlades * PerBlade;
        Assert.Equal(near + GrassRenderer.FarBlades * 6, indices.Length);
        for (int i = 0; i < indices.Length; i += 3)
        {
            bool detailed = i < near;
            uint corners = (uint)(detailed ? GrassRenderer.NearCorners : GrassRenderer.FarCorners), blade = (uint)(detailed ? i / PerBlade : (i - near) / 6);
            Assert.Equal(2u, indices[i] % corners); // must match grass.vert
            Assert.All(indices[i..(i + 3)], index => Assert.Equal(blade, index / corners));
        }
    }

    [Fact]
    public void ShadersCountWithTheSameNumbers()
    {
        string Source(string file) => File.ReadAllText(EdwinCraft.Graphics.Vulkan.Shader.PathOf(file));
        Assert.Contains($"NEAR_BLADES = {GrassRenderer.NearBlades}, FAR_BLADES = {GrassRenderer.FarBlades};", Source("grass.vert"));
        Assert.Contains($"uDetailed ? {GrassRenderer.NearCorners} : {GrassRenderer.FarCorners};", Source("grass.vert"));
        Assert.Contains($"GRASS_KINDS = {GrassRenderer.MostTops};", Source("meadow.glsl"));
        Assert.Contains($"uGrass[{GrassRenderer.MostTops}];", Source("grass_collect.comp"));
    }

    [Fact]
    public void EveryKindOfGrassHasItsOwnLook()
    {
        var style = BladeStyle.Plain with { Lean = 0.5f, Plumes = 0.1f, Flowers = 0.2f, FlowerColors = [new(1, 0, 0), new(0, 0, 1)] };
        var looks = GrassRenderer.Looks([new(3, 0.1f, 1, true, BladeStyle.Plain), new(5, 0.1f, 1, false, style)]);
        Assert.Equal(BladeStyle.Plain.Lean, looks[0].X);
        Assert.Equal((0.5f, 0.1f, 0.2f), (looks[6].X, looks[7].W, looks[8].W));
        // Two colours for three places: the first one comes twice.
        Assert.Equal((looks[9], new System.Numerics.Vector4(0, 0, 1, 0)), (looks[11], looks[10]));
    }

    [Fact]
    public void AStyleOutsideItsLimitsIsAnError()
    {
        Assert.Same(BladeStyle.Plain, BladeStyle.From(null, "x.json"));
        Assert.Equal(0.6f, BladeStyle.From(new() { Lean = 0.6f }, "x.json").Lean);
        Assert.Throws<InvalidDataException>(() => BladeStyle.From(new() { Lean = 3 }, "x.json"));
        Assert.Throws<InvalidDataException>(() => BladeStyle.From(new() { Tip = [1, 1] }, "x.json"));
        Assert.Throws<InvalidDataException>(() => BladeStyle.From(new() { FlowerColors = [[1, 1, 1], [1, 1, 1], [1, 1, 1], [1, 1, 1]] }, "x.json"));
    }
}
