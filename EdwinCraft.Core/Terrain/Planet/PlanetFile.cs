using System.IO.Compression;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// <c>planet.bin</c> in a world's save folder: its <see cref="PlanetAtlas"/>, rounded and compressed to about 3 MB. A server
/// can send it as it is; calculated anew on another machine, a river might run elsewhere.
/// </summary>
public static class PlanetFile
{
    public const string FileName = "planet.bin";
    /// <summary>Raise it when the format or anything that shapes a planet changes; older files are then made anew.</summary>
    public const int Version = 6;
    private const uint Mark = 0x4C504345; // "ECPL"
    private const int MostPlaces = 10_000, MostRoads = 10_000;

    // Steps per unit, and what is added before.
    private const float HeightSteps = 32, TemperatureSteps = 4, TemperatureShift = 32, RainSteps = 50, MagicSteps = 255, DischargeSteps = 16;

    internal static void Write(Stream stream, PlanetGrid grid, int seed, PlanetFields fields, IReadOnlyList<PlanetPlace> places, IReadOnlyList<PlanetRoad> roads, int? start, IReadOnlyList<RimLine?> rims)
    {
        using (var head = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            head.Write(Mark);
            head.Write(Version);
            head.Write(seed);
            head.Write(grid.Size);
            head.Write(grid.Period);
        }
        using var packed = new ZLibStream(stream, CompressionLevel.Fastest, leaveOpen: true);
        using var writer = new BinaryWriter(packed);
        WriteShorts(p => fields.Height[p] * HeightSteps);
        WriteShorts(p => (fields.Level[p] - fields.Height[p]) * HeightSteps);
        WriteBytes(p => (fields.Temperature[p] + TemperatureShift) * TemperatureSteps);
        WriteBytes(p => fields.Rain[p] * RainSteps);
        WriteBytes(p => fields.Moisture[p] * RainSteps);
        WriteBytes(p => fields.Magic[p] * MagicSteps);
        WriteBytes(p => MathF.Log2(1 + fields.Discharge[p]) * DischargeSteps);
        writer.Write(fields.Down);
        writer.Write(places.Count);
        foreach (var place in places)
        {
            writer.Write((byte)place.Kind);
            writer.Write(place.Point);
        }
        writer.Write(roads.Count);
        foreach (var road in roads)
        {
            writer.Write(road.Trail);
            writer.Write(road.Points.Length);
            foreach (int point in road.Points) writer.Write(point);
        }
        writer.Write(start ?? -1);
        foreach (var rim in rims)
        {
            writer.Write(rim != null);
            foreach (float blocks in rim?.Radii ?? []) writer.Write((ushort)blocks);
        }

        // The difference to the point before is mostly small, which packs well. High and low bytes apart do so even better.
        void WriteShorts(Func<int, float> value)
        {
            byte[] low = new byte[grid.Count], high = new byte[grid.Count];
            int before = 0;
            for (int p = 0; p < grid.Count; p++)
            {
                int now = (int)MathF.Round(Math.Clamp(value(p), short.MinValue, short.MaxValue)), step = now - before;
                (low[p], high[p], before) = ((byte)step, (byte)(step >> 8), now);
            }
            writer.Write(low);
            writer.Write(high);
        }

        void WriteBytes(Func<int, float> value)
        {
            var bytes = new byte[grid.Count];
            int before = 0;
            for (int p = 0; p < grid.Count; p++)
            {
                int now = (int)MathF.Round(Math.Clamp(value(p), 0, 255));
                (bytes[p], before) = ((byte)(now - before), now);
            }
            writer.Write(bytes);
        }
    }

    /// <summary>Whether a file is a planet of this version, seed and size, by its first bytes. Throws <see cref="IOException"/> when there are none.</summary>
    internal static bool Fits(Stream stream, int seed, int size, int period)
    {
        using var head = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        return head.ReadUInt32() == Mark && head.ReadInt32() == Version && head.ReadInt32() == seed && head.ReadInt32() == size && head.ReadInt32() == period;
    }

