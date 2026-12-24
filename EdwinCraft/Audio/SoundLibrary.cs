using EdwinCraft.Core.Content;
using System.Reflection;

namespace EdwinCraft.Audio;

/// <summary>How a block sounds when it is broken or walked on.</summary>
public enum SoundMaterial { Dirt, Stone, Wood, Leaves, Snow, Sand }

/// <summary>A mono 16-bit PCM sound.</summary>
public sealed record SoundClip(short[] Samples, int SampleRate)
{
    public float Seconds => (float)Samples.Length / SampleRate;
}

/// <summary>Interleaved 16-bit PCM music (mono or stereo).</summary>
public sealed record MusicClip(short[] Samples, int Channels, int SampleRate)
{
    public float Seconds => (float)Samples.Length / Channels / SampleRate;
}

/// <summary>
/// Loads the game's sound effects, which are embedded WAV files in <c>Content/Core/Sounds</c>
/// (generated with ElevenLabs Sound Effects, cut and normalized to mono 16-bit 22.05 kHz).
/// A sound with variants is stored as <c>name_0.wav</c>, <c>name_1.wav</c>, ...; a single sound as <c>name.wav</c>.
/// </summary>
public static class SoundLibrary
{
    /// <summary>Content folder of the sounds (<c>Content/&lt;namespace&gt;/Sounds</c>, see <see cref="ContentFolders"/>).</summary>
    public const string Folder = "Sounds";
    public const string MusicFolder = "Music";

    /// <summary>
    /// The sound material a block file names in <c>properties.sound</c> ("stone", "wood", "leaves", "snow", "sand", "dirt");
    /// a block without one, or with an unknown one, sounds like dirt.
    /// </summary>
    public static SoundMaterial MaterialFor(string? material) =>
        Enum.TryParse(material, ignoreCase: true, out SoundMaterial parsed) && Enum.IsDefined(parsed) ? parsed : SoundMaterial.Dirt;

    /// <summary>The break sound's name for a material.</summary>
    public static string BreakSound(SoundMaterial material) => material switch
    {
        SoundMaterial.Stone => "break_stone",
        SoundMaterial.Wood => "break_wood",
        SoundMaterial.Leaves => "break_leaves",
        SoundMaterial.Snow => "break_snow",
        SoundMaterial.Sand => "break_sand",
        _ => "break_dirt"
    };

    /// <summary>The footstep sound's name for a material. Leaves (tree tops, bushes) share the grass steps.</summary>
    public static string StepSound(SoundMaterial material) => material switch
    {
        SoundMaterial.Stone => "step_stone",
        SoundMaterial.Wood => "step_wood",
        SoundMaterial.Snow => "step_snow",
        SoundMaterial.Sand => "step_sand",
        _ => "step_grass"
    };

    public const string Place = "place", Splash = "splash", Land = "land", Eat = "eat", Bucket = "bucket", Sizzle = "sizzle", RainLoop = "rain_loop", CricketLoop = "crickets_loop", BirdLoop = "birds_loop", WindLoop = "wind_loop";

    /// <summary>Sound name of an NPC kind's voice, e.g. <c>npc_witch</c>.</summary>
    public static string Voice(string kind) => EdwinCraft.Core.Characters.NpcTraits.VoiceOf(kind);

    /// <summary>All variants of a sound, at least one.</summary>
    public static IReadOnlyList<SoundClip> Load(string name)
    {
        var clips = new List<SoundClip>();
        for (int i = 0; TryLoad($"{name}_{i}", out var clip); i++) clips.Add(clip);
        if (clips.Count == 0)
        {
            if (!TryLoad(name, out var single)) throw new FileNotFoundException($"Sound '{name}' is not in any Content/<namespace>/{Folder} folder.");
            clips.Add(single);
        }
        return clips;
    }

    /// <summary>The background music track (ElevenLabs Music, Ogg Vorbis in <c>Content/Core/Music</c>).</summary>
    public const string AmbientMusic = "ambient_1";

    /// <summary>Decodes an Ogg Vorbis track from a <c>Content/&lt;namespace&gt;/Music</c> folder; null when it is missing.</summary>
    public static MusicClip? LoadMusic(string name)
    {
        if (ContentFolders.Find(MusicFolder, name + ".ogg") is not { } path) return null;
        using var stream = File.OpenRead(path);
        return ReadOgg(stream);
    }

    /// <summary>Decodes a whole Ogg Vorbis stream to 16-bit PCM.</summary>
    public static MusicClip ReadOgg(Stream stream)
    {
        using var vorbis = new NVorbis.VorbisReader(stream, closeOnDispose: false);
        var samples = new List<short>((int)Math.Min(vorbis.TotalSamples * vorbis.Channels, int.MaxValue / 2));
        var buffer = new float[vorbis.SampleRate * vorbis.Channels];
        int read;
        while ((read = vorbis.ReadSamples(buffer, 0, buffer.Length)) > 0)
            for (int i = 0; i < read; i++) samples.Add((short)Math.Clamp(buffer[i] * 32767f, -32768f, 32767f));
        return new MusicClip(samples.ToArray(), vorbis.Channels, vorbis.SampleRate);
    }

    private static bool TryLoad(string fileName, out SoundClip clip)
    {
        clip = null!;
        // A mod's sound in a format the game cannot play leaves the one it was to replace.
        foreach (var file in ContentFolders.Of().Named(Folder, fileName + ".wav"))
            try
            {
                using var stream = File.OpenRead(file.Path);
                clip = ReadWav(stream);
                return true;
            }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException) { Console.Error.WriteLine($"[Sound] {file.Path}: {e.Message}"); }
        return false;
    }

    /// <summary>Reads a RIFF WAV file holding mono 16-bit PCM.</summary>
    public static SoundClip ReadWav(Stream stream)
    {
        using var reader = new BinaryReader(stream);
        if (new string(reader.ReadChars(4)) != "RIFF") throw new InvalidDataException("Not a RIFF file.");
        reader.ReadInt32();
        if (new string(reader.ReadChars(4)) != "WAVE") throw new InvalidDataException("Not a WAVE file.");
        int sampleRate = 0;
        while (stream.Position + 8 <= stream.Length)
        {
            string id = new(reader.ReadChars(4));
            int size = reader.ReadInt32();
            if (id == "fmt ")
            {
                short format = reader.ReadInt16(), channels = reader.ReadInt16();
                sampleRate = reader.ReadInt32();
                reader.ReadInt32(); reader.ReadInt16();
                short bits = reader.ReadInt16();
                if (format != 1 || channels != 1 || bits != 16)
                    throw new InvalidDataException($"Expected mono 16-bit PCM, got format {format}, {channels} channels, {bits} bits.");
                stream.Seek(size - 16, SeekOrigin.Current);
            }
            else if (id == "data")
            {
                if (sampleRate == 0) throw new InvalidDataException("The data chunk comes before the fmt chunk.");
                var samples = new short[size / 2];
                for (int i = 0; i < samples.Length; i++) samples[i] = reader.ReadInt16();
                return new SoundClip(samples, sampleRate);
            }
            else stream.Seek(size + (size & 1), SeekOrigin.Current);
        }
        throw new InvalidDataException("No data chunk.");
    }
}
