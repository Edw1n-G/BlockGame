using System.Numerics;
using EdwinCraft.Core.Common;
using Silk.NET.OpenAL;

namespace EdwinCraft.Audio;

/// <summary>
/// Plays the sound effects (<see cref="SoundLibrary"/>) through OpenAL Soft as positional mono sources. Main thread only.
/// <see cref="TryCreate"/> returns null when the library or an audio device is missing, so the game
/// stays silent instead of failing.
/// </summary>
public sealed unsafe class SoundPlayer : IDisposable
{
    private const int SourceCount = 8;
    /// <summary>Full volume within this many blocks, then half of it with every doubling of the distance.</summary>
    private const float Near = 4f, Far = 8f;
    // How many different block sounds go on at the same time; there are only a few kinds.
    private const int HumCount = 3;
    private const float HumGain = 0.8f;

    private readonly ALContext _alc;
    private readonly AL _al;
    private readonly Device* _device;
    private readonly Context* _context;
    private readonly uint[] _sources = new uint[SourceCount];
    private readonly (uint Source, string? Sound)[] _hums = new (uint, string?)[HumCount];
    private readonly Dictionary<string, uint[]> _buffers = [];
    private readonly RoomEffect? _room;
    private readonly List<uint> _allBuffers = [];
    private readonly Random _random = new();
    private int _nextSource;
    private readonly AmbientLoop _rain, _crickets, _birds, _wind;
    // Background music: one source-relative (non-positional) track, started by the schedule.
    private readonly uint _musicSource, _musicBuffer;
    private readonly float _musicSeconds;
    private readonly MusicSchedule _music = new();
    /// <summary>Music sits under the effects; the overall volume still scales it.</summary>
    public const float MusicGain = 0.45f;

    private SoundPlayer(ALContext alc, AL al, Device* device, Context* context)
    {
        _alc = alc; _al = al; _device = device; _context = context;
        for (int i = 0; i < SourceCount; i++)
        {
            _sources[i] = al.GenSource();
        }
        for (int i = 0; i < HumCount; i++)
        {
            _hums[i].Source = al.GenSource();
            // A fire is small: it is loud beside it and faint a few blocks on.
            al.SetSourceProperty(_hums[i].Source, SourceFloat.ReferenceDistance, 2f);
            al.SetSourceProperty(_hums[i].Source, SourceBoolean.Looping, true);
        }
        _room = RoomEffect.TryCreate(al, [.. _sources, .. _hums.Select(h => h.Source)]);
        _rain = new AmbientLoop(al, Buffers(SoundLibrary.RainLoop)[0], 0.8f);
        _crickets = new AmbientLoop(al, Buffers(SoundLibrary.CricketLoop)[0], 0.25f);
        _birds = new AmbientLoop(al, Buffers(SoundLibrary.BirdLoop)[0], 0.3f);
        _wind = new AmbientLoop(al, Buffers(SoundLibrary.WindLoop)[0], 0.5f);
        if (SoundLibrary.LoadMusic(SoundLibrary.AmbientMusic) is { Channels: 1 or 2 } music)
        {
            _musicBuffer = al.GenBuffer();
            fixed (short* data = music.Samples)
                al.BufferData(_musicBuffer, music.Channels == 2 ? BufferFormat.Stereo16 : BufferFormat.Mono16, data,
                    music.Samples.Length * sizeof(short), music.SampleRate);
            _musicSeconds = music.Seconds;
            _musicSource = al.GenSource();
            al.SetSourceProperty(_musicSource, SourceBoolean.SourceRelative, true);
            al.SetSourceProperty(_musicSource, SourceInteger.Buffer, (int)_musicBuffer);
            al.SetSourceProperty(_musicSource, SourceFloat.Gain, MusicGain);
        }
    }

