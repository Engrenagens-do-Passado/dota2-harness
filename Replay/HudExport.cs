using System.Text.Json;
using Heldota.Calibration.Evaluation;
using Heldota.EventLog;
using Heldota.Viewer;

namespace Dota2.Replay;

internal static class HudExport
{
    public const string Schema = "dota2-harness.replay-hud.v1";
    public static readonly string[] StatColumns = ["tick","kills","deaths","assists","lastHits","denies",
        "gold","netWorth","mana","maxMana"];
    static readonly string[] Slots = Enumerable.Range(0, HeroCards.ItemSlots).Select(i => $"m_hItems.{i:D4}").ToArray();
    static readonly DotaTruthProjector Projector = new();

    sealed class HeroHud(int heroId, int team)
    {
        public int HeroId { get; } = heroId;
        public int Team { get; } = team;
        public List<long?[]> Stats { get; } = [];
        public List<object[]> Inventory { get; } = [];
        string?[]? last;

        public void Track(uint tick, string?[] slots)
        {
            if (last != null && last.SequenceEqual(slots)) return;
            Inventory.Add([tick,slots]);
            last = slots;
        }
    }

    static long? Number(EntityState? entity, string? key)
    {
        if (entity == null || key == null || !entity.Props.TryGetValue(key, out var value)) return null;
        return value.Kind switch
        {
            LogValueKind.Int => value.Integer,
            LogValueKind.Uint when value.Unsigned <= long.MaxValue => (long)value.Unsigned,
            _ => null
        };
    }

    static EntityState? Unique(GameState state, string type)
    {
        var found = state.Entities.Values.Where(e => e.Class == type).Take(2).ToArray();
        return found.Length == 1 ? found[0] : null;
    }

    // Follow the selected hero reference back to its owning PlayerResource record.
    // Never assume a relation between entity IDs, player IDs and a team's slot.
    internal static long?[] Stats(uint tick, GameState state, EntityState? resource, HeroCard card)
    {
        var subject = new TruthSubject(EntityId:card.EntityId);
        long? Project(string key)
        {
            var field = Projector.Project(state,key,subject);
            return field.Supported && field.Value is { } number && number.TryGetInt64(out var n) ? n : null;
        }
        const string selection = "m_hSelectedHero";
        string[] owners = resource?.Props.Where(p =>
            p.Key.StartsWith("m_vecPlayerTeamData.",StringComparison.Ordinal) &&
            p.Key.EndsWith("." + selection,StringComparison.Ordinal) &&
            p.Value.Kind == LogValueKind.Ref && p.Value.Unsigned == card.EntityId)
            .Select(p => p.Key[..^selection.Length]).Take(2).ToArray() ?? [];
        long? Player(string key) => owners.Length == 1 ? Number(resource,owners[0]+key) : null;
        long? slot = Player("m_iTeamSlot");
        var team = Unique(state,card.Team == 2 ? "CDOTA_DataRadiant" : "CDOTA_DataDire");
        long? Team(string key) => slot is >= 0 and <= 4 ? Number(team,$"m_vecDataTeam.{slot:D4}.{key}") : null;
        return [tick,Player("m_iKills"),Player("m_iDeaths"),Player("m_iAssists"),
            Team("m_iLastHitCount"),Team("m_iDenyCount"),Project("selected.gold"),Team("m_iNetWorth"),
            Project("selected.mana.current"),Project("selected.mana.max")];
    }

    // Same distinction as DotaTruthProjector: an explicit null handle is empty.
    // A missing field or unresolved reference carries no evidence of an empty slot.
    internal static string?[] ReadSlots(GameState state, EntityState hero)
    {
        string?[] slots = new string?[Slots.Length];
        for (int i=0;i<slots.Length;i++)
        {
            if (!hero.Props.TryGetValue(Slots[i],out var value)) continue;
            if (value.Kind == LogValueKind.Null) slots[i] = "";
            if (value.Kind == LogValueKind.Ref && state.Entities.TryGetValue(value.Unsigned,out var item))
                slots[i] = item.Class;
        }
        return slots;
    }

