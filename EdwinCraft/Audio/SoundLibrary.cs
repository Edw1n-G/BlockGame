using System.Reflection;

namespace EdwinCraft.Audio;

/// <summary>How a block sounds when it is broken or walked on.</summary>
public enum SoundMaterial { Dirt, Stone, Wood, Leaves, Snow }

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
    private const string ResourcePrefix = "Core.Sounds.";
    private static readonly Assembly Assembly = typeof(SoundLibrary).Assembly;

    /// <summary>The material of a block by its registry name; anything unknown sounds like dirt.</summary>
    public static SoundMaterial MaterialFor(string? blockName) => blockName switch
    {
        "core:stone" => SoundMaterial.Stone,
        "core:wood_planks" or "core:tree_log" => SoundMaterial.Wood,
        "core:tree_leaves" => SoundMaterial.Leaves,
        "core:snow" => SoundMaterial.Snow,
        _ => SoundMaterial.Dirt // dirt, grass and anything new
    };

    /// <summary>The break sound's name for a material.</summary>
    public static string BreakSound(SoundMaterial material) => material switch
    {
        SoundMaterial.Stone => "break_stone",
        SoundMaterial.Wood => "break_wood",
        SoundMaterial.Leaves => "break_leaves",
        SoundMaterial.Snow => "break_snow",
        _ => "break_dirt"
    };

    /// <summary>The footstep sound's name for a material. Leaves (tree tops, bushes) share the grass steps.</summary>
    public static string StepSound(SoundMaterial material) => material switch
    {
        SoundMaterial.Stone => "step_stone",
        SoundMaterial.Wood => "step_wood",
        SoundMaterial.Snow => "step_snow",
        _ => "step_grass"
    };

    public const string Place = "place", Splash = "splash", RainLoop = "rain_loop", CricketLoop = "crickets_loop", BirdLoop = "birds_loop";

    /// <summary>Sound name of an NPC kind's voice, e.g. <c>npc_witch</c>.</summary>
    public static string Voice(string kind) => "npc_" + kind;

    /// <summary>All variants of a sound, at least one.</summary>
    public static IReadOnlyList<SoundClip> Load(string name)
    {
        var clips = new List<SoundClip>();
        for (int i = 0; TryLoad($"{name}_{i}", out var clip); i++) clips.Add(clip);
        if (clips.Count == 0)
        {
            if (!TryLoad(name, out var single)) throw new FileNotFoundException($"Sound '{name}' is not embedded.");
            clips.Add(single);
        }
        return clips;
    }

    /// <summary>The background music track (ElevenLabs Music, Ogg Vorbis in <c>Content/Core/Music</c>).</summary>
    public const string AmbientMusic = "ambient_1";

    /// <summary>Decodes an embedded Ogg Vorbis track from <c>Content/Core/Music</c>; null when it is missing.</summary>
    public static MusicClip? LoadMusic(string name)
    {
        using var stream = Assembly.GetManifestResourceStream($"Core.Music.{name}.ogg");
        return stream == null ? null : ReadOgg(stream);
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
        using var stream = Assembly.GetManifestResourceStream($"{ResourcePrefix}{fileName}.wav");
        clip = stream == null ? null! : ReadWav(stream);
        return stream != null;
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