    /// <summary>Advances the music schedule by play time; turning music off stops a playing track at once.</summary>
    public void UpdateMusic(float seconds, bool enabled)
    {
        if (_musicBuffer == 0) return;
        if (!enabled)
        {
            if (_music.Playing) _al.SourceStop(_musicSource);
            _music.Stop();
            return;
        }
        if (_music.Update(seconds, _musicSeconds)) _al.SourcePlay(_musicSource);
    }

    public static SoundPlayer? TryCreate()
    {
        ALContext? alc = null;
        try
        {
            alc = ALContext.GetApi(soft: true);
            var al = AL.GetApi(soft: true);
            Device* device = alc.OpenDevice("");
            if (device == null)
            {
                Console.WriteLine("[Sound] No audio device; sounds are off.");
                alc.Dispose(); al.Dispose();
                return null;
            }
            Context* context = alc.CreateContext(device, null);
            if (context == null || !alc.MakeContextCurrent(context))
            {
                Console.WriteLine("[Sound] Could not create an audio context; sounds are off.");
                if (context != null) alc.DestroyContext(context);
                alc.CloseDevice(device);
                alc.Dispose(); al.Dispose();
                return null;
            }
            return new SoundPlayer(alc, al, device, context);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or FileNotFoundException or InvalidOperationException or BadImageFormatException)
        {
            Console.WriteLine($"[Sound] OpenAL is not available ({ex.GetType().Name}); sounds are off.");
            alc?.Dispose();
            return null;
        }
    }

    /// <summary>Rain loudness 0..1; 0 stops the rain loop.</summary>
    public void SetRain(float loudness) => _rain.SetLoudness(loudness);

    /// <summary>Night cricket loudness 0..1; 0 stops the loop.</summary>
    public void SetCrickets(float loudness) => _crickets.SetLoudness(loudness);

    /// <summary>Outdoor wind loudness 0..1; 0 stops the loop.</summary>
    public void SetWind(float loudness) => _wind.SetLoudness(loudness);

    /// <summary>Daytime birdsong loudness 0..1; 0 stops the loop.</summary>
    public void SetBirds(float loudness) => _birds.SetLoudness(loudness);

    /// <summary>The blocks around that go on sounding (<see cref="NearbyHums"/>); what is not in the list stops.</summary>
    public void SetHums(IReadOnlyList<Hum> hums)
    {
        foreach (ref var playing in _hums.AsSpan())
        {
            if (playing.Sound == null || IndexOf(hums, playing.Sound) >= 0) continue;
            _al.SourceStop(playing.Source);
            playing.Sound = null;
        }
        foreach (var hum in hums)
        {
            int at = Array.FindIndex(_hums, h => h.Sound == hum.Sound);
            if (at < 0)
            {
                if ((at = Array.FindIndex(_hums, h => h.Sound == null)) < 0 || OptionalBuffers(hum.Sound) is not [var buffer, ..]) continue;
                _hums[at].Sound = hum.Sound;
                _al.SetSourceProperty(_hums[at].Source, SourceInteger.Buffer, (int)buffer);
                _al.SetSourceProperty(_hums[at].Source, SourceFloat.Gain, 0f);
                _al.SourcePlay(_hums[at].Source);
            }
            _al.SetSourceProperty(_hums[at].Source, SourceVector3.Position, hum.Position.X, hum.Position.Y, hum.Position.Z);
            _al.SetSourceProperty(_hums[at].Source, SourceFloat.Gain, hum.Loudness * HumGain);
        }
    }

    private static int IndexOf(IReadOnlyList<Hum> hums, string sound)
    {
        for (int i = 0; i < hums.Count; i++)
            if (hums[i].Sound == sound) return i;
        return -1;
    }

    /// <summary>A looping sound that moves with the listener (ambience), started and stopped by its loudness.</summary>
    private sealed class AmbientLoop
    {
        private readonly AL _al;
        private readonly uint _source;
        private readonly float _maxGain;
        private bool _playing;

