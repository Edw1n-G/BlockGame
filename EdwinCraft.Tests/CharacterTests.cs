using System.Numerics;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Settings;
using EdwinCraft.Player;

namespace EdwinCraft.Tests;

public sealed class CharacterTests
{
    private static string CharacterFolder => Path.Combine(AppContext.BaseDirectory, "Content", "Core", "Characters");

    private const string TwoParts = """
        {
          // comments and trailing commas are fine in hand-written files
          "parts": [
            { "name": "body", "pivot": [0, 1, 0], "shapes": [ { "type": "box", "from": [-0.2, 0, -0.2], "to": [0.2, 0.5, 0.2] } ] },
            { "name": "arm", "parent": "body", "pivot": [0.3, 0.4, 0], "color": "#f00",
              "shapes": [ { "type": "prism", "from": [0, 0, 0], "to": [0, -0.4, 0], "radius": 0.05, "sides": 4 } ] },
          ],
          "clips": {
            "idle": { "length": 1, "keys": { "arm": [ { "time": 0, "rotate": [0, 0, 0] }, { "time": 0.5, "rotate": [90, 0, 0] } ] } },
            "wave": { "length": 1, "fps": 4, "loop": false, "keys": { "arm": [ { "time": 0, "rotate": [0, 0, 0] }, { "time": 1, "rotate": [0, 0, 100] } ] } },
          },
        }
        """;

    [Fact]
    public void ShippedCharactersLoadAndThePlayerHasEveryMovementClip()
    {
        var models = CharacterModel.LoadDirectory(CharacterFolder);
        Assert.Contains("player", models.Keys);
        Assert.True(models.Count >= 2, "at least one NPC kind besides the player");
        foreach (string clip in new[] { "idle", "walk", "run", "fall", "swim", "fly" })
            Assert.Contains(clip, models["player"].Clips.Keys);
        foreach (var model in models.Values)
        {
            Assert.Contains("idle", model.Clips.Keys);
            Assert.Contains("walk", model.Clips.Keys);
            Assert.NotEmpty(CharacterMesh.Build(model));
        }
    }

    [Fact]
    public void ShippedCharactersStandOnTheirFeetAndFitThePlayerBody()
    {
        foreach (var (name, model) in CharacterModel.LoadDirectory(CharacterFolder))
        {
            var animator = new CharacterAnimator(model);
            var (min, max) = Bounds(model, animator.Pose);
            Assert.InRange(min.Y, -0.03f, 0.03f); // Feet on the ground at rest.
            Assert.InRange(max.Y, model.Grown == null ? 0.5f : 0.3f, PlayerBody.Height + 0.15f);
            Assert.True(max.X - min.X < 1.2f, $"{name} is too wide");
        }
    }

    [Fact]
    public void PartsFollowTheirParentsPivotAndRotation()
    {
        var model = CharacterModel.Parse(TwoParts, "test");
        var animator = new CharacterAnimator(model);
        Assert.True(animator.Play("idle"));
        Assert.Equal(new Vector3(0.3f, 1.4f, 0), Vector3.Transform(Vector3.Zero, animator.Pose[1]));
        animator.Update(0.5f);
        // Pitched 90 degrees, a limb hanging down now points backwards (-Z).
        var hand = Vector3.Transform(new Vector3(0, -0.4f, 0), animator.Pose[1]);
        AssertNear(new Vector3(0.3f, 1.4f, -0.4f), hand);
    }

    [Fact]
    public void SwitchingClipsBlendsFromTheLastPose()
    {
        var model = CharacterModel.Parse(TwoParts, "test");
        var animator = new CharacterAnimator(model);
        animator.Play("idle");
        animator.Update(0.5f);
        var before = animator.Pose[1];
        animator.Play("wave");
        animator.Update(0);
        AssertNear(Vector3.Transform(new Vector3(0, -0.4f, 0), before), Vector3.Transform(new Vector3(0, -0.4f, 0), animator.Pose[1]));
        animator.Update(CharacterAnimator.FadeSeconds);
        Assert.NotEqual(before, animator.Pose[1]);
    }

