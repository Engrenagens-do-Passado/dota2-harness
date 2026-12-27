using System.Globalization;
using System.Text.Json;
using Heldota.EventLog;
using Heldota.Viewer;

namespace Dota2.Replay;

// Join a height to heroRow[7] by (snapshot.tick, heroRow[0]) at read time.
// Keep the seven-column replay.v1 byte stream and its existing proof intact.
internal static class HeightExport
{
    // Heldota.Viewer.Core/WorldPosition.cs, TryAxis, applied to Z.
    internal static double? SourceZ(EntityState entity)
    {
        if (!entity.Props.TryGetValue("CBodyComponent.m_cellZ", out var cell) ||
            !entity.Props.TryGetValue("CBodyComponent.m_vecZ", out var vec) ||
            vec.Kind != LogValueKind.Fixed) return null;
        long? c = cell.Kind switch
        {
            LogValueKind.Int => cell.Integer,
            LogValueKind.Uint => (long)cell.Unsigned,
            _ => null
        };
        return c * 128 + vec.Integer * LogValue.Step(vec.Scale) - 16384;
    }

    internal static void Run(string logPath, string timeline, string output)
    {
        using var log = HlogReader.Open(logPath);
        using var document = JsonDocument.Parse(File.ReadAllBytes(timeline));
        var data = document.RootElement;
        string matchId = log.Meta.MatchId.ToString(CultureInfo.InvariantCulture);
        string sha256 = Convert.ToHexStringLower(log.Meta.ReplaySha256);
        if (data.GetProperty("schema").GetString() != "dota2-harness.replay.v1" ||
            data.GetProperty("matchId").GetString() != matchId ||
            data.GetProperty("sha256").GetString() != sha256 ||
            data.GetProperty("gameBuild").GetInt32() != log.Meta.GameBuild ||
            data.GetProperty("lastTick").GetUInt32() != log.Meta.LastTick)
            throw new InvalidDataException("Replay and HLOG identity mismatch.");

        var frames = new List<double[]>();
        var state = new GameState();
        using var events = log.Read().GetEnumerator();
        bool pending = events.MoveNext();
        uint? previous = null;
        int total = 0;
        foreach (var snapshot in data.GetProperty("snapshots").EnumerateArray())
        {
            uint tick = snapshot.GetProperty("tick").GetUInt32();
            if (previous is null ? tick != 0 : tick <= previous)
                throw new InvalidDataException("Invalid snapshot order.");
            previous = tick;
            while (pending && events.Current.Tick <= tick)
            {
                state.Apply(events.Current);
                pending = events.MoveNext();
            }
            var heroes = HeroCards.Read(state).Where(c => c.Team is 2 or 3 && c.HeroId > 0)
                .ToDictionary(c => c.HeroId, c => state.Entities[c.EntityId]);
            foreach (var row in snapshot.GetProperty("heroes").EnumerateArray())
            {
                int id = row[0].GetInt32();
                if (row.GetArrayLength() != 7 || !heroes.Remove(id, out var entity))
                    throw new InvalidDataException($"Hero mismatch at {tick}/{id}.");
                if (!WorldPosition.TryGet(entity, out float x, out float y))
                {
                    if (row[1].ValueKind != JsonValueKind.Null || row[2].ValueKind != JsonValueKind.Null)
                        throw new InvalidDataException($"Unexpected position at {tick}/{id}.");
                    continue;
                }
                if (row[1].GetSingle() != x || row[2].GetSingle() != y)
                    throw new InvalidDataException($"XY mismatch at {tick}/{id}.");
                total++;
                if (SourceZ(entity) is double z && double.IsFinite(z)) frames.Add([tick, id, z]);
            }
            if (heroes.Count != 0) throw new InvalidDataException($"Incomplete heroes at {tick}.");
        }
        if (pending || previous != log.Meta.LastTick || frames.Count == 0)
            throw new InvalidDataException("Incomplete timeline or missing heights.");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { matchId, sha256, frames });
        if (File.Exists(output))
        {
            if (!File.ReadAllBytes(output).AsSpan().SequenceEqual(bytes))
                throw new InvalidDataException("Existing height data does not match. Refusing to overwrite.");
        }
        else
        {
            using var file = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            file.Write(bytes);
        }
        Console.WriteLine(FormattableString.Invariant(
            $"{matchId} Z {frames.Count}/{total} XY positions, range {frames.Min(f => f[2])}..{frames.Max(f => f[2])}, {bytes.Length} bytes"));
    }
}
