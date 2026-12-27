using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Heldota.Calibration.Evaluation;
using Heldota.EventLog;
using Heldota.Viewer;

namespace Dota2.Replay;

internal static class Program
{
    const int Hz = GameClock.TicksPerSecond;
    internal record Hero(int HeroId, int Team, string Name);
    internal record Snapshot(uint Tick, double Seconds, int? Radiant, int? Dire, List<object?[]> Heroes);

    static int Main(string[] args)
    {
        try
        {
            if (args is ["--heights", var hlog, var replayJson, var target])
            {
                HeightExport.Run(hlog, replayJson, target);
                return 0;
            }
            if (args is ["--common",var logs, var matches])
                return CommonHeroes.Run(logs,matches);
            if (args is ["--batch",var heldota, var replays, var work, var destination, var parallel])
                return Batch.Run(heldota,replays,work,destination,int.Parse(parallel,CultureInfo.InvariantCulture));
            if (args is ["--probe-hud", var reportPath, var probePath])
            {
                Checks.ProbeHud(reportPath,probePath);
                return 0;
            }
            if (args is ["--verify-hud", var demPath, var timelinePath, var hudPath])
            {
                var baseline = File.ReadAllBytes(timelinePath);
                Checks.Verify(demPath,baseline);
                using var json = JsonDocument.Parse(baseline);
                Checks.VerifyHud(json.RootElement, File.ReadAllBytes(hudPath));
                return 0;
            }
            if (args is ["--hud", var source, var log, var timeline, var output])
            {
                HudExport.Run(source, log, timeline, output);
                return 0;
            }
            if (args is ["--verify", var demo, var report])
            {
                Checks.Verify(demo, File.ReadAllBytes(report));
                return 0;
            }
            if (args.Length != 4)
                throw new ArgumentException("ReplayExport replay.dem replay.hlog heldota-assets-directory output.json");
            Run(args[0], args[1], args[2], args[3]);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    internal static void Run(string replay, string logPath, string metadata, string output)
    {
        using var log = HlogReader.Open(logPath);
        using var demo = new FileStream(replay, FileMode.Open, FileAccess.Read, FileShare.Read,
            1024 * 1024, FileOptions.SequentialScan);
        var digest = SHA256.HashData(demo);
        if (!digest.AsSpan().SequenceEqual(log.Meta.ReplaySha256))
            throw new InvalidDataException("Replay and log SHA-256 differ.");
        string id = log.Meta.MatchId.ToString(CultureInfo.InvariantCulture);
        if (log.Meta.MatchId == 0 || id != Path.GetFileNameWithoutExtension(replay))
            throw new InvalidDataException("Replay filename and internal match ID differ.");
        Console.WriteLine($"Match {id} build {log.Meta.GameBuild}, {log.Meta.LastTick} last tick");
        var names = ReadNames(metadata);
        using var mapData = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(metadata, "map.json")));
        var mapJson = mapData.RootElement;
        double left = mapJson.GetProperty("posX").GetDouble();
        double top = mapJson.GetProperty("posY").GetDouble();
        // Heldota.Viewer/web/src/mapping.ts: scale is expressed against a 1024-wide overview.
        double size = 1024 * mapJson.GetProperty("scale").GetDouble();
        if (!(size > 0)) throw new InvalidDataException("Missing overview scale.");

        var clock = GameClock.GetTimeline(log);
        var marks = MajorEvents.Extract(log, clock);
        var runs = new DotaTruthProjector().ReadScoreTimeline(log);
        Console.WriteLine($"Horn {clock.HornTick}, {marks.Count} markers, {runs.Count} score runs");
        var ticks = new SortedSet<uint> { 0, clock.HornTick, log.Meta.LastTick };
        for (uint tick = 0; tick < log.Meta.LastTick; tick = checked(tick + Hz)) ticks.Add(tick);
        foreach (var pause in clock.Pauses)
        {
            ticks.Add(pause.Start);
            if (pause.End is uint end) ticks.Add(end);
        }
        foreach (var marker in marks) ticks.Add(marker.Tick);
        foreach (var score in runs)
        {
            ticks.Add(score.Ticks.First);
            if (score.Ticks.Last < log.Meta.LastTick) ticks.Add(score.Ticks.Last + 1);
        }

        // Fold each state once, *including* all updates stamped with the requested tick.
        var state = new GameState();
        var roster = new Dictionary<int, Hero>();
        var snapshots = new List<Snapshot>(ticks.Count);
        using var events = log.Read().GetEnumerator();
        bool pending = events.MoveNext();
        int index = 0;
        foreach (var tick in ticks)
        {
            while (pending && events.Current.Tick <= tick)
            {
                state.Apply(events.Current);
                pending = events.MoveNext();
            }
            while (index < runs.Count && runs[index].Ticks.Last < tick) index++;
            var score = index < runs.Count && runs[index].Ticks.First <= tick ? runs[index] : null;
            var rows = new List<object?[]>(10);
            foreach (var card in HeroCards.Read(state).OrderBy(c => c.HeroId))
            {
                if (card.Team is not (2 or 3) || card.HeroId <= 0) continue;
                if (!roster.TryAdd(card.HeroId, new Hero(card.HeroId, card.Team, names.GetValueOrDefault(
                    card.HeroId, $"hero_{card.HeroId}"))) && roster[card.HeroId].Team != card.Team)
                    throw new InvalidDataException("Unexpected team switch.");
                var entity = state.Entities[card.EntityId];
                bool positioned = WorldPosition.TryGet(entity, out var x, out var y);
                bool HasNumber(string key) => entity.Props.TryGetValue(key, out var value)
                    && value.Kind is LogValueKind.Int or LogValueKind.Uint;
                // Never serialize a HeroCard or an entity. The output has exactly seven safe columns.
                rows.Add([card.HeroId, positioned ? x : null, positioned ? y : null,
                    HasNumber("m_iHealth") ? card.Health : null,
                    HasNumber("m_iMaxHealth") ? card.MaxHealth : null,
                    HasNumber("m_lifeState") || HasNumber("m_iHealth") ? card.Alive : null,
                    HasNumber("m_iCurrentLevel") ? card.Level : null]);
            }
            snapshots.Add(new(tick, clock.GameTimeAt(tick), score?.RadiantScore, score?.DireScore, rows));
        }
        if (pending || snapshots[^1].Tick != log.Meta.LastTick)
            throw new InvalidDataException("Log has events outside its declared timeline.");
        var report = new
        {
            schema = "dota2-harness.replay.v1", matchId = id, sha256 = Convert.ToHexStringLower(digest),
            gameBuild = log.Meta.GameBuild, ticksPerSecond = Hz, clock.HornTick, log.Meta.LastTick,
            map = new { minX = left, maxX = left + size, minY = top - size, maxY = top },
            roster = roster.Values.OrderBy(h => h.Team).ThenBy(h => h.HeroId),
            snapshots,
            events = marks.Select(e => new { e.Tick, seconds = e.GameTime, kind = e.Kind.ToString(), e.Team }),
            pauses = clock.Pauses.Select(p => new { startTick = p.Start, endTick = p.End })
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(report, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Checks.Verify(replay, bytes);
        File.WriteAllBytes(output, bytes);
        Console.WriteLine($"{snapshots.Count} snapshots, {roster.Count} heroes, {bytes.Length} bytes");
    }

    static Dictionary<int, string> ReadNames(string metadata)
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(metadata, "heroes.json")));
        var names = new Dictionary<int, string>();
        const string prefix = "npc_dota_hero_";
        foreach (var item in json.RootElement.EnumerateArray())
        {
            string? name = item.GetProperty("name").GetString();
            if (name != null && name.StartsWith(prefix, StringComparison.Ordinal)
                && Regex.IsMatch(name, "^[a-z0-9_]+$"))
                names.Add(item.GetProperty("id").GetInt32(), name[prefix.Length..]);
        }
        return names;
    }
}
