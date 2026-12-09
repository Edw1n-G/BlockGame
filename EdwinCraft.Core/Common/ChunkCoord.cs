

namespace EdwinCraft.Core.Common;

/// <summary>A packed, seven-byte chunk-grid coordinate: three signed 16-bit axes and one LOD byte.</summary>
public struct ChunkCoord : IEquatable<ChunkCoord>
{
    public readonly short X;
    public readonly short Y;
    public readonly short Z;
    public readonly byte LodLevel;

    public ChunkCoord(int x, int y, int z, byte Lod)
    {
        // Canonical on wrap-around worlds, so every copy of a chunk shares one key (see WorldWrap).
        X = (short)WorldWrap.Chunk(x, Lod);
        Y = (short)y;
        Z = (short)WorldWrap.Chunk(z, Lod);
        LodLevel = Lod;
    }

    public bool Equals(ChunkCoord other) => X == other.X && Y == other.Y && Z == other.Z && LodLevel == other.LodLevel;
    
    public override bool Equals(object? obj) => obj is ChunkCoord other && Equals(other);
    
    public override int GetHashCode() => HashCode.Combine(X, Y, Z, LodLevel);
    
    public static bool operator ==(ChunkCoord left, ChunkCoord right) => left.Equals(right);
    
    public static bool operator !=(ChunkCoord left, ChunkCoord right) => !left.Equals(right);
    
    public override string ToString() => $"({X}, {Y}, {Z})";
}