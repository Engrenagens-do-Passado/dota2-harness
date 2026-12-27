using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Heldota.Calibration;

namespace Dota2.Audit;

internal static class Program
{
    public static int Main(string[] args)
    {
        try
        {
            if (args is ["--test", var work])
            {
                Checks.Run(work);
                return 0;
            }
            if (args.Length != 2) throw new ArgumentException("CalibrationAudit <heldota-root> <output.json>");
            string root = Path.GetFullPath(args[0]);
            var files = Directory.GetFiles(Path.Combine(root, "data", "calibration"), "*.hcal").Order().ToArray();
            if (files.Length == 0) throw new InvalidDataException("No Heldota calibrations.");
            var videos = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var path in Directory.EnumerateFiles(Path.Combine(root, "data", "videos")).Order())
            {
                if (Path.GetExtension(path).ToLowerInvariant() is not (".mp4" or ".webm" or ".mkv" or ".mov")) continue;
                // Hash large VODs sequentially. SHA256.HashData normally requests
                // small blocks, so let FileStream read ahead in larger chunks.
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                    1024 * 1024, FileOptions.SequentialScan);
                var identity = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(stream));
                if (!videos.TryGetValue(identity, out var names)) videos[identity] = names = [];
                names.Add(Path.GetFileName(path));
            }

            // Fixture names are hints only. A matching ID in a confirmed discovery
            // is required before listing a fixture candidate alongside an analysis.
            var fixtureIds = new SortedSet<ulong>();
            string fixtures = Path.Combine(root, "fixtures");
            if (Directory.Exists(fixtures))
            {
                foreach (var path in Directory.EnumerateFiles(fixtures, "*.dem"))
                {
                    if (!ulong.TryParse(Path.GetFileNameWithoutExtension(path), NumberStyles.None,
                        CultureInfo.InvariantCulture, out var id) || id == 0) continue;
                    using var file = File.OpenRead(path);
                    var header = new byte[8];
                    if (file.ReadAtLeast(header, 8, throwOnEndOfStream: false) == 8 &&
                        header.AsSpan().SequenceEqual("PBDEMS2\0"u8)) fixtureIds.Add(id);
                }
            }

            var analyses = files.Select(file => new Audit().Read(file, videos, fixtureIds)).ToArray();
            var report = new { schema = "dota2-harness.calibration.v1", fixtureIds, analyses };
            var bytes = JsonSerializer.SerializeToUtf8Bytes(report, new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                WriteIndented = true
            });
            string output = Path.GetFullPath(args[1]);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            File.WriteAllBytes(output, bytes);
            Console.WriteLine($"{analyses.Length} calibrations, {fixtureIds.Count} local replay IDs.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}

internal sealed class Audit
{
    readonly SortedDictionary<string, int> layouts = new(StringComparer.Ordinal);
    readonly SortedDictionary<string, int> discovery = new(StringComparer.Ordinal);
    readonly SortedDictionary<string, SortedDictionary<string, int>> fields = new(StringComparer.Ordinal);
    readonly SortedSet<ulong> confirmed = [];
    readonly List<Reading> readings = [];
    long previous = -1;
    int observations, withSignals, alignedRecords;
    double? first, last;
    string? source, analysisId, profileHash;
    double? sampleRate;

    internal record Reading(double VideoSeconds, long ClockSeconds, string? Layout, long? Radiant,
        long? Dire, int ObservedFields);

    public object Read(string file, Dictionary<string, List<string>> videos, SortedSet<ulong> fixtures)
    {
        var result = CalibrationStore.InspectCommitted(file, Visit);
        if (source == null || result.SourceIdentity != source)
            throw new InvalidDataException("Metadata and calibration header disagree.");
        var candidates = confirmed.Where(fixtures.Contains).ToArray();
        return new
        {
            analysisId, sourceId = source, profileSha256 = profileHash,
            verifiedVideos = videos.GetValueOrDefault(source) ?? [],
            result.TerminalStatus, result.Truncated, result.TotalRecords,
            sampleRateHz = sampleRate, observations, firstVideoSeconds = first, lastVideoSeconds = last,
            layouts, withSignals, withClock = readings.Count,
            withClockAndScore = readings.Count(r => r.Radiant >= 0 && r.Dire >= 0),
            discovery, confirmedMatchIds = confirmed, candidateFixtureIds = candidates, alignedRecords,
            fields = fields.Select(pair => new
            {
                id = pair.Key,
                observed = pair.Value.GetValueOrDefault("observed"),
                missing = observations - pair.Value.Values.Sum(),
                statuses = pair.Value
            }),
            clockReadings = readings
        };
    }

    void Visit(CalibrationRecord record)
    {
        var data = record.Payload;
        switch (record.Kind)
        {
            case "metadata":
                if (source != null) throw new InvalidDataException("Repeated metadata.");
                source = data.GetProperty("source_id").GetString();
                analysisId = data.GetProperty("analysis_id").GetString();
                profileHash = data.GetProperty("profile_sha256").GetString();
                sampleRate = data.GetProperty("sample_rate").GetDouble();
                break;
            case "observation":
                var frame = HelenUiObservationReader.Parse(data);
                if (frame.SourceId != source || record.FrameId != frame.FrameId || frame.Sequence <= previous)
                    throw new InvalidDataException("Mismatched or reordered frame.");
                previous = frame.Sequence;
                Observe(frame);
                break;
            case "discovery":
                string status = data.GetProperty("status").GetString() ?? "unknown";
                Increment(discovery, status);
                if (status == "confirmed" && data.TryGetProperty("matchId", out var match) &&
                    match.ValueKind == JsonValueKind.Number && match.TryGetUInt64(out var id) && id > 0)
                    confirmed.Add(id);
                break;
            case "alignment":
                if (data.TryGetProperty("ticks", out var ticks) && ticks.ValueKind == JsonValueKind.Object)
                    alignedRecords++;
                break;
        }
    }

    static void Increment(SortedDictionary<string, int> counts, string name) =>
        counts[name] = counts.GetValueOrDefault(name) + 1;

    void Observe(FrameObservation frame)
    {
        observations++;
        Increment(layouts, frame.LayoutId ?? "unknown");
        first ??= frame.Timestamp.Seconds;
        last = frame.Timestamp.Seconds;
        foreach (var field in frame.Fields)
        {
            if (!fields.TryGetValue(field.Id, out var counts))
                fields.Add(field.Id, counts = new(StringComparer.Ordinal));
            Increment(counts, field.Status.ToString().ToLowerInvariant());
        }
        var observed = frame.Fields.Where(f => f.Status == ObservationStatus.Observed).ToArray();
        if (observed.Length > 0) withSignals++;
        long? Value(string id) => observed.FirstOrDefault(f => f.Id == id)?.IntegerValue;
        if (Value("game.clock") is long seconds)
        {
            long? Score(string team) => frame.LayoutId == "player"
                ? Value($"player.{team}.score") ?? Value($"{team}.score")
                : Value($"{team}.score") ?? Value($"player.{team}.score");
            readings.Add(new(frame.Timestamp.Seconds, seconds, frame.LayoutId, Score("radiant"),
                Score("dire"), observed.Length));
        }
    }
}
