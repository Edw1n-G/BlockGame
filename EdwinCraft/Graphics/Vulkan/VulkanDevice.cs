using System.Runtime.InteropServices;
using Silk.NET.Core;
using Silk.NET.Core.Contexts;
using Silk.NET.Core.Native;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.EXT;
using Silk.NET.Vulkan.Extensions.KHR;

namespace EdwinCraft.Graphics.Vulkan;

/// <summary>
/// The Vulkan instance, the graphics card and its one queue. Needs Vulkan 1.3 and the features named in
/// <see cref="CreateDevice"/>; a card without them is refused with a message that says what is missing.
/// </summary>
public sealed unsafe class VulkanDevice : IDisposable
{
    /// <summary>Set to 1 to run Vulkan's validation layer; its messages go to the error output.</summary>
    public const string ValidationVariable = "EDWINCRAFT_VULKAN_VALIDATION";

    /// <summary>Set to off to do without ray tracing on a card that can, to compare cost and image on the same build.</summary>
    public const string RayTracingVariable = "EDWINCRAFT_RAY_TRACING";

    private const string ValidationLayer = "VK_LAYER_KHRONOS_validation";
    private const string MemoryBudgetExtension = "VK_EXT_memory_budget";

    public Vk Vk { get; } = Vk.GetApi();
    public Instance Instance { get; private set; }
    public PhysicalDevice PhysicalDevice { get; private set; }
    public Device Device { get; private set; }
    public Queue Queue { get; private set; }
    public uint QueueFamily { get; private set; }
    /// <summary>The window's surface; empty without a window (tests).</summary>
    public SurfaceKHR Surface { get; private set; }
    public KhrSurface Surfaces { get; private set; } = null!;
    public KhrSwapchain Swapchains { get; private set; } = null!;
    public KhrPushDescriptor PushDescriptors { get; private set; } = null!;
    /// <summary>Builds what rays are tested against; null when <see cref="HasRayQueries"/> is false.</summary>
    public KhrAccelerationStructure? AccelerationStructures { get; private set; }
    /// <summary>Whether shaders can send rays (<c>GL_EXT_ray_query</c>). The game must work without.</summary>
    public bool HasRayQueries => AccelerationStructures != null;
    public PhysicalDeviceProperties Properties { get; private set; }
    /// <summary>How several depths of a pixel become one: the farthest where the card can, else that of the first sample.</summary>
    public ResolveModeFlags DepthResolve { get; private set; }
    public bool HasMemoryBudget { get; private set; }
    /// <summary>Name of the card and versions of Vulkan and the driver, for logs and benchmark evidence.</summary>
    public string Description { get; private set; } = "";
    /// <summary>Whether the card has memory of its own instead of using the computer's.</summary>
    public bool HasOwnMemory => Properties.DeviceType == PhysicalDeviceType.DiscreteGpu;
    /// <summary>Errors and warnings the validation layer reported in this process; static like the function that the driver calls with them.</summary>
    public static int ValidationMessages => _validationMessages;

    private static int _validationMessages;
    private ExtDebugUtils? _debug;
    private DebugUtilsMessengerEXT _messenger;

    /// <summary>Fails when Vulkan itself is missing. To be asked before a window is made for it, which fails less clearly.</summary>
    public static void RequireVulkan()
    {
        if (!NativeLibrary.TryLoad(OperatingSystem.IsWindows() ? "vulkan-1.dll" : "libvulkan.so.1", out _))
            throw VulkanException.Unsupported("Vulkan is not installed. Please update the graphics driver.");
    }

    /// <param name="window">Makes the surface to present to; null for a device that only draws into images.</param>
    public VulkanDevice(IVkSurface? window)
    {
        bool validation = Environment.GetEnvironmentVariable(ValidationVariable) == "1";
        CreateInstance(window, validation);
        if (window != null)
        {
            Surface = window.Create<AllocationCallbacks>(Instance.ToHandle(), null).ToSurface();
            if (!Vk.TryGetInstanceExtension(Instance, out KhrSurface surfaces)) throw VulkanException.Unsupported("Vulkan cannot draw to a window here.");
            Surfaces = surfaces;
        }
        PickCard();
        CreateDevice();
    }

