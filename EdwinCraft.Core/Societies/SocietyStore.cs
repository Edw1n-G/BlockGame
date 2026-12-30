using EdwinCraft.Core.Terrain.Persistence;

namespace EdwinCraft.Core.Societies;

/// <summary>
/// The settlements of a world on disk. Only what changes is saved; land, names and neighbours follow from the planet again.
/// Goods, jobs and the like are saved by name, so a mod may add some later or take some away.
/// </summary>
public static class SocietyStore
{
    /// <summary>Name in a world folder.</summary>
    public const string FileName = "societies.bin";
    private const int Magic = 0x434F5345, Version = 2;

    public static void Save(string path, SocietyRounds rounds) => rounds.Read(round => SafeFile.Write(path, stream =>
    {
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        new Writing(writer, rounds.Rules).Write(rounds.Settlements, round);
    }));

    /// <summary>
    /// Puts what was saved into settlements that were just founded and returns their round; 0, and nothing changed, when
    /// there is no file. Throws <see cref="InvalidDataException"/> for a broken one or one of another planet.
    /// </summary>
    public static int Load(string path, SocietyRules rules, Func<IReadOnlyList<Settlement>> found, out IReadOnlyList<Settlement> settlements)
    {
        // A broken file leaves half read settlements behind, so its older version starts from new ones.
        var read = SafeFile.Read(path, stream =>
        {
            var places = found();
            using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            return new Loaded(new Reading(reader, rules).Read(places), places);
        });
        settlements = read?.Settlements ?? found();
        return read?.Round ?? 0;
    }

    private sealed record Loaded(int Round, IReadOnlyList<Settlement> Settlements);

    private sealed class Writing(BinaryWriter to, SocietyRules rules)
    {
        public void Write(IReadOnlyList<Settlement> settlements, int round)
        {
            to.Write(Magic);
            to.Write(Version);
            Names(rules.Goods.Select(good => good.Id));
            Names(rules.Jobs.Select(job => job.Id));
            Names(rules.ToolKinds);
            Names(rules.Tools.Select(tool => tool.Id));
            Names(rules.Crops.Select(crop => crop.Id));
            Names(rules.Buildings.Select(building => building.Id));
            to.Write(round);
            to.Write(settlements.Count);
            foreach (var place in settlements) Write(place);
        }

        private void Names(IEnumerable<string> names)
        {
            string[] all = [.. names];
            to.Write(all.Length);
            foreach (string name in all) to.Write(name);
        }

        private void Write(Settlement place)
        {
            to.Write(place.X);
            to.Write(place.Z);
            to.Write(place.Round);
            to.Write(place.ToldPeople);
            to.Write(place.Hungry);
            var ledger = place.Ledger;
            to.Write(ledger.People);
            to.Write(ledger.Morale);
            to.Write(ledger.Forest);
            to.Write(ledger.Wild);
            Numbers(ledger.Stock);
            Numbers(ledger.Shares);
            foreach (int count in ledger.Built) to.Write(count);
            Numbers(ledger.Tools);
            Numbers(ledger.Seeds);
            to.Write(ledger.Project);
            to.Write(ledger.WorkLeft);
            to.Write(ledger.Sown.Length);
            foreach (var sowing in ledger.Sown)
            {
                to.Write(sowing.Crop);
                to.Write(sowing.Field);
                to.Write(sowing.Plots);
                to.Write(sowing.Grown);
            }
            to.Write(place.Beliefs.Length);
            foreach (var belief in place.Beliefs)
            {
                to.Write(belief.Trust);
                to.Write(belief.Sent);
                to.Write(belief.Last != null);
                if (belief.Last != null) Write(belief.Last);
            }
            Write(place.Inbox);
            Write(place.Outbox);
            to.Write(place.Deeds.Count);
            foreach (var deed in place.Deeds)
            {
                to.Write(deed.Round);
                to.Write((byte)deed.Kind);
                to.Write(deed.What);
            }
            to.Write(place.Esteem);
            to.Write(place.Orders.Count);
            foreach (var order in place.Orders)
            {
                to.Write(order.Good);
                to.Write(order.Amount);
                to.Write(order.Delivered);
                to.Write(order.PayGood);
                to.Write(order.Pay);
                to.Write(order.Paid);
                to.Write(order.Until);
            }
        }

        private void Write(List<Letter> letters)
        {
            to.Write(letters.Count);
            foreach (var letter in letters)
            {
                to.Write((byte)letter.Kind);
                to.Write(letter.From);
                to.Write(letter.To);
                to.Write(letter.Arrives);
                to.Write(letter.Travel);
                Numbers(letter.Cargo);
                to.Write(letter.People);
                Write(letter.News);
            }
        }

        private void Write(Report report)
        {
            to.Write(report.Round);
            to.Write(report.People);
            Numbers(report.Stock);
        }

        private void Numbers(float[] numbers)
        {
            foreach (float number in numbers) to.Write(number);
        }
    }

    private sealed class Reading(BinaryReader from, SocietyRules rules)
    {
        private int _version;
        // By the number in the file: the number now, -1 for what is gone.
        private int[] _goods = [], _jobs = [], _kinds = [], _tools = [], _crops = [], _buildings = [];

