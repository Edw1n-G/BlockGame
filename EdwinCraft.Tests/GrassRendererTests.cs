using EdwinCraft.Graphics;

namespace EdwinCraft.Tests;

public class GrassRendererTests
{
    [Fact]
    public void TrianglesStartWithACornerThatTheShaderLights()
    {
        uint[] indices = GrassRenderer.Indices();
        const int near = GrassRenderer.NearBlades * 15;
        Assert.Equal(near + GrassRenderer.FarBlades * 3, indices.Length);
        for (int i = 0; i < indices.Length; i += 3)
        {
            bool detailed = i < near;
            uint corners = detailed ? 7u : 3u, blade = (uint)(detailed ? i / 15 : (i - near) / 3);
            Assert.Contains(indices[i] % corners, detailed ? [3u, 5u] : new[] { 0u }); // must match grass.vert
            Assert.All(indices[i..(i + 3)], index => Assert.Equal(blade, index / corners));
        }
    }
}