    private void CreateInstance(IVkSurface? window, bool validation)
    {
        uint version = 0;
        Check(Vk.EnumerateInstanceVersion(ref version));
        if (version < Vk.Version13) throw VulkanException.Unsupported("The game needs Vulkan 1.3. Please update the graphics driver.");

        var extensions = new List<string>();
        if (window != null)
        {
            byte** required = window.GetRequiredExtensions(out uint count);
            extensions.AddRange(SilkMarshal.PtrToStringArray((nint)required, (int)count));
        }
        if (validation) extensions.AddRange([ExtDebugUtils.ExtensionName, "VK_EXT_validation_features"]);
        string[] layers = validation ? [ValidationLayer] : [];

        var application = new ApplicationInfo { SType = StructureType.ApplicationInfo, ApiVersion = Vk.Version13 };
        nint extensionNames = SilkMarshal.StringArrayToPtr(extensions), layerNames = SilkMarshal.StringArrayToPtr(layers);
        var info = new InstanceCreateInfo
        {
            SType = StructureType.InstanceCreateInfo, PApplicationInfo = &application,
            EnabledExtensionCount = (uint)extensions.Count, PpEnabledExtensionNames = (byte**)extensionNames,
            EnabledLayerCount = (uint)layers.Length, PpEnabledLayerNames = (byte**)layerNames
        };
        var messenger = new DebugUtilsMessengerCreateInfoEXT
        {
            SType = StructureType.DebugUtilsMessengerCreateInfoExt,
            MessageSeverity = DebugUtilsMessageSeverityFlagsEXT.ErrorBitExt | DebugUtilsMessageSeverityFlagsEXT.WarningBitExt,
            MessageType = DebugUtilsMessageTypeFlagsEXT.ValidationBitExt | DebugUtilsMessageTypeFlagsEXT.GeneralBitExt,
            PfnUserCallback = new PfnDebugUtilsMessengerCallbackEXT(OnMessage)
        };
        // Barriers are the part of this renderer that goes wrong silently, so validation always checks them too.
        var synchronization = ValidationFeatureEnableEXT.SynchronizationValidationExt;
        var features = new ValidationFeaturesEXT
        {
            SType = StructureType.ValidationFeaturesExt, EnabledValidationFeatureCount = 1, PEnabledValidationFeatures = &synchronization
        };
        if (validation) info.PNext = &features;

        Instance instance;
        var result = Vk.CreateInstance(&info, null, &instance);
        SilkMarshal.Free(extensionNames);
        SilkMarshal.Free(layerNames);
        if (result == Result.ErrorLayerNotPresent) throw new NotSupportedException($"{ValidationVariable} is set, but the Vulkan validation layer is not installed.");
        if (result == Result.ErrorIncompatibleDriver) throw VulkanException.Unsupported("No Vulkan driver was found. Please update the graphics driver.");
        Check(result);
        Instance = instance;
        if (validation && Vk.TryGetInstanceExtension(Instance, out _debug))
        {
            DebugUtilsMessengerEXT handle;
            Check(_debug!.CreateDebugUtilsMessenger(Instance, &messenger, null, &handle));
            _messenger = handle;
        }
    }

    // Kept in a static field: native code holds the only other reference to it.
    private static readonly DebugUtilsMessengerCallbackFunctionEXT OnMessage = (severity, _, data, _) =>
    {
        Interlocked.Increment(ref _validationMessages);
        Console.Error.WriteLine($"[Vulkan {(severity.HasFlag(DebugUtilsMessageSeverityFlagsEXT.ErrorBitExt) ? "error" : "warning")}] {Marshal.PtrToStringUTF8((nint)data->PMessage)}");
        return Vk.False;
    };