    [Fact]
    public void FpsSnapsTimeAndNonLoopingClipsHoldTheLastKey()
    {
        var model = CharacterModel.Parse(TwoParts, "test");
        var animator = new CharacterAnimator(model);
        animator.Play("wave");
        animator.Update(0.3f);
        var a = animator.Pose[1];
        animator.Update(0.1f); // 0.4 s: still the 0.25 s pose at 4 fps.
        Assert.Equal(a, animator.Pose[1]);
        animator.Update(5f);
        Assert.Equal(1f, animator.Time);
        var hand = Vector3.Transform(new Vector3(0, -0.4f, 0), animator.Pose[1]);
        Assert.True(hand.X > 0.3f + 0.35f, "rolled 100 degrees outwards");
    }

    [Fact]
    public void LoopingTracksWrapFromTheLastKeyToTheFirst()
    {
        var track = new CharacterTrack([new(0.2f, new Vector3(10, 0, 0), Vector3.Zero), new(0.6f, new Vector3(30, 0, 0), Vector3.Zero)]);
        Assert.Equal(20, track.Sample(0.4f, 1, loop: true).Rotate.X, 3);
        // From 0.6 (30) back to 0.2 + 1.0 (10), halfway at 0.9; time 0 lies two thirds along.
        Assert.Equal(20, track.Sample(0.9f, 1, loop: true).Rotate.X, 3);
        Assert.Equal(30 - 20 * 2 / 3f, track.Sample(0f, 1, loop: true).Rotate.X, 3);
        Assert.Equal(10, track.Sample(0f, 1, loop: false).Rotate.X, 3);
        Assert.Equal(30, track.Sample(0.9f, 1, loop: false).Rotate.X, 3);
    }

    [Theory]
    [InlineData("""{ "type": "prism", "from": [0, 0, 0], "to": [0.2, 1, 0.1], "radius": [0.3, 0.1], "sides": 5, "squash": 0.6, "twist": 20 }""")]
    [InlineData("""{ "type": "cone", "from": [0, 0, 0], "to": [0, 0, 1], "radius": 0.3, "sides": 3 }""")]
    [InlineData("""{ "type": "ball", "center": [0, 0, 0], "radius": [0.3, 0.5, 0.2], "sides": 7, "rings": 4 }""")]
    [InlineData("""{ "type": "box", "from": [0.3, 0, -0.2], "to": [-0.1, 0.4, 0.5] }""")]
    public void ShapeTrianglesFaceOutwardsForBackFaceCulling(string shape)
    {
        var model = CharacterModel.Parse($$"""{ "parts": [ { "name": "p", "shapes": [ {{shape}} ] } ] }""", "shape");
        float[] data = CharacterMesh.Build(model);
        Assert.Equal(0, data.Length % (CharacterMesh.Stride * 3));
        var center = Vector3.Zero;
        int vertices = data.Length / CharacterMesh.Stride;
        for (int v = 0; v < vertices; v++) center += Position(data, v);
        center /= vertices;
        for (int t = 0; t < vertices; t += 3)
        {
            Vector3 a = Position(data, t), b = Position(data, t + 1), c = Position(data, t + 2);
            var winding = Vector3.Cross(b - a, c - a);
            var stored = new Vector3(data[t * CharacterMesh.Stride + 3], data[t * CharacterMesh.Stride + 4], data[t * CharacterMesh.Stride + 5]);
            Assert.True(Vector3.Dot(winding, (a + b + c) / 3 - center) > 0, $"triangle {t / 3} faces inwards");
            Assert.True(Vector3.Dot(Vector3.Normalize(winding), stored) > 0.3f, "smoothed normal leans away from the face");
        }
    }

    [Fact]
    public void ShippedCharactersStayWithinAPlayStationStyleTriangleBudget()
    {
        foreach (var (name, model) in CharacterModel.LoadDirectory(CharacterFolder))
            Assert.InRange(CharacterMesh.TriangleCount(model), 800, 1500);
    }

