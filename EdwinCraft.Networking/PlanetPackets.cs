using System.Security.Cryptography;

namespace EdwinCraft.Networking;

/// <summary>Which planet a server's world has: the size and the SHA-256 of its <c>planet.bin</c>.</summary>
/// <param name="Hash">In lower-case hexadecimal digits.</param>
public sealed record PlanetOffer(int Length, string Hash)
{
    public static PlanetOffer Of(byte[] file) => new(file.Length, Convert.ToHexStringLower(SHA256.HashData(file)));

    /// <summary>Whether these are the contents of the server's file.</summary>
    public bool Fits(byte[] file) => file.Length == Length && Of(file) == this;

    public int Parts => (Length + Protocol.PlanetPartBytes - 1) / Protocol.PlanetPartBytes;
}

/// <summary>
/// Client → server, between the welcome and the ready: send these parts of the planet. Every part only once; a client that
/// has the planet from before asks for none.
/// </summary>
public sealed record PlanetRequestPacket(uint ConnectionGeneration, int First, int Count) : Packet
{
    public override PacketId Id => PacketId.PlanetRequest;
}

/// <summary>Server → client: <see cref="Protocol.PlanetPartBytes"/> bytes of the planet's file, fewer in the last part.</summary>
public sealed record PlanetPartPacket(uint ConnectionGeneration, int Part, byte[] Data) : Packet
{
    public override PacketId Id => PacketId.PlanetPart;
}
