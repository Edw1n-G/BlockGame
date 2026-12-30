namespace EdwinCraft.Core.Societies;

/// <summary>
/// Caravans between settlements. One carries what is plenty at home to where it is believed to be missing, and brings back
/// what the other can spare. Both sides value goods by how scarce they are with them, so there are no fixed prices. What
/// leaves one ledger is in a letter until it is in another: nothing is lost and nothing comes from nowhere.
/// </summary>
public sealed class Trade(SocietyRules rules)
{
    /// <summary>What a caravan carries of one good at most.</summary>
    public const float MaxCargo = 40;
    private const float Carriers = 2;
    // A small gift to those nobody has visited yet.
    private const float Gift = 8;
    private const float LongWay = 2500;
    // Blocks per second, slower than one alone walks.
    private const float Speed = 1.6f;

    /// <summary>The value of one more of a good for someone who has so much of what they need.</summary>
    public float Price(int good, float stock, float people) =>
        rules.Goods[good].Worth * 2 / (0.25f + 2 * MathF.Max(0, stock) / rules.Goods[good].NeedOf(people));

    /// <summary>Rounds a caravan takes for a way.</summary>
    public static int RoundsFor(float way) => Math.Max(1, (int)(way / (Speed * SocietyRounds.RoundSeconds)));

    /// <summary>Sends a caravan if one is worth it.</summary>
    public void SendCaravan(Settlement place)
    {
        var ledger = place.Ledger;
        if (ledger.People <= 4 * Carriers) return;
        for (int i = 0; i < place.Neighbours.Count; i++) if (place.Neighbours[i].Supplied && Supply(place, i)) return;
        int to = -1;
        float most = 0.2f + 0.6f * (1 - place.Leader.Trade);
        float[] cargo = [];
        for (int i = 0; i < place.Neighbours.Count; i++)
        {
            float[] load = new float[rules.Goods.Count];
            float gain = LoadFor(place, i, load);
            if (gain > most) (most, to, cargo) = (gain, i, load);
        }
        if (to >= 0) Send(place, to, cargo);
    }

    // Food for an outpost, before it runs out as far as one can tell from here. What it digs up comes back.
    private bool Supply(Settlement place, int neighbour)
    {
        var last = place.Beliefs[neighbour].Last;
        int travel = RoundsFor(place.Neighbours[neighbour].Way);
        if (IsUnderWay(place, neighbour)) return false;
        float arrives = last == null ? travel : place.Round + travel - last.Round, people = last?.People ?? OutpostPeople;
        float left = (last?.Stock[rules.Food] ?? 0) - people * arrives / SocietyRounds.RoundsPerDay;
        if (left > SupplyDays * people) return false;
        float[] cargo = new float[rules.Goods.Count];
        cargo[rules.Food] = MathF.Min(MathF.Min(MaxCargo, 2 * SupplyDays * people), place.Ledger.Stock[rules.Food] * 0.3f);
        if (cargo[rules.Food] < 1) return false;
        Send(place, neighbour, cargo);
        return true;
    }

    // Nobody sends a second caravan before the first can be back.
    private static bool IsUnderWay(Settlement place, int neighbour) =>
        place.Beliefs[neighbour].Sent is > 0 and var sent && place.Round - sent <= 2 * RoundsFor(place.Neighbours[neighbour].Way);

    private const float SupplyDays = 5, OutpostPeople = 8;

    private static void Send(Settlement place, int to, float[] cargo)
    {
        var ledger = place.Ledger;
        for (int good = 0; good < cargo.Length; good++) ledger.Stock[good] -= cargo[good];
        ledger.People -= Carriers;
        place.Beliefs[to] = place.Beliefs[to] with { Sent = place.Round };
        int travel = RoundsFor(place.Neighbours[to].Way);
        place.Outbox.Add(new Letter(LetterKind.Caravan, place.Index, place.Neighbours[to].To, place.Round + travel, travel, cargo, Carriers, Report.Of(ledger, place.Round)));
    }

