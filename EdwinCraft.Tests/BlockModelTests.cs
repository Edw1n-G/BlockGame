using System.Numerics;
using System.Text.Json;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Blocks.Models;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Content.Mods;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Meshing;
using EdwinCraft.Graphics.Chunks;

namespace EdwinCraft.Tests;

/// <summary>Blocks that are 3D models (docs/block-models.md).</summary>
public sealed class BlockModelTests : IDisposable
{
    private readonly EngineSession _session = new(new GameSettings());
    private readonly string _mods = Directory.CreateTempSubdirectory("models-").FullName;
    private BlockRegistry Registry => _session.BlockRegistry;
    private ushort Id(string name) => Registry.GetBlockId("core:" + name);

    public void Dispose()
    {
        _session.Dispose();
        Directory.Delete(_mods, recursive: true);
    }

    /// <summary>A glTF file of upright cards one block wide and <paramref name="height"/> high, one per node.</summary>
    private static byte[] Glb(float height = 1, string material = "core:stone", string node = "body", bool twoSided = false, string scale = "[1, 1, 1]", float farU = 1, int nodes = 1, int mode = 4)
    {
        float[] numbers =
        [
            0, 0, 0.5f, 1, 0, 0.5f, 1, height, 0.5f, 0, height, 0.5f,
            0, 1, farU, 1, farU, 0, 0, 0,
            1, 1, 1, 0.5f, 0.5f, 0.5f, 1, 1, 1, 1, 1, 1
        ];
        var bin = new MemoryStream();
        foreach (float number in numbers) bin.Write(BitConverter.GetBytes(number));
        foreach (ushort index in new ushort[] { 0, 1, 2, 0, 2, 3 }) bin.Write(BitConverter.GetBytes(index));
        string name = JsonSerializer.Serialize(material), two = twoSided ? "true" : "false";
        string parts = string.Join(", ", Enumerable.Range(0, nodes).Select(i => $$"""{ "mesh": 0, "name": "{{(i == 0 ? node : "body")}}", "scale": {{scale}} }"""));
        string json = $$"""
            { "asset": { "version": "2.0" }, "nodes": [ {{parts}} ],
              "meshes": [ { "primitives": [ { "mode": {{mode}}, "attributes": { "POSITION": 0, "TEXCOORD_0": 1, "COLOR_0": 2 }, "indices": 3, "material": 0 } ] } ],
              "materials": [ { "name": {{name}}, "doubleSided": {{two}} } ],
              "buffers": [ { "byteLength": 140 } ],
              "bufferViews": [ { "buffer": 0, "byteOffset": 0, "byteLength": 48 }, { "buffer": 0, "byteOffset": 48, "byteLength": 32 },
                { "buffer": 0, "byteOffset": 80, "byteLength": 48 }, { "buffer": 0, "byteOffset": 128, "byteLength": 12 } ],
              "accessors": [ { "bufferView": 0, "componentType": 5126, "count": 4, "type": "VEC3" }, { "bufferView": 1, "componentType": 5126, "count": 4, "type": "VEC2" },
                { "bufferView": 2, "componentType": 5126, "count": 4, "type": "VEC3" }, { "bufferView": 3, "componentType": 5123, "count": 6, "type": "SCALAR" } ] }
            """;
        return GltfMesh.Pack(json, bin.ToArray());
    }

    [Fact]
    public void AFileIsReadAsQuads()
    {
        var quad = Assert.Single(BlockModel.Parse(Glb(material: "core:stone.001", twoSided: true), "card").Quads);
        Assert.Equal("core:stone", quad.Texture); // Blender's number is cut off.
        Assert.True(quad.TwoSided);
        Assert.Equal(new Vector3(0, 0, 1), quad.Normal);
        var right = Assert.Single(quad.Corners.ToArray(), c => c.Position == new Vector3(1, 0, 0.5f));
        Assert.Equal(new Vector2(1, 0), right.Uv); // From the lower left, while files count from the upper left.
        Assert.Equal(0.5f, right.Shade);
    }

