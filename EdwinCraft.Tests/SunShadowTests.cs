using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Lod;
using EdwinCraft.Core.Terrain.Meshing;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.Chunks;

namespace EdwinCraft.Tests;

/// <summary>What the sun's shadows are made of, as far as it needs no graphics card.</summary>
public class SunShadowTests : EngineTestBase
{
    [Fact]
    public void ShadeIsDeepestAtNoonAndGoneAtNightAndInTheRain()
    {
        Assert.Equal(SceneLight.DeepestShade, SceneLight.ShadeAt(0.5f, rain: 0));
        Assert.Equal(0, SceneLight.ShadeAt(0.5f, rain: 1));
        foreach (float time in new[] { 0f, 0.1f, 0.25f, 0.75f, 0.9f }) Assert.Equal(0, SceneLight.ShadeAt(time, rain: 0));
        // It comes and goes without a jump.
        for (float time = 0; time < 1; time += 0.001f)
            Assert.True(MathF.Abs(SceneLight.ShadeAt(time + 0.001f, 0) - SceneLight.ShadeAt(time, 0)) < 0.02f);
    }

    [Fact]
    public void OnlyWaterAndGlassLetLightThrough()
    {
        var blocks = new BlockRegistry();
        blocks.InitializeHeadless();
        uint[] clear = ChunkRayShapes.ClearLayers(blocks);
        bool IsClear(string name)
        {
            Assert.True(blocks.TryGetBlockId(name, out ushort id));
            int layer = blocks.Get(id, BlockRegistry.Top);
            return (clear[layer >> 5] >> (layer & 31) & 1) != 0;
        }
        Assert.True(IsClear("core:water"));
        Assert.True(IsClear("core:glass"));
        foreach (string solid in new[] { "core:stone", "core:grass", "core:tree_leaves", "core:wood_planks" }) Assert.False(IsClear(solid));
    }

    [Fact]
    public void EveryTriangleOfACharacterBelongsToOnePart()
    {
        foreach (var model in CharacterModel.LoadContent().Values)
        {
            float[] data = CharacterMesh.Build(model);
            var parts = CharacterMesh.TrianglesByPart(data);
            Assert.All(parts.Keys, part => Assert.InRange(part, 0, model.Parts.Count - 1));
            Assert.Equal(Enumerable.Range(0, data.Length / CharacterMesh.Stride).Select(i => (uint)i), parts.Values.SelectMany(p => p).Order());
        }
    }

    [Fact]
    public void NoRayTowardsTheSunEntersTheGroundByTheFacesLeftOut()
    {
        // The first two groups look up and towards +Z.
        for (float time = 0; time < 1; time += 0.001f)
            if (SceneLight.ShadeAt(time, rain: 0) > 0)
                Assert.True(DayCycle.SunDirection(time) is { Y: > 0, Z: > 0 });
        var groups = new FaceGroups([0, 10, 25, 40, 41, 60, 80]);
        Assert.Equal((25, 80), ChunkRayShapes.EntryFaces(groups, faces: 90));
        Assert.Equal((0, 90), ChunkRayShapes.EntryFaces(default, faces: 90));
    }

    [Fact]
    public void ShadowsReachToTheEndOfTheBlockyTerrain()
    {
        var settings = new GameSettings { MapSize = 1000, WrapWorld = false };
        Assert.Equal(settings.Lod1Distance * 128, ChunkRayShapes.ReachOf(new LodTree(settings), settings.RenderDistance));
        settings.SetViewDistance(1000);
        Assert.Equal(1000, ChunkRayShapes.ReachOf(new LodTree(settings), settings.RenderDistance));
        Assert.Equal(320, ChunkRayShapes.ReachOf(null, 20));
    }

    [Fact]
    public void TheSwitchIsSaved()
    {
        Assert.True(new GameSettings().SunShadows);
        var loaded = new GameSettings();
        UserSettings.From(new GameSettings { SunShadows = false }).ApplyTo(loaded);
        Assert.False(loaded.SunShadows);
    }
}
