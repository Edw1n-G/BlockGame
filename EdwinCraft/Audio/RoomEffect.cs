using Silk.NET.OpenAL;
using Silk.NET.OpenAL.Extensions.Creative;

namespace EdwinCraft.Audio;

/// <summary>
/// Reverb for closed spaces and the dull sound under water, through OpenAL's effects extension (EFX, part of OpenAL
/// Soft). Attached to the sources of one-off sounds; without the extension there is no object and sounds stay dry.
/// </summary>
public sealed class RoomEffect : IDisposable
{
    /// <summary>What the listener's surroundings do to sounds.</summary>
    /// <param name="Reverb">Loudness of the reverb, 0 to 1.</param>
    /// <param name="DecaySeconds">How long it rings.</param>
    /// <param name="Treble">Share of the high tones that is left, 0 to 1.</param>
    /// <param name="Outside">Share of the weather and animal sounds that gets in from outside, 0 to 1.</param>
    public readonly record struct Room(float Reverb, float DecaySeconds, float Treble, float Outside)
    {
        /// <summary>The room for a space of a given <paramref name="enclosure"/> (0..1) and <paramref name="size"/> (average distance to the walls in blocks).</summary>
        public static Room For(float enclosure, float size, bool underWater) => new(
            // A hut hardly echoes, a cave hall rings for seconds.
            enclosure * Math.Clamp(0.25f + size / 12f, 0.25f, 1f),
            Math.Clamp(0.4f + size * 0.28f, 0.4f, 5f),
            underWater ? 0.01f : 1f,
            1 - 0.8f * enclosure);

        /// <summary>Whether the difference can be heard; every change makes OpenAL rebuild the reverb.</summary>
        public bool DiffersFrom(Room other) => Math.Abs(Reverb - other.Reverb) > 0.03f ||
            Math.Abs(DecaySeconds - other.DecaySeconds) > 0.15f || Math.Abs(Treble - other.Treble) > 0.01f;
    }

    private readonly EffectExtension _efx;
    private readonly uint _slot, _reverb, _filter, _wallFilter;
    private readonly uint[] _sources;
    private readonly bool[] _behindWall;
    private Room _room = new(0, 1, 1, 1);

    private RoomEffect(EffectExtension efx, uint[] sources)
    {
        _efx = efx;
        _sources = sources;
        _behindWall = new bool[sources.Length];
        _slot = efx.GenAuxiliaryEffectSlot();
        _reverb = efx.GenEffect();
        _filter = efx.GenFilter();
        _wallFilter = efx.GenFilter();
        efx.SetEffectProperty(_reverb, EffectInteger.EffectType, (int)EffectType.Reverb);
        efx.SetFilterProperty(_filter, FilterInteger.FilterType, (int)FilterType.Lowpass);
        efx.SetFilterProperty(_wallFilter, FilterInteger.FilterType, (int)FilterType.Lowpass);
        Apply();
    }

    public static RoomEffect? TryCreate(AL al, uint[] sources) =>
        al.TryGetExtension<EffectExtension>(out var efx) ? new RoomEffect(efx, sources) : null;

    public void Set(Room room)
    {
        if (!room.DiffersFrom(_room)) return;
        _room = room;
        Apply();
    }

    private void Apply()
    {
        _efx.SetEffectProperty(_reverb, EffectFloat.ReverbGain, 0.5f * _room.Reverb);
        _efx.SetEffectProperty(_reverb, EffectFloat.ReverbDecayTime, _room.DecaySeconds);
        // Stone keeps the low tones longer than the high ones.
        _efx.SetEffectProperty(_reverb, EffectFloat.ReverbDecayHFRatio, 0.6f);
        // A slot takes a copy of the effect, and a source one of the filter: both have to be handed over again.
        _efx.SetAuxiliaryEffectSlotProperty(_slot, EffectSlotInteger.Effect, (int)_reverb);
        // What is dull is also quieter: most of these sounds are low already, and the filter alone hardly shows.
        _efx.SetFilterProperty(_filter, FilterFloat.LowpassGain, _room.Treble < 0.5f ? 0.7f : 1f);
        _efx.SetFilterProperty(_filter, FilterFloat.LowpassGainHF, _room.Treble);
        _efx.SetFilterProperty(_wallFilter, FilterFloat.LowpassGain, 0.45f);
        _efx.SetFilterProperty(_wallFilter, FilterFloat.LowpassGainHF, 0.25f * _room.Treble);
        for (int i = 0; i < _sources.Length; i++) Attach(i);
    }

    /// <summary>
    /// Whether the sound of a source comes around a corner: then its direct part is dull and quiet, while the echo of the
    /// cave stays as it is. Holds until it is set again.
    /// </summary>
    /// <param name="index">Place of the source in the list given to <see cref="TryCreate"/>.</param>
    public void SetBehindWall(int index, bool behindWall)
    {
        if (_behindWall[index] == behindWall) return;
        _behindWall[index] = behindWall;
        Attach(index);
    }

    private void Attach(int index)
    {
        _efx.SetSourceProperty(_sources[index], EFXSourceInteger.DirectFilter, (int)(_behindWall[index] ? _wallFilter : _filter));
        _efx.SetSourceProperty(_sources[index], EFXSourceInteger3.AuxiliarySendFilter, (int)_slot, 0, (int)_filter);
    }

    /// <summary>Call after the sources are gone: a slot in use cannot be deleted.</summary>
    public void Dispose()
    {
        _efx.DeleteAuxiliaryEffectSlot(_slot);
        _efx.DeleteEffect(_reverb);
        _efx.DeleteFilter(_filter);
        _efx.DeleteFilter(_wallFilter);
        // The extension object is not disposed: it shares the library with AL, which would then be freed twice.
    }
}
