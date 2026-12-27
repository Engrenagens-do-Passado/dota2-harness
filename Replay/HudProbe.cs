using System.Text.Json;
using Heldota.EventLog;

namespace Dota2.Replay;

internal static partial class Checks
{
    // Independent comparison against heldota-replay probe. That tool reads live
    // Entity.Map values directly from the demo, without any event-log sampling.
    internal static void ProbeHud(string reportPath, string probePath)
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(reportPath));
        var root = json.RootElement;
        Require(root.GetProperty("matchId").GetString() == "9059855376", "Unexpected fixture");
        var players = root.GetProperty("heroes").EnumerateArray()
            .ToDictionary(hero => hero.GetProperty("heroId").GetInt32());
        int[] hudTicks = [22324,22326,22350,24932,25022,43488,65986,68220,74230,84676,113080];
        var states = root.GetProperty("gameStates").EnumerateArray().ToArray();
        int[] expected = hudTicks.Concat(states.SelectMany(s =>
        {
            int at = s.GetProperty("tick").GetInt32();
            return new[]{at-1,at};
        })).Distinct().Order().ToArray();
        int frames = 0, statRows = 0, slots = 0;
        foreach (var line in File.ReadLines(probePath))
        {
            using var frame = JsonDocument.Parse(line);
            var tick = frame.RootElement.GetProperty("tick").GetInt32();
            Require(frames < expected.Length && expected[frames++] == tick, "Unexpected probe tick");
            var entities = frame.RootElement.GetProperty("entities").EnumerateArray()
                .ToDictionary(e => e.GetProperty("id").GetUInt64());
            JsonElement Props(string type) => entities.Values.Single(e =>
                e.GetProperty("class").GetString() == type).GetProperty("props");
            if (tick == 1)
                Require(!entities.Values.Any(e => e.GetProperty("class").GetString() == GameClock.GameRulesClass),
                    "Expected no rules state before the first marker");
            else
                CheckLivePhase(tick,Props(GameClock.GameRulesClass),states);
            if (!hudTicks.Contains(tick)) continue;
            var resource = Props("CDOTA_PlayerResource");
            foreach (var selected in resource.EnumerateObject().Where(p =>
                p.Name.EndsWith(".m_hSelectedHero",StringComparison.Ordinal) &&
                p.Value.GetProperty("kind").GetString() == "ref"))
            {
                var unit = entities[selected.Value.GetProperty("id").GetUInt64()].GetProperty("props");
                string prefix = selected.Name[..^"m_hSelectedHero".Length];
                int Player(string key) => Integer(resource.GetProperty(prefix+key));
                int id = Player("m_nSelectedHeroID");
                var hero = players[id];
                var team = Integer(unit.GetProperty("m_iTeamNum"));
                Require(hero.GetProperty("team").GetInt32() == team, "Probe team differs");
                var inventory = hero.GetProperty("inventory").EnumerateArray().Last(r => r[0].GetInt32() <= tick)[1];
                for (int slot=0;slot<9;slot++)
                {
                    var item = unit.GetProperty($"m_hItems.{slot:D4}");
                    string? type = item.GetProperty("kind").GetString() switch
                    {
                        "null" => "",
                        "ref" => entities[item.GetProperty("id").GetUInt64()].GetProperty("class").GetString(),
                        _ => throw new InvalidDataException("Unexpected probe item type")
                    };
                    Require(inventory[slot].GetString() == type, $"Slot {slot} differs for hero {id} at {tick}");
                    slots++;
                }
                if (tick < 22350) continue; // only inventory is tracked before the first full HUD sample
                var stats = hero.GetProperty("stats").EnumerateArray().Single(s => s[0].GetInt32() == tick);
                var data = Props(team == 2 ? "CDOTA_DataRadiant" : "CDOTA_DataDire");
                string owner = $"m_vecDataTeam.{Player("m_iTeamSlot"):D4}.";
                int Team(string key) => Integer(data.GetProperty(owner+key));
                int[] live = [tick,Player("m_iKills"),Player("m_iDeaths"),Player("m_iAssists"),
                    Team("m_iLastHitCount"),Team("m_iDenyCount"),
                    Team("m_iReliableGold")+Team("m_iUnreliableGold"),Team("m_iNetWorth"),
                    Mana(unit.GetProperty("m_flMana")),Mana(unit.GetProperty("m_flMaxMana"))];
                for (int col=1;col<live.Length;col++)
                    Require(stats[col].GetInt32() == live[col], $"Hero {id}, tick {tick}: {HudExport.StatColumns[col]} differs");
                statRows++;
            }
        }
        Require(frames == expected.Length && statRows == 90 && slots == 954, "Incomplete probe coverage");
        Console.WriteLine($"Live probe: {frames} ticks, {states.Length} rule changes, {9*statRows} attributes and {slots} slots matched.");
    }

    static void CheckLivePhase(int tick,JsonElement props,JsonElement[] states)
    {
        var current = states.Last(s => s.GetProperty("tick").GetInt32() <= tick);
        JsonElement Field(string key) => props.GetProperty("m_pGameRules." + key);
        int? ReadTeam(string key) => Integer(Field(key)) switch { 2 => 2, 3 => 3, _ => null };
        int? Team(string key) => current.GetProperty(key).ValueKind == JsonValueKind.Null ? null
            : current.GetProperty(key).GetInt32();
        Require(Integer(Field("m_nGameState")) == current.GetProperty("state").GetInt32()
            && ReadTeam("m_nGameWinner") == Team("winner") && ReadTeam("m_nGGTeam") == Team("ggTeam")
            && Field("m_bGGCalled").GetProperty("bool").GetBoolean() == current.GetProperty("ggCalled").GetBoolean(),
            "Direct game state mismatch at " + tick);
        var end = states.First(s => s.GetProperty("state").GetInt32() == 6);
        long endFixed = Field("m_flGameEndTime").GetProperty("q").GetInt64();
        Require((endFixed != 0) == (tick >= end.GetProperty("tick").GetInt32()), "Game end flag mismatch");
        if (endFixed == 0) return;
        long startFixed = Field("m_flGameStartTime").GetProperty("q").GetInt64();
        double unit = LogValue.Step(LogScale.Default);
        Require(Math.Abs((endFixed - startFixed)*unit - end.GetProperty("seconds").GetDouble()) <= unit,
            "Game rules duration differs from the pause-corrected timeline");
    }

    static int Integer(JsonElement property)
    {
        string? kind = property.GetProperty("kind").GetString();
        Require(kind is "int" or "uint", "Unexpected probe integer");
        return property.GetProperty(kind!).GetInt32();
    }

    static int Mana(JsonElement property)
    {
        Require(property.GetProperty("kind").GetString() == "fixed" &&
            property.GetProperty("scale").GetString() == "default", "Unexpected mana scale");
        return (int)Math.Floor(property.GetProperty("q").GetInt64() * LogValue.Step(LogScale.Default));
    }
}