    [Theory]
    [InlineData(0.6f, 1)] // A leaf that is a little bent.
    [InlineData(1.2f, 2)]
    public void TwoTrianglesAreOneQuadUnlessTheyAreFolded(float depth, int count)
    {
        byte[] glb = Glb();
        // The z of the last corner, which only the second triangle has.
        int at = glb.AsSpan().IndexOf("BIN\0"u8) + 4 + 11 * 4;
        BitConverter.GetBytes(depth).CopyTo(glb, at);
        Assert.Equal(count, BlockModel.Parse(glb, "leaf").Quads.Count);
    }

    [Fact]
    public void AMirroredPartIsNotInsideOut() =>
        Assert.Equal(new Vector3(0, 0, -1), BlockModel.Parse(Glb(scale: "[1, 1, -0.4]"), "mirrored").Quads[0].Normal);

    [Fact]
    public void DetailsComeFirst()
    {
        var model = BlockModel.Parse(Glb(node: "leaf_Detail.002", nodes: 3), "plant");
        Assert.Equal([true, false, false], model.Quads.Select(quad => quad.IsDetail));
        Assert.Equal(1, model.DetailCount);
    }

    [Fact]
    public void AMistakeInAFileNamesTheFile()
    {
        foreach (var (glb, reason) in new[] { (Glb(height: 1.5f), "cell"), (Glb(farU: 2), "texture coordinates"), (Glb(mode: 1), "triangles"), (new byte[5], "") })
        {
            var error = Assert.Throws<InvalidDataException>(() => BlockModel.Parse(glb, "lamp.glb"));
            Assert.Contains("lamp.glb", error.Message);
            Assert.Contains(reason, error.Message);
        }
    }

    [Fact]
    public void FourQuarterTurnsAreNone()
    {
        var quad = BlockModel.Parse(Glb(), "card").Quads[0];
        Assert.Equal(quad, quad.Turned(4));
        Assert.Equal(1, MathF.Abs(quad.Turned(1).Normal.X), 0.001f);
        Assert.Equal(quad.Turned(3), quad.Turned(1).Turned(2));
    }

    [Theory]
    [InlineData(0, 1, 1, 1, 1)]
    [InlineData(0.25f, 0.75f, 0.5f, 0.5f, 0.5f)]
    [InlineData(0.45f, 0.6f, 0.05f, 0.25f, 0.125f)] // Around the middle of the cell, as wide as the farther side needs.
    [InlineData(-0.2f, 1.2f, 1.2f, 1, 1)]
    public void TheBoxOfABlockHoldsItsModel(float low, float high, float top, float width, float height)
    {
        var box = Assert.Single(BlockShapes.Boxes(BlockShapes.Around(new(low, 0, low), new(high, top, high))).ToArray());
        Assert.Equal((0.5f - width / 2, 0f, 0.5f + width / 2, height), (box.MinX, box.MinY, box.MaxX, box.MaxY));
        Assert.Equal((box.MinX, box.MaxX), (box.MinZ, box.MaxZ));
    }

    [Fact]
    public void EveryStageOfACropIsAModelWithoutHoles()
    {
        var pictures = ContentFolders.Of().Files("Textures", ".png").ToDictionary(file => $"{file.Namespace}:{file.Name}", file => file.Path, StringComparer.OrdinalIgnoreCase);
        var plants = Registry.GetByTag("tag:plant").Where(id => new[] { "wheat", "carrot", "potato" }.Any(Registry.GetBlockName(id)!.Contains)).ToList();
        Assert.True(plants.Count >= 10);
        foreach (ushort plant in plants)
        {
            var entry = Registry.Models.Of(plant);
            Assert.True(entry != null, Registry.GetBlockName(plant));
            Assert.Equal(4, entry.Turns);
            // A field is seen from far away most of the time.
            Assert.True(entry.Count - entry.Model.DetailCount <= 100, $"{Registry.GetBlockName(plant)}: {entry.Count} quads, {entry.Model.DetailCount} details");
            foreach (string texture in entry.Model.Quads.Select(quad => quad.Texture).Distinct())
            {
                var image = PngOf(pictures[texture]);
                Assert.True(Enumerable.Range(0, image.Width * image.Height).All(i => image.At(i % image.Width, i / image.Width).A == 255), texture);
            }
        }
    }

