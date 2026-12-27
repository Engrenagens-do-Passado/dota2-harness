using System.Text.Json;
using System.Text.RegularExpressions;
using Heldota.EventLog;
using Heldota.Viewer;

namespace Dota2.Replay;

internal static class CommonHeroes
{
    // Only the final hero key leaves this in-memory join. No player identifiers,
    // names, nicknames, or hashes derived from a participant are serialized.
    static ulong Integer(EntityState entity,string key)
    {
        if (!entity.Props.TryGetValue(key,out var v)) return 0;
        return v.Kind switch { LogValueKind.Uint => v.Unsigned, LogValueKind.Int when v.Integer > 0 => (ulong)v.Integer, _ => 0 };
    }

    static Dictionary<ulong,int> Roster(GameState state,string id)
    {
        var resource = state.Entities.Values.Single(e => e.Class=="CDOTA_PlayerResource");
        var result = new Dictionary<ulong,int>();
        var cards = HeroCards.Read(state).ToDictionary(card=>card.EntityId);
        int idsPlayer=0,idsTeam=0;
        foreach (var (key,value) in resource.Props)
        {
            if (!key.StartsWith("m_vecPlayerTeamData.",StringComparison.Ordinal) ||
                !key.EndsWith(".m_hSelectedHero",StringComparison.Ordinal) ||
                value.Kind != LogValueKind.Ref || !cards.TryGetValue(value.Unsigned,out var card)) continue;
            string index = key.Split('.')[1];
            string owner = "m_vecPlayerTeamData."+index+".";
            var slot = resource.Props[owner+"m_iTeamSlot"];
            long teamSlot = slot.Kind switch {LogValueKind.Uint => checked((long)slot.Unsigned),
                LogValueKind.Int => slot.Integer,_=> -1};
            if (teamSlot is <0 or >4 || card.Team is not (2 or 3) ||
                Integer(resource,owner+"m_nSelectedHeroID") != (ulong)card.HeroId)
                throw new InvalidDataException("Unverified hero owner");
            var data = state.Entities.Values.Single(e => e.Class==(card.Team==2?"CDOTA_DataRadiant":"CDOTA_DataDire"));
            var player = Integer(resource,$"m_vecPlayerData.{index}.m_iPlayerSteamID");
            var team = Integer(data,$"m_vecDataTeam.{teamSlot:D4}.m_iPlayerSteamID");
            if (player>0) idsPlayer++;
            if (team>0) idsTeam++;
            if (card.HeroId==150)
            {
                var className=state.Entities[value.Unsigned].Class;
                if (Regex.IsMatch(className,@"\ACDOTA_Unit_Hero_[a-zA-Z0-9_]+\z"))
                    Console.WriteLine($"{id} tick {state.Tick} hero 150: {className}");
            }
            if (player==0 || player!=team || !result.TryAdd(player,card.HeroId)) continue;
        }
        Console.WriteLine($"{id} tick {state.Tick}: {cards.Count} heroes, {idsPlayer} resource, {idsTeam} team, {result.Count} cross-checked");
        return result;
    }

    internal static int Run(string logs,string matches)
    {
        var files=Directory.GetFiles(logs,"915*.hlog").Where(f=>Regex.IsMatch(Path.GetFileName(f),@"\A915[0-9]{7}\.hlog\z")).Order().ToArray();
        if (files.Length!=8) throw new InvalidDataException("Expected exactly eight 915 logs");
        var rosters=new List<(string id,string sha256,Dictionary<ulong,int> heroes)>();
        foreach(var file in files)
        {
            using var log=HlogReader.Open(file);
            string id=Path.GetFileNameWithoutExtension(file),sha256=Convert.ToHexStringLower(log.Meta.ReplaySha256);
            using var timeline=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(matches,id,"replay.json")));
            var root=timeline.RootElement;
            if (log.Meta.MatchId.ToString()!=id || root.GetProperty("matchId").GetString()!=id ||
                sha256!=root.GetProperty("sha256").GetString()) throw new InvalidDataException("Demo metadata mismatch");
            uint horn=root.GetProperty("hornTick").GetUInt32();
            var first=Roster(StateMaterializer.At(log,horn),id);
            var second=Roster(StateMaterializer.At(log,horn+900),id);
            if (first.Count!=10 || second.Count!=10 || !first.All(kv=>second.GetValueOrDefault(kv.Key)==kv.Value) ||
                !first.Values.ToHashSet().SetEquals(root.GetProperty("roster").EnumerateArray().Select(x=>x.GetProperty("heroId").GetInt32())))
                continue;
            rosters.Add((id,sha256,first));
        }
        if (rosters.Count!=8) { Console.WriteLine("Incomplete roster confirmation. No output.");return 2; }
        var common=rosters[0].heroes.Keys.ToHashSet();
        foreach(var r in rosters.Skip(1)) common.IntersectWith(r.heroes.Keys);
        Console.WriteLine($"{common.Count} participants shared between all eight demos");
        if(common.Count!=1)return 3;
        var only=common.Single();
        var data=rosters.Select(r=>new {r.id,heroId=r.heroes[only],r.sha256}).ToArray();
        byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(new {schema=1,matches=data});
        string target=Path.Combine(matches,"common-heroes.json");
        if(File.Exists(target) && !File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes))
            throw new InvalidDataException("Existing hero association differs");
        if(!File.Exists(target))File.WriteAllBytes(target,bytes);
        return 0;
    }
}
