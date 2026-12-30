namespace EdwinCraft.Core.Societies;

/// <summary>Something a settlement asks players for. What it pays is put aside, so it can always keep its word.</summary>
/// <param name="Amount">What it wants of the good, and how much of that has been brought.</param>
/// <param name="Pay">Pieces of the item <see cref="Good.PaysWith"/> of the other good, and how many of them were handed out.</param>
/// <param name="Until">The last round in which it counts.</param>
public sealed record Order(int Good, float Amount, float Delivered, int PayGood, int Pay, int Paid, int Until);

/// <summary>What a settlement thinks of the player, worst first.</summary>
public enum Standing { Unwelcome, Stranger, Known, Friend, Hero }

/// <param name="Taken">Pieces the settlement took.</param>
/// <param name="Item">What it paid with, 0 for nothing.</param>
public readonly record struct Handover(int Taken, ushort Item = 0, int Count = 0);

/// <summary>
/// What passes between a settlement and a player: gifts, orders and how one thinks of the other. Works on the ledger at
/// once, under the lock of the settlement, so may be used from any thread while the settlement lives on.
/// </summary>
public sealed class Dealings(SocietyRules rules, Trade trade)
{
    /// <summary>Orders a settlement has at once, and days until it gives up on one.</summary>
    public const int MaxOrders = 2, OrderDays = 5;
    // Less than this part of what they need is worth asking strangers for; more than this part can be spared.
    private const float Scarce = 0.9f, Spare = 1f;
    private const float MostAsked = 24;
    // More is paid than the goods are worth to them, as someone has to bring them; friends get more still.
    private const float Premium = 1.25f, FriendPremium = 0.4f;
    // A gift worth what everyone eats in a day makes a stranger known; an order is work done for them and counts more.
    private const float GiftEsteem = 0.25f, OrderEsteem = 0.35f;
    private const float HitEsteem = 0.06f, RobberyEsteem = 0.3f, CompanyEsteem = 0.08f;
    // For something they have none of, caravans offer many times its worth. A single player would get rich with that at once.
    private const float MostValued = 2.5f;

    public static Standing StandingOf(float esteem) => esteem switch
    {
        < -0.2f => Standing.Unwelcome,
        < 0.1f => Standing.Stranger,
        < 0.4f => Standing.Known,
        < 0.75f => Standing.Friend,
        _ => Standing.Hero
    };

    /// <summary>Gives up old orders and asks for what is missing most. Once a day, by the leader.</summary>
    internal void PlaceOrders(Settlement place)
    {
        var ledger = place.Ledger;
        for (int i = place.Orders.Count - 1; i >= 0; i--)
        {
            if (place.Orders[i].Until > place.Round) continue;
            ledger.Stock[place.Orders[i].PayGood] += LeftToPay(place.Orders[i]);
            place.Orders.RemoveAt(i);
        }
        while (place.Orders.Count < MaxOrders && NextOrder(place) is { } order)
        {
            ledger.Stock[order.PayGood] -= LeftToPay(order);
            place.Orders.Add(order);
        }
    }

    /// <summary>What an order still keeps out of the store, in its good.</summary>
    public float LeftToPay(Order order) => (order.Pay - order.Paid) * PieceOf(order.PayGood);

    private float PieceOf(int good) => rules.Goods[good].Items[rules.Goods[good].PaysWith];

    private Order? NextOrder(Settlement place)
    {
        var ledger = place.Ledger;
        float Has(int good) => ledger.Stock[good] / rules.Goods[good].NeedOf(ledger.People);
        int wanted = -1, pay = -1;
        for (int good = 0; good < rules.Goods.Count; good++)
        {
            if (rules.Goods[good].Items.Count == 0 || place.Orders.Exists(order => order.Good == good || order.PayGood == good)) continue;
            if (Has(good) < Scarce && (wanted < 0 || Has(good) < Has(wanted))) wanted = good;
            if (Has(good) > Spare && rules.Goods[good].PaysWith != 0 && (pay < 0 || Has(good) > Has(pay))) pay = good;
        }
        if (wanted < 0 || pay < 0) return null;
        float need = rules.Goods[wanted].NeedOf(ledger.People);
        float amount = MathF.Floor(Math.Clamp(need * 0.3f, 4, MostAsked));
        // What each is worth to them now decides the price, as with caravans.
        float rate = MathF.Min(Price(place, wanted) / Price(place, pay), MostValued * rules.Goods[wanted].Worth / rules.Goods[pay].Worth) * (Premium + FriendPremium * MathF.Max(0, place.Esteem));
        float spare = (ledger.Stock[pay] - 0.7f * rules.Goods[pay].NeedOf(ledger.People)) * 0.5f;
        if (amount * rate > spare) amount = MathF.Floor(spare / rate);
        int pieces = (int)(amount * rate / PieceOf(pay));
        return amount < 2 || pieces < 1 ? null : new Order(wanted, amount, 0, pay, pieces, 0, place.Round + OrderDays * SocietyRounds.RoundsPerDay);
    }

