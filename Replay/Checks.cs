using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Dota2.Replay;

internal static partial class Checks
{
    static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidDataException(message);
    }

    // Reject accidental publication of additional fields (especially entity IDs,
    // player details, strings from the combat log and links to private local paths).
    static void Keys(JsonElement element, params string[] permitted)
    {
        var names = element.EnumerateObject().Select(p => p.Name).ToArray();
        Require(names.Length == permitted.Length && new HashSet<string>(names).SetEquals(permitted),
            "Unexpected JSON schema");
    }

    internal static void Verify(string replay, byte[] bytes)
    {
        using var json = JsonDocument.Parse(bytes);
        using var stream = new FileStream(replay, FileMode.Open, FileAccess.Read, FileShare.Read, 1024*1024,
            FileOptions.SequentialScan);
        string hash = Convert.ToHexStringLower(SHA256.HashData(stream));
        var root = json.RootElement;
        Keys(root, "schema", "matchId", "sha256", "gameBuild", "ticksPerSecond", "hornTick", "lastTick",
            "map", "roster", "snapshots", "events", "pauses");
        Require(root.GetProperty("schema").GetString() == "dota2-harness.replay.v1", "Wrong schema");
        Require(root.GetProperty("sha256").GetString() == hash, "Wrong replay hash");
        string id = root.GetProperty("matchId").GetString()!;
        Require(id == Path.GetFileNameWithoutExtension(replay) && ulong.TryParse(id, out _), "Wrong match ID");
        int horn = root.GetProperty("hornTick").GetInt32(), last = root.GetProperty("lastTick").GetInt32();
        int hz = root.GetProperty("ticksPerSecond").GetInt32();
        Require(hz == 30 && horn <= last && horn >= 0, "Invalid tick rate or range");
        var map = root.GetProperty("map");
        Keys(map, "minX","maxX","minY","maxY");
        foreach (var p in map.EnumerateObject()) Require(double.IsFinite(p.Value.GetDouble()), "Invalid map");
        var teams = new Dictionary<int,int>();
        foreach (var hero in root.GetProperty("roster").EnumerateArray())
        {
            Keys(hero, "heroId", "team", "name");
            int team = hero.GetProperty("team").GetInt32();
            int heroId = hero.GetProperty("heroId").GetInt32();
            Require(heroId > 0 && team is 2 or 3 && teams.TryAdd(heroId, team), "Invalid roster");
            Require(Regex.IsMatch(hero.GetProperty("name").GetString()!, "^[a-z0-9_]+$"), "Invalid hero key");
        }
        var pauses = new List<(int Start, int End)>();
        foreach (var p in root.GetProperty("pauses").EnumerateArray())
        {
            Keys(p, "startTick", "endTick");
            int start = p.GetProperty("startTick").GetInt32();
            var rawEnd = p.GetProperty("endTick");
            int end = rawEnd.ValueKind == JsonValueKind.Null ? last : rawEnd.GetInt32();
            Require(start >= horn && end >= start && end <= last &&
                (pauses.Count == 0 || start >= pauses[^1].End), "Unexpected pause interval");
            pauses.Add((start, end));
        }
        var samples = new Dictionary<int,JsonElement>();
        int previous = -1;
        foreach (var sample in root.GetProperty("snapshots").EnumerateArray())
        {
            Keys(sample, "tick","seconds","radiant","dire","heroes");
            int tick = sample.GetProperty("tick").GetInt32();
            Require(tick > previous && tick <= last && tick - previous <= hz, "Tick gap/reversal");
            previous = tick;
            int paused = pauses.Sum(p => Math.Clamp(tick - p.Start, 0, p.End - p.Start));
            Require(Math.Abs((tick - horn - paused) / (double)hz - sample.GetProperty("seconds").GetDouble()) < 1e-8,
                "Clock mismatch at " + tick);
            foreach (string score in new[] { "radiant", "dire" })
            {
                var field = sample.GetProperty(score);
                Require(field.ValueKind == JsonValueKind.Null || field.GetInt32() >= 0, "Invalid score");
            }
            var seen = new HashSet<int>();
            foreach (var h in sample.GetProperty("heroes").EnumerateArray())
            {
                Require(h.GetArrayLength() == 7 && teams.ContainsKey(h[0].GetInt32()) && seen.Add(h[0].GetInt32()),
                    "Duplicate or unknown hero at " + tick);
                for (int k = 1; k < 7; k++)
                    Require(h[k].ValueKind == JsonValueKind.Null || (k == 5
                        ? h[k].ValueKind is JsonValueKind.True or JsonValueKind.False
                        : h[k].ValueKind == JsonValueKind.Number), "Unexpected hero data");
            }
            samples.Add(tick, sample);
        }
        Require(samples.ContainsKey(0) && samples.ContainsKey(horn) && samples.ContainsKey(last), "Incomplete replay");
        var events = root.GetProperty("events").EnumerateArray().ToArray();
        previous = -1;
        foreach (var e in events)
        {
            Keys(e, "tick", "seconds", "kind", "team");
            int tick = e.GetProperty("tick").GetInt32();
            Require(tick >= previous && samples.ContainsKey(tick) && samples[tick].GetProperty("seconds").GetDouble()
                == e.GetProperty("seconds").GetDouble(), "Missing event snapshot");
            Require(e.GetProperty("team").GetInt32() is 0 or 2 or 3, "Invalid event team");
            Require(e.GetProperty("kind").GetString() is "HeroDeath" or "BuildingKill" or "RoshanKill"
                or "FirstBlood" or "Buyback", "Unexpected event");
            previous = tick;
        }

        if (id == "9059855376")
        {
            // Heldota StateFixtureTests, TrackFixtureTests and FixtureParityTests anchors.
            Require(hash == "04599916898adc3324ee491cc6bd6f0fdde5f9453a9689293e2bbf46cb297fdd"
                && root.GetProperty("gameBuild").GetInt32() == 6966, "Reference demo changed");
            Require(horn == 25022 && last == 113080 && pauses.SequenceEqual([(65986,68220)]),
                "Reference pause or horn changed");
            Require(teams.Count == 10 && teams.Values.Count(t => t == 2) == 5, "Incomplete reference roster");
            foreach (var (tick,sample) in samples.Where(p => p.Key >= horn))
            {
                Require(sample.GetProperty("heroes").GetArrayLength() == 10 &&
                    sample.GetProperty("heroes").EnumerateArray().All(h => h.EnumerateArray().All(v => v.ValueKind != JsonValueKind.Null))
                    && sample.GetProperty("radiant").ValueKind == JsonValueKind.Number &&
                    sample.GetProperty("dire").ValueKind == JsonValueKind.Number, "Missing in-game telemetry at " + tick);
            }
            var dead = samples[horn].GetProperty("heroes").EnumerateArray().Single(h => !h[5].GetBoolean());
            Require(dead[0].GetInt32() == 123, "Expected Hoodwink down at horn");
            Require(samples[last].GetProperty("radiant").GetInt32() == 13 &&
                samples[last].GetProperty("dire").GetInt32() == 49, "Final score mismatch");
            void Marker(string kind, int count, int first)
            {
                var found = events.Where(e => e.GetProperty("kind").GetString() == kind).ToArray();
                Require(found.Length == count && found[0].GetProperty("tick").GetInt32() == first, kind + " mismatch");
            }
            Marker("FirstBlood",1,24932);
            Marker("HeroDeath",63,24932);
            Marker("BuildingKill",18,43488);
            Marker("RoshanKill",1,74230);
            Marker("Buyback",1,84676);
        }
        Console.WriteLine($"Verified {id}: {samples.Count} snapshots, {teams.Count} heroes, {events.Length} markers.");
    }
}
