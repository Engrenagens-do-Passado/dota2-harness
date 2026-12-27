using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Heldota.Replay3D;

static class Program
{
    [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);
    [STAThread]
    static int Main()
    {
        SetErrorMode(3);
        try {
            using var output=new BinaryWriter(Console.OpenStandardOutput());
            Console.SetOut(Console.Error);
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            string root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,".."));
            string assets=Path.Combine(root,"heldota");
            using var window=new Form{ClientSize=new(Dx.Size,Dx.Size),ShowInTaskbar=false,AutoScaleMode=AutoScaleMode.None};
            using var core=new Core(new CoreInitializationOptions{ContentStreamSource=new HostFileSystemContentStreamSource(assets)});
            var dx=new Dx{Visible=false,FrustumCullingEnabled=true};
            var input=new InputBackendWindows(window.Handle){ReceiveInputInBackground=false};
            dx.AddWindow(window.Handle,Dx.Size,Dx.Size);
            core.Initialize(dx,dx.Render2D,input,new PlatformInfo("windows","1"));
            try{
                using var arena=new Arena(core,dx);
                arena.Load(assets);
                Match? match=null;
                using var encoded=new MemoryStream();
                using var quality=new EncoderParameters(1);
                quality.Param[0]=new EncoderParameter(Encoder.Quality,88L);
                var codec=ImageCodecInfo.GetImageEncoders().Single(c=>c.FormatID==ImageFormat.Jpeg.Guid);
                while(Console.ReadLine() is string line){
                    Application.DoEvents();
                    var p=line.Split(' ');
                    if(p.Length!=4||p[0].Length is <6 or >20||!p[0].All(char.IsAsciiDigit)||
                        !int.TryParse(p[1],out int tick)||!int.TryParse(p[2],out int hero)||
                        !int.TryParse(p[3],out int zoom)||zoom is <1 or >3){
                        output.Write(0);output.Flush();continue;
                    }
                    if(match?.Id!=p[0])match=new Match(root,p[0]);
                    if(!match.Valid(tick,hero)){output.Write(0);output.Flush();continue;}
                    var frame=arena.Draw(match,tick,hero,zoom);
                    encoded.SetLength(0);
                    Encode(frame.Pixels,frame.Labels,encoded,codec,quality);
                    output.Write((int)encoded.Length);
                    output.Write(encoded.GetBuffer(),0,(int)encoded.Length);
                    output.Flush();
                }
            }finally{dx.Finish();}
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }

    static unsafe void Encode(byte[] pixels,Action<Graphics> labels,Stream encoded,ImageCodecInfo codec,EncoderParameters quality)
    {
        fixed(byte* ptr=pixels){
            using var bmp=new Bitmap(Dx.Size,Dx.Size,Dx.Size*4,PixelFormat.Format32bppArgb,(IntPtr)ptr);
            using(var g=Graphics.FromImage(bmp))labels(g);
            bmp.Save(encoded,codec,quality);
        }
    }
}
