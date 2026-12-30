namespace EdwinCraft.Networking;

/// <summary>
/// Puts a server's planet together from its parts, which may arrive in any order. Several are under way at a time
/// (<see cref="Window"/>): more as long as they come quickly, so that a long way or lost packets do not hold the file up,
/// and fewer when they begin to queue, so that a slow connection is not flooded.
/// </summary>
internal sealed class PlanetDownload(PlanetOffer offer)
{
    public const int FirstWindow = 32, LeastWindow = 8, MostWindow = 768;
    /// <summary>Parts queue somewhere when even the quickest of a round takes this many times as long as the quickest of all, and <see cref="Patience"/> seconds more.</summary>
    private const double Late = 1.5, Patience = 0.05;

    private readonly byte[] _file = new byte[offer.Length];
    // When each part was asked for; not a number once it is there.
    private readonly double[] _askedAt = new double[offer.Parts];
    private int _asked, _taken;
    private double _quickest = double.MaxValue;
    // The round: parts asked for since the window last changed.
    private double _changedAt = double.MinValue, _quickestOfRound = double.MaxValue;
    private int _ofRound;
    private bool _queued;

    public bool Complete => _taken == offer.Parts;
    /// <summary>How much is there, 0..1.</summary>
    public float Done => (float)_taken / offer.Parts;
    /// <summary>Most parts that are asked for and not there yet.</summary>
    public int Window { get; private set; } = FirstWindow;

    /// <summary>The parts to ask for now: the first one and how many; none when enough are under way.</summary>
    /// <param name="now">Seconds, from any start.</param>
    public (int First, int Count) Ask(double now)
    {
        int first = _asked, count = Math.Clamp(_taken + Window - _asked, 0, offer.Parts - _asked);
        Array.Fill(_askedAt, now, first, count);
        _asked += count;
        return (first, count);
    }

    /// <summary>False when nobody asked for this part, when it was there already or when it has the wrong size.</summary>
    public bool Take(int part, byte[] data, double now)
    {
        if (part < 0 || part >= _asked || double.IsNaN(_askedAt[part])) return false;
        int at = part * Protocol.PlanetPartBytes;
        if (data.Length != Math.Min(Protocol.PlanetPartBytes, _file.Length - at)) return false;
        data.CopyTo(_file, at);
        double asked = _askedAt[part], took = now - asked;
        _askedAt[part] = double.NaN;
        _taken++;
        _quickest = Math.Min(_quickest, took);
        if (asked >= _changedAt) Judge(took, now);
        return true;
    }

    // By the quickest part: a single slow one only had to be sent again, but when parts queue, all are slow.
    private void Judge(double took, double now)
    {
        _quickestOfRound = Math.Min(_quickestOfRound, took);
        if (++_ofRound < Window) return;
        bool late = _quickestOfRound > _quickest * Late + Patience;
        _queued |= late;
        // Doubles until parts queue for the first time, then it feels its way.
        Window = Math.Clamp(late ? Window * 2 / 3 : _queued ? Window + Window / 8 : Window * 2, LeastWindow, MostWindow);
        (_changedAt, _quickestOfRound, _ofRound) = (now, double.MaxValue, 0);
    }

    /// <summary>The whole file; null when something in it is wrong.</summary>
    public byte[]? File => Complete && offer.Fits(_file) ? _file : null;
}