    // Fills the load and tells how good a trade is expected to be.
    private float LoadFor(Settlement place, int neighbour, float[] load)
    {
        var ledger = place.Ledger;
        var (last, trust, _) = place.Beliefs[neighbour];
        float way = place.Neighbours[neighbour].Way, gain = 0;
        if (trust < -0.5f || IsUnderWay(place, neighbour)) return 0;
        for (int good = 0; good < load.Length; good++)
        {
            float spare = ledger.Stock[good] - 0.7f * rules.Goods[good].NeedOf(ledger.People);
            if (spare < 4) continue;
            if (last == null)
            {
                load[good] = MathF.Min(Gift, spare * 0.5f);
                gain = 0.9f;
                continue;
            }
            float ratio = MathF.Log(Price(good, last.Stock[good], last.People) / Price(good, ledger.Stock[good], ledger.People));
            if (ratio < 0.3f) continue;
            load[good] = MathF.Min(MaxCargo, spare * 0.5f);
            gain += ratio * load[good] / MaxCargo;
        }
        if (last == null) return gain * MathF.Exp(-way / 1500);
        // Someone who was there yesterday brings little new.
        float age = (place.Round - last.Round) / (float)SocietyRounds.RoundsPerDay;
        return gain * MathF.Min(1, 0.3f + age / 5) * (1 + 0.3f * trust) / (1 + way / LongWay);
    }

    /// <summary>A letter arrived.</summary>
    public void Receive(Settlement place, Letter letter)
    {
        int from = place.NeighbourAt(letter.From);
        if (from >= 0)
        {
            var (last, trust, sent) = place.Beliefs[from];
            if (last == null) place.Tell(DeedKind.FirstTrade, from);
            // Two caravans may meet: the older news does not replace the newer.
            place.Beliefs[from] = new(last?.Round > letter.News.Round ? last : letter.News, MathF.Min(1, trust + 0.05f), sent);
        }
        if (letter.Kind == LetterKind.Caravan) Barter(place, letter);
        else
        {
            // What is brought home is kept, also when the store is full.
            for (int good = 0; good < letter.Cargo.Length; good++) place.Ledger.Stock[good] += letter.Cargo[good];
            place.Ledger.People += letter.People;
        }
    }

    private void Barter(Settlement place, Letter letter)
    {
        var ledger = place.Ledger;
        float[] back = new float[letter.Cargo.Length];
        float credit = 0;
        for (int good = 0; good < back.Length; good++)
        {
            float taken = Math.Clamp(ledger.RoomOf(good) - ledger.Stock[good], 0, letter.Cargo[good]);
            if (taken > 0) credit += taken * Price(good, ledger.Stock[good], ledger.People);
            ledger.Stock[good] += taken;
            back[good] = letter.Cargo[good] - taken;
        }
        for (int turn = 0; turn < rules.Goods.Count && credit > 0; turn++)
        {
            int best = -1;
            float gain = 1.1f;
            for (int good = 0; good < back.Length; good++)
            {
                if (letter.Cargo[good] > 0 || back[good] > 0 || ledger.Stock[good] < 0.6f * rules.Goods[good].NeedOf(ledger.People)) continue;
                float ratio = Price(good, letter.News.Stock[good], letter.News.People) / Price(good, ledger.Stock[good], ledger.People);
                if (ratio > gain) (gain, best) = (ratio, good);
            }
            if (best < 0) break;
            float price = Price(best, ledger.Stock[best], ledger.People), given = MathF.Min(credit / price, MathF.Min(MaxCargo, ledger.Stock[best] * 0.5f));
            back[best] = given;
            ledger.Stock[best] -= given;
            credit -= given * price;
        }
        place.Outbox.Add(new Letter(LetterKind.Return, place.Index, letter.From, place.Round + letter.Travel, letter.Travel, back, letter.People, Report.Of(ledger, place.Round)));
    }
}
