using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

// This is a compatibility check. The complete set of observed score pairs in
// the displayed second is retained, including pauses and event snapshots.
static JsonNode Read(string file) => JsonNode.Parse(File.ReadAllBytes(file)) ?? throw new InvalidDataException(file);
static string Digest(string file) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)));
static int? Observed(JsonNode fields, string key) =>
    (string?)fields[key]?["status"] == "observed" && fields[key]?["value"] is JsonValue v &&
    v.TryGetValue<int>(out var number) && number >= 0 ? number : null;

static string Judge(int? radiant, int? dire, (int?, int?)[] scores)
{
    if (radiant is null || dire is null) return "unread";
    var valid = scores.Where(p => p.Item1.HasValue && p.Item2.HasValue).Distinct().ToArray();
    if (valid.Length == 0) return "missing";
    if (!valid.Contains((radiant,dire))) return "different";
    return valid.Length == 1 ? "same" : "ambiguous";
}
if (args is ["--test"]) {
    if (Judge(1, 2, [(1,2),(1,2)]) != "same" ||
        Judge(1, 2, [(0,2),(1,2)]) != "ambiguous" ||
        Judge(1, 2, [(2,1)]) != "different" ||
        Judge(null, 2, [(1,2)]) != "unread" ||
        Judge(1, 2, [(null,2)]) != "missing" ||
        Observed(JsonNode.Parse("""{"x":{"status":"ambiguous","value":7}}""")!, "x") is not null)
        throw new Exception("Invalid score matching");
    Console.WriteLine("OK · repeated samples, ambiguous scores, sides, missing values, abstention");
    return;
}
if (args.Length != 2) throw new ArgumentException("Alignment <artifact directory> <result path>");
var root = args[0];
var reportFile = Path.Combine(root,"bench","report.json");
var replayFile = Path.Combine(root,"replay.json");
var phaseFile = Path.Combine(root,"replay-hud.json");
var report = Read(reportFile);
var game = Read(replayFile);
var phases = Read(phaseFile);
if ((string?)game["schema"] != "dota2-harness.replay.v1" ||
    (string?)phases["schema"] != "dota2-harness.replay-hud.v1" ||
    new[]{"matchId","sha256","gameBuild","ticksPerSecond","lastTick","hornTick"}.Any(k =>
        game[k] is null || !JsonNode.DeepEquals(game[k], phases[k])))
    throw new InvalidDataException("Replay mismatch");
int end = (int)phases["gameStates"]!.AsArray().First(r => (int)r!["state"]! == 6)!["tick"]!;
var roster = game["roster"]!.AsArray().Select(h => (int)h!["heroId"]!).ToHashSet();
var snapshots = game["snapshots"]!.AsArray().Where(s => (int)s!["tick"]! < end)
    .ToLookup(s => (int)Math.Floor((double)s!["seconds"]!));
var videos = new List<object>();
foreach (var video in report["videos"]!.AsArray()) {
    string view = (string)video!["view"]!;
    string prefix = view switch {"player" => "player.", "spectator" => "", _ => throw new InvalidDataException(view)};
    var occurrences = new Dictionary<int,int>();
    var verdicts = new List<string>();
    var rows = new List<object>();
    foreach (var row in video["rows"]!.AsArray()) {
        var fields = row!["candidate"]!["fields"]!;
        int? seconds = Observed(fields,"game.clock");
        int? radiant = Observed(fields,prefix+"radiant.score"), dire = Observed(fields,prefix+"dire.score");
        var hero = Observed(fields,"selected.hero_id");
        var ids = fields.AsObject().Select(pair=>pair.Key)
            .Where(k=>k.StartsWith("roster.",StringComparison.Ordinal)&&k.EndsWith(".hero_id",StringComparison.Ordinal))
            .Select(k=>Observed(fields,k)).Append(hero).OfType<int>().Where(id=>id>0).Distinct().Order().ToArray();
        foreach (int id in ids) occurrences[id] = occurrences.GetValueOrDefault(id)+1;
        var matches = (seconds is int sec ? snapshots[sec] : []).Select(s=>new {
            tick=(int)s!["tick"]!, radiant=(int?)s["radiant"], dire=(int?)s["dire"]
        }).ToArray();
        var verdict = seconds is null ? "noClock" : Judge(radiant,dire,matches.Select(x=>(x.radiant,x.dire)).ToArray());
        verdicts.Add(verdict);
        rows.Add(new {frame=(int)row["frame"]!, seconds, radiant, dire, hero, ids,
            inRoster=ids.Where(roster.Contains), matches, verdict});
    }
    var repeated=occurrences.Where(p=>p.Value>=2).OrderByDescending(p=>p.Value).ThenBy(p=>p.Key)
        .Select(p=>new {id=p.Key, frames=p.Value, inRoster=roster.Contains(p.Key)}).ToArray();
    videos.Add(new {view,videoHash=(string)video["videoHash"]!,profileHash=(string)video["candidateHash"]!,
        rows, repeated, totals=verdicts.GroupBy(v=>v).ToDictionary(v=>v.Key,v=>v.Count())});
    Console.WriteLine($"{view} · {string.Join(", ",verdicts.GroupBy(v=>v).Select(v=>$"{v.Key} {v.Count()}"))} · {repeated.Count(p=>p.inRoster)}/{repeated.Length} repeated IDs in roster");
}
var result = new {schema=1,matchId=(string)game["matchId"]!,sha256=(string)game["sha256"]!,end,
    reportSha256=Digest(reportFile),replaySha256=Digest(replayFile),phasesSha256=Digest(phaseFile),videos};
File.WriteAllBytes(args[1],JsonSerializer.SerializeToUtf8Bytes(result));