    /// <summary>Reads a planet. Null when it is from another version, or not one for this seed and size; throws <see cref="InvalidDataException"/> or <see cref="IOException"/> when it is broken.</summary>
    public static PlanetAtlas? Read(Stream stream, int seed, int size, int period)
    {
        if (!Fits(stream, seed, size, period)) return null;
        var grid = new PlanetGrid(size, period);
        using var packed = new ZLibStream(stream, CompressionMode.Decompress, leaveOpen: true);
        using var reader = new BinaryReader(packed);
        var height = ReadShorts();
        var depth = ReadShorts();
        for (int p = 0; p < depth.Length; p++) depth[p] = (height[p] + depth[p]) / HeightSteps;
        for (int p = 0; p < height.Length; p++) height[p] /= HeightSteps;
        var temperature = ReadBytes(v => v / TemperatureSteps - TemperatureShift);
        var rain = ReadBytes(v => v / RainSteps);
        var moisture = ReadBytes(v => v / RainSteps);
        var magic = ReadBytes(v => v / MagicSteps);
        var discharge = ReadBytes(v => MathF.Pow(2, v / DischargeSteps) - 1);
        byte[] down = Bytes(grid.Count);
        if (down.Any(d => d > PlanetFields.NoWay)) throw new InvalidDataException("a direction is wrong");

        var places = new PlanetPlace[Count(MostPlaces)];
        for (int i = 0; i < places.Length; i++)
        {
            var kind = (PlaceKind)reader.ReadByte();
            if (!Enum.IsDefined(kind)) throw new InvalidDataException("an unknown kind of place");
            places[i] = new PlanetPlace(kind, Point(reader.ReadInt32()));
        }
        var roads = new PlanetRoad[Count(MostRoads)];
        int laid = 0;
        for (int i = 0; i < roads.Length; i++)
        {
            bool trail = reader.ReadBoolean();
            var points = new int[Count(grid.Count - laid)]; // It may come from a server: never more than fits.
            laid += points.Length;
            for (int j = 0; j < points.Length; j++) points[j] = Point(reader.ReadInt32());
            roads[i] = new PlanetRoad(trail, points);
        }
        int start = reader.ReadInt32();
        float[]?[] rims = [Rim(RimShape.Start), Rim(RimShape.Far)];
        return new PlanetAtlas(grid, seed, new PlanetFields(height, depth, temperature, rain, moisture, magic, discharge, down), places, roads, start < 0 ? null : Point(start), rims);

        float[]? Rim(RimShape shape)
        {
            if (!reader.ReadBoolean()) return null;
            var radii = new float[shape.Directions];
            for (int i = 0; i < radii.Length; i++) radii[i] = reader.ReadUInt16() is var blocks && shape.Allows(blocks) ? blocks : throw new InvalidDataException("a rim too near or too far");
            return radii;
        }

        int Count(int most) => reader.ReadInt32() is var count && count >= 0 && count <= most ? count : throw new InvalidDataException("too many entries");
        int Point(int point) => point >= 0 && point < grid.Count ? point : throw new InvalidDataException("a point outside the planet");

        byte[] Bytes(int count) => reader.ReadBytes(count) is { } bytes && bytes.Length == count ? bytes : throw new InvalidDataException("the file ends too early");

        float[] ReadShorts()
        {
            byte[] low = Bytes(grid.Count), high = Bytes(grid.Count);
            var values = new float[grid.Count];
            short value = 0;
            for (int p = 0; p < values.Length; p++) values[p] = value = unchecked((short)(value + (low[p] | high[p] << 8)));
            return values;
        }

        float[] ReadBytes(Func<float, float> value)
        {
            byte[] steps = Bytes(grid.Count);
            var values = new float[grid.Count];
            byte sum = 0;
            for (int p = 0; p < values.Length; p++) values[p] = value(sum = unchecked((byte)(sum + steps[p])));
            return values;
        }
    }
}
