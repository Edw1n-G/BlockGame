using System.Numerics;
using Silk.NET.OpenAL;

namespace EdwinCraft.Audio;

/// <summary>
/// Plays the block sounds through OpenAL Soft as positional mono sources. Main thread only.
/// <see cref="TryCreate"/> returns null when the library or an audio device is missing, so the game
/// stays silent instead of failing.
/// </summary>
public sealed unsafe class SoundPlayer : IDisposable
{
    private const int SourceCount = 8;
    private const int Variants = 3;

    private readonly ALContext _alc;
    private readonly AL _al;
    private readonly Device* _device;
    private readonly Context* _context;
    private readonly uint[] _sources = new uint[SourceCount];
    private readonly Dictionary<float, uint[]> _breakBuffers = [];
    private readonly Dictionary<float, uint[]> _stepBuffers = [];
    private readonly uint[] _placeBuffers = new uint[Variants];
    private readonly uint[] _splashBuffers = new uint[Variants];
    private readonly List<uint> _allBuffers = [];
    private readonly Random _random = new();
    private int _nextSource;
    private readonly uint _rainSource, _rainBuffer;
    private bool _rainPlaying;

    private SoundPlayer(ALContext alc, AL al, Device* device, Context* context)
    {
        _alc = alc; _al = al; _device = device; _context = context;
        for (int i = 0; i < SourceCount; i++)
        {
            _sources[i] = al.GenSource();
            // Full volume within 4 blocks, then fading with distance.
            al.SetSourceProperty(_sources[i], SourceFloat.ReferenceDistance, 4f);
        }
        // Rain is ambient: a looping source that moves with the listener.
        _rainBuffer = Upload(SoundSynth.RainLoop(300));
        _rainSource = al.GenSource();
        al.SetSourceProperty(_rainSource, SourceBoolean.SourceRelative, true);
        al.SetSourceProperty(_rainSource, SourceBoolean.Looping, true);
        al.SetSourceProperty(_rainSource, SourceInteger.Buffer, (int)_rainBuffer);
        for (int i = 0; i < Variants; i++)
        {
            _placeBuffers[i] = Upload(SoundSynth.Place(100 + i));
            _splashBuffers[i] = Upload(SoundSynth.Splash(200 + i));
        }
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
    public void SetRain(float loudness)
    {
        if (loudness <= 0)
        {
            if (_rainPlaying) _al.SourceStop(_rainSource);
            _rainPlaying = false;
            return;
        }
        _al.SetSourceProperty(_rainSource, SourceFloat.Gain, Math.Min(loudness, 1f) * 0.5f);
        if (!_rainPlaying) _al.SourcePlay(_rainSource);
        _rainPlaying = true;
    }

    /// <summary>Overall volume 0..1 (the listener gain scales every source).</summary>
    public void SetVolume(float volume) => _al.SetListenerProperty(ListenerFloat.Gain, Math.Clamp(volume, 0f, 1f));

    /// <summary>Moves the listener to the viewing camera.</summary>
    public void SetListener(Vector3 position, Vector3 front, Vector3 up)
    {
        _al.SetListenerProperty(ListenerVector3.Position, position.X, position.Y, position.Z);
        float* orientation = stackalloc float[6] { front.X, front.Y, front.Z, up.X, up.Y, up.Z };
        _al.SetListenerProperty(ListenerFloatArray.Orientation, orientation);
    }

    public void PlayBreak(Vector3 blockCorner, string? blockName) =>
        Play(Buffers(_breakBuffers, SoundSynth.BrightnessFor(blockName), SoundSynth.Break), blockCorner + new Vector3(0.5f), 0.7f);

    /// <summary>A footstep on <paramref name="blockName"/>, heard at the walker's feet.</summary>
    public void PlayStep(Vector3 feet, string? blockName) =>
        Play(Buffers(_stepBuffers, SoundSynth.BrightnessFor(blockName), SoundSynth.Step), feet, 0.35f);

    /// <summary>One random variant of a sound, built and uploaded the first time a brightness is used.</summary>
    private uint Buffers(Dictionary<float, uint[]> cache, float brightness, Func<float, int, short[]> build)
    {
        if (!cache.TryGetValue(brightness, out var buffers))
        {
            buffers = new uint[Variants];
            for (int i = 0; i < Variants; i++) buffers[i] = Upload(build(brightness, i));
            cache[brightness] = buffers;
        }
        return buffers[_random.Next(Variants)];
    }

    /// <summary>A splash where the player entered the water.</summary>
    public void PlaySplash(Vector3 position) =>
        Play(_splashBuffers[_random.Next(Variants)], position, 0.6f);

    public void PlayPlace(Vector3 blockCorner) =>
        Play(_placeBuffers[_random.Next(Variants)], blockCorner + new Vector3(0.5f), 0.8f);

    private void Play(uint buffer, Vector3 position, float gain)
    {
        uint source = _sources[_nextSource];
        _nextSource = (_nextSource + 1) % SourceCount;
        // The oldest source is reused even if it still plays; 8 overlapping sounds are plenty.
        _al.SourceStop(source);
        _al.SetSourceProperty(source, SourceInteger.Buffer, (int)buffer);
        _al.SetSourceProperty(source, SourceVector3.Position, position.X, position.Y, position.Z);
        _al.SetSourceProperty(source, SourceFloat.Gain, gain);
        _al.SetSourceProperty(source, SourceFloat.Pitch, 0.9f + 0.2f * (float)_random.NextDouble());
        _al.SourcePlay(source);
    }

    private uint Upload(short[] samples)
    {
        uint buffer = _al.GenBuffer();
        fixed (short* data = samples)
            _al.BufferData(buffer, BufferFormat.Mono16, data, samples.Length * sizeof(short), SoundSynth.SampleRate);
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
        _al.SourceStop(_rainSource);
        _al.DeleteSource(_rainSource);
        foreach (uint buffer in _allBuffers) _al.DeleteBuffer(buffer);
        _alc.MakeContextCurrent(null);
        _alc.DestroyContext(_context);
        _alc.CloseDevice(_device);
        _al.Dispose();
        _alc.Dispose();
    }
}
