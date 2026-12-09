using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Input;
using EdwinCraft.Player;
using Silk.NET.OpenGL;

namespace EdwinCraft.Systems;

/// <summary>F2: saves the finished frame as a PNG in the screenshots folder next to the saves folder.</summary>
public sealed class Screenshots : IGameSystem
{
    private readonly GL _gl;
    private bool _requested;

    /// <summary>Folder for F2 screenshots, next to the saves folder.</summary>
    public static string Directory =>
        Path.Combine(Path.GetDirectoryName(GameSettings.DefaultSaveDirectory)!, "screenshots");

    public Screenshots(GL gl, InputManager input)
    {
        _gl = gl;
        input.SetActionBindings(Actions.Screenshot, () => _requested = true);
    }

    /// <summary>Call after the frame (world and UI) is drawn: takes the requested screenshot.</summary>
    public void AfterFrame(int width, int height)
    {
        if (!_requested) return;
        _requested = false;
        Take(width, height);
    }

    /// <summary>Reads the finished frame and writes it as a PNG on a background thread.</summary>
    private unsafe void Take(int width, int height)
    {
        if (width <= 0 || height <= 0) return;
        byte[] pixels = new byte[width * height * 4];
        _gl.PixelStore(PixelStoreParameter.PackAlignment, 1);
        fixed (byte* data = pixels)
            _gl.ReadPixels(0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.UnsignedByte, data);
        string directory = Directory;
        string path = Path.Combine(directory, $"{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.png");
        _ = Task.Run(() =>
        {
            try
            {
                // The back buffer may carry alpha below 1; screenshots are opaque.
                for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
                PngWriter.FlipRows(pixels, width, height);
                System.IO.Directory.CreateDirectory(directory);
                File.WriteAllBytes(path, PngWriter.Encode(pixels, width, height));
                Console.WriteLine($"[Screenshot] {path}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"[Screenshot] Could not save {path}: {e.Message}");
            }
        });
    }
}