    private static RgbaImage PngOf(string path)
    {
        var image = StbImageSharp.ImageResult.FromMemory(File.ReadAllBytes(path), StbImageSharp.ColorComponents.RedGreenBlueAlpha);
        return new(image.Width, image.Height, image.Data);
    }

    [Fact]
    public void AModelStandsBehindTheFacesOfTheBlocks_AndHidesNoneOfThem()
    {
        ushort wheat = Id("wheat_ripe"), stone = Id("stone");
        var coord = new ChunkCoord(0, 0, 0, 0);
        uint[] Mesh(ushort beside, out int models, out int details, out FaceGroups groups)
        {
            var blocks = new ushort[4096];
            blocks[5 * 256 + 5 * 16 + 5] = stone;
            blocks[5 * 256 + 6 * 16 + 5] = beside;
            blocks[6 * 256 + 5 * 16 + 5] = beside;
            using var mesher = new Lod0Mesher(coord, new ChunkData(coord, blocks), _session.ChunkProvider, Registry);
            (models, details, groups) = (mesher.ModelCount, mesher.ModelDetailCount, mesher.Groups);
            return mesher.CpuFaces.ToArray();
        }
        var alone = Mesh(0, out int none, out _, out _);
        var faces = Mesh(wheat, out int count, out int detailCount, out var g);
        var entry = Registry.Models.Of(wheat)!;
        Assert.Equal(0, none);
        Assert.Equal((2 * entry.Count, 2 * entry.Model.DetailCount), (count, detailCount));
        // The stone keeps all six faces, exactly as bright; only its top knows the color of the wheat on it.
        Assert.Equal(6, g.Start(FaceGroups.Count));
        for (int i = 0; i < 6; i++)
        {
            bool top = (faces[i * 2] >> 12 & 7) == BlockRegistry.Top;
            Assert.Equal((alone[i * 2], alone[i * 2 + 1] | (top ? Registry.Models.GroundOf(wheat) : 0)), (faces[i * 2], faces[i * 2 + 1]));
        }
        for (int i = 6; i < 6 + count; i++)
        {
            uint where = faces[i * 2] & 0xFFF, rest = faces[i * 2 + 1];
            Assert.Equal(1u, rest >> 15 & 1);
            bool upper = where == (5u | 6u << 4 | 5u << 8);
            Assert.True(upper || where == (6u | 5u << 4 | 5u << 8));
            int first = upper ? entry.FirstAt(5, 6, 5) : entry.FirstAt(6, 5, 5), number = (int)(rest >> 16) - first;
            Assert.InRange(number, 0, entry.Count - 1);
            Assert.Equal(i - 6 < detailCount, entry.Model.Quads[number].IsDetail);
        }
    }

    [Fact]
    public void AFieldIsTurnedAllWays()
    {
        var entry = Registry.Models.Of(Id("wheat_ripe"))!;
        var turns = Enumerable.Range(0, 400).GroupBy(i => (entry.FirstAt(i % 20, 7, i / 20 - 10) - entry.First) / entry.Count).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal([0, 1, 2, 3], turns.Keys.Order());
        Assert.All(turns.Values, count => Assert.InRange(count, 60, 140));
    }

