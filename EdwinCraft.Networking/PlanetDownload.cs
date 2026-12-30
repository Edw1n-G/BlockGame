namespace EdwinCraft.Networking;

/// <summary>
/// Puts a server's planet together from its parts. A few requests are under way at a time (<see cref="Window"/>), so that
/// the way there and back does not hold it up and a slow connection still gets a part now and then.
/// </summary>
internal sealed class PlanetDownload(PlanetOffer offer)
{
    /// <summary>Parts asked for and not there yet.</summary>
    public const int Window = 4;

    private readonly byte[] _file = new byte[offer.Length];
    private int _asked, _taken;

    public bool Complete => _taken == offer.Parts;
    /// <summary>How much is there, 0..1.</summary>
    public float Done => (float)_taken / offer.Parts;

    /// <summary>The parts to ask for now.</summary>
    public IEnumerable<int> Ask()
    {
        while (_asked < offer.Parts && _asked - _taken < Window) yield return _asked++;
    }

    /// <summary>False when it is not the part that comes next.</summary>
    public bool Take(int part, byte[] data)
    {
        int at = _taken * Protocol.PlanetPartBytes;
        if (part != _taken || part >= _asked || data.Length != Math.Min(Protocol.PlanetPartBytes, _file.Length - at)) return false;
        data.CopyTo(_file, at);
        _taken++;
        return true;
    }

    /// <summary>The whole file; null when something in it is wrong.</summary>
    public byte[]? File => Complete && offer.Fits(_file) ? _file : null;
}
