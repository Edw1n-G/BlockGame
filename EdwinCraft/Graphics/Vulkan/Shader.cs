using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Core.Native;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics.Vulkan;

/// <summary>
/// A shader program from GLSL files. Uniforms and textures are set by name, storage buffers by their
/// <c>binding</c>; they keep their values until set again. <see cref="Gpu"/> hands them over with each draw or
/// dispatch, so changing one never disturbs what was recorded before. Main thread only.
/// </summary>
public sealed unsafe class Shader : IDisposable
{
    /// <summary>
    /// Storage buffers keep the binding written in the GLSL, which is below this; everything else is numbered from here.
    /// </summary>
    internal const uint FirstFreeBinding = 16;

    /// <summary>Defined in every program on a card that can trace rays; <c>sun_shadow.glsl</c> asks for it.</summary>
    internal const string RayQueryDefine = "RAY_QUERY";

    private sealed class Stage
    {
        public required SpirvModule Code;
        public required ShaderModule Module;
        public required ShaderStageFlags Flag;
        public required int UniformSlot;
        public required byte[] Uniforms;
        public required Dictionary<string, SpirvUniform> Names;
    }

    /// <summary>What is bound at one binding now.</summary>
    private struct Slot
    {
        public string Name;
        public uint Binding;
        public BindingKind Kind;
        public BufferSlice Buffer;
        public GpuTexture? Texture;
        public ImageView View;
    }

    private readonly Gpu _gpu;
    private readonly string _name;
    private readonly Stage[] _stages;
    private readonly Slot[] _slots;
    private readonly DescriptorSetLayout _setLayout;
    private readonly PipelineLayout _layout;
    private readonly Dictionary<(DrawState State, Format Color, Format? Depth, uint Samples), Pipeline> _pipelines = [];
    private readonly bool _compute;
    private bool _uniformsChanged = true;
    private long _frame = -1;

    /// <param name="defines">Preprocessor symbols defined after each source's #version line.</param>
    public Shader(Gpu gpu, string vertexPath, string fragmentPath, IReadOnlyList<string>? defines = null)
        : this(gpu, Path.GetFileName(vertexPath), CompileProgram(vertexPath, fragmentPath, DefinesFor(gpu, defines))) { }

    /// <summary>A compute program.</summary>
    public Shader(Gpu gpu, string computePath) : this(gpu, Path.GetFileName(computePath), CompileProgram(computePath)) { }

    private static IReadOnlyList<string> DefinesFor(Gpu gpu, IReadOnlyList<string>? defines) =>
        gpu.Device.HasRayQueries ? [.. defines ?? [], RayQueryDefine] : defines ?? [];

    /// <summary>The path of a shader file that comes with the game.</summary>
    public static string PathOf(string file) => Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader", file);

    private Shader(Gpu gpu, string name, SpirvModule[] modules)
    {
        _gpu = gpu;
        _name = name;
        _compute = modules.Length == 1;
        var (vk, device) = (gpu.Device.Vk, gpu.Device.Device);

        var slots = new List<Slot>();
        _stages = new Stage[modules.Length];
        for (int i = 0; i < modules.Length; i++)
        {
            foreach (var binding in modules[i].Bindings)
                if (slots.FindIndex(s => s.Binding == binding.Binding) < 0)
                    slots.Add(new() { Name = binding.Name, Binding = binding.Binding, Kind = binding.Kind });
            var uniforms = modules[i].Bindings.FirstOrDefault(b => b.Kind == BindingKind.Uniforms);
            _stages[i] = new()
            {
                Code = modules[i], Module = CreateModule(modules[i]),
                Flag = _compute ? ShaderStageFlags.ComputeBit : i == 0 ? ShaderStageFlags.VertexBit : ShaderStageFlags.FragmentBit,
                UniformSlot = uniforms == null ? -1 : slots.FindIndex(s => s.Binding == uniforms.Binding),
                Uniforms = new byte[modules[i].UniformBytes],
                Names = modules[i].Uniforms.ToDictionary(u => u.Name, StringComparer.Ordinal)
            };
        }
        _slots = [.. slots];

        var bindings = _slots.Select(s => new DescriptorSetLayoutBinding
        {
            Binding = s.Binding, DescriptorCount = 1, DescriptorType = TypeOf(s.Kind),
            StageFlags = _compute ? ShaderStageFlags.ComputeBit : ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit
        }).ToArray();
        fixed (DescriptorSetLayoutBinding* data = bindings)
        {
            var info = new DescriptorSetLayoutCreateInfo
            {
                SType = StructureType.DescriptorSetLayoutCreateInfo, Flags = DescriptorSetLayoutCreateFlags.PushDescriptorBitKhr,
                BindingCount = (uint)bindings.Length, PBindings = data
            };
            VulkanDevice.Check(vk.CreateDescriptorSetLayout(device, &info, null, out _setLayout));
        }
        var setLayout = _setLayout;
        var layoutInfo = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &setLayout };
        VulkanDevice.Check(vk.CreatePipelineLayout(device, &layoutInfo, null, out _layout));

