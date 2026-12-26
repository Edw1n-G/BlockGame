using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace EdwinCraft.Core.Terrain.Generation.Noise;

/// <summary>
/// The samples of a density grid: x fastest, then y, then z.
/// </summary>
internal readonly record struct SampleGrid(int StartX, int StartY, int StartZ, int SizeX, int SizeY, int SizeZ, int Step)
{
    public int Length => SizeX * SizeY * SizeZ;
    public float X(int i) => StartX + i * Step;
    public float Y(int i) => StartY + i * Step;
    public float Z(int i) => StartZ + i * Step;
}

/// <summary>Where a noise puts its values, FastNoise2's "Output Min" and "Output Max".</summary>
internal readonly struct OutputRange(float min, float max, float nativeMin, float nativeMax)
{
    private readonly float _nativeMin = nativeMin, _factor = 1f / (nativeMax - nativeMin) * (max - min);
    public float Min { get; } = min;
    public float Max { get; } = max;
    public float Lowest => MathF.Min(Min, Max);
    public float Highest => MathF.Max(Min, Max);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vector256<float> Of(Vector256<float> value) =>
        Vector256.FusedMultiplyAdd(Vector256.Create(_factor), value - Vector256.Create(_nativeMin), Vector256.Create(Min));
}

/// <summary>The places of the lanes whose sign bit is set, up to an end.</summary>
internal ref struct Lanes(Vector256<float> mask, int start, int end)
{
    private uint _rest = mask.ExtractMostSignificantBits();
    public int Current { get; private set; }
    public readonly Lanes GetEnumerator() => this;

    public bool MoveNext()
    {
        if (_rest == 0) return false;
        Current = start + BitOperations.TrailingZeroCount(_rest);
        _rest &= _rest - 1;
        return Current < end;
    }
}

/// <summary>What the noises of FastNoise2 are made of, eight values at a time (MIT License, Jordan Peck; see licenses).</summary>
internal static class NoiseMath
{
    public const int PrimeX = unchecked((int)0xF797C5C7), PrimeY = 0x6C060C89, PrimeZ = 0x465FD04F;
    private const int Multiplier = unchecked((int)0xB7E0A5F5);
    public const float ValueBounds = 2147483648f;