        public AmbientLoop(AL al, uint buffer, float maxGain)
        {
            _al = al; _maxGain = maxGain;
            _source = al.GenSource();
            al.SetSourceProperty(_source, SourceBoolean.SourceRelative, true);
            al.SetSourceProperty(_source, SourceBoolean.Looping, true);
            al.SetSourceProperty(_source, SourceInteger.Buffer, (int)buffer);
        }

        /// <summary>Share of the loop that gets to the listener, 0 to 1.</summary>
        public float Outside { private get; set; } = 1;

        public void SetLoudness(float loudness)
        {
            loudness *= Outside;
            if (loudness <= 0)
            {
                if (_playing) _al.SourceStop(_source);
                _playing = false;
                return;
            }
            _al.SetSourceProperty(_source, SourceFloat.Gain, Math.Min(loudness, 1f) * _maxGain);
            if (!_playing) _al.SourcePlay(_source);
            _playing = true;
        }

        public void Dispose()
        {
            _al.SourceStop(_source);
            _al.DeleteSource(_source);
        }
    }

    /// <summary>Overall volume 0..1 (the listener gain scales every source).</summary>
    public void SetVolume(float volume) => _al.SetListenerProperty(ListenerFloat.Gain, Math.Clamp(volume, 0f, 1f));

    /// <summary>What the space around the listener does to sounds: one-off sounds echo, loops from outside get quieter, music stays as it is.</summary>
    public void SetRoom(RoomEffect.Room room)
    {
        _room?.Set(room);
        _rain.Outside = _crickets.Outside = _birds.Outside = _wind.Outside = room.Outside;
    }

    /// <summary>Moves the listener to the viewing camera.</summary>
    public void SetListener(Vector3 position, Vector3 front, Vector3 up)
    {
        _al.SetListenerProperty(ListenerVector3.Position, position.X, position.Y, position.Z);
        float* orientation = stackalloc float[6] { front.X, front.Y, front.Z, up.X, up.Y, up.Z };
        _al.SetListenerProperty(ListenerFloatArray.Orientation, orientation);
    }

    public void PlayBreak(Vector3 blockCorner, string? material) =>
        Play(AnyVariant(SoundLibrary.BreakSound(SoundLibrary.MaterialFor(material))), blockCorner + new Vector3(0.5f), 0.7f);

    /// <summary>A footstep on <paramref name="blockName"/>, heard at the walker's feet.</summary>
    public void PlayStep(Vector3 feet, string? material, float gain = 0.35f) =>
        Play(AnyVariant(SoundLibrary.StepSound(SoundLibrary.MaterialFor(material))), feet, gain);

    /// <summary>The thud of a body that fell deep, on top of the step sound of the ground.</summary>
    public void PlayLanding(Vector3 feet, float gain) => Play(AnyVariant(SoundLibrary.Land), feet, gain);

    /// <summary>A splash where the player entered the water.</summary>
    public void PlaySplash(Vector3 position) =>
        Play(AnyVariant(SoundLibrary.Splash), position, 0.6f);

    public void PlayEating(Vector3 mouth) => Play(AnyVariant(SoundLibrary.Eat), mouth, 0.5f);

    public void PlayPlace(Vector3 blockCorner) =>
        Play(AnyVariant(SoundLibrary.Place), blockCorner + new Vector3(0.5f), 0.8f);

    /// <summary>
    /// An NPC's voice (<c>npc_&lt;kind&gt;.wav</c> or its variants, ElevenLabs sound effects), heard at its head.
    /// Kinds without a voice stay silent.
    /// </summary>
    /// <summary>Plays a random variant of an NPC's call (<paramref name="sound"/>, e.g. "npc_witch"); silent when it has none.</summary>
    public void PlayVoice(Vector3 position, string sound)
    {
        var buffers = OptionalBuffers(sound);
        if (buffers.Length > 0) Play(buffers[_random.Next(buffers.Length)], position, 0.8f);
    }

