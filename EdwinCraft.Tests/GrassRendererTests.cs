using EdwinCraft.Graphics;

namespace EdwinCraft.Tests;

public class GrassRendererTests
{
    [Fact]
    public void TrianglesStartWithACornerThatTheShaderLights()
    {
        uint[] indices = GrassRenderer.Indices();
        const int near = GrassRenderer.NearBlades * 12;
        Assert.Equal(near + GrassRenderer.FarBlades * 6, indices.Length);
        for (int i = 0; i < indices.Length; i += 3)
        {
            bool detailed = i < near;
            uint corners = (uint)(detailed ? GrassRenderer.NearCorners : GrassRenderer.FarCorners), blade = (uint)(detailed ? i / 12 : (i - near) / 6);
            Assert.Equal(2u, indices[i] % corners); // must match grass.vert
            Assert.All(indices[i..(i + 3)], index => Assert.Equal(blade, index / corners));
        }
    }
}
