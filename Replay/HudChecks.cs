using System.Text.Json;
using System.Text.RegularExpressions;
using Heldota.EventLog;
using Heldota.Viewer;

namespace Dota2.Replay;

internal static partial class Checks
{
    // Compare against the actual replay.json hero appearances, not a fixed sample rate.
    internal static void VerifyHud(JsonElement baseline, byte[] bytes)
    {
        TestMissingData();
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        Keys(root, "schema", "matchId", "sha256", "gameBuild", "ticksPerSecond", "hornTick", "lastTick",
            "statColumns","heroes","gameStates");
        Require(root.GetProperty("schema").GetString() == HudExport.Schema, "Invalid HUD schema");
        foreach (string property in new[]{"matchId","sha256","gameBuild","ticksPerSecond","hornTick","lastTick"})
            Require(JsonElement.DeepEquals(baseline.GetProperty(property),root.GetProperty(property)),
                "HUD and replay disagree on " + property);
        Require(root.GetProperty("statColumns").EnumerateArray().Select(x => x.GetString())
            .SequenceEqual(HudExport.StatColumns), "Unexpected HUD columns");
        var last = root.GetProperty("lastTick").GetUInt32();
        var roster = baseline.GetProperty("roster").EnumerateArray()
            .ToDictionary(h => h.GetProperty("heroId").GetInt32(), h => h.GetProperty("team").GetInt32());
        var ticks = roster.Keys.ToDictionary(key => key, _ => new List<uint>());
        foreach (var frame in baseline.GetProperty("snapshots").EnumerateArray())
            foreach (var row in frame.GetProperty("heroes").EnumerateArray())
                ticks[row[0].GetInt32()].Add(frame.GetProperty("tick").GetUInt32());

        var seen = new HashSet<int>();
        var classes = new HashSet<string>(StringComparer.Ordinal);
        int statRows = 0, inventoryRows = 0;
        bool fixture = root.GetProperty("matchId").GetString() == "9059855376";
        CheckStates(root.GetProperty("gameStates"),baseline,fixture);
        foreach (var hero in root.GetProperty("heroes").EnumerateArray())
        {
            Keys(hero,"heroId","team","stats","inventory");
            int id = hero.GetProperty("heroId").GetInt32();
            Require(seen.Add(id) && roster.TryGetValue(id,out int team) && team == hero.GetProperty("team").GetInt32(),
                "Repeated hero or wrong team");
            var stats = hero.GetProperty("stats").EnumerateArray().ToArray();
            Require(stats.Length == ticks[id].Count, "HUD sample count mismatch");
            statRows += stats.Length;
            for (int i=0;i<stats.Length;i++)
            {
                var row = stats[i];
                Require(row.GetArrayLength() == HudExport.StatColumns.Length &&
                    row[0].GetUInt32() == ticks[id][i], "HUD tick or width mismatch");
                foreach (var value in row.EnumerateArray())
                    Require((!fixture && value.ValueKind == JsonValueKind.Null) ||
                        value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _), "Invalid HUD stat");
            }

            var inventory = hero.GetProperty("inventory").EnumerateArray().ToArray();
            inventoryRows += inventory.Length;
            if (stats.Length > 0)
                Require(inventory.Length > 0 && inventory[0][0].GetUInt32() <= ticks[id][0], "Missing initial slots");
            for (int i=0;i<inventory.Length;i++)
            {
                var row = inventory[i];
                Require(row.GetArrayLength() == 2 && row[0].GetUInt32() <= last &&
                    row[1].GetArrayLength() == HeroCards.ItemSlots, "Malformed inventory");
                if (i>0) Require(inventory[i-1][0].GetUInt32() < row[0].GetUInt32() &&
                    !JsonElement.DeepEquals(inventory[i-1][1],row[1]), "Inventory order or repeated state");
                foreach (var slot in row[1].EnumerateArray())
                {
                    if (!fixture && slot.ValueKind == JsonValueKind.Null) continue;
                    string? name = slot.GetString();
                    Require(name == "" || name != null && Regex.IsMatch(name, @"\ACDOTA_Item_[a-zA-Z0-9_]+\z"),
                        "Unrecognized item class");
                    if (!string.IsNullOrEmpty(name)) classes.Add(name);
                }
            }
            if (fixture)
            {
                // StateFixtureTests.HeroCards_AtHorn: one kill, three assists, Hoodwink down.
                var horn = stats.Single(s => s[0].GetUInt32() == 25022);
                Require(horn[1].GetInt32() == (id == 54 ? 1 : 0) && horn[2].GetInt32() == (id == 123 ? 1 : 0)
                    && horn[3].GetInt32() == (id is 3 or 21 or 90 ? 1 : 0), "Unexpected KDA at the horn");
                if (id == 3)
                {
                    Require(inventory[0][0].GetInt32() == 22324 && inventory[1][0].GetInt32() == 22326 &&
                        inventory[0][1][2].GetString() == "CDOTA_Item_ObserverWard" &&
                        inventory[1][1][2].GetString() == "CDOTA_Item_Ward_Dispenser" &&
                        inventory[1][1][8].GetString() == "", "Missed subsecond inventory change");
                }
                if (id == 12)
                    Require(stats[^1][4].GetInt32() == 405 && stats[^1][5].GetInt32() == 7 &&
                        stats[^1][6].GetInt32() == 2292 && stats[^1][7].GetInt32() == 26902, "Team slot mismatch");
            }
        }
        Require(seen.SetEquals(roster.Keys), "Missing heroes");
        if (fixture) Require(statRows == 31000 && inventoryRows == 676 && classes.Count == 86, "HUD coverage changed");
        Console.WriteLine($"Verified HUD: {statRows} stat rows, {inventoryRows} inventory states, {classes.Count} classes.");
    }

    static void CheckStates(JsonElement states,JsonElement baseline,bool fixture)
    {
        var clock = GameStateHistory.Clock(baseline);
        uint? prior = null;
        var seen = new List<(uint tick,int state,int? winner,int? ggTeam,bool? called)>();
        foreach (var m in states.EnumerateArray())
        {
            Keys(m,"tick","seconds","state","name","winner","ggTeam","ggCalled");
            uint tick = m.GetProperty("tick").GetUInt32();
            int state = m.GetProperty("state").GetInt32();
            int? Team(string key) => m.GetProperty(key).ValueKind == JsonValueKind.Null ? null : m.GetProperty(key).GetInt32();
            bool? called = m.GetProperty("ggCalled").ValueKind == JsonValueKind.Null ? null : m.GetProperty("ggCalled").GetBoolean();
            Require((prior == null || tick > prior) && tick <= baseline.GetProperty("lastTick").GetUInt32() &&
                clock.GameTimeAt(tick) == m.GetProperty("seconds").GetDouble(), "Invalid state tick or clock");
            Require(m.GetProperty("name").GetString() == GameStateHistory.Name(state) &&
                Team("winner") is null or 2 or 3 && Team("ggTeam") is null or 2 or 3, "Invalid state or team");
            prior = tick;
            seen.Add((tick,state,Team("winner"),Team("ggTeam"),called));
        }
        if (fixture)
        {
            Require(seen.SequenceEqual([
                (2u,2,null,null,false),(20038u,3,null,null,false),(21840u,8,null,null,false),
                (22320u,4,null,null,false),(25022u,5,null,null,false),(85030u,5,null,2,false),
                (85330u,5,3,null,true),(85332u,6,3,null,true),(96132u,7,3,null,true)
            ]), "Unexpected phase, GG or winner in reference match");
        }
    }

    // Missing, explicitly empty, and unresolved are different records on the wire.
    // For the compact report both missing and unresolved mean no class evidence.
    static void TestMissingData()
    {
        var state = new GameState();
        void Create(ulong id, string type) => state.Apply(new(0,LogOp.Create,"test",null,id,type,null,null,default,[]));
        void Set(ulong id,string key,LogValue value) => state.Apply(new(0,LogOp.Set,"test",null,id,null,key,null,value,[]));
        Create(1,"CDOTA_Unit_Hero_Bane");
        Create(2,"CDOTA_PlayerResource");
        Create(3,"CDOTA_DataRadiant");
        Create(4,"CDOTA_Item_Tango");
        Set(1,"m_hItems.0000",LogValue.Null());
        Set(1,"m_hItems.0001",LogValue.Ref(99));
        Set(1,"m_hItems.0002",LogValue.Ref(4));
        var slots = HudExport.ReadSlots(state,state.Entities[1]);
        Require(slots[0] == "" && slots[1] == null && slots[2] == "CDOTA_Item_Tango" && slots[3] == null,
            "Missing or unresolved inventory slot was mistaken for empty");
        const string player = "m_vecPlayerTeamData.0004.";
        const string team = "m_vecDataTeam.0001.";
        Set(1,"m_iTeamNum",LogValue.Int(2));
        Set(2,player+"m_hSelectedHero",LogValue.Ref(1));
        Set(2,player+"m_nSelectedHeroID",LogValue.Int(3));
        Set(2,player+"m_iTeamSlot",LogValue.Int(1));
        Set(2,player+"m_iKills",LogValue.Int(0));
        Set(3,team+"m_iNetWorth",LogValue.Int(600));
        Set(3,team+"m_iReliableGold",LogValue.Int(0));
        Set(3,team+"m_iLastHitCount",LogValue.Uint(2));
        long?[] Read() => HudExport.Stats(0,state,state.Entities[2],HeroCards.Read(state).Single());
        Require(Read().SequenceEqual(new long?[]{0,0,null,null,2,null,null,600,null,null}), "Absent stats inferred");
        Set(3,team+"m_iUnreliableGold",LogValue.Int(75));
        Require(Read()[6] == 75, "Gold differs from reliable plus unreliable");
    }
}
