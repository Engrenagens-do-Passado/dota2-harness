using System.Numerics;
using System.Text.Json;
using Heldota.Player.Authoring;

namespace Heldota.Replay3D;

record Hero(int Id,int Slot,string Name,int Team,Vector3 Point,bool RecordedZ,int Hp,int MaxHp,bool Alive,int Level);
record Sample(int Tick,Hero[] Heroes);

sealed class Match
{
    public string Id {get;}
    public int Horn {get;}
    public int Hz {get;}
    public int End {get;}
    readonly Sample[] timeline;
    readonly int[] ticks;
    readonly HashSet<int> ids;

    public Match(string root,string id)
    {
        string file=id=="9059855376"?Path.Combine(root,"replay.json"):Path.Combine(root,"matches",id,"replay.json");
        using var doc=JsonDocument.Parse(File.ReadAllBytes(file));
        var data=doc.RootElement;
        if(data.GetProperty("matchId").GetString()!=id||data.GetProperty("schema").GetString()!="dota2-harness.replay.v1")
            throw new InvalidDataException("Replay mismatch");
        Id=id;
        Horn=data.GetProperty("hornTick").GetInt32();
        Hz=data.GetProperty("ticksPerSecond").GetInt32();
        End=data.GetProperty("lastTick").GetInt32();
        var roster=data.GetProperty("roster").EnumerateArray().Select((h,i)=>new{
            Id=h.GetProperty("heroId").GetInt32(),Slot=i+1,
            Name=h.GetProperty("name").GetString()!.Replace('_',' ').ToUpperInvariant(),Team=h.GetProperty("team").GetInt32()
        }).ToDictionary(h=>h.Id);
        ids=roster.Keys.ToHashSet();
        var heights=new Dictionary<(int,int),float>();
        string extra=Path.Combine(Path.GetDirectoryName(file)!,"replay-z.json");
        if(File.Exists(extra)){
            using var heightData=JsonDocument.Parse(File.ReadAllBytes(extra));
            var z=heightData.RootElement;
            if(z.GetProperty("matchId").GetString()!=id||z.GetProperty("sha256").GetString()!=data.GetProperty("sha256").GetString())
                throw new InvalidDataException("Height track mismatch");
            foreach(var row in z.GetProperty("frames").EnumerateArray())
                heights.Add((row[0].GetInt32(),row[1].GetInt32()),row[2].GetSingle());
        }
        Hero Read(JsonElement row,int tick){
            int hero=row[0].GetInt32();
            var entry=roster[hero];
            bool recorded=heights.TryGetValue((tick,hero),out float z);
            var point=MapCoordinates.FromSource(new(row[1].GetSingle(),row[2].GetSingle(),z));
            return new(hero,entry.Slot,entry.Name,entry.Team,point,recorded,row[3].GetInt32(),row[4].GetInt32(),row[5].GetBoolean(),row[6].GetInt32());
        }
        timeline=data.GetProperty("snapshots").EnumerateArray().Select(s=>{
            var tick=s.GetProperty("tick").GetInt32();
            return new Sample(tick,s.GetProperty("heroes").EnumerateArray().Select(h=>Read(h,tick)).ToArray());
        }).ToArray();
        ticks=timeline.Select(s=>s.Tick).ToArray();
        if(Hz<=0||timeline.Length==0||!ticks.SequenceEqual(ticks.Distinct().Order()))throw new InvalidDataException("Replay clock");
    }

    public bool Valid(int tick,int hero)=>tick>=0&&tick<=End&&(hero==0||ids.Contains(hero));

    // Blend nearby XY samples only. Never interpolate stats, death, respawn or large jumps.
    public Hero[] At(int tick)
    {
        int i=Array.BinarySearch(ticks,tick);
        if(i>=0)return timeline[i].Heroes;
        int next=~i;
        if(next==0)return [];
        var prev=timeline[next-1];
        if(next>=timeline.Length||ticks[next]-prev.Tick>Hz)return prev.Heroes;
        float f=(tick-prev.Tick)/(float)(ticks[next]-prev.Tick);
        float max=MapCoordinates.SourceUnitMeters*(96+620f*(ticks[next]-prev.Tick)/Hz);
        return prev.Heroes.Select(a=>{
            var b=Array.Find(timeline[next].Heroes,x=>x.Id==a.Id);
            if(!a.Alive||b is not {Alive:true}||a.RecordedZ!=b.RecordedZ||Vector3.Distance(a.Point,b.Point)>max)return a;
            return a with{Point=Vector3.Lerp(a.Point,b.Point,f)};
        }).ToArray();
    }
}
