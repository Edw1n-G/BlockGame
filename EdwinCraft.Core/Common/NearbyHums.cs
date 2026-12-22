using System.Numerics;

namespace EdwinCraft.Core.Common;

/// <summary>A sound that goes on for as long as its block is there.</summary>
/// <param name="Sound">Name of the loop, from the block file.</param>
/// <param name="Position">Middle of the nearest block with it.</param>
/// <param name="Loudness">0 to 1; fades with the distance and when the block comes or goes.</param>
public readonly record struct Hum(string Sound, Vector3 Position, float Loudness);

/// <summary>
/// Finds the blocks around the listener that make a sound of their own, such as a burning furnace. One layer of blocks
/// is looked through per update, so a full look around takes a third of a second and costs next to nothing. Of every
/// sound only the nearest block counts: a lake of lava is one sound that comes from its shore. Pure logic (no audio);
/// main thread only.
/// </summary>
public sealed class NearbyHums
{
    /// <summary>How far a block is heard, in blocks.</summary>
    public const int Reach = 10;
    // Within this distance to the end of the reach the sound fades out.
    private const float FadeBlocks = 5f;
    private const float FadeSeconds = 0.5f;

    private readonly Dictionary<string, (Vector3 Position, float DistanceSquared)> _found = [];
    private readonly List<Hum> _hums = [];
    // Sounds whose block was not found in the last look and that are fading out.
    private readonly HashSet<string> _gone = [];
    private int _layer = -Reach;

    /// <summary>What is heard now.</summary>
    public IReadOnlyList<Hum> Heard => _hums;

    /// <param name="humAt">The loop of the block in a cell, or null.</param>
    public void Update(Vector3 ear, float seconds, Func<int, int, int, string?> humAt)
    {
        int cx = (int)MathF.Floor(ear.X), y = (int)MathF.Floor(ear.Y) + _layer, cz = (int)MathF.Floor(ear.Z);
        for (int z = cz - Reach; z <= cz + Reach; z++)
        for (int x = cx - Reach; x <= cx + Reach; x++)
        {
            if (humAt(x, y, z) is not { } sound) continue;
            var middle = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f);
            float distance = Vector3.DistanceSquared(middle, ear);
            if (!_found.TryGetValue(sound, out var nearest) || distance < nearest.DistanceSquared) _found[sound] = (middle, distance);
        }
        if (++_layer > Reach) FinishLook();
        for (int i = _hums.Count - 1; i >= 0; i--)
        {
            var hum = _hums[i];
            // The old place still sounds until the fade is over, wherever the listener went.
            float target = _gone.Contains(hum.Sound) ? 0 : Math.Clamp((Reach - Vector3.Distance(hum.Position, ear)) / FadeBlocks, 0, 1);
            float step = seconds / FadeSeconds;
            float loudness = hum.Loudness + Math.Clamp(target - hum.Loudness, -step, step);
            if (loudness <= 0 && _gone.Remove(hum.Sound)) _hums.RemoveAt(i);
            else _hums[i] = hum with { Loudness = loudness };
        }
    }

    private void FinishLook()
    {
        _layer = -Reach;
        _gone.Clear();
        for (int i = 0; i < _hums.Count; i++)
        {
            if (_found.Remove(_hums[i].Sound, out var nearest)) _hums[i] = _hums[i] with { Position = nearest.Position };
            else _gone.Add(_hums[i].Sound);
        }
        foreach (var (sound, nearest) in _found) _hums.Add(new Hum(sound, nearest.Position, 0));
        _found.Clear();
    }
}