    /// <summary>Takes the first card that can draw to the window, a real graphics card before one in the processor.</summary>
    private void PickCard()
    {
        uint count = 0;
        Check(Vk.EnumeratePhysicalDevices(Instance, &count, null));
        var cards = new PhysicalDevice[count];
        fixed (PhysicalDevice* data = cards) Check(Vk.EnumeratePhysicalDevices(Instance, &count, data));

        int best = -1;
        foreach (var card in cards)
        {
            Vk.GetPhysicalDeviceProperties(card, out var properties);
            if (properties.ApiVersion < Vk.Version13 || FindQueue(card) is not { } family) continue;
            int rank = properties.DeviceType switch
            {
                PhysicalDeviceType.DiscreteGpu => 3, PhysicalDeviceType.IntegratedGpu => 2, PhysicalDeviceType.VirtualGpu => 1, _ => 0
            };
            if (rank <= best) continue;
            best = rank;
            (PhysicalDevice, QueueFamily, Properties) = (card, family, properties);
        }
        if (best < 0) throw VulkanException.Unsupported("No graphics card with Vulkan 1.3 was found. Please update the graphics driver.");
        var chosen = Properties;
        var depth = new PhysicalDeviceDepthStencilResolveProperties { SType = StructureType.PhysicalDeviceDepthStencilResolveProperties };
        var more = new PhysicalDeviceProperties2 { SType = StructureType.PhysicalDeviceProperties2, PNext = &depth };
        Vk.GetPhysicalDeviceProperties2(PhysicalDevice, &more);
        // Depth is reversed (DepthConvention): the farthest is the smallest.
        DepthResolve = (depth.SupportedDepthResolveModes & ResolveModeFlags.MinBit) != 0 ? ResolveModeFlags.MinBit : ResolveModeFlags.SampleZeroBit;
        Description = $"{SilkMarshal.PtrToString((nint)chosen.DeviceName)}; Vulkan {Version(chosen.ApiVersion)}; driver {chosen.DriverVersion:x8}";

        static string Version(uint v) => $"{v >> 22 & 0x7f}.{v >> 12 & 0x3ff}.{v & 0xfff}";
    }

    /// <summary>The queue family that draws, computes and presents: every desktop driver has one that does all three.</summary>
    private uint? FindQueue(PhysicalDevice card)
    {
        uint count = 0;
        Vk.GetPhysicalDeviceQueueFamilyProperties(card, &count, null);
        var families = new QueueFamilyProperties[count];
        fixed (QueueFamilyProperties* data = families) Vk.GetPhysicalDeviceQueueFamilyProperties(card, &count, data);
        for (uint i = 0; i < count; i++)
        {
            if (!families[i].QueueFlags.HasFlag(QueueFlags.GraphicsBit | QueueFlags.ComputeBit)) continue;
            if (Surface.Handle == 0) return i;
            Bool32 presents = false;
            Check(Surfaces.GetPhysicalDeviceSurfaceSupport(card, i, Surface, &presents));
            if (presents) return i;
        }
        return null;
    }