    /// <summary>
    /// A random variant of a sound that carries far through a cave; silent when it has none. Behind a wall
    /// (<paramref name="behindWall"/>) little more than its echo arrives.
    /// </summary>
    public void PlayFar(Vector3 position, string sound, bool behindWall)
    {
        var buffers = OptionalBuffers(sound);
        if (buffers.Length > 0) Play(buffers[_random.Next(buffers.Length)], position, 0.8f, Far, behindWall);
    }

    /// <summary>All variants of a sound a content file names; empty when there is no such sound.</summary>
    private uint[] OptionalBuffers(string sound)
    {
        if (_buffers.TryGetValue(sound, out var buffers)) return buffers;
        try { buffers = SoundLibrary.Load(sound).Select(Upload).ToArray(); }
        catch (FileNotFoundException) { buffers = []; }
        return _buffers[sound] = buffers;
    }

    private uint AnyVariant(string sound)
    {
        var buffers = Buffers(sound);
        return buffers[_random.Next(buffers.Length)];
    }

    /// <summary>All variants of a sound, loaded and uploaded the first time it is played.</summary>
    private uint[] Buffers(string sound)
    {
        if (!_buffers.TryGetValue(sound, out var buffers))
            _buffers[sound] = buffers = SoundLibrary.Load(sound).Select(Upload).ToArray();
        return buffers;
    }

    private void Play(uint buffer, Vector3 position, float gain, float reference = Near, bool behindWall = false)
    {
        int index = FreeSource();
        uint source = _sources[index];
        _al.SourceStop(source);
        _room?.SetBehindWall(index, behindWall);
        _al.SetSourceProperty(source, SourceFloat.ReferenceDistance, reference);
        _al.SetSourceProperty(source, SourceInteger.Buffer, (int)buffer);
        _al.SetSourceProperty(source, SourceVector3.Position, position.X, position.Y, position.Z);
        _al.SetSourceProperty(source, SourceFloat.Gain, gain);
        _al.SetSourceProperty(source, SourceFloat.Pitch, 0.9f + 0.2f * (float)_random.NextDouble());
        _al.SourcePlay(source);
    }

    /// <summary>A source that is silent; when all play, the oldest one, since 8 overlapping sounds are plenty.</summary>
    private int FreeSource()
    {
        int index = _nextSource;
        for (int i = 0; i < SourceCount; i++)
        {
            int candidate = (_nextSource + i) % SourceCount;
            _al.GetSourceProperty(_sources[candidate], GetSourceInteger.SourceState, out int state);
            if (state == (int)SourceState.Playing) continue;
            index = candidate;
            break;
        }
        _nextSource = (index + 1) % SourceCount;
        return index;
    }

    private uint Upload(SoundClip clip)
    {
        uint buffer = _al.GenBuffer();
        fixed (short* data = clip.Samples)
            _al.BufferData(buffer, BufferFormat.Mono16, data, clip.Samples.Length * sizeof(short), clip.SampleRate);
        _allBuffers.Add(buffer);
        return buffer;
    }

    public void Dispose()
    {
        foreach (uint source in _sources)
        {
            _al.SourceStop(source);
            _al.DeleteSource(source);
        }
        foreach (var (source, _) in _hums)
        {
            _al.SourceStop(source);
            _al.DeleteSource(source);
        }
        _room?.Dispose();
        _rain.Dispose();
        _crickets.Dispose();
        if (_musicBuffer != 0)
        {
            _al.SourceStop(_musicSource);
            _al.DeleteSource(_musicSource);
            _al.DeleteBuffer(_musicBuffer);
        }
        _birds.Dispose();
        foreach (uint buffer in _allBuffers) _al.DeleteBuffer(buffer);
        _alc.MakeContextCurrent(null);
        _alc.DestroyContext(_context);
        _alc.CloseDevice(_device);
        _al.Dispose();
        _alc.Dispose();
    }
}
