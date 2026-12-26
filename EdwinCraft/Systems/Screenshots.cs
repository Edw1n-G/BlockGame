using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Graphics.Vulkan;
using EdwinCraft.Input;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>F2: saves the finished frame as a PNG in the screenshots folder next to the saves folder.</summary>
public sealed class Screenshots : IGameFeature
{
    public static int Order => 270;

    public static IGameSystem? Create(GameWorld game) => new Screenshots(game.Gpu, game.Input);

    private readonly Gpu _gpu;
    private bool _requested;

    /// <summary>Folder for F2 screenshots, next to the saves folder.</summary>
    public static string Directory =>
        Path.Combine(Path.GetDirectoryName(GameSettings.DefaultSaveDirectory)!, "screenshots");

    public Screenshots(Gpu gpu, InputManager input)
    {
        _gpu = gpu;
        input.SetActionBindings(Actions.Screenshot, () => _requested = true);
    }

    /// <summary>Call after the frame (world and UI) is drawn: takes the requested screenshot.</summary>
    public void AfterFrame()
    {
        if (!_requested) return;
        _requested = false;
        Take();
    }

    /// <summary>Reads the finished frame and writes it as a PNG on a background thread.</summary>
    private void Take()
    {
        var screen = _gpu.Screen;
        var (width, height) = ((int)screen.Width, (int)screen.Height);
        byte[] pixels = _gpu.ReadPixels(screen);
        string directory = Directory;
        string path = Path.Combine(directory, $"{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.png");
        _ = Task.Run(() =>
        {
            try
            {
                // The picture may carry alpha below 1; screenshots are opaque.
                for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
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