        public int Read(IReadOnlyList<Settlement> settlements)
        {
            if (from.ReadInt32() != Magic || (_version = from.ReadInt32()) is < 1 or > Version) throw new InvalidDataException("not a file of settlements");
            _goods = Names([.. rules.Goods.Select(good => good.Id)]);
            _jobs = Names([.. rules.Jobs.Select(job => job.Id)]);
            _kinds = Names(rules.ToolKinds);
            _tools = Names([.. rules.Tools.Select(tool => tool.Id)]);
            _crops = Names([.. rules.Crops.Select(crop => crop.Id)]);
            _buildings = Names([.. rules.Buildings.Select(building => building.Id)]);
            int round = from.ReadInt32();
            if (from.ReadInt32() != settlements.Count) throw new InvalidDataException("the settlements of another planet");
            foreach (var place in settlements) Read(place, settlements.Count);
            return round;
        }

        private int[] Names(IReadOnlyList<string> now)
        {
            int count = Count(1 << 16);
            int[] numbers = new int[count];
            for (int i = 0; i < count; i++)
            {
                string name = from.ReadString();
                numbers[i] = SocietyRules.IndexOf(now, id => id == name);
            }
            return numbers;
        }

        private int Count(int most) => from.ReadInt32() is var count && count >= 0 && count <= most ? count : throw new InvalidDataException("an impossible count");

        private float Number() => from.ReadSingle() is var number && float.IsFinite(number) ? number : throw new InvalidDataException("an impossible number");

        private void Read(Settlement place, int settlements)
        {
            if (from.ReadInt32() != place.X || from.ReadInt32() != place.Z) throw new InvalidDataException("the settlements of another planet");
            place.Round = from.ReadInt32();
            place.ToldPeople = Number();
            place.Hungry = from.ReadBoolean();
            var ledger = place.Ledger;
            (ledger.People, ledger.Morale, ledger.Forest, ledger.Wild) = (Number(), Number(), Number(), Number());
            Numbers(_goods, ledger.Stock);
            Numbers(_jobs, ledger.Shares);
            Array.Clear(ledger.Built);
            foreach (int building in _buildings)
            {
                int count = from.ReadInt32();
                if (building >= 0) ledger.Built[building] = count;
            }
            Array.Clear(ledger.Tools);
            foreach (int kind in _kinds)
            foreach (int quality in _tools)
            {
                float count = Number();
                if (kind >= 0 && quality >= 0) ledger.ToolsOf(kind, quality) = count;
            }
            Numbers(_crops, ledger.Seeds);
            int project = from.ReadInt32();
            ledger.Project = project < 0 ? -1 : _buildings[project];
            ledger.WorkLeft = Number();
            ledger.ClearFields();
            for (int left = Count(Ledger.MaxSowings); left > 0; left--)
            {
                var sowing = new Sowing(_crops[from.ReadInt32()], _buildings[from.ReadInt32()], Number(), Number());
                if (sowing.Crop >= 0 && sowing.Field >= 0 && rules.Buildings[sowing.Field].Field != null) ledger.Restore(sowing);
            }
            int beliefs = Count(1 << 10);
            for (int i = 0; i < beliefs; i++)
            {
                float trust = Number();
                int sent = from.ReadInt32();
                var belief = new Belief(from.ReadBoolean() ? ReadReport() : null, trust, sent);
                if (i < place.Beliefs.Length) place.Beliefs[i] = belief;
            }
            ReadLetters(place.Inbox, settlements);
            ReadLetters(place.Outbox, settlements);
            for (int left = Count(Settlement.MaxDeeds); left > 0; left--)
            {
                var deed = new Deed(from.ReadInt32(), (DeedKind)from.ReadByte(), from.ReadInt32());
                int what = deed.Kind switch { DeedKind.Built => _buildings[deed.What], DeedKind.NewTools => _tools[deed.What], DeedKind.Helped => _goods[deed.What], _ => deed.What };
                if (what >= 0) place.Deeds.Add(deed with { What = what });
            }
            // Those of the first version knew no players.
            if (_version < 2) return;
            place.Esteem = Math.Clamp(Number(), -1, 1);
            for (int left = Count(Dealings.MaxOrders); left > 0; left--)
            {
                int good = _goods[from.ReadInt32()];
                float amount = Number(), delivered = Number();
                var order = new Order(good, amount, delivered, _goods[from.ReadInt32()], from.ReadInt32(), from.ReadInt32(), from.ReadInt32());
                // Without the good, or the item it is paid with, nobody could fulfil it.
                if (good >= 0 && order.PayGood >= 0 && rules.Goods[order.PayGood].PaysWith != 0) place.Orders.Add(order);
            }
        }

        private void ReadLetters(List<Letter> letters, int settlements)
        {
            for (int left = Count(1 << 16); left > 0; left--)
            {
                var kind = (LetterKind)from.ReadByte();
                int sender = from.ReadInt32(), to = from.ReadInt32(), arrives = from.ReadInt32(), travel = from.ReadInt32();
                if ((uint)sender >= settlements || (uint)to >= settlements || !Enum.IsDefined(kind)) throw new InvalidDataException("a letter from nowhere");
                float[] cargo = new float[rules.Goods.Count];
                Numbers(_goods, cargo);
                letters.Add(new Letter(kind, sender, to, arrives, travel, cargo, Number(), ReadReport()));
            }
        }

        private Report ReadReport()
        {
            int round = from.ReadInt32();
            float people = Number();
            float[] stock = new float[rules.Goods.Count];
            Numbers(_goods, stock);
            return new Report(round, people, stock);
        }

        private void Numbers(int[] numbers, float[] into)
        {
            Array.Clear(into);
            foreach (int number in numbers)
            {
                float value = Number();
                if (number >= 0) into[number] = value;
            }
        }
    }
}