    // A newly resolved or lost handle affects a snapshot even when the inventory
    // handle itself was not set again. Observe every entity lifetime boundary.
    static bool AffectsInventory(LogEvent e) =>
        e.Op is LogOp.Create or LogOp.Remove ||
        e.Op == LogOp.Set && e.Prop is string key &&
        (key is "m_iTeamNum" or Illusions.ReplicatingOtherHeroModel ||
            key.StartsWith("m_hItems.",StringComparison.Ordinal) ||
            key.EndsWith(".m_hSelectedHero",StringComparison.Ordinal) ||
            key.EndsWith(".m_nSelectedHeroID",StringComparison.Ordinal));

    internal static void Run(string demo, string logPath, string timeline, string output)
    {
        if (Path.GetFullPath(timeline).Equals(Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The HUD report must be separate from replay.json.");
        var source = File.ReadAllBytes(timeline);
        Checks.Verify(demo,source);
        using var doc = JsonDocument.Parse(source);
        var root = doc.RootElement;
        using var log = HlogReader.Open(logPath);
        string sha256 = Convert.ToHexStringLower(log.Meta.ReplaySha256);
        if (root.GetProperty("sha256").GetString() != sha256 ||
            root.GetProperty("matchId").GetString() != log.Meta.MatchId.ToString() ||
            root.GetProperty("lastTick").GetUInt32() != log.Meta.LastTick ||
            root.GetProperty("gameBuild").GetUInt32() != log.Meta.GameBuild)
            throw new InvalidDataException("Log and replay timeline refer to different inputs.");

        var heroes = root.GetProperty("roster").EnumerateArray().Select(row =>
            new HeroHud(row.GetProperty("heroId").GetInt32(),row.GetProperty("team").GetInt32()))
            .ToDictionary(h => h.HeroId);
        var times = root.GetProperty("snapshots").EnumerateArray().Select(s => s.GetProperty("tick").GetUInt32()).ToHashSet();
        var state = new GameState();
        var phases = new GameStateHistory(root);
        using var cursor = log.Read().GetEnumerator();
        bool pending = cursor.MoveNext();
        var selected = new HashSet<int>();
        for (uint tick=0;tick<=log.Meta.LastTick;tick++)
        {
            bool sampled = times.Contains(tick), dirty = false;
            while (pending && cursor.Current.Tick == tick)
            {
                dirty |= AffectsInventory(cursor.Current);
                phases.Observe(cursor.Current);
                state.Apply(cursor.Current);
                pending = cursor.MoveNext();
            }
            phases.FinishTick(tick,state);
            if (!dirty && !sampled) continue;
            var current = new HashSet<int>();
            var resource = sampled ? Unique(state,"CDOTA_PlayerResource") : null;
            foreach (var card in HeroCards.Read(state))
            {
                if (card.Team is not (2 or 3) || card.HeroId <= 0) continue;
                if (!heroes.TryGetValue(card.HeroId, out var hero) || card.Team != hero.Team || !current.Add(card.HeroId))
                    throw new InvalidDataException($"Unexpected or duplicate hero {card.HeroId} at {tick}.");
                if (sampled) hero.Stats.Add(Stats(tick,state,resource,card));
                hero.Track(tick,ReadSlots(state,state.Entities[card.EntityId]));
            }
            foreach (int id in selected)
                if (!current.Contains(id)) heroes[id].Track(tick,new string?[Slots.Length]);
            selected = current;
        }
        if (pending) throw new InvalidDataException("Unconsumed events.");
        var report = new
        {
            schema = Schema, matchId = root.GetProperty("matchId").GetString(), sha256,
            gameBuild = log.Meta.GameBuild, ticksPerSecond = GameClock.TicksPerSecond,
            hornTick = root.GetProperty("hornTick").GetUInt32(), lastTick = log.Meta.LastTick,
            statColumns = StatColumns, heroes = heroes.Values.OrderBy(h => h.Team).ThenBy(h => h.HeroId),
            gameStates = phases.Markers
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(report,new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Checks.VerifyHud(root,bytes);
        File.WriteAllBytes(output,bytes);
        Console.WriteLine($"{heroes.Count} heroes, {heroes.Values.Sum(h => h.Stats.Count)} stat samples, " +
            $"{heroes.Values.Sum(h => h.Inventory.Count)} inventory states, {bytes.Length} bytes");
    }
}
