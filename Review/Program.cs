using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class Program
{
    record Field(string status, JsonNode? value, double? score, JsonNode? box);
    record Observation(string? layout, string status, Dictionary<string,Field> fields);
    record Frame(int frame, Observation original, Observation candidate);

    static JsonElement Read(string file)
    {
        using var doc=JsonDocument.Parse(File.ReadAllText(file));
        return doc.RootElement.Clone();
    }
    static string Hash(string file)
    {
        using var stream=File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
    static void Require(bool ok,string reason)
    {
        if(!ok)throw new InvalidDataException(reason);
    }
    static Observation Analyze(string path)
    {
        var data=Read(path);
        var fields=new Dictionary<string,Field>();
        foreach(var f in data.GetProperty("dense_fields").EnumerateArray()){
            string id=f.GetProperty("id").GetString()!;
            // Do not publish names of account holders or the raw OCR text.
            if(id=="selected.player_name")continue;
            string status=f.GetProperty("status").GetString()!;
            var box=f.GetProperty("bounds");
            fields.Add(id,new(status,
                status=="observed"?JsonNode.Parse(f.GetProperty("value").GetRawText()):null,
                f.TryGetProperty("score",out var score)&&score.ValueKind==JsonValueKind.Number?score.GetDouble():null,
                box.ValueKind==JsonValueKind.Object?JsonNode.Parse(box.GetRawText()):null));
        }
        Require(fields.ContainsKey("game.clock"),"Missing dense fields");
        return new(data.GetProperty("layout_id").GetString(),data.GetProperty("layout_status").GetString()!,fields);
    }
    static object Summary(IEnumerable<Observation> source,string view)
    {
        var rows=source.ToArray();
        bool Hit(Observation row,string id)=>row.fields.TryGetValue(id,out var f)&&f.status=="observed"&&f.value!=null;
        string prefix=view=="player"?"player.":"";
        return new {
            recognized=rows.Count(o=>o.status=="observed"&&o.layout==view),
            other=rows.Count(o=>o.status=="observed"&&o.layout!=view),
            clock=rows.Count(o=>Hit(o,"game.clock")),
            score=rows.Count(o=>Hit(o,prefix+"radiant.score")&&Hit(o,prefix+"dire.score")),
            hero=rows.Count(o=>Hit(o,"selected.hero_id")),
            life=rows.Count(o=>Hit(o,"selected.health.current")&&Hit(o,"selected.health.max")),
            mana=rows.Count(o=>Hit(o,"selected.mana.current")&&Hit(o,"selected.mana.max"))};
    }
    static void Publish(string player,string spectator,string layers,string dest)
    {
        var sam=Read(Path.Combine(layers,"sam3.json"));
        Require(sam.GetProperty("independent").GetBoolean(),"Different matches must not be compared.");
        int count=sam.GetProperty("frames").GetInt32();
        double fps=sam.GetProperty("fps").GetDouble();
        Require(count==1800&&fps==60,"Expected 30s @ 60 Hz");
        var samples=sam.GetProperty("samples").EnumerateArray().ToArray();
        Require(samples.Select(r=>r[0].GetInt32()).SequenceEqual(Enumerable.Range(0,90).Select(i=>i*20).Append(1799)),"Incomplete SAM 3 clock");
        Require(samples.All(r=>r[3].EnumerateArray().All(c=>c[2].ValueKind==JsonValueKind.Null)),"Unexpected cross-match IoU");
        var videos=new List<object>();
        var files=new List<(string source,string name,string hash)>();
        string[] dirs=[player,spectator];
        for(int i=0;i<dirs.Length;i++){
            string dir=dirs[i],view=i==0?"player":"spectator";
            var meta=Read(Path.Combine(dir,"source.json"));
            string video=Path.Combine(dir,"clip.mp4"),mask=Path.Combine(layers,i==0?"masks-a.webm":"masks-b.webm");
            var videoHash=Hash(video);
            var layerHash=Hash(mask);
            Require(meta.GetProperty("view").GetString()==view&&videoHash==meta.GetProperty("clipHash").GetString()!.ToLowerInvariant()
                &&videoHash==sam.GetProperty("sha256")[i].GetString(),"Mismatched video and masks");
            var rows=meta.GetProperty("samples").EnumerateArray().Select(n=>{
                int frame=n.GetInt32();
                var baseline=Analyze(Path.Combine(dir,$"{frame}.json"));
                var candidate=Analyze(Path.Combine(dir,$"{frame}.alt.json"));
                Require(baseline.fields.Keys.SequenceEqual(candidate.fields.Keys),"Mismatched HelenUI fields");
                return new Frame(frame,baseline,candidate);
            }).ToArray();
            Require(rows.First().frame==0&&rows.Last().frame==count-1&&rows.Zip(rows.Skip(1)).All(p=>p.First.frame<p.Second.frame),"Invalid HUD timeline");
            var coverage=samples.Select(r=>new {frame=r[0].GetInt32(),areas=r[3].EnumerateArray().Select(c=>c[i].GetDouble()).ToArray()}).ToArray();
            videos.Add(new {view,meta,videoHash,layerHash,candidateHash=Hash(Path.Combine(dir,"candidate.json")),
                original=Summary(rows.Select(r=>r.original),view),candidate=Summary(rows.Select(r=>r.candidate),view),rows,coverage});
            files.Add((video,view+".mp4",videoHash));
            files.Add((mask,view+".webm",layerHash));
        }
        var profile=Read(Path.Combine(player,"candidate.json"));
        var lookup=profile.GetProperty("dense_recognition").GetProperty("graphs").EnumerateArray()
            .SelectMany(g=>g.GetProperty("nodes").EnumerateArray())
            .Single(n=>n.GetProperty("id").GetString()=="hero_id"&&n.GetProperty("operation").GetString()=="lookup")
            .GetProperty("table");
        var heroNames=lookup.EnumerateObject().GroupBy(p=>p.Value.GetInt32()).ToDictionary(g=>g.Key,g=>g.First().Name);
        var report=new {fps,count,concepts=sam.GetProperty("classes"),heroNames,videos};
        Directory.CreateDirectory(dest);
        foreach(var f in files){
            string target=Path.Combine(dest,f.name);
            if(!File.Exists(target))File.Copy(f.source,target);
            Require(Hash(target)==f.hash,"Use a new publication directory for changed media.");
        }
        File.WriteAllText(Path.Combine(dest,"report.json"),JsonSerializer.Serialize(report));
        File.Copy(Path.Combine(layers,"sam3.json"),Path.Combine(dest,"sam3.json"),true);
        Console.WriteLine($"Published {videos.Count} independent VODs, {samples.Length} SAM samples per video.");
    }
    public static int Main(string[] args)
    {
        try {
            if(args.Length!=4)throw new ArgumentException("Review <player> <spectator> <layers> <destination>");
            Publish(args[0],args[1],args[2],args[3]);
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
