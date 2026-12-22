namespace EdwinCraft.Networking;

/// <summary>
/// Client → server: the sender punched the player <paramref name="TargetId"/>. The attacker is the connection; the
/// server checks reach and the punch rate before anything happens.
/// </summary>
public sealed record HitPacket(uint ConnectionGeneration, int TargetId) : Packet
{
    public override PacketId Id => PacketId.Hit;
}

/// <summary>
/// Server → every client: <paramref name="AttackerId"/> hit <paramref name="TargetId"/> for <paramref name="Damage"/>
/// health points. Everyone shows the punch and the red flash; the target takes the damage (the server already
/// knocked it back in its simulation, which reaches the target as a correction).
/// </summary>
public sealed record PlayerHitPacket(uint ConnectionGeneration, int AttackerId, int TargetId, float Damage) : Packet
{
    public override PacketId Id => PacketId.PlayerHit;
}

/// <summary>
/// Client → server: the player died and wants to come back, at the <paramref name="Bed"/> they last slept in if it still
/// stands (the server checks), else at the spawn. The new place arrives with the next snapshot.
/// </summary>
public sealed record RespawnPacket(uint ConnectionGeneration, (int X, int Y, int Z)? Bed) : Packet
{
    public override PacketId Id => PacketId.Respawn;
}