    [Fact]
    public void TheGroundUnderAFieldKnowsItsColor_AlsoAcrossChunks()
    {
        ushort wheat = Id("wheat_ripe"), field = Id("field");
        var coord = new ChunkCoord(0, 0, 0, 0);
        var above = new ChunkCoord(0, 1, 0, 0);
        var blocks = new ushort[4096];
        blocks[3 * 256 + 4 * 16 + 5] = field;
        blocks[3 * 256 + 5 * 16 + 5] = wheat;
        blocks[3 * 256 + 4 * 16 + 9] = field;
        blocks[7 * 256 + 15 * 16 + 7] = field;
        var upper = new ushort[4096];
        upper[7 * 256 + 7] = wheat;
        _session.ChunkProvider.Chunkdata[above] = new ChunkData(above, upper);
        using var mesher = new Lod0Mesher(coord, new ChunkData(coord, blocks), _session.ChunkProvider, Registry);
        var ground = mesher.CpuFaces.ToArray().Take(mesher.Groups.Start(FaceGroups.Count) * 2).Chunk(2).Where(f => f[1] >> 15 != 0).ToDictionary(f => f[0] & 0x7FFF, f => f[1] & 0xFFFF0000);
        uint color = Registry.Models.GroundOf(wheat);
        Assert.NotEqual(0u, color);
        Assert.Equal(new() { [3u | 4 << 4 | 5 << 8] = color, [7u | 15 << 4 | 7 << 8] = color }, ground);
    }

    [Fact]
    public void AFarFieldHasNoHoles()
    {
        ushort LayerOf(string block)
        {
            var coord = new ChunkCoord(0, 0, 0, 1);
            var blocks = new ushort[4096];
            blocks[3 * 256 + 4 * 16 + 5] = Id(block);
            using var mesher = new Lod1Mesher(coord, new ChunkData(coord, blocks), _session.ChunkProvider, Registry);
            return Assert.Single(mesher.CpuFaces.ToArray().Take(6).Select(word => (ushort)(word >> 15)).Distinct());
        }
        Assert.Equal(Registry.TextureLayer("core:wheat_straw"), LayerOf("wheat_ripe"));
        Assert.Equal(Registry.TextureLayer("core:carrot_leaf"), LayerOf("carrot_ripe"));
        Assert.Equal(Registry.TextureLayer("core:potato_leaf"), LayerOf("potato_ripe"));
        Assert.Equal(Registry.Get(Id("field"), BlockRegistry.Top), LayerOf("wheat_sprouts"));
        Assert.Equal(Registry.Get(Id("stone"), BlockRegistry.Top), LayerOf("stone"));
    }

    [Theory]
    [InlineData("yellow", 0.5f)]
    [InlineData("#C39D4", 0.5f)]
    [InlineData("#C39D49", 0)]
    [InlineData("#C39D49", 1.5f)]
    public void AGroundThatIsNoColorIsRefused(string color, float cover) =>
        Assert.Contains("wheat.json", Assert.Throws<InvalidDataException>(() => new BlockModels().SetGround(1, color, cover, "wheat.json")).Message);

    [Fact]
    public void AGroundIsFourTimesFourBits()
    {
        var models = new BlockModels();
        models.SetGround(1, "#FF0033", 1, "");
        Assert.Equal(0xF30F0000u, models.GroundOf(1));
        Assert.Equal(0u, models.GroundOf(2));
    }

    [Fact]
    public void AShadowStandsAsItsBlockIsDrawn()
    {
        ushort wheat = Id("wheat_ripe");
        var coord = new ChunkCoord(-2, 3, 5, 0);
        var blocks = new ushort[4096];
        for (int x = 0; x < 16; x++) for (int z = 0; z < 16; z++) blocks[x * 256 + 7 * 16 + z] = wheat;
        using var mesher = new Lod0Mesher(coord, new ChunkData(coord, blocks), _session.ChunkProvider, Registry);
        Assert.Equal(256, mesher.ModelBlocks!.Length);
        var entry = Registry.Models.Of(wheat)!;
        // The number of the first quad of each block in the picture.
        var first = mesher.CpuFaces.ToArray().Chunk(2).GroupBy(f => f[0] & 0xFFF).ToDictionary(g => g.Key, g => (int)g.Min(f => f[1] >> 16));
        foreach (uint word in mesher.ModelBlocks)
        {
            var (_, turn, block) = BlockModels.UnpackPlaced(word);
            Assert.Equal(wheat, block);
            Assert.Equal(first[word & 0xFFF], entry.First + turn * entry.Count);
        }
        for (int turn = 0; turn < 4; turn++)
        {
            var place = ModelShadows.PlaceOf(new(3, 4, 5), turn);
            foreach (var quad in entry.Model.Quads)
                for (int c = 0; c < 4; c++)
                    Assert.True(Vector3.Distance(Vector3.Transform(quad.Corners[c].Position, place), quad.Turned(turn).Corners[c].Position + new Vector3(3, 4, 5)) < 1e-4f);
        }
    }

