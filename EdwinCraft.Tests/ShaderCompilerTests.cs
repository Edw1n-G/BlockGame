using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Tests;

/// <summary>Every shader of the game compiles and its numbers fit together; needs no graphics card.</summary>
public class ShaderCompilerTests
{
    // Programs whose stages have different file names; all others are pairs of the same name.
    private static readonly Dictionary<string, string[]> OtherFragments = new()
    {
        ["frustum.vert"] = ["highlight.frag"],
        ["screen.vert"] = ["show.frag", "glow.frag", "retro.frag"],
    };

    private static string Folder => Path.GetDirectoryName(Shader.PathOf("shader.vert"))!;

    public static TheoryData<string> VertexShaders => [.. Directory.GetFiles(Folder, "*.vert").Select(f => Path.GetFileName(f)).Order()];
    public static TheoryData<string> ComputeShaders => [.. Directory.GetFiles(Folder, "*.comp").Select(f => Path.GetFileName(f)).Order()];

    [Theory, MemberData(nameof(VertexShaders))]
    public void DrawingProgramsCompileAndTheirStagesAgree(string vertex)
    {
        foreach (string fragment in OtherFragments.GetValueOrDefault(vertex, [Path.ChangeExtension(vertex, ".frag")]))
        {
            CheckProgram(Shader.CompileProgram(Shader.PathOf(vertex), Shader.PathOf(fragment)));
            // As on a card that can trace rays.
            CheckProgram(Shader.CompileProgram(Shader.PathOf(vertex), Shader.PathOf(fragment), [Shader.RayQueryDefine]));
        }
    }

    [Fact]
    public void TerrainCompilesWithSeeThroughWater() =>
        CheckProgram(Shader.CompileProgram(Shader.PathOf("shader.vert"), Shader.PathOf("shader.frag"), ["FLUID_DITHER"]));

    [Theory, MemberData(nameof(ComputeShaders))]
    public void ComputeProgramsCompile(string compute) => CheckBindings(Shader.CompileProgram(Shader.PathOf(compute)));

    private static void CheckProgram(SpirvModule[] modules)
    {
        CheckBindings(modules);
        // What the fragment stage reads has the number the vertex stage writes it to.
        var written = modules[0].Varyings.Where(v => v.Output).ToDictionary(v => v.Name, v => modules[0].Words[v.LocationWord]);
        Assert.Equal(written.Count, written.Values.Distinct().Count());
        foreach (var read in modules[1].Varyings.Where(v => !v.Output))
            Assert.Equal(written[read.Name], modules[1].Words[read.LocationWord]);
    }

    private static void CheckBindings(SpirvModule[] modules)
    {
        // One number stands for one thing, in every stage.
        foreach (var number in modules.SelectMany(m => m.Bindings).GroupBy(b => b.Binding))
            Assert.Single(number.Select(b => (b.Name, b.Kind)).Distinct());
        foreach (var binding in modules.SelectMany(m => m.Bindings))
            Assert.Equal(binding.Kind == BindingKind.StorageBuffer, binding.Binding < Shader.FirstFreeBinding);
    }

    [Fact]
    public void UniformsHaveTheirNamesOffsetsAndSizes()
    {
        const string source = """
            #version 460 core
            uniform float uFirst;
            uniform vec3 uColor;
            uniform float uList[3];
            uniform mat4 uTurn;
            uniform sampler2D uPicture;
            layout(std430, binding = 5) readonly buffer Numbers { uint number[]; };
            out vec4 color;
            void main() { color = uTurn * vec4(uColor * uFirst * uList[2], number[0]) + texture(uPicture, vec2(0)); }
            """;
        var module = ShaderCompiler.Compile(source, ShaderStage.Fragment, "test.frag");
        var uniforms = module.Uniforms.ToDictionary(u => u.Name);
        // std140: a vec3 starts at a multiple of 16, and so does every element of an array.
        Assert.Equal(new SpirvUniform("uFirst", 0, 4, 0), uniforms["uFirst"]);
        Assert.Equal(new SpirvUniform("uColor", 16, 12, 0), uniforms["uColor"]);
        Assert.Equal((32, 16), (uniforms["uList"].Offset, uniforms["uList"].Stride));
        Assert.Equal((80, 64), (uniforms["uTurn"].Offset, uniforms["uTurn"].Size));
        Assert.Equal(144, module.UniformBytes);
        Assert.Contains(module.Bindings, b => b is { Name: "uPicture", Kind: BindingKind.Texture });
        Assert.Contains(module.Bindings, b => b is { Kind: BindingKind.StorageBuffer, Binding: 5 });
    }

    [Fact]
    public void MistakesNameFileAndLine()
    {
        var error = Assert.ThrowsAny<Exception>(() => ShaderCompiler.Compile("#version 460 core\nvoid main() { nothing = 1; }", ShaderStage.Vertex, "broken.vert"));
        Assert.Contains("broken.vert:2", error.Message);
    }

    [Fact]
    public void DefinesGoAfterTheVersionLine() =>
        Assert.Equal("#version 460 core\n#define A\n#define B\nvoid main() {}", Shader.InsertDefines("#version 460 core\nvoid main() {}", ["A", "B"]));
}