    [Fact]
    public void SmoothBallsGetRadialNormalsAndFlatOnesKeepFaceNormals()
    {
        foreach (bool smooth in new[] { true, false })
        {
            var model = CharacterModel.Parse($$"""{ "smooth": {{(smooth ? "true" : "false")}}, "parts": [ { "name": "p", "shapes": [ { "type": "ball", "radius": 1, "sides": 12, "rings": 8 } ] } ] }""", "b");
            float[] data = CharacterMesh.Build(model);
            float worst = 1;
            for (int v = 0; v < data.Length / CharacterMesh.Stride; v++)
            {
                var n = new Vector3(data[v * CharacterMesh.Stride + 3], data[v * CharacterMesh.Stride + 4], data[v * CharacterMesh.Stride + 5]);
                worst = Math.Min(worst, Vector3.Dot(n, Vector3.Normalize(Position(data, v))));
            }
            if (smooth) Assert.True(worst > 0.97f, $"smooth normals deviate: {worst}");
            else Assert.True(worst < 0.97f, "flat shading keeps the facets");
        }
    }

    [Fact]
    public void OpenShellsLeaveTheFrontOpenAndDoubleSidedOnesHaveAnInside()
    {
        var single = CharacterModel.Parse("""{ "parts": [ { "name": "p", "shapes": [ { "type": "prism", "from": [0, 0, 0], "to": [0, 1, 0], "radius": 1, "sides": 8, "arc": 180 } ] } ] }""", "s");
        var both = CharacterModel.Parse("""{ "parts": [ { "name": "p", "shapes": [ { "type": "prism", "from": [0, 0, 0], "to": [0, 1, 0], "radius": 1, "sides": 8, "arc": 180, "doubleSided": true } ] } ] }""", "d");
        float[] data = CharacterMesh.Build(single);
        Assert.Equal(16, data.Length / CharacterMesh.Stride / 3); // 8 quads, no caps.
        for (int v = 0; v < data.Length / CharacterMesh.Stride; v++)
            Assert.True(Position(data, v).Z <= 1e-4f, "a 180 degree arc wraps the back only");
        Assert.Equal(2 * data.Length, CharacterMesh.Build(both).Length);
    }

    [Fact]
    public void CentersBendALatheAndColorToShadesAlongIt()
    {
        var model = CharacterModel.Parse("""
            { "parts": [ { "name": "p", "shapes": [ { "type": "prism", "radius": [0.1, 0.1, 0.1], "color": "#000000", "colorTo": "#ffffff",
              "centers": [[0, 0, 0], [0, 1, 0.5], [0, 2, 0]] } ] } ] }
            """, "c");
        float[] data = CharacterMesh.Build(model);
        bool bent = false;
        for (int v = 0; v < data.Length / CharacterMesh.Stride; v++)
        {
            var p = Position(data, v);
            float gray = data[v * CharacterMesh.Stride + 6];
            Assert.Equal(p.Y / 2, gray, 2);
            if (MathF.Abs(p.Y - 1) < 1e-3f) bent |= p.Z > 0.35f;
        }
        Assert.True(bent, "the middle ring sits on its own centre");
        Assert.Contains("centers", Assert.Throws<FormatException>(() => CharacterModel.Parse(
            """{ "parts": [ { "name": "p", "shapes": [ { "type": "prism", "radius": [0.1, 0.1], "centers": [[0, 0, 0], [0, 1, 0], [0, 2, 0]] } ] } ] }""", "x")).Message);
    }

    [Fact]
    public void BallCutKeepsTheTopOnly()
    {
        var model = CharacterModel.Parse("""{ "parts": [ { "name": "p", "shapes": [ { "type": "ball", "radius": 1, "cut": 90, "sides": 8, "rings": 4 } ] } ] }""", "cap");
        float[] data = CharacterMesh.Build(model);
        for (int v = 0; v < data.Length / CharacterMesh.Stride; v++)
            Assert.True(Position(data, v).Y >= -1e-4f);
    }