    [Fact]
    public void APlacedBlockFitsIntoAWord() =>
        Assert.Equal((new Vector3(15, 1, 14), 3, (ushort)65535), BlockModels.UnpackPlaced(BlockModels.PackPlaced(15, 1, 14, 3, 65535)));

    [Fact]
    public void TheCullerLearnsWhereModelsEndAndWhichAreDetails()
    {
        var node = LodCuller.NodeFor(new(1, 2, 3, 0), 0, 1, MeshFormat.Faces, new FaceGroups([0, 1, 2, 3, 4, 5, 6]), modelCount: 5000, modelDetailCount: 1300);
        Assert.NotEqual(0u, node.KeyYL & LodCuller.ModelsBit);
        Assert.Equal(5006u, node.Reserved & (1u << LodCuller.ModelEndBits) - 1);
        Assert.Equal(2u, node.Reserved >> LodCuller.ModelEndBits); // Whole steps of 512, the rest is drawn everywhere.
    }

    [Fact]
    public void AnIconShowsTheModel()
    {
        var red = new RgbaImage(1, 1, [200, 0, 0, 255]);
        var icon = BlockIcon.RenderModel(32, BlockModel.Parse(Glb(twoSided: true), "card"), _ => red);
        var middle = icon.At(16, 16);
        Assert.Equal(255, middle.A);
        Assert.InRange(middle.R, 60, 200);
        Assert.Equal(0, icon.At(31, 0).A);
    }

    private BlockRegistry WithMod(string model, byte[] glb)
    {
        foreach (string folder in new[] { "Blocks", "Models" }) Directory.CreateDirectory(Path.Combine(_mods, "lamps", folder));
        File.WriteAllText(Path.Combine(_mods, "lamps", "mod.json"), """{ "id": "lamps", "version": "1" }""");
        File.WriteAllText(Path.Combine(_mods, "lamps", "Blocks", "torch.json"),
            $$"""{ "properties": { "model": { "mesh": "{{model}}" }, "lightEmission": 12, "isSolid": false }, "textures": { "sides": "core:stone" } }""");
        File.WriteAllBytes(Path.Combine(_mods, "lamps", "Models", "torch.glb"), glb);
        var set = ModSet.Load(ContentFolders.Root, new ModOptions(_mods), _ => { });
        var registry = new BlockRegistry();
        ContentFolders.Using(set.Content, () => registry.InitializeHeadless(ContentFolders.Root));
        return registry;
    }

    [Fact]
    public void AModAddsABlockWithAModel()
    {
        var registry = WithMod("lamps:torch", Glb(height: 0.5f));
        ushort torch = registry.GetBlockId("lamps:torch");
        Assert.Equal(1, registry.Models.Of(torch)!.Turns);
        Assert.Equal(0.5f, BlockShapes.Boxes(registry.ShapeOf(torch))[0].MaxY);
    }

    [Fact]
    public void AModelThatIsMissingOrShowsAnUnknownTextureIsNamed()
    {
        Assert.Contains("lamps:tors", Assert.Throws<InvalidDataException>(() => WithMod("lamps:tors", Glb())).Message);
        Assert.Contains("core:nothing", Assert.Throws<InvalidDataException>(() => WithMod("lamps:torch", Glb(material: "core:nothing"))).Message);
    }
}
