using System.Numerics;
using System.Runtime.InteropServices;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Vegetation;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.Vulkan;
using EdwinCraft.Player;
using Silk.NET.Vulkan;

namespace EdwinCraft.Tests;

/// <summary>Culling of trees and characters: nothing visible may be left out, and what is clearly outside must be.</summary>
public class ObjectCullingTests
{
    private static Frustum Build(Camera cam) =>
        cam.CreateFrustum(cam.GetViewMatrix(), Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, 16f / 9, 0.1f, 500));

    private static Camera Looking(Vector3 position, Vector3 front) => new(position) { Front = Vector3.Normalize(front) };

    private static bool Contains(in Frustum f, Vector3 p) => f.IntersectsSphere(p, 0);

    [Fact]
    public void BoxesAndSpheresWithAVisiblePoint_AreNeverCulled()
    {
        var rng = new Random(7);
        float Rand(float range) => (rng.NextSingle() * 2 - 1) * range;
        int visible = 0;
        for (int i = 0; i < 20000; i++)
        {
            var frustum = Build(Looking(new(Rand(1000), Rand(100), Rand(1000)), new(Rand(1), Rand(1), Rand(1) + 0.01f)));
            var half = new Vector3(rng.NextSingle(), rng.NextSingle(), rng.NextSingle()) * 20;
            var point = new Vector3(Rand(1000), Rand(100), Rand(1000));
            if (!Contains(frustum, point)) continue;
            visible++;
            var center = point + new Vector3(Rand(half.X), Rand(half.Y), Rand(half.Z));
            Assert.True(frustum.IntersectsBox(center, half + new Vector3(0.01f)));
            Assert.True(frustum.IntersectsSphere(center, half.Length() + 0.01f));
        }
        Assert.True(visible > 100, $"only {visible} points were in view");
    }

    [Fact]
    public void TreeBatch_BesideOrBehindThePlayer_IsCulled()
    {
        var frustum = Build(Looking(new(8, 80, 8), -Vector3.UnitZ));
        TreeBatchMesh At(float x, float z) => new() { Origin = new(x, 0, z), BoundsMin = new(-3, 70, -3), BoundsMax = new(19, 95, 19) };
        Assert.True(At(0, -64).IsVisible(frustum, new(8, 80, 8)));
        Assert.True(At(0, 0).IsVisible(frustum, new(8, 80, 8)));
        Assert.False(At(0, 32).IsVisible(frustum, new(8, 80, 8)));
        Assert.False(At(128, -64).IsVisible(frustum, new(8, 80, 8)));
        // Same column, but far below the view.
        var below = new TreeBatchMesh { Origin = new(0, 0, -64), BoundsMin = new(0, -60, 0), BoundsMax = new(16, -30, 16) };
        Assert.False(below.IsVisible(frustum, new(8, 80, 8)));
    }

    [Fact]
    public void FallingTree_StaysVisible_WhileItsCrownIs()
    {
        // The base stands behind the player; the crown falls 15 blocks forward into view.
        var frustum = Build(Looking(new(0, 2, 0), -Vector3.UnitZ));
        var tree = new TreeBatchMesh { Origin = new(0, 0, 5), BoundsMin = new(-3, 0, -3), BoundsMax = new(3, 15, 3) };
        Assert.False(tree.IsVisible(frustum, new(0, 2, 0)));
        Assert.True(tree.IsVisibleTurned(frustum, new(0, 2, 0)));
    }

    [Fact]
    public void TreesAreDrawn_NearestBoxFirst_AndEmptyBatchesNotAtAll()
    {
        var viewer = new Vector3(100, 20, 100);
        TreeBatchMesh At(float x, float z, float width = 16, int indices = 3) =>
            new() { Origin = new(x, 0, z), BoundsMin = default, BoundsMax = new(width, 40, 16), IndexCount = indices };
        // The wide one starts further away than the narrow one and still reaches closer.
        TreeBatchMesh far = At(300, 100), around = At(92, 92), narrow = At(140, 92), wide = At(20, 92, width: 70), empty = At(100, 100, indices: 0);
        var order = new List<TreeRenderer.Drawn>();
        // Twice: the list is used again in every frame.
        for (int frame = 0; frame < 2; frame++)
            TreeRenderer.NearestFirst([.. new[] { far, narrow, empty, wide, around }.Select(m => (m, Matrix4x4.Identity))], viewer, order);
        Assert.Equal([around, wide, narrow, far], order.Select(d => d.Mesh));
        Assert.Equal(0, order[0].Distance);
        Assert.Equal(200 - TreeBatchMesh.WindReach, order[3].Distance, 1e-3f);
    }

    private static bool Near(Vector3 a, Vector3 b) => Vector3.Distance(a, b) < 1e-3f;

    [Fact]
    public void OcclusionBox_IsRelativeToTheViewer_AndHoldsWindAndEveryFallingAngle()
    {
        var viewer = new Vector3(100, 50, -20);
        var tree = new TreeBatchMesh { Origin = new(110, 40, -40), BoundsMin = new(-3, 0, -2), BoundsMax = new(3, 15, 2) };
        var standing = tree.OcclusionBox(viewer, turned: false);
        Assert.Equal(tree.Origin + tree.BoundsMin - new Vector3(TreeBatchMesh.WindReach) - viewer, standing.Low, Near);
        Assert.Equal(tree.Origin + tree.BoundsMax + new Vector3(TreeBatchMesh.WindReach) - viewer, standing.High, Near);

        var turned = tree.OcclusionBox(viewer, turned: true);
        for (int step = 0; step < 16; step++)
            foreach (var axis in new[] { Vector3.UnitX, Vector3.UnitZ, Vector3.Normalize(new(1, 0, 1)) })
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) != 0 ? 3 : -3, (i & 2) != 0 ? 15 : 0, (i & 4) != 0 ? 2 : -2);
                    var p = tree.Origin - viewer + Vector3.Transform(corner, Matrix4x4.CreateFromAxisAngle(axis, MathF.PI * step / 8));
                    Assert.Equal(p, Vector3.Clamp(p, turned.Low, turned.High));
                }
    }

    [Fact]
    public void OcclusionTypes_MatchTheirGpuLayout()
    {
        Assert.Equal(32, Marshal.SizeOf<OcclusionBox>());
        Assert.Equal(12, (int)Marshal.OffsetOf<OcclusionBox>("<DepthPull>k__BackingField"));
        Assert.Equal(16, (int)Marshal.OffsetOf<OcclusionBox>("<High>k__BackingField"));
        // occlusion.comp clears the second word of either command.
        Assert.Equal(16, Marshal.SizeOf<DrawIndirectCommand>());
        Assert.Equal(20, Marshal.SizeOf<DrawIndexedIndirectCommand>());
        Assert.Equal(4, (int)Marshal.OffsetOf<DrawIndirectCommand>("InstanceCount"));
        Assert.Equal(4, (int)Marshal.OffsetOf<DrawIndexedIndirectCommand>("InstanceCount"));
    }

    [Theory]
    [InlineData("cull.comp")]
    [InlineData("occlusion.comp")]
    public void OcclusionShaders_IncludeTheSharedTest(string file)
    {
        string source = Shader.ReadSource(Shader.PathOf(file));
        Assert.DoesNotContain("#include", source);
        Assert.StartsWith("#version", source);
        Assert.Contains("bool isUnoccluded(vec3 low, vec3 high, float depthPull)", source);
    }

    [Fact]
    public void TreeBounds_HoldEveryVertex()
    {
        var skeleton = TreeSkeleton.Grow(TreeSpecies.LoadAll()[0], 5, 1, new HashSet<uint>());
        var vertices = new List<TreeVertex>();
        TreeMesher.Build([new TreeMeshInput(skeleton, new(4, 70, 9), 0)], 0, vertices, []);
        var (min, max) = TreeBatchMesh.BoundsOf(vertices.ToArray());
        Assert.All(vertices, v => Assert.Equal(v.Position, Vector3.Clamp(v.Position, min, max)));
        Assert.True(min.Y > 65 && max.Y > min.Y + 3);
    }

    [Fact]
    public void CharacterSphere_HoldsEveryClipOfEveryModel()
    {
        var worst = new List<string>();
        foreach (var (name, model) in CharacterModel.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "Content", "Core", "Characters")))
        {
            float[] data = CharacterMesh.Build(model);
            var (center, radius) = CharacterMesh.BoundingSphere(model, data);
            var animator = new CharacterAnimator(model);
            foreach (string clip in model.Clips.Keys)
            {
                animator.Play(clip);
                for (int step = 0; step < 8; step++)
                {
                    animator.Seek(animator.Clip!.Length * step / 8);
                    float farthest = 0;
                    for (int v = 0; v < data.Length; v += CharacterMesh.Stride)
                        farthest = MathF.Max(farthest, Vector3.Distance(center, CharacterMesh.Posed(model, animator.Pose, data.AsSpan(v, CharacterMesh.Stride))));
                    if (farthest > radius) worst.Add($"{name}/{clip} at step {step} reaches {farthest / radius * CharacterMesh.PoseMargin:0.00} times the rest radius");
                }
            }
        }
        Assert.True(worst.Count == 0, string.Join('\n', worst));
    }
}