        ShaderModule CreateModule(SpirvModule code)
        {
            fixed (uint* words = code.Words)
            {
                var info = new ShaderModuleCreateInfo { SType = StructureType.ShaderModuleCreateInfo, CodeSize = (nuint)code.Words.Length * 4, PCode = words };
                ShaderModule module;
                VulkanDevice.Check(vk.CreateShaderModule(device, &info, null, &module));
                return module;
            }
        }
    }

    // ---- Compiling ----

    /// <summary>Compiles the stages of a drawing program and makes their numbers agree.</summary>
    internal static SpirvModule[] CompileProgram(string vertexPath, string fragmentPath, IReadOnlyList<string>? defines = null)
    {
        SpirvModule[] modules =
        [
            ShaderCompiler.Compile(InsertDefines(ReadSource(vertexPath), defines ?? []), ShaderStage.Vertex, Path.GetFileName(vertexPath)),
            ShaderCompiler.Compile(InsertDefines(ReadSource(fragmentPath), defines ?? []), ShaderStage.Fragment, Path.GetFileName(fragmentPath))
        ];
        NumberBindings(modules);
        NumberVaryings(modules[0], modules[1], Path.GetFileName(fragmentPath));
        return modules;
    }

    /// <summary>Compiles a compute program.</summary>
    internal static SpirvModule[] CompileProgram(string computePath)
    {
        SpirvModule[] modules = [ShaderCompiler.Compile(ReadSource(computePath), ShaderStage.Compute, Path.GetFileName(computePath))];
        NumberBindings(modules);
        return modules;
    }

    /// <summary>
    /// Gives textures, images and uniform blocks numbers that no storage buffer has. A texture used by both stages gets
    /// one number, the uniform blocks one each.
    /// </summary>
    private static void NumberBindings(SpirvModule[] modules)
    {
        var numbers = new Dictionary<string, uint>(StringComparer.Ordinal);
        for (int i = 0; i < modules.Length; i++)
            foreach (var binding in modules[i].Bindings)
            {
                if (binding.Kind == BindingKind.StorageBuffer) continue;
                string key = binding.Kind == BindingKind.Uniforms ? $"uniforms {i}" : binding.Name;
                if (!numbers.TryGetValue(key, out uint number)) numbers.Add(key, number = FirstFreeBinding + (uint)numbers.Count);
                modules[i].Renumber(binding.BindingWord, number);
            }
        // Read again, so that the numbers in the lists are the new ones.
        for (int i = 0; i < modules.Length; i++) modules[i] = new SpirvModule(MemoryMarshal.AsBytes(modules[i].Words.AsSpan()));
    }

    /// <summary>The compiler counts the values between the stages in the order each declares them; this pairs them by name.</summary>
    private static void NumberVaryings(SpirvModule vertex, SpirvModule fragment, string name)
    {
        var numbers = new Dictionary<string, uint>(StringComparer.Ordinal);
        foreach (var varying in vertex.Varyings.Where(v => v.Output))
        {
            uint number = (uint)numbers.Count;
            numbers.Add(varying.Name, number);
            vertex.Renumber(varying.LocationWord, number);
        }
        foreach (var varying in fragment.Varyings.Where(v => !v.Output))
            fragment.Renumber(varying.LocationWord, numbers.TryGetValue(varying.Name, out uint number) ? number
                : throw new InvalidDataException($"{name} reads '{varying.Name}', which its vertex shader does not write."));
    }

    /// <summary>Inserts <c>#define</c> lines after the first line (the #version directive).</summary>
    internal static string InsertDefines(string source, IReadOnlyList<string> defines)
    {
        if (defines.Count == 0) return source;
        int lineEnd = source.IndexOf('\n');
        string header = lineEnd < 0 ? source + "\n" : source[..(lineEnd + 1)];
        string rest = lineEnd < 0 ? "" : source[(lineEnd + 1)..];
        return header + string.Concat(defines.Select(d => $"#define {d}\n")) + rest;
    }

    /// <summary>
    /// The source with every <c>#include "file"</c> line replaced by that file from the same folder. An included
    /// file has no #version line and includes nothing itself.
    /// </summary>
    internal static string ReadSource(string path)
    {
        string source = File.ReadAllText(path);
        if (!source.Contains(IncludeStart, StringComparison.Ordinal)) return source;
        string folder = Path.GetDirectoryName(path) ?? "";
        return string.Join('\n', source.Split('\n').Select(line => line.StartsWith(IncludeStart, StringComparison.Ordinal)
            ? File.ReadAllText(Path.Combine(folder, line[IncludeStart.Length..].TrimEnd().TrimEnd('"')))
            : line));
    }

    private const string IncludeStart = "#include \"";

    // ---- Uniforms: set in every stage that has them, ignored when none does ----

    public void SetUniform(string name, int value) => Set(name, new ReadOnlySpan<int>(in value));
    public void SetUniform(string name, float value) => Set(name, new ReadOnlySpan<float>(in value));
    public void SetUniform(string name, bool value) => SetUniform(name, value ? 1 : 0);
    public void SetUniform(string name, Vector2 value) => Set(name, new ReadOnlySpan<Vector2>(in value));
    public void SetUniform(string name, Vector3 value) => Set(name, new ReadOnlySpan<Vector3>(in value));
    public void SetUniform(string name, Vector4 value) => Set(name, new ReadOnlySpan<Vector4>(in value));
    public void SetUniform(string name, int x, int y) => Set<int>(name, [x, y]);
    public void SetUniform(string name, int x, int y, int z) => Set<int>(name, [x, y, z]);
    public void SetUniform(string name, Matrix4x4 value) => Set(name, new ReadOnlySpan<Matrix4x4>(in value));

    /// <summary>Sets an array from its first element on.</summary>
    public void SetUniform(string name, ReadOnlySpan<Matrix4x4> values) => Set(name, values);
    /// <summary>Sets an array from its first element on.</summary>
    public void SetUniform(string name, ReadOnlySpan<Vector4> values) => Set(name, values);
    /// <summary>Sets an array from its first element on.</summary>
    public void SetUniform(string name, ReadOnlySpan<Vector3> values) => Set(name, values);
    /// <summary>Sets an array from its first element on.</summary>
    public void SetUniform(string name, ReadOnlySpan<float> values) => Set(name, values);
    /// <summary>Sets an ivec4 array (four ints per element) from its first element on.</summary>
    public void SetUniform4(string name, ReadOnlySpan<int> values) => Set(name, MemoryMarshal.Cast<int, Vector4>(values));

    private void Set<T>(string name, ReadOnlySpan<T> values) where T : unmanaged
    {
        foreach (var stage in _stages)
        {
            if (!stage.Names.TryGetValue(name, out var uniform)) continue;
            var target = stage.Uniforms.AsSpan(uniform.Offset, uniform.Size);
            var source = MemoryMarshal.AsBytes(values);
            if (uniform.Stride == 0 || uniform.Stride == sizeof(T))
            {
                if (source.Length > target.Length) throw new ArgumentException($"Too much data for uniform {name} of {_name}.");
                source.CopyTo(target);
            }
            else
            {
                // Every element of a uniform array starts at a multiple of 16 bytes.
                for (int i = 0; i < values.Length; i++) source.Slice(i * sizeof(T), sizeof(T)).CopyTo(target[(i * uniform.Stride)..]);
            }
            _uniformsChanged = true;
        }
    }

    // ---- Resources ----

    /// <summary>Sets a storage buffer by the binding in the GLSL; ignored when the shader has none there.</summary>
    public void SetBuffer(uint binding, BufferSlice buffer)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Binding != binding || _slots[i].Buffer == buffer) continue;
            _slots[i].Buffer = buffer;
        }
    }

    /// <summary>Sets the texture a sampler reads; ignored when the shader has no such sampler.</summary>
    public void SetTexture(string name, GpuTexture texture) => SetView(name, texture, texture.View);

    /// <summary>Sets the texture level a storage image writes.</summary>
    public void SetImage(string name, GpuTexture texture, uint mip) => SetView(name, texture, texture.Part(mip));

    private void SetView(string name, GpuTexture texture, ImageView view)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Kind is not (BindingKind.Texture or BindingKind.StorageImage) || _slots[i].Name != name || _slots[i].View.Handle == view.Handle) continue;
            (_slots[i].Texture, _slots[i].View) = (texture, view);
        }
    }

    // ---- Binding: called by Gpu ----

    internal void BindCompute(CommandBuffer commands)
    {
        if (!_pipelines.TryGetValue(default, out var pipeline)) _pipelines.Add(default, pipeline = CreateComputePipeline());
        _gpu.Device.Vk.CmdBindPipeline(commands, PipelineBindPoint.Compute, pipeline);
        PushDescriptors(commands, PipelineBindPoint.Compute);
    }

    internal void BindDraw(CommandBuffer commands, in DrawState state, RenderTarget target)
    {
        var key = (state, target.Color.Format, target.Depth?.Format, target.Samples);
        if (!_pipelines.TryGetValue(key, out var pipeline)) _pipelines.Add(key, pipeline = CreateDrawPipeline(state, target));
        _gpu.Device.Vk.CmdBindPipeline(commands, PipelineBindPoint.Graphics, pipeline);
        PushDescriptors(commands, PipelineBindPoint.Graphics);
    }

    /// <summary>Hands over everything the shader reads. All of it each time: another shader may have been used in between.</summary>
    private void PushDescriptors(CommandBuffer commands, PipelineBindPoint point)
    {
        if (_uniformsChanged || _frame != _gpu.Frame)
        {
            foreach (var stage in _stages)
                if (stage.UniformSlot >= 0) _slots[stage.UniformSlot].Buffer = _gpu.Upload<byte>(stage.Uniforms);
            _uniformsChanged = false;
            _frame = _gpu.Frame;
        }

        int count = _slots.Length;
        var writes = stackalloc WriteDescriptorSet[count];
        var buffers = stackalloc DescriptorBufferInfo[count];
        var images = stackalloc DescriptorImageInfo[count];
        var scene = _gpu.Rays?.Handle ?? default;
        var structure = new WriteDescriptorSetAccelerationStructureKHR
        {
            SType = StructureType.WriteDescriptorSetAccelerationStructureKhr, AccelerationStructureCount = 1, PAccelerationStructures = &scene
        };
        for (int i = 0; i < count; i++)
        {
            ref var slot = ref _slots[i];
            writes[i] = new()
            {
                SType = StructureType.WriteDescriptorSet, DstBinding = slot.Binding, DescriptorCount = 1, DescriptorType = TypeOf(slot.Kind),
                PBufferInfo = buffers + i, PImageInfo = images + i
            };
            // There is one scene for all rays.
            if (slot.Kind == BindingKind.AccelerationStructure) writes[i].PNext = &structure;
            else if (slot.Kind is BindingKind.Texture or BindingKind.StorageImage)
            {
                var texture = slot.Texture ?? _gpu.SharedTextures.GetValueOrDefault(slot.Name)
                    ?? throw new InvalidOperationException($"{_name}: no texture set for {slot.Name}.");
                images[i] = new(texture.Sampler, slot.Texture != null ? slot.View : texture.View, ImageLayout.General);
            }
            else
            {
                if (slot.Buffer.Buffer.Handle == 0) throw new InvalidOperationException($"{_name}: no buffer set for {slot.Name}.");
                _gpu.CheckAge(slot.Buffer);
                buffers[i] = new(slot.Buffer.Buffer, slot.Buffer.Offset, slot.Buffer.Size);
            }
        }
        if (count > 0) _gpu.Device.PushDescriptors.CmdPushDescriptorSet(commands, point, _layout, 0, (uint)count, writes);
    }

    private static DescriptorType TypeOf(BindingKind kind) => kind switch
    {
        BindingKind.Uniforms => DescriptorType.UniformBuffer,
        BindingKind.Texture => DescriptorType.CombinedImageSampler,
        BindingKind.StorageImage => DescriptorType.StorageImage,
        BindingKind.AccelerationStructure => DescriptorType.AccelerationStructureKhr,
        _ => DescriptorType.StorageBuffer
    };

    // ---- Pipelines ----

    private Pipeline CreateComputePipeline()
    {
        nint main = SilkMarshal.StringToPtr("main");
        var info = new ComputePipelineCreateInfo
        {
            SType = StructureType.ComputePipelineCreateInfo, Layout = _layout,
            Stage = new() { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.ComputeBit, Module = _stages[0].Module, PName = (byte*)main }
        };
        Pipeline pipeline;
        var result = _gpu.Device.Vk.CreateComputePipelines(_gpu.Device.Device, default, 1, &info, null, &pipeline);
        SilkMarshal.Free(main);
        VulkanDevice.Check(result);
        return pipeline;
    }

    private Pipeline CreateDrawPipeline(in DrawState state, RenderTarget target)
    {
        nint main = SilkMarshal.StringToPtr("main");
        var stages = stackalloc PipelineShaderStageCreateInfo[_stages.Length];
        for (int i = 0; i < _stages.Length; i++)
            stages[i] = new() { SType = StructureType.PipelineShaderStageCreateInfo, Stage = _stages[i].Flag, Module = _stages[i].Module, PName = (byte*)main };

        var layout = state.Vertices;
        var binding = new VertexInputBindingDescription(0, layout?.Stride ?? 0, VertexInputRate.Vertex);
        int attributeCount = layout?.Attributes.Length ?? 0;
        var attributes = stackalloc VertexInputAttributeDescription[attributeCount];
        for (int i = 0; i < attributeCount; i++)
            attributes[i] = new(layout!.Attributes[i].Location, 0, layout.Attributes[i].Format, layout.Attributes[i].Offset);
        var vertexInput = new PipelineVertexInputStateCreateInfo
        {
            SType = StructureType.PipelineVertexInputStateCreateInfo, VertexBindingDescriptionCount = layout == null ? 0u : 1u,
            PVertexBindingDescriptions = &binding, VertexAttributeDescriptionCount = (uint)attributeCount, PVertexAttributeDescriptions = attributes
        };
        var assembly = new PipelineInputAssemblyStateCreateInfo { SType = StructureType.PipelineInputAssemblyStateCreateInfo, Topology = state.Topology };
        var area = new PipelineViewportStateCreateInfo { SType = StructureType.PipelineViewportStateCreateInfo, ViewportCount = 1, ScissorCount = 1 };
        var raster = new PipelineRasterizationStateCreateInfo
        {
            SType = StructureType.PipelineRasterizationStateCreateInfo, LineWidth = 1, FrontFace = FrontFace.CounterClockwise,
            PolygonMode = state.Wireframe ? PolygonMode.Line : PolygonMode.Fill,
            CullMode = state.Cull switch { Cull.Back => CullModeFlags.BackBit, Cull.Front => CullModeFlags.FrontBit, _ => CullModeFlags.None }
        };
        var samples = new PipelineMultisampleStateCreateInfo { SType = StructureType.PipelineMultisampleStateCreateInfo, RasterizationSamples = (SampleCountFlags)target.Samples };
        var depth = new PipelineDepthStencilStateCreateInfo
        {
            SType = StructureType.PipelineDepthStencilStateCreateInfo, DepthTestEnable = state.DepthTest || state.DepthWrite, DepthWriteEnable = state.DepthWrite,
            // Reversed depth, see DepthConvention. Vulkan only writes depth with the test on.
            DepthCompareOp = !state.DepthTest ? CompareOp.Always : state.DepthEqual ? CompareOp.Equal : CompareOp.Greater
        };
        var attachment = BlendState(state.Blend);
        if (state.DepthOnly) attachment.ColorWriteMask = 0;
        var blend = new PipelineColorBlendStateCreateInfo { SType = StructureType.PipelineColorBlendStateCreateInfo, AttachmentCount = 1, PAttachments = &attachment };
        var dynamics = stackalloc DynamicState[] { DynamicState.Viewport, DynamicState.Scissor };
        var dynamic = new PipelineDynamicStateCreateInfo { SType = StructureType.PipelineDynamicStateCreateInfo, DynamicStateCount = 2, PDynamicStates = dynamics };
        var color = target.Color.Format;
        var rendering = new PipelineRenderingCreateInfo
        {
            SType = StructureType.PipelineRenderingCreateInfo, ColorAttachmentCount = 1, PColorAttachmentFormats = &color,
            DepthAttachmentFormat = target.Depth?.Format ?? Format.Undefined
        };
        var info = new GraphicsPipelineCreateInfo
        {
            SType = StructureType.GraphicsPipelineCreateInfo, PNext = &rendering, StageCount = (uint)_stages.Length, PStages = stages,
            PVertexInputState = &vertexInput, PInputAssemblyState = &assembly, PViewportState = &area, PRasterizationState = &raster,
            PMultisampleState = &samples, PDepthStencilState = &depth, PColorBlendState = &blend, PDynamicState = &dynamic, Layout = _layout
        };
        Pipeline pipeline;
        var result = _gpu.Device.Vk.CreateGraphicsPipelines(_gpu.Device.Device, default, 1, &info, null, &pipeline);
        SilkMarshal.Free(main);
        VulkanDevice.Check(result);
        return pipeline;
    }

    private static PipelineColorBlendAttachmentState BlendState(Blend blend)
    {
        var (source, target) = blend switch
        {
            Blend.Alpha => (BlendFactor.SrcAlpha, BlendFactor.OneMinusSrcAlpha),
            Blend.Add => (BlendFactor.One, BlendFactor.One),
            Blend.AddAlpha => (BlendFactor.SrcAlpha, BlendFactor.One),
            Blend.Premultiplied => (BlendFactor.One, BlendFactor.OneMinusSrcAlpha),
            _ => (BlendFactor.One, BlendFactor.Zero)
        };
        return new()
        {
            BlendEnable = blend != Blend.None, SrcColorBlendFactor = source, DstColorBlendFactor = target, ColorBlendOp = BlendOp.Add,
            SrcAlphaBlendFactor = blend == Blend.Premultiplied ? BlendFactor.OneMinusDstAlpha : source,
            DstAlphaBlendFactor = blend == Blend.Premultiplied ? BlendFactor.One : target, AlphaBlendOp = BlendOp.Add,
            ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit | ColorComponentFlags.BBit | ColorComponentFlags.ABit
        };
    }

    public void Dispose()
    {
        _gpu.AfterFrame(() =>
        {
            var (vk, device) = (_gpu.Device.Vk, _gpu.Device.Device);
            foreach (var pipeline in _pipelines.Values) vk.DestroyPipeline(device, pipeline, null);
            foreach (var stage in _stages) vk.DestroyShaderModule(device, stage.Module, null);
            vk.DestroyPipelineLayout(device, _layout, null);
            vk.DestroyDescriptorSetLayout(device, _setLayout, null);
        });
    }
}
