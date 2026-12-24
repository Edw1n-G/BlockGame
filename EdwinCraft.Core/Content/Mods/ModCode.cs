using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;

namespace EdwinCraft.Core.Content.Mods;

/// <summary>
/// The C# of one mod: the assembly that its mod.json names and those beside it. The game's own assemblies (and what they
/// use) are shared with the mod, and so is the code of the mods it names, so that one mod can build on another.
/// The code runs with all rights of the game; nothing keeps it from the player's files.
/// </summary>
internal sealed class ModCode : AssemblyLoadContext
{
    // The same files give the same assembly again, however often the list of mods is read: loaded code never goes away.
    private static readonly Dictionary<string, ModCode> Known = [];
    private static readonly Lock Gate = new();

    private readonly string _folder;
    private readonly IReadOnlyList<ModCode> _named;
    private readonly string _key;
    private readonly Dictionary<string, Assembly?> _own = new(StringComparer.OrdinalIgnoreCase);

    private ModCode(string id, string folder, IReadOnlyList<ModCode> named, string key) : base(id) => (_folder, _named, _key) = (folder, named, key);

    public Assembly Main { get; private set; } = null!;

    /// <param name="file">The assembly, relative to the mod's folder.</param>
    /// <param name="named">The code of the mods this one names.</param>
    /// <exception cref="InvalidDataException">It cannot be used; says why.</exception>
    public static ModCode Load(string id, string modFolder, string file, IReadOnlyList<ModCode> named)
    {
        string path = Path.Combine(modFolder, file), folder = Path.GetDirectoryName(path)!;
        if (!File.Exists(path)) throw new InvalidDataException($"{file} is missing");
        lock (Gate)
        {
            string key = $"{id}|{Path.GetFullPath(path)}|{Fingerprint(folder)}|{string.Join('|', named.Select(code => code._key))}";
            if (Known.TryGetValue(key, out var known)) return known;
            var code = new ModCode(id, folder, named, key);
            try
            {
                code.Main = code.Own(Path.GetFileNameWithoutExtension(path)) ?? throw new InvalidDataException($"{file} is missing");
                // Finds out now whether everything it is made of is there and fits this version of the game.
                _ = code.Main.GetTypes();
            }
            catch (ReflectionTypeLoadException e) { throw new InvalidDataException($"{file} does not fit this version of the game: {e.LoaderExceptions.FirstOrDefault()?.Message ?? e.Message}", e); }
            catch (Exception e) when (e is BadImageFormatException or IOException or UnauthorizedAccessException) { throw new InvalidDataException($"{file}: {e.Message}", e); }
            return Known[key] = code;
        }
    }

    protected override Assembly? Load(AssemblyName name)
    {
        // The game first: a mod that brings its own copy of the game or of Egui would otherwise have other types of the same name.
        try { return Default.LoadFromAssemblyName(new AssemblyName(name.Name!)); }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException) { }
        return Shared(name.Name!);
    }

    private Assembly? Shared(string name) => _named.Select(code => code.Shared(name)).FirstOrDefault(found => found != null) ?? Own(name);

    // Read into memory, so that the file can be replaced while the game runs.
    private Assembly? Own(string name)
    {
        if (_own.TryGetValue(name, out var loaded)) return loaded;
        string path = Path.Combine(_folder, name + ".dll"), symbols = Path.ChangeExtension(path, ".pdb");
        if (!File.Exists(path)) return _own[name] = null;
        using var code = new MemoryStream(File.ReadAllBytes(path));
        using var lines = File.Exists(symbols) ? new MemoryStream(File.ReadAllBytes(symbols)) : null;
        return _own[name] = LoadFromStream(code, lines);
    }

    private static string Fingerprint(string folder)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string file in Directory.EnumerateFiles(folder, "*.dll").Order(StringComparer.Ordinal))
        {
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(Path.GetFileName(file)));
            hash.AppendData(File.ReadAllBytes(file));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
