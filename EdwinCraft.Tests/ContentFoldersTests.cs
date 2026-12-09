using EdwinCraft.Audio;
using EdwinCraft.Core.Content;

namespace EdwinCraft.Tests;

public class ContentFoldersTests
{
    [Fact]
    public void CoreComesFirstAndALaterNamespaceOverridesAFile()
    {
        string root = Path.Combine(Path.GetTempPath(), "content-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (string ns in new[] { "zmod", "Core", "amod" }) Directory.CreateDirectory(Path.Combine(root, ns, "Sounds"));
            File.WriteAllText(Path.Combine(root, "Core", "Sounds", "place.wav"), "core");
            File.WriteAllText(Path.Combine(root, "amod", "Sounds", "place.wav"), "mod");
            File.WriteAllText(Path.Combine(root, "Core", "Sounds", "only_core.wav"), "core");

            Assert.Equal(["Core", "amod", "zmod"], ContentFolders.Namespaces(root).Select(Path.GetFileName));
            Assert.Equal("mod", File.ReadAllText(ContentFolders.Find("Sounds", "place.wav", root)!));
            Assert.Equal("core", File.ReadAllText(ContentFolders.Find("Sounds", "only_core.wav", root)!));
            Assert.Null(ContentFolders.Find("Sounds", "missing.wav", root));
            Assert.StartsWith("Core: 2 sounds", ContentFolders.Describe(root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ShippedSoundsAndMusicAreLooseFiles()
    {
        Assert.NotNull(ContentFolders.Find("Sounds", "place.wav"));
        Assert.NotEmpty(SoundLibrary.Load("place"));
        Assert.NotNull(ContentFolders.Find("Music", SoundLibrary.AmbientMusic + ".ogg"));
        // Only the menu image is embedded.
        Assert.All(typeof(SoundLibrary).Assembly.GetManifestResourceNames(), name => Assert.StartsWith("Core.images.", name));
    }
}
