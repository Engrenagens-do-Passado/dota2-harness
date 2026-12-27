using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Dota2.Replay;

internal static class Batch
{
    internal static int Run(string heldota,string replays,string work,string destination,int parallel)
    {
        if (parallel is <1 or >4 || !Path.GetFullPath(work).StartsWith(@"C:\sweet-temp\",StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Expected 1-4 workers in a Sweet Storage lease.");
        var preferred = Environment.GetEnvironmentVariable("HELDOTA_REPLAY_ID");
        var demos = Directory.GetFiles(replays,"915*.dem")
            .Where(f => Regex.IsMatch(Path.GetFileName(f),@"\A915[0-9]{7}\.dem\z"))
            .OrderByDescending(f => Path.GetFileNameWithoutExtension(f) == preferred)
            .ThenByDescending(f=>f,StringComparer.Ordinal).ToArray();
        if (demos.Length==0) throw new InvalidDataException("No local 915 demos.");
        var settings = JsonNode.Parse(File.ReadAllBytes(Path.Combine(heldota,"policy","default.json")))!;
        if ((string?)settings["default"]?["mode"] != "exact") throw new InvalidDataException("Review extraction policy");
        var rules = settings["rules"]!.AsArray();
        foreach (var item in rules.Where(r=>(string?)r?["prop"]=="m_flMana").ToArray()) rules.Remove(item);
        string policy=Path.Combine(work,"batch-policy.json");
        File.WriteAllText(policy,settings.ToJsonString());
        int errors=0;
        Parallel.ForEach(demos,new ParallelOptions{MaxDegreeOfParallelism=parallel},demo =>
        {
            string id=Path.GetFileNameWithoutExtension(demo);
            string prefix=Path.Combine(work,id);
            string log=prefix+".hlog";
            string folder=Path.Combine(destination,id);
            string step="extract";
            void Progress(string message)
            {
                string line=$"{DateTime.Now:HH:mm:ss} {id} {message}";
                Console.WriteLine(line);
                File.AppendAllText(prefix+".progress",line+Environment.NewLine);
            }
            void Publish(string source,string name)
            {
                Directory.CreateDirectory(folder);
                var output=Path.Combine(folder,name);
                if (!File.Exists(output)) File.Copy(source,output);
                if (!File.ReadAllBytes(source).AsSpan().SequenceEqual(File.ReadAllBytes(output)))
                    throw new IOException("Published result differs; refusing to replace " + output);
                Progress(name+" ready");
            }
            try
            {
                if (!File.Exists(log))
                {
                    Progress("extracting");
                    var psi=new ProcessStartInfo(Path.Combine(heldota,"artifacts","windows","heldota-replay.exe"))
                    {
                        UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true
                    };
                    foreach(string arg in new[]{"extract","--replay",demo,"--policy",policy,"--out",log})
                        psi.ArgumentList.Add(arg);
                    psi.Environment["GOMAXPROCS"]="3";
                    using var child=Process.Start(psi)??throw new IOException("Extractor did not start");
                    var errorsText=child.StandardError.ReadToEndAsync();
                    child.StandardOutput.BaseStream.CopyTo(Stream.Null);
                    child.WaitForExit();
                    if(child.ExitCode!=0)throw new InvalidDataException(errorsText.GetAwaiter().GetResult());
                }
                step="timeline";
                Progress("timeline");
                string timeline=prefix+".json";
                Program.Run(demo,log,Path.Combine(heldota,"assets","dota"),timeline);
                Publish(timeline,"replay.json");
                step="hud";
                HudExport.Run(demo,log,timeline,prefix+".hud.json");
                Publish(prefix+".hud.json","replay-hud.json");
                step="heights";
                HeightExport.Run(log,timeline,prefix+".z.json");
                Publish(prefix+".z.json","replay-z.json");
            }
            catch(Exception error)
            {
                Interlocked.Increment(ref errors);
                Progress(step+" failed: "+error.Message);
                File.WriteAllText(prefix+".error",error.ToString());
            }
        });
        return errors==0?0:1;
    }
}
