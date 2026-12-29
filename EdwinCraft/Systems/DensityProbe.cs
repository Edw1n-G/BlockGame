using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Generation.Noise;

namespace EdwinCraft.Systems;

/// <summary>
/// Debug overlay values: the generator density at the camera's block and at the aimed block (negative = solid), so a
/// node tree's values can be compared with the Node Editor. On a planet it is the density of the ground, which the tree
/// only shapes. Sampled again only when either block or the tree changes.
/// </summary>
public sealed class DensityProbe(NoiseCalculator noise, TerrainGenerator? planet)
{
    private (int X, int Y, int Z)? _here, _aimed;
    private string? _tree;

    public float? DensityHere { get; private set; }
    public float? DensityAimed { get; private set; }

    private float At((int X, int Y, int Z) block)
    {
        var (x, z) = (WorldWrap.Block(block.X), WorldWrap.Block(block.Z));
        if (planet is null) return noise.GetNoiseValues(x, block.Y, z, 1, 1, 1)[0];
        Span<float> density = stackalloc float[1];
        planet.SampleDensity(density, [x], [block.Y], [z]);
        return density[0];
    }

    public void Sample(System.Numerics.Vector3 camera, (int X, int Y, int Z)? aimBlock)
    {
        var block = ((int)MathF.Floor(camera.X), (int)MathF.Floor(camera.Y), (int)MathF.Floor(camera.Z));
        string tree = noise.CurrentNodeTree;
        bool treeChanged = !ReferenceEquals(_tree, tree);
        _tree = tree;
        if (treeChanged || _here != block)
        {
            _here = block;
            DensityHere = At(block);
        }
        if (treeChanged || _aimed != aimBlock)
        {
            _aimed = aimBlock;
            // Canonical position: an aimed block across the border is sampled where its terrain comes from.
            DensityAimed = aimBlock is { } aim ? At(aim) : null;
        }
    }
}
