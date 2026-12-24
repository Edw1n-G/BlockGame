using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.KHR;
using Semaphore = Silk.NET.Vulkan.Semaphore;

namespace EdwinCraft.Graphics.Vulkan;

/// <summary>The window's pictures. The game draws elsewhere and copies the finished picture into one of them.</summary>
internal sealed unsafe class Swapchain(VulkanDevice device) : IDisposable
{
    private SwapchainKHR _handle;
    private Image[] _images = [];
    /// <summary>One per picture: a picture waits for its own until it is shown again.</summary>
    private Semaphore[] _finished = [];
    /// <summary>One per frame in flight: the card waits for it when the frame is sent off.</summary>
    private Semaphore[] _acquired = [];
    private int _frame;
    private bool _outdated = true;
    private uint _index;

    public Extent2D Size { get; private set; }
    public Image Image => _images[_index];
    public Semaphore Acquired => _acquired[_frame];
    public Semaphore Finished => _finished[_index];

    /// <summary>Waits for the screen. Off shows a picture as soon as it is done.</summary>
    public bool VSync
    {
        get;
        set
        {
            _outdated |= field != value;
            field = value;
        }
    } = true;

    /// <summary>Takes the next picture to draw to; false while the window has no area (minimized).</summary>
    /// <param name="window">The window's size, for systems that leave the size of the pictures to the program.</param>
    /// <param name="frame">Which of the frames in flight this is; the card must be done with the one before that had the number.</param>
    public bool Acquire(Extent2D window, int frame)
    {
        _frame = frame;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (_outdated && !Recreate(window)) return false;
            uint index = 0;
            var result = device.Swapchains.AcquireNextImage(device.Device, _handle, ulong.MaxValue, Acquired, default, ref index);
            _index = index;
            if (result == Result.ErrorOutOfDateKhr)
            {
                _outdated = true;
                continue;
            }
            VulkanDevice.Check(result);
            _outdated = result == Result.SuboptimalKhr;
            return true;
        }
        return false;
    }

    public void Present()
    {
        var (handle, index, wait) = (_handle, _index, Finished);
        var info = new PresentInfoKHR
        {
            SType = StructureType.PresentInfoKhr, WaitSemaphoreCount = 1, PWaitSemaphores = &wait,
            SwapchainCount = 1, PSwapchains = &handle, PImageIndices = &index
        };
        var result = device.Swapchains.QueuePresent(device.Queue, &info);
        if (result is Result.ErrorOutOfDateKhr or Result.SuboptimalKhr) _outdated = true;
        else VulkanDevice.Check(result);
    }

    private bool Recreate(Extent2D window)
    {
        var (vk, surfaces) = (device.Vk, device.Surfaces);
        VulkanDevice.Check(surfaces.GetPhysicalDeviceSurfaceCapabilities(device.PhysicalDevice, device.Surface, out var capabilities));
        // Windows reports no area while minimized; all bits set leave the size to the program.
        var size = capabilities.CurrentExtent.Width == uint.MaxValue ? window : capabilities.CurrentExtent;
        if (size.Width == 0 || size.Height == 0) return false;

        // Nothing may still show or draw the old pictures.
        vk.DeviceWaitIdle(device.Device);
        var old = _handle;
        var format = ChooseFormat();
        uint count = capabilities.MinImageCount + 1;
        if (capabilities.MaxImageCount > 0) count = Math.Min(count, capabilities.MaxImageCount);
        var info = new SwapchainCreateInfoKHR
        {
            SType = StructureType.SwapchainCreateInfoKhr, Surface = device.Surface, MinImageCount = count,
            ImageFormat = format.Format, ImageColorSpace = format.ColorSpace, ImageExtent = size, ImageArrayLayers = 1,
            ImageUsage = ImageUsageFlags.TransferDstBit, ImageSharingMode = SharingMode.Exclusive,
            PreTransform = capabilities.CurrentTransform, CompositeAlpha = CompositeAlphaFlagsKHR.OpaqueBitKhr,
            PresentMode = ChoosePresentMode(), Clipped = true, OldSwapchain = old
        };
        SwapchainKHR handle;
        VulkanDevice.Check(device.Swapchains.CreateSwapchain(device.Device, &info, null, &handle));
        Release();
        _handle = handle;
        Size = size;

        uint images = 0;
        VulkanDevice.Check(device.Swapchains.GetSwapchainImages(device.Device, _handle, &images, null));
        _images = new Image[images];
        fixed (Image* data = _images) VulkanDevice.Check(device.Swapchains.GetSwapchainImages(device.Device, _handle, &images, data));
        _finished = [.. _images.Select(_ => CreateSemaphore())];
        _acquired = [.. Enumerable.Range(0, Gpu.FramesInFlight).Select(_ => CreateSemaphore())];
        _outdated = false;
        return true;
    }

    /// <summary>A plain 8-bit format: colors are written as they are, like everything in the game expects.</summary>
    private SurfaceFormatKHR ChooseFormat()
    {
        uint count = 0;
        VulkanDevice.Check(device.Surfaces.GetPhysicalDeviceSurfaceFormats(device.PhysicalDevice, device.Surface, &count, null));
        var formats = new SurfaceFormatKHR[count];
        fixed (SurfaceFormatKHR* data = formats)
            VulkanDevice.Check(device.Surfaces.GetPhysicalDeviceSurfaceFormats(device.PhysicalDevice, device.Surface, &count, data));
        foreach (var format in formats)
            if (format.Format is Format.B8G8R8A8Unorm or Format.R8G8B8A8Unorm) return format;
        return formats[0];
    }

    private PresentModeKHR ChoosePresentMode()
    {
        // Every driver has FIFO, which waits for the screen.
        if (VSync) return PresentModeKHR.FifoKhr;
        uint count = 0;
        VulkanDevice.Check(device.Surfaces.GetPhysicalDeviceSurfacePresentModes(device.PhysicalDevice, device.Surface, &count, null));
        var modes = new PresentModeKHR[count];
        fixed (PresentModeKHR* data = modes)
            VulkanDevice.Check(device.Surfaces.GetPhysicalDeviceSurfacePresentModes(device.PhysicalDevice, device.Surface, &count, data));
        return modes.Contains(PresentModeKHR.ImmediateKhr) ? PresentModeKHR.ImmediateKhr
            : modes.Contains(PresentModeKHR.MailboxKhr) ? PresentModeKHR.MailboxKhr : PresentModeKHR.FifoKhr;
    }

    private Semaphore CreateSemaphore()
    {
        var info = new SemaphoreCreateInfo { SType = StructureType.SemaphoreCreateInfo };
        Semaphore semaphore;
        VulkanDevice.Check(device.Vk.CreateSemaphore(device.Device, &info, null, &semaphore));
        return semaphore;
    }

    private void Release()
    {
        foreach (var semaphore in _finished.Concat(_acquired)) device.Vk.DestroySemaphore(device.Device, semaphore, null);
        if (_handle.Handle != 0) device.Swapchains.DestroySwapchain(device.Device, _handle, null);
        (_finished, _acquired, _handle) = ([], [], default);
    }

    public void Dispose() => Release();
}
