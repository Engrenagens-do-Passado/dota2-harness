using RecognitionCli.Analysis;
using RecognitionCli.Analysis.Graphs;
using RecognitionCli.Analysis.Ocr;
using RecognitionCli.Config;
using System.Text.Json;

// Run the installed HelenUI clock graph without invoking the roster and inventory readers.
// Only the pixels of the current frame are available to the graph.
static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try {
            if(args.Length<3)throw new ArgumentException("Clock profile.json recognition-config.json file.png [...]");
            OpenCvSharp.Cv2.SetNumThreads(1);
            var config=new RecognitionCliConfigLoader().Load(args[1]);
            var project=new ProjectLoader().Load(args[0],config.CatalogManifestPath);
            var definition=project.DenseRecognition??throw new InvalidDataException("Missing dense profile");
            var field=definition.Fields.Single(f=>f.Id=="game.clock");
            var engine=new OcrPoolRunner(config.Ocr!.Engines!,new OcrEngineFactory());
            await engine.PrepareAsync();
            foreach(string file in args.Skip(2)){
                var session=new RecognitionGraphSession(definition,Path.GetFullPath(file),engine);
                using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var result=await session.ReadAsync(field,cancel.Token);
                if(result.GraphTrace!.FirstOrDefault(n=>n.Id=="frame")?.Status!="observed")
                    throw new InvalidDataException(result.GraphTrace!.First().Error);
                var trace=result.GraphTrace!.Select(n=>new{n.Id,n.Status,n.Text,n.Value,n.Score,n.Bounds,n.Error});
                Console.WriteLine(JsonSerializer.Serialize(new {
                    name=Path.GetFileNameWithoutExtension(file),result.Status,result.Value,result.Bounds,trace
                }));
            }
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
