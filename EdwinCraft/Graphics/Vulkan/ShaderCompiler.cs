using System.Runtime.InteropServices;
using Silk.NET.Core.Contexts;
using Silk.NET.Core.Native;
using Silk.NET.Shaderc;

namespace EdwinCraft.Graphics.Vulkan;

public enum ShaderStage { Vertex, Fragment, Compute }

/// <summary>
/// Compiles the game's GLSL to SPIR-V when it starts. Uniforms outside of blocks, which Vulkan's GLSL does not know,
/// are collected into one block per stage ("relaxed" rules). Nothing is optimized away, because the names of the
/// uniforms must survive and the graphics driver optimizes anyway.
/// </summary>
public static unsafe class ShaderCompiler
{
    private static readonly Shaderc Api = Load();
    // Kept until the game ends: releasing the last compiler throws away the tables of everything GLSL knows, and building
    // them again takes much longer than compiling a shader of the game.
    private static readonly Compiler* Compiler = Api.CompilerInitialize();

    // Found by .NET itself: Silk's own search does not know every Linux distribution and misses the file that comes with
    // the game there.
    private static Shaderc Load()
    {
        nint library = NativeLibrary.Load("shaderc_shared", typeof(ShaderCompiler).Assembly, null);
        return new Shaderc(new LamdaNativeContext(name => NativeLibrary.TryGetExport(library, name, out nint function) ? function : 0));
    }

    /// <param name="name">Named in error messages.</param>
    public static SpirvModule Compile(string source, ShaderStage stage, string name)
    {
        var options = Api.CompileOptionsInitialize();
        CompilationResult* result = null;
        try
        {
            Api.CompileOptionsSetTargetEnv(options, TargetEnv.Vulkan, (uint)EnvVersion.Vulkan13);
            // The lowest version that knows rays. Later ones replace "discard" by instructions that need further device features.
            Api.CompileOptionsSetTargetSpirv(options, SpirvVersion.Shaderc14);
            Api.CompileOptionsSetOptimizationLevel(options, OptimizationLevel.Zero);
            Api.CompileOptionsSetVulkanRulesRelaxed(options, 1);
            Api.CompileOptionsSetAutoBindUniforms(options, 1);
            Api.CompileOptionsSetAutoMapLocations(options, 1);
            var kind = stage switch
            {
                ShaderStage.Vertex => ShaderKind.VertexShader, ShaderStage.Fragment => ShaderKind.FragmentShader, _ => ShaderKind.ComputeShader
            };
            int bytes = System.Text.Encoding.UTF8.GetByteCount(source);
            result = Api.CompileIntoSpv(Compiler, source, (nuint)bytes, kind, name, "main", options);
            if (Api.ResultGetCompilationStatus(result) != CompilationStatus.Success)
                throw new InvalidDataException($"Error compiling shader {name}: {Api.ResultGetErrorMessageS(result)}");
            return new SpirvModule(new ReadOnlySpan<byte>(Api.ResultGetBytes(result), (int)Api.ResultGetLength(result)));
        }
        finally
        {
            if (result != null) Api.ResultRelease(result);
            Api.CompileOptionsRelease(options);
        }
    }
}