    public static readonly Vector256<int> Counting = Vector256.Create(0, 1, 2, 3, 4, 5, 6, 7);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector256<float> Load(float[] values, int at) => Vector256.LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(values), (nuint)at);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector256<int> Load(int[] values, int at) => Vector256.LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(values), (nuint)at);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Store(Vector256<float> value, float[] values, int at) => value.StoreUnsafe(ref MemoryMarshal.GetArrayDataReference(values), (nuint)at);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Store(Vector256<int> value, int[] values, int at) => value.StoreUnsafe(ref MemoryMarshal.GetArrayDataReference(values), (nuint)at);

    /// <summary>Hash of a grid corner that a cellular noise takes its point from.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector256<int> CellHash(Vector256<int> seededCorner) => seededCorner * Vector256.Create(Multiplier);

    /// <summary>Hash of a grid corner whose low four bits choose a gradient.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector256<int> GradientHash(Vector256<int> seededCorner)
    {
        var hash = seededCorner * Vector256.Create(Multiplier);
        return hash >> 15 ^ hash;
    }

    /// <summary>The number a value noise has at a grid corner.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector256<float> CornerValue(Vector256<int> seededCorner) =>
        Vector256.ConvertToSingle(seededCorner * (seededCorner * Vector256.Create(Multiplier)));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector256<float> Lerp(Vector256<float> a, Vector256<float> b, Vector256<float> t) => Vector256.FusedMultiplyAdd(t, b - a, a);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector256<float> Hermite(Vector256<float> t) => t * t * Vector256.FusedMultiplyAdd(-t, Vector256.Create(2f), Vector256.Create(3f));
    public static float Hermite(float t) => t * t * MathF.FusedMultiplyAdd(-t, 2, 3);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector256<float> Quintic(Vector256<float> t) => t * t * t *
        Vector256.FusedMultiplyAdd(t, Vector256.FusedMultiplyAdd(t, Vector256.Create(6f), Vector256.Create(-15f)), Vector256.Create(10f));
    public static float Quintic(float t) => t * t * t * MathF.FusedMultiplyAdd(t, MathF.FusedMultiplyAdd(t, 6, -15), 10);

    /// <summary>Dot product of a corner's gradient, one of the twelve edge directions of a cube, with the way from the corner.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector256<float> GradientDot(Vector256<int> hash, Vector256<float> x, Vector256<float> y, Vector256<float> z)
    {
        var kind = hash & Vector256.Create(13);
        var u = Vector256.ConditionalSelect(((hash << 28) >> 31).AsSingle(), y, x);
        var v = Vector256.ConditionalSelect(Vector256.Equals(kind, Vector256.Create(12)).AsSingle(), x, z);
        v = Vector256.ConditionalSelect(Vector256.LessThan(kind, Vector256.Create(2)).AsSingle(), y, v);
        return (u ^ (hash << 31).AsSingle()) + (v ^ ((hash >>> 1) << 31).AsSingle());
    }

    /// <summary>The direction a cellular noise moves a cell's point in, before it is made one long.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static (Vector256<float> X, Vector256<float> Y, Vector256<float> Z) CellDirection(Vector256<int> hash)
    {
        var mask = Vector256.Create(0x3ff);
        var middle = Vector256.Create(0x3ff / 2f);
        return (Vector256.ConvertToSingle(hash & mask) - middle, Vector256.ConvertToSingle(hash >> 11 & mask) - middle,
            Vector256.ConvertToSingle(hash >>> 22) - middle);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Lowest(Vector256<float> v)
    {
        var half = Vector128.MinNative(v.GetLower(), v.GetUpper());
        half = Vector128.MinNative(half, Vector128.Shuffle(half, Vector128.Create(2, 3, 0, 1)));
        return MathF.Min(half[0], half[1]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Highest(Vector256<float> v) => -Lowest(-v);

    /// <summary>Fills the last vector up with the last value, so whole vectors can be read. The array has room for them.</summary>
    public static void Repeat(float[] values, int count)
    {
        if ((count & 7) != 0) Vector256.Create(values[count - 1]).StoreUnsafe(ref values[count]);
    }

    /// <summary>The lowest and highest of some values, given in whole vectors.</summary>
    public static (float Low, float High) Extremes(float[] values, int start, int end)
    {
        Vector256<float> low = Load(values, start), high = low;
        for (int i = start + 8; i < end; i += 8)
        {
            var v = Load(values, i);
            (low, high) = (Vector256.MinNative(low, v), Vector256.MaxNative(high, v));
        }
        return (Lowest(low), Highest(high));
    }

    /// <summary>Eight values of a table by index.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe Vector256<float> Pick(float[] table, Vector256<int> index)
    {
        if (Avx2.IsSupported) fixed (float* start = table) return Avx2.GatherVector256(start, index, 4);
        return Vector256.Create(table[index[0]], table[index[1]], table[index[2]], table[index[3]],
            table[index[4]], table[index[5]], table[index[6]], table[index[7]]);
    }

    /// <summary>Writes eight values to the places that a list names from some position on.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Spread(Vector256<float> values, float[] table, int[] list, int at)
    {
        ref float start = ref MemoryMarshal.GetArrayDataReference(table);
        ref int index = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(list), at);
        Vector128<float> low = values.GetLower(), high = values.GetUpper();
        Unsafe.Add(ref start, index) = low[0];
        Unsafe.Add(ref start, Unsafe.Add(ref index, 1)) = low[1];
        Unsafe.Add(ref start, Unsafe.Add(ref index, 2)) = low[2];
        Unsafe.Add(ref start, Unsafe.Add(ref index, 3)) = low[3];
        Unsafe.Add(ref start, Unsafe.Add(ref index, 4)) = high[0];
        Unsafe.Add(ref start, Unsafe.Add(ref index, 5)) = high[1];
        Unsafe.Add(ref start, Unsafe.Add(ref index, 6)) = high[2];
        Unsafe.Add(ref start, Unsafe.Add(ref index, 7)) = high[3];
    }

    /// <summary>The lower of two surfaces, rounded where they meet.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector256<float> SmoothMin(Vector256<float> a, Vector256<float> b, float smoothness)
    {
        var s = Vector256.Create(smoothness);
        var h = Vector256.MaxNative(s - Vector256.Abs(a - b), Vector256<float>.Zero) * Vector256.Create(1 / smoothness);
        return Vector256.FusedMultiplyAdd(Vector256.Create(-1f / 6), h * h * h * s, Vector256.MinNative(a, b));
    }
}
