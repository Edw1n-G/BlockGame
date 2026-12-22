using System.Runtime.InteropServices;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Settings;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Diagnostics;

/// <summary>
/// Tells the player why the game stopped. The console closes together with the game, so the error also goes to a file beside
/// the settings and, on Windows, into a message.
/// </summary>
public static class CrashReport
{
    public const string FileName = "crash.txt";

    /// <summary>The graphics card, once there is one.</summary>
    public static string Graphics { get; set; } = "none yet";

    /// <summary>Also reports errors of other threads, which end the game without reaching Main.</summary>
    public static void Install() => AppDomain.CurrentDomain.UnhandledException += (_, e) =>
    {
        if (e.ExceptionObject is Exception error) Show(error);
    };

    public static void Show(Exception error)
    {
        Console.Error.WriteLine(error);
        string? file = Write(error, Path.GetDirectoryName(UserSettings.DefaultPath)!);
        string message = UiText.T(ReasonKey(error));
        if (file != null) message += "\n\n" + UiText.T("crash.details", file);
        Console.Error.WriteLine(message);
        if (OperatingSystem.IsWindows()) MessageBox(0, message, "EdwinCraft", ErrorIcon | SetForeground | TopMost);
    }

    /// <summary>Writes the report over the last one; null when that fails too.</summary>
    public static string? Write(Exception error, string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            string file = Path.Combine(directory, FileName);
            File.WriteAllText(file, $"""
                {DateTime.Now:yyyy-MM-dd HH:mm:ss}
                System: {RuntimeInformation.OSDescription}, .NET {Environment.Version}
                Graphics card: {Graphics}

                {error}

                """);
            return file;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"The crash report could not be written: {e.Message}");
            return null;
        }
    }

    /// <summary>The text that explains <paramref name="error"/> to a player.</summary>
    public static string ReasonKey(Exception error) => (error as VulkanException)?.Result switch
    {
        Result.ErrorIncompatibleDriver => "crash.unsupported",
        Result.ErrorOutOfDeviceMemory or Result.ErrorOutOfHostMemory => "crash.memory",
        Result.ErrorDeviceLost => "crash.device_lost",
        _ => "crash.error"
    };

    private const uint ErrorIcon = 0x10, SetForeground = 0x10000, TopMost = 0x40000;

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(nint window, string text, string title, uint type);
}