    [Fact]
    public void PreviewCommandLineIsRecognised()
    {
        try
        {
            Assert.False(EdwinCraft.States.CharacterPreview.Handle(["--benchmark"]));
            Assert.True(EdwinCraft.States.CharacterPreview.Handle(["--character-shot", "out.png", "--clip", "walk", "--time", "0.5", "--only", "player"]));
            var o = EdwinCraft.States.CharacterPreview.Options!;
            Assert.EndsWith("out.png", o.ShotPath);
            Assert.Equal(("walk", 0.5f, "player"), (o.Clip, o.Time, o.Only));
            Assert.True(Directory.Exists(EdwinCraft.States.CharacterPreview.FindCharacterFolder()));
        }
        finally { EdwinCraft.States.CharacterPreview.Options = null; }
    }

    [Theory]
    [InlineData("""{ "parts": [] }""", "at least one part")]
    [InlineData("""{ "parts": [ { "name": "a", "parent": "b" }, { "name": "b" } ] }""", "must be listed before")]
    [InlineData("""{ "parts": [ { "name": "a", "color": "blue" } ] }""", "#rrggbb")]
    [InlineData("""{ "parts": [ { "name": "a", "shapes": [ { "type": "star" } ] } ] }""", "unknown type")]
    [InlineData("""{ "parts": [ { "name": "a" } ], "clips": { "idle": { "length": 1, "keys": { "b": [ { "time": 0 } ] } } } }""", "unknown part 'b'")]
    [InlineData("""{ "parts": [ { "name": "a" } ], "clips": { "idle": { "keys": {} } } }""", "length > 0")]
    [InlineData("""{ "parts": [ { "name": "a", "pivot": [1, 2] } ] }""", "three numbers")]
    [InlineData("""{ "parts": [ """, "Character 'bad'")]
    public void MistakesInAFileAreReportedByName(string json, string message)
    {
        var e = Assert.Throws<FormatException>(() => CharacterModel.Parse(json, "bad"));
        Assert.Contains("bad", e.Message);
        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void NpcsWanderOnFlatGroundStayNearHomeAndOutOfWater()
    {
        var model = CharacterModel.LoadDirectory(CharacterFolder)["villager"];
        // Ground at y < 0; a lake covers x > 6.
        bool Solid(int x, int y, int z) => y < 0 && x <= 6;
        bool Water(int x, int y, int z) => x > 6 && y < 0;
        var npc = new Npc(model, new Vector3(0.5f, 0, 0.5f), Solid, Water, new Random(3));
        float farthest = 0;
        bool walked = false;
        for (int i = 0; i < 60 * 120; i++)
        {
            npc.Update(1 / 60f);
            walked |= npc.Speed > 0.5f;
            farthest = Math.Max(farthest, new Vector2(npc.Body.Position.X, npc.Body.Position.Z).Length());
            Assert.True(npc.Body.Position.X < 6.9f, $"walked into the lake at {npc.Body.Position}");
        }
        Assert.True(walked);
        Assert.InRange(farthest, 1f, Npc.HomeRadius + 6);
        Assert.InRange(npc.Body.Position.Y, -0.01f, 0.01f);
    }

    [Fact]
    public void NpcsCallOutNowAndThenOnlyWhenThePlayerIsNear()
    {
        var model = CharacterModel.LoadDirectory(CharacterFolder)["witch"];
        var npc = new Npc(model, new Vector3(0.5f, 0, 0.5f), (_, y, _) => y < 0, (_, _, _) => false, new Random(7));
        int near = 0, far = 0;
        for (int i = 0; i < 60 * 120; i++)
        {
            if (npc.TakeVoiceCue(1 / 60f, new Vector3(3, 0, 0))) near++;
        }
        for (int i = 0; i < 60 * 120; i++)
        {
            if (npc.TakeVoiceCue(1 / 60f, new Vector3(VoiceTimer.Distance + 5, 0, 0))) far++;
        }
        // Two minutes with calls every 8 to 25 seconds.
        Assert.InRange(near, 120 / (int)VoiceTimer.MaxSeconds, 120 / (int)VoiceTimer.MinSeconds + 1);
        Assert.Equal(0, far);
    }

    [Fact]
    public void ReferenceInspiredNpcsHaveTheirOwnDanceWalkAndIdle()
    {
        var models = CharacterModel.LoadDirectory(CharacterFolder);
        foreach (var name in new[] { "witch", "jester", "vampire", "official" })
        {
            var model = models[name];
            Assert.True(model.Clips.ContainsKey("idle") && model.Clips.ContainsKey("walk"), name);
        }
        // The jester prances: his walk lifts the hips well off the ground, unlike the others.
        var jester = new CharacterAnimator(models["jester"]);
        jester.Play("walk");
        float highest = 0;
        for (int i = 0; i < 48; i++)
        {
            jester.Update(1 / 60f, models["jester"].WalkSpeed);
            highest = Math.Max(highest, Vector3.Transform(Vector3.Zero, jester.Pose[0]).Y - models["jester"].InverseRest[0].Translation.Y * -1);
        }
        Assert.True(highest > 0.08f, $"hips rose {highest}");
    }

    [Fact]
    public void NpcsHopOverOneBlockWallsAndTurnAtHighOnes()
    {
        var model = CharacterModel.LoadDirectory(CharacterFolder)["villager"];
        bool Solid(int x, int y, int z) => y < 0 || (Math.Abs(x) == 8 || Math.Abs(z) == 8) && y < 4;
        var npc = new Npc(model, new Vector3(0.5f, 0, 0.5f), Solid, (_, _, _) => false, new Random(5));
        for (int i = 0; i < 60 * 60; i++)
        {
            npc.Update(1 / 60f);
            Assert.InRange(npc.Body.Position.X, -7.8f, 7.8f);
            Assert.InRange(npc.Body.Position.Z, -7.8f, 7.8f);
        }
    }

    [Theory]
    [InlineData(-1.5f, 2.0f, 3.5f - 2 * MathF.PI)]
    [InlineData(3.0f, -3.0f, -6.0f + 2 * MathF.PI)]
    [InlineData(-1.5f, 1.5f, 3.0f)]
    [InlineData(0.5f, 0.25f, -0.25f)]
    public void AngleDifferenceTakesTheShortWay(float from, float to, float expected) =>
        Assert.Equal(expected, Npc.AngleDifference(from, to), 4);

    [Fact]
    public void PopulationSpawnsOnDryGroundAndRemovesFarNpcs()
    {
        var models = CharacterModel.LoadDirectory(CharacterFolder);
        var kinds = models.Where(m => m.Key != "player").Select(m => m.Value).ToList();
        bool Ground(int x, int y, int z) => y < 10;
        var population = new NpcPopulation(kinds, Ground, (_, _, _) => false, Ground, new Random(1)) { MaxCount = 3, MaxAnimals = 0 };
        var player = new Vector3(0, 10, 0);
        for (int i = 0; i < 10 * 20; i++) population.Update(0.05f, player);
        Assert.Equal(3, population.Npcs.Count);
        foreach (var npc in population.Npcs)
        {
            Assert.Equal(10, npc.Body.Position.Y, 2);
            float d = new Vector2(npc.Body.Position.X, npc.Body.Position.Z).Length();
            Assert.InRange(d, NpcPopulation.MinSpawnDistance - 4, NpcPopulation.MaxSpawnDistance + 6);
        }
        population.Update(0.05f, new Vector3(500, 10, 0));
        Assert.All(population.Npcs, npc => Assert.True(npc.Body.Position.X > 400, "old NPCs near the origin were removed"));
    }

    [Fact]
    public void NoSpawnOnWaterOrWhereTerrainIsMissing()
    {
        var kinds = new[] { CharacterModel.Parse(TwoParts, "t") };
        var flooded = new NpcPopulation(kinds, (_, y, _) => y < 0, (_, y, _) => y is >= 0 and < 3, (_, y, _) => y < 0, new Random(2));
        var unloaded = new NpcPopulation(kinds, (_, _, _) => true, (_, _, _) => false, (_, _, _) => false, new Random(2));
        for (int i = 0; i < 20; i++)
        {
            Assert.Null(flooded.FindSpawn(Vector3.Zero));
            Assert.Null(unloaded.FindSpawn(Vector3.Zero));
        }
    }

    [Fact]
    public void PlayerFigurePicksAClipFromItsMovement()
    {
        bool Floor(int x, int y, int z) => y < 0;
        var standing = new PlayerBody(Vector3.Zero, Floor);
        standing.Step(0.05f, Vector2.Zero, false);
        Assert.Equal("idle", CharacterCast.PlayerClips(standing, 0, 0)[0]);
        Assert.Equal("walk", CharacterCast.PlayerClips(standing, 4.5f, 0)[0]);
        Assert.Equal("run", CharacterCast.PlayerClips(standing, 8f, 0)[0]);
        Assert.Equal("fall", CharacterCast.PlayerClips(standing, 0, 0.5f)[0]);
        Assert.Equal("fly", CharacterCast.PlayerClips(null, 3, 0)[0]);
        var swimming = new PlayerBody(Vector3.Zero, Floor, (_, _, _) => true);
        Assert.Equal("swim", CharacterCast.PlayerClips(swimming, 0, 0)[0]);
    }

    [Fact]
    public void NpcsAreOnByDefaultPersistedAndOffForFrameBenchmarks()
    {
        Assert.True(new GameSettings().Npcs);
        Assert.False(new GameSettings { Npcs = false }.Clone().Npcs);
        var target = new GameSettings();
        UserSettings.From(new GameSettings { Npcs = false }).ApplyTo(target);
        Assert.False(target.Npcs);
        var old = new UserSettings { RenderDistance = 8, VerticalRenderDistance = 4, Lod1Distance = 8, FieldOfView = 70 };
        var fresh = new GameSettings { Npcs = false };
        old.ApplyTo(fresh);
        Assert.True(fresh.Npcs); // Files from before NPCs keep them on.
        Assert.False(EdwinCraft.Diagnostics.FrameBenchmarkOptions.Parse(["--benchmark", "--render-distance", "12"]).Settings().Npcs);
    }

    [Fact]
    public void ShippedCharactersAreOneClosedWeldedMeshWithASmallPixelTexture()
    {
        foreach (var (name, model) in CharacterModel.LoadDirectory(CharacterFolder))
        {
            var skin = model.Skin;
            Assert.NotNull(skin);

            // UV seams and hard edges split vertices, so weld by position: then every edge must be
            // shared by exactly two triangles (no loose primitives, holes or open borders).
            var ids = new Dictionary<(int, int, int), int>();
            int Id(int i)
            {
                var p = skin.Positions[i] * 1e4f;
                var key = ((int)MathF.Round(p.X), (int)MathF.Round(p.Y), (int)MathF.Round(p.Z));
                if (!ids.TryGetValue(key, out int id)) ids[key] = id = ids.Count;
                return id;
            }
            var edges = new Dictionary<(int, int), int>();
            for (int t = 0; t < skin.Indices.Length; t += 3)
                for (int k = 0; k < 3; k++)
                {
                    int a = Id(skin.Indices[t + k]), b = Id(skin.Indices[t + (k + 1) % 3]);
                    var edge = a < b ? (a, b) : (b, a);
                    edges[edge] = edges.GetValueOrDefault(edge) + 1;
                }
            Assert.All(edges.Values, uses => Assert.Equal(2, uses));

            // One PNG atlas of at most 256x256 (width and height sit in the IHDR chunk).
            Assert.NotNull(skin.Texture);
            Assert.Equal(0x89, skin.Texture[0]);
            int width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(skin.Texture.AsSpan(16));
            int height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(skin.Texture.AsSpan(20));
            Assert.InRange(width, 1, 256);
            Assert.InRange(height, 1, 256);
            Assert.All(skin.Uvs, uv => Assert.True(uv.X is >= 0 and <= 1 && uv.Y is >= 0 and <= 1, $"{name} UV {uv} is outside the atlas"));
        }
    }

    [Fact]
    public void GlbMeshesLoadWithJointsWeightsAndRestPositions()
    {
        // One triangle skinned to a root joint at the origin and a child joint at y = 1.
        var bin = new List<byte>();
        void Floats(params float[] values) { foreach (var v in values) bin.AddRange(BitConverter.GetBytes(v)); }
        Floats(0, 0, 0, 1, 0, 0, 0, 1, 0);                 // POSITION      0..36
        Floats(0, 0, 1, 0, 0, 1, 0, 0, 1);                 // NORMAL       36..72
        Floats(0, 0, 1, 0, 0, 1);                          // TEXCOORD_0   72..96
        bin.AddRange(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0 }); // JOINTS_0 96..108
        Floats(1, 0, 0, 0, 1, 0, 0, 0, 0.5f, 0.5f, 0, 0);  // WEIGHTS_0   108..156
        foreach (ushort i in new ushort[] { 0, 1, 2, 0 }) bin.AddRange(BitConverter.GetBytes(i)); // indices 156..164
        Floats(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);   // IBM joint 0  164..228
        Floats(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, -1, 0, 1);  // IBM joint 1 (column-major, y = 1)
        string json = """
            {
              "asset": { "version": "2.0" },
              "nodes": [ { "mesh": 0, "skin": 0 }, { "name": "body", "children": [2] }, { "name": "arm", "translation": [0, 1, 0] } ],
              "skins": [ { "joints": [1, 2], "inverseBindMatrices": 6 } ],
              "meshes": [ { "primitives": [ { "attributes": { "POSITION": 0, "NORMAL": 1, "TEXCOORD_0": 2, "JOINTS_0": 3, "WEIGHTS_0": 4 }, "indices": 5 } ] } ],
              "buffers": [ { "byteLength": 292 } ],
              "bufferViews": [
                { "buffer": 0, "byteOffset": 0, "byteLength": 36 }, { "buffer": 0, "byteOffset": 36, "byteLength": 36 },
                { "buffer": 0, "byteOffset": 72, "byteLength": 24 }, { "buffer": 0, "byteOffset": 96, "byteLength": 12 },
                { "buffer": 0, "byteOffset": 108, "byteLength": 48 }, { "buffer": 0, "byteOffset": 156, "byteLength": 6 },
                { "buffer": 0, "byteOffset": 164, "byteLength": 128 }
              ],
              "accessors": [
                { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" },
                { "bufferView": 1, "componentType": 5126, "count": 3, "type": "VEC3" },
                { "bufferView": 2, "componentType": 5126, "count": 3, "type": "VEC2" },
                { "bufferView": 3, "componentType": 5121, "count": 3, "type": "VEC4" },
                { "bufferView": 4, "componentType": 5126, "count": 3, "type": "VEC4" },
                { "bufferView": 5, "componentType": 5123, "count": 3, "type": "SCALAR" },
                { "bufferView": 6, "componentType": 5126, "count": 2, "type": "MAT4" }
              ]
            }
            """;
        var mesh = GltfMesh.Parse(GltfMesh.Pack(json, bin.ToArray()));
        Assert.Equal(["body", "arm"], mesh.JointNames);
        Assert.Equal([-1, 0], mesh.JointParents);
        AssertNear(new Vector3(0, 1, 0), mesh.JointRestPositions[1]);
        Assert.Equal([0, 1, 2], mesh.Indices);
        Assert.Equal(1, mesh.Joints[2].B);
        Assert.Equal(new Vector4(0.5f, 0.5f, 0, 0), mesh.Weights[2]);
        Assert.Equal(new Vector2(1, 0), mesh.Uvs[1]);
        Assert.Null(mesh.Texture);

        string dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "tri.glb"), GltfMesh.Pack(json, bin.ToArray()));
            var model = CharacterModel.Parse("""
                { "mesh": "tri.glb", "clips": { "idle": { "length": 1, "keys": { "arm": [ { "time": 0, "move": [0, 0, 1] } ] } } } }
                """, "tri", dir);
            Assert.Equal(["body", "arm"], model.Parts.Select(p => p.Name));
            var animator = new CharacterAnimator(model);
            animator.Play("idle");
            animator.Update(0.1f);
            // The arm's rest position is undone, posed, and applied again: the tip moves by the key.
            var tip = Vector3.Transform(new Vector3(0, 1, 0), model.InverseRest[1] * animator.Pose[1]);
            AssertNear(new Vector3(0, 1, 1), tip);
            Assert.Equal(1, CharacterMesh.TriangleCount(model));

            var both = Assert.Throws<FormatException>(() => CharacterModel.Parse("""
                { "mesh": "tri.glb", "parts": [ { "name": "x" } ] }
                """, "both", dir));
            Assert.Contains("mesh", both.Message);
            Assert.Throws<FormatException>(() => CharacterModel.Parse("""{ "mesh": "missing.glb" }""", "gone", dir));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void SharedClipLibrariesFillInClipsAndSkipPartsTheCharacterLacks()
    {
        string dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, CharacterModel.ClipLibraryFolder));
            File.WriteAllText(Path.Combine(dir, CharacterModel.ClipLibraryFolder, "lib.json"), """
                {
                  // "tail" is not a part of TwoParts: library clips skip it.
                  "fall": { "length": 0.5, "keys": { "arm": [ { "time": 0, "rotate": [0, 0, 60] } ], "tail": [ { "time": 0, "rotate": [1, 0, 0] } ] } },
                  "idle": { "length": 9, "keys": { "arm": [ { "time": 0, "rotate": [0, 0, 0] } ] } },
                }
                """);
            var model = CharacterModel.Parse(TwoParts.Replace("\"parts\":", "\"sharedClips\": [\"lib\"], \"parts\":"), "shared", dir);
            Assert.Equal(0.5f, model.Clips["fall"].Length);
            Assert.NotNull(model.Clips["fall"].Tracks[1]);
            // The character's own idle wins over the library's.
            Assert.Equal(1f, model.Clips["idle"].Length);

            var missing = Assert.Throws<FormatException>(() => CharacterModel.Parse(
                TwoParts.Replace("\"parts\":", "\"sharedClips\": [\"nope\"], \"parts\":"), "missing", dir));
            Assert.Contains("nope", missing.Message);
            Assert.Throws<FormatException>(() => CharacterModel.Parse(
                TwoParts.Replace("\"parts\":", "\"sharedClips\": [\"../lib\"], \"parts\":"), "escape", dir));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ShippedHumanoidNpcsGetSwimAndFallFromTheSharedLibrary()
    {
        var models = CharacterModel.LoadDirectory(CharacterFolder);
        foreach (string name in new[] { "villager", "official", "witch", "vampire", "jester" })
        {
            Assert.True(models[name].Clips.ContainsKey("swim"), $"{name} has no swim clip");
            Assert.True(models[name].Clips.ContainsKey("fall"), $"{name} has no fall clip");
        }
        Assert.DoesNotContain("swim", models["critter"].Clips.Keys);
    }

    private static Vector3 Position(float[] data, int vertex) =>
        new(data[vertex * CharacterMesh.Stride], data[vertex * CharacterMesh.Stride + 1], data[vertex * CharacterMesh.Stride + 2]);

    internal static (Vector3 Min, Vector3 Max) Bounds(CharacterModel model, Matrix4x4[] pose)
    {
        float[] data = CharacterMesh.Build(model);
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        int s = CharacterMesh.Stride;
        for (int v = 0; v < data.Length / s; v++)
        {
            // Same skinning as character.vert: blend the four joints' InverseRest * Pose.
            var p = Vector3.Zero;
            for (int k = 0; k < 4; k++)
            {
                float w = data[v * s + 15 + k];
                if (w <= 0) continue;
                int joint = (int)data[v * s + 11 + k];
                p += Vector3.Transform(Position(data, v), model.InverseRest[joint] * pose[joint]) * w;
            }
            p *= model.Scale;
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        return (min, max);
    }

    private static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-3f, $"expected {expected}, got {actual}");
}