    private void CreateDevice()
    {
        uint count = 0;
        Check(Vk.EnumerateDeviceExtensionProperties(PhysicalDevice, (byte*)null, &count, null));
        var available = new ExtensionProperties[count];
        fixed (ExtensionProperties* data = available) Check(Vk.EnumerateDeviceExtensionProperties(PhysicalDevice, (byte*)null, &count, data));
        var names = available.Select(e => SilkMarshal.PtrToString((nint)e.ExtensionName)).ToHashSet();

        var extensions = new List<string> { KhrPushDescriptor.ExtensionName };
        if (Surface.Handle != 0) extensions.Add(KhrSwapchain.ExtensionName);
        if (extensions.Find(e => !names.Contains(e)) is { } missing)
            throw VulkanException.Unsupported($"The graphics card '{Description}' lacks {missing}.");
        HasMemoryBudget = names.Contains(MemoryBudgetExtension);
        if (HasMemoryBudget) extensions.Add(MemoryBudgetExtension);

        string[] rayExtensions = [KhrAccelerationStructure.ExtensionName, "VK_KHR_ray_query", "VK_KHR_deferred_host_operations"];
        bool rays = Array.TrueForAll(rayExtensions, names.Contains)
            && !string.Equals(Environment.GetEnvironmentVariable(RayTracingVariable), "off", StringComparison.OrdinalIgnoreCase);
        var rayQuery = new PhysicalDeviceRayQueryFeaturesKHR { SType = StructureType.PhysicalDeviceRayQueryFeaturesKhr };
        var structures = new PhysicalDeviceAccelerationStructureFeaturesKHR { SType = StructureType.PhysicalDeviceAccelerationStructureFeaturesKhr, PNext = &rayQuery };

        var features13 = new PhysicalDeviceVulkan13Features { SType = StructureType.PhysicalDeviceVulkan13Features, PNext = rays ? &structures : null };
        var features12 = new PhysicalDeviceVulkan12Features { SType = StructureType.PhysicalDeviceVulkan12Features, PNext = &features13 };
        var features11 = new PhysicalDeviceVulkan11Features { SType = StructureType.PhysicalDeviceVulkan11Features, PNext = &features12 };
        var supported = new PhysicalDeviceFeatures2 { SType = StructureType.PhysicalDeviceFeatures2, PNext = &features11 };
        Vk.GetPhysicalDeviceFeatures2(PhysicalDevice, &supported);
        // The structures now say what the card can do; below they are reduced to what the game uses.
        Require(features13.DynamicRendering, "dynamicRendering");
        Require(features13.Synchronization2, "synchronization2");
        Require(features12.DrawIndirectCount, "drawIndirectCount");
        Require(features11.ShaderDrawParameters, "shaderDrawParameters");
        Require(supported.Features.MultiDrawIndirect, "multiDrawIndirect");
        Require(supported.Features.DrawIndirectFirstInstance, "drawIndirectFirstInstance");
        Require(supported.Features.FillModeNonSolid, "fillModeNonSolid");
        Require(supported.Features.LargePoints, "largePoints");
        Require(supported.Features.SamplerAnisotropy, "samplerAnisotropy");

        rays = rays && rayQuery.RayQuery && structures.AccelerationStructure && features12.BufferDeviceAddress;
        if (rays) extensions.AddRange(rayExtensions);

        rayQuery = new() { SType = StructureType.PhysicalDeviceRayQueryFeaturesKhr, RayQuery = true };
        structures = new() { SType = StructureType.PhysicalDeviceAccelerationStructureFeaturesKhr, PNext = &rayQuery, AccelerationStructure = true };
        features13 = new() { SType = StructureType.PhysicalDeviceVulkan13Features, PNext = rays ? &structures : null, DynamicRendering = true, Synchronization2 = true };
        features12 = new() { SType = StructureType.PhysicalDeviceVulkan12Features, PNext = &features13, DrawIndirectCount = true, BufferDeviceAddress = rays };
        features11 = new() { SType = StructureType.PhysicalDeviceVulkan11Features, PNext = &features12, ShaderDrawParameters = true };
        var enabled = new PhysicalDeviceFeatures2
        {
            SType = StructureType.PhysicalDeviceFeatures2, PNext = &features11,
            Features = new()
            {
                MultiDrawIndirect = true, DrawIndirectFirstInstance = true, FillModeNonSolid = true, LargePoints = true, SamplerAnisotropy = true
            }
        };

        float priority = 1;
        var queue = new DeviceQueueCreateInfo
        {
            SType = StructureType.DeviceQueueCreateInfo, QueueFamilyIndex = QueueFamily, QueueCount = 1, PQueuePriorities = &priority
        };
        nint extensionNames = SilkMarshal.StringArrayToPtr(extensions);
        var info = new DeviceCreateInfo
        {
            SType = StructureType.DeviceCreateInfo, PNext = &enabled, QueueCreateInfoCount = 1, PQueueCreateInfos = &queue,
            EnabledExtensionCount = (uint)extensions.Count, PpEnabledExtensionNames = (byte**)extensionNames
        };
        Device device;
        var result = Vk.CreateDevice(PhysicalDevice, &info, null, &device);
        SilkMarshal.Free(extensionNames);
        Check(result);
        Device = device;
        Vk.GetDeviceQueue(Device, QueueFamily, 0, out var handle);
        Queue = handle;
        Vk.TryGetDeviceExtension(Instance, Device, out KhrPushDescriptor pushDescriptors);
        PushDescriptors = pushDescriptors;
        if (rays && Vk.TryGetDeviceExtension(Instance, Device, out KhrAccelerationStructure accelerationStructures)) AccelerationStructures = accelerationStructures;
        if (Surface.Handle != 0)
        {
            Vk.TryGetDeviceExtension(Instance, Device, out KhrSwapchain swapchains);
            Swapchains = swapchains;
        }

        void Require(Bool32 feature, string name)
        {
            if (!feature) throw VulkanException.Unsupported($"The graphics card '{Description}' lacks the Vulkan feature {name}.");
        }
    }

    /// <summary>Throws when a Vulkan call failed.</summary>
    public static void Check(Result result)
    {
        if (result < 0) throw new VulkanException(result);
    }

    public void Dispose()
    {
        Vk.DestroyDevice(Device, null);
        if (Surface.Handle != 0) Surfaces.DestroySurface(Instance, Surface, null);
        if (_messenger.Handle != 0) _debug!.DestroyDebugUtilsMessenger(Instance, _messenger, null);
        Vk.DestroyInstance(Instance, null);
        Vk.Dispose();
    }
}
