using System.Text.Json;
using Heldota.Calibration;

namespace Dota2.Audit;

internal static class Checks
{
    public static void Run(string work)
    {
        string directory = Path.GetFullPath(work);
        if (!directory.StartsWith(@"C:\sweet-temp\", StringComparison.OrdinalIgnoreCase) ||
            !Directory.Exists(directory)) throw new ArgumentException("Expected a Sweet Storage lease.");
        var root = Directory.CreateDirectory(Path.Combine(directory, $"audit-{Guid.NewGuid():N}")).FullName;
        string file = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "data", "calibration")).FullName, "test.hcal");
        var media = Directory.CreateDirectory(Path.Combine(root, "data", "videos")).FullName;
        var bytesForIdentity = new byte[1024*1024 + 73];
        bytesForIdentity[^1] = 123;
        File.WriteAllBytes(Path.Combine(media, "test.mp4"), bytesForIdentity);
        File.WriteAllBytes(Path.Combine(media, "other.mp4"), []);
        string id = "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytesForIdentity));
        object Field(string key, string status, int value) =>
            new { id = key, value_type = "integer", status, value };
        using (var store = CalibrationStore.Create(file, id, overwrite: false))
        {
            void Add(string kind, string? frame, object payload) =>
                store.Append(new(kind, frame, 0, JsonSerializer.SerializeToElement(payload)));
            Add("metadata", null, new { source_id = id, analysis_id = "test", profile_sha256 = "abc", sample_rate = 1 });
            void Frame(int sequence, string layout, object[] fields) =>
                Add("observation", sequence.ToString(), new
                {
                    schema = HelenUiObservationReader.Schema, source_id = id, frame_id = sequence.ToString(),
                    sequence, timestamp = new { numerator = sequence + 10, denominator = 2 },
                    width = 1920, height = 1080, recognition = new { layout_id = layout, dense_fields = fields }
                });
            Frame(0, "player", [Field("game.clock","observed",0),Field("player.radiant.score","observed",0),
                Field("player.dire.score","observed",1)]);
            Frame(1, "spectator", [Field("game.clock","ambiguous",22)]);
            Frame(2, "spectator", [Field("game.clock","observed",1),Field("radiant.score","observed",2),
                Field("dire.score","observed",1)]);
            Add("discovery", null, new { status = "ambiguous", matchId = 15 });
            Add("discovery", null, new { status = "confirmed", matchId = 22 });
            store.Complete("completed");
        }
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var fixtures = Directory.CreateDirectory(Path.Combine(root, "fixtures")).FullName;
        foreach (int number in new[] { 15, 22 })
            File.WriteAllBytes(Path.Combine(fixtures, $"{number}.dem"), "PBDEMS2\0"u8.ToArray());
        File.WriteAllBytes(Path.Combine(fixtures, "23.dem"), "invalid"u8.ToArray());
        string destination = Path.Combine(root, "report.json");
        if (Program.Main([root, destination]) != 0) throw new Exception("Synthetic audit failed.");
        using var json = JsonDocument.Parse(File.ReadAllBytes(destination));
        var report = json.RootElement.GetProperty("analyses")[0];
        void Check(bool valid, string label)
        {
            if (!valid) throw new Exception(label);
        }
        Check(json.RootElement.GetProperty("fixtureIds").GetArrayLength() == 2, "invalid fixture accepted");
        Check(report.GetProperty("verifiedVideos").GetArrayLength() == 1 &&
            report.GetProperty("verifiedVideos")[0].GetString() == "test.mp4", "source association");
        Check(report.GetProperty("withClockAndScore").GetInt32() == 2, "ambiguous reading counted");
        var clocks = report.GetProperty("clockReadings");
        Check(clocks.GetArrayLength() == 2 && clocks[0].GetProperty("clockSeconds").GetInt32() == 0 &&
            clocks[0].GetProperty("radiant").GetInt32() == 0 && clocks[1].GetProperty("radiant").GetInt32() == 2 &&
            clocks[1].GetProperty("videoSeconds").GetDouble() == 6, "zero, rational timestamp or layout");
        var matches = report.GetProperty("candidateFixtureIds");
        Check(matches.GetArrayLength() == 1 && matches[0].GetUInt64() == 22, "ambiguous replay");
        var bytes = File.ReadAllBytes(file);
        File.WriteAllBytes(file, bytes[..^1]);
        var torn = JsonSerializer.SerializeToElement(new Audit().Read(file, new(), []), options);
        Check(torn.GetProperty("truncated").GetBoolean() &&
            torn.GetProperty("verifiedVideos").GetArrayLength() == 0, "partial or unverified input");
        bytes[^1] ^= 1;
        File.WriteAllBytes(file, bytes);
        try { new Audit().Read(file, new(), []); }
        catch (InvalidDataException) { Console.WriteLine("Calibration audit checks passed."); return; }
        throw new Exception("Damaged record accepted.");
    }
}