    private float Price(Settlement place, int good) => trade.Price(good, place.Ledger.Stock[good], place.Ledger.People);

    /// <summary>A gift for the stores. They take no more than there is room for.</summary>
    public Handover Give(Settlement place, ushort item, int count)
    {
        if (rules.GoodOf(item) is not { } worth) return default;
        lock (place.Gate)
        {
            float room = place.Ledger.RoomOf(worth.Good) - place.Ledger.Stock[worth.Good];
            int taken = Math.Clamp((int)(room / worth.Amount), 0, count);
            if (taken == 0) return default;
            Thank(place, worth.Good, taken * worth.Amount, GiftEsteem);
            place.Ledger.Stock[worth.Good] += taken * worth.Amount;
            return new(taken);
        }
    }

    /// <summary>Brings what an order asks for, all of it or a part; every part is paid at once.</summary>
    public Handover Deliver(Settlement place, int good, ushort item, int count)
    {
        if (rules.GoodOf(item) is not { } worth || worth.Good != good) return default;
        lock (place.Gate)
        {
            int at = place.Orders.FindIndex(order => order.Good == good);
            if (at < 0) return default;
            var order = place.Orders[at];
            int taken = Math.Clamp((int)MathF.Ceiling((order.Amount - order.Delivered) / worth.Amount - 1e-3f), 0, count);
            if (taken == 0) return default;
            float delivered = MathF.Min(order.Amount, order.Delivered + taken * worth.Amount);
            bool done = order.Amount - delivered < 1e-3f;
            int paid = done ? order.Pay : (int)(order.Pay * delivered / order.Amount);
            Thank(place, good, taken * worth.Amount, OrderEsteem);
            // An order is only made for what is scarce, so there is room.
            place.Ledger.Stock[good] += taken * worth.Amount;
            if (done)
            {
                place.Orders.RemoveAt(at);
                place.Tell(DeedKind.Helped, good);
            }
            else place.Orders[at] = order with { Delivered = delivered, Paid = paid };
            return new(taken, rules.Goods[order.PayGood].PaysWith, paid - order.Paid);
        }
    }

    // The more it is needed the more it counts, and the last steps to a hero are the longest.
    private void Thank(Settlement place, int good, float amount, float most)
    {
        float value = amount * MathF.Min(Price(place, good), MostValued * rules.Goods[good].Worth) / MathF.Max(5, place.Ledger.People);
        place.Esteem += (1 - place.Esteem) * (1 - MathF.Exp(-most * value));
    }

    /// <summary>The player hit someone who lives there.</summary>
    public void Hurt(Settlement place)
    {
        lock (place.Gate) place.Esteem = MathF.Max(-1, place.Esteem - HitEsteem);
    }

    /// <summary>
    /// The player takes a part of what a caravan carries. Returns how much of each good; null when it is no longer on this
    /// way, as it has just arrived. Its home hears of it at once: a caravan that is late is asked about.
    /// </summary>
    /// <param name="to">The settlement the letter goes to.</param>
    /// <param name="home">The one the caravan belongs to.</param>
    public float[]? Rob(Letter letter, Settlement to, Settlement home, float part)
    {
        float[] taken = [.. letter.Cargo.Select(amount => amount * part)];
        lock (to.Gate)
        {
            int at = to.Inbox.FindIndex(other => ReferenceEquals(other, letter));
            if (at < 0) return null;
            to.Inbox[at] = letter with { Cargo = [.. letter.Cargo.Zip(taken, (had, gone) => had - gone)] };
        }
        lock (home.Gate)
        {
            home.Esteem = MathF.Max(-1, home.Esteem - RobberyEsteem);
            if (home.NeighbourAt(letter.Goal) is >= 0 and var goal) home.Tell(DeedKind.Robbed, goal);
        }
        return taken;
    }

    /// <summary>The player went a good part of the way with a caravan of this settlement.</summary>
    public void Accompanied(Settlement home)
    {
        lock (home.Gate) home.Esteem += (1 - home.Esteem) * CompanyEsteem;
    }
}
