using System.Diagnostics;
using System.Numerics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Heldota.Player.Authoring;

namespace Heldota.Replay3D;

sealed partial class Arena
{
    readonly List<Entity> pins=[];
    Entity? overlay;
    readonly CameraComponent annotationLens=new(){CameraDrawOrder=1,LayerMask=2,Viewport=new(0,0,1,1),
        FieldOfView=.8f,NearPlaneDistance=.5f,FarPlaneDistance=1500,
        ClearSettings=new CameraClearSettings(false,new(0,0,0,1),true,1,false,0)};
    readonly Color radiant=Color.FromArgb(78,255,194),dire=Color.FromArgb(255,104,117);
    readonly Color focus=Color.FromArgb(255,218,102);
    readonly Terrain ground=new();
    const int Mid=Dx.Size/2;
    readonly Font title=new("Segoe UI",19,FontStyle.Bold,GraphicsUnit.Pixel);
    readonly Font label=new("Consolas",18,FontStyle.Bold,GraphicsUnit.Pixel);
    readonly Font overview=new("Consolas",22,FontStyle.Bold,GraphicsUnit.Pixel);

    void CreatePins()
    {
        release.Push(title.Dispose);release.Push(label.Dispose);release.Push(overview.Dispose);
        overlay=Node("Heldota.Telemetry",2);
        overlay.AddComponent(annotationLens);
        overlay.InitializeHierarchy();
        // A faceted beacon for each tracked slot. Render in a second pass so tree canopies
        // cannot hide a player's recorded XY when the demo lacks a height channel.
        const int sides=8;
        List<float3> vertices=[];
        List<uint> triangles=[];
        for(int i=0;i<sides;i++){
            float a=i*MathF.Tau/sides;
            vertices.Add(new(MathF.Cos(a),1.3f,MathF.Sin(a)));
            uint next=(uint)((i+1)%sides);
            triangles.AddRange([(uint)i,next,sides,next,(uint)i,sides+1]);
        }
        vertices.Add(new(0,0,0));vertices.Add(new(0,2.1f,0));
        using var data=new ModelAsset{Positions=vertices.ToArray(),Normals=vertices.Select(v=>new float3(v.X,1,v.Z)).ToArray(),
            TexCoords=new float2[vertices.Count],Indices32=triangles.ToArray(),
            Submeshes=[new(){MaterialSlotName="team",IndexStart=0,IndexCount=triangles.Count}]};
        var mesh=Upload(data);
        foreach(var color in new[]{radiant,dire,focus,Color.SlateGray}){
            var mat=new RuntimeMaterial{LightingModel=RuntimeMaterialLightingModel.Unlit};
            release.Push(mat.Dispose);mat.RenderState.CullMode=MaterialCullMode.None;
            dx.SetBaseColor(mat,new(color.R/255f,color.G/255f,color.B/255f,1));
            for(int i=0;i<10;i++){
                var node=Node($"Replay.Pin.{pins.Count}",2);
                node.AddComponent(new MeshComponent{Model=mesh,Materials=[mat]});
                node.InitializeHierarchy();node.Enabled=false;pins.Add(node);
            }
        }
    }

    public (byte[] Pixels,Action<Graphics> Labels) Draw(Match match,int tick,int hero,int zoom)
    {
        if(overlay==null)CreatePins();
        var heroes=match.At(tick).Select(h=>h.RecordedZ?h:h with{Point=h.Point with{Y=ground.At(h.Point)}}).ToArray();
        var following=heroes.FirstOrDefault(h=>h.Id==hero);
        bool wide=following==null;
        var center=following?.Point??new Vector3(0,5,0);
        // Local client camera presets. See CAMERA-CPP.md. Square viewport uses the
        // base field of view directly. Camera focus is derived from hero telemetry.
        const float rad=MathF.PI/180;
        var (units,pitch,degrees)=zoom switch{
            2=>(2600f,60f,55f), // team spectator
            3=>(1134f,38f,45f), // minimum zoom parameter
            _=>(1200f,60f,70f)  // regular camera
        };
        float distance=wide?573f:units*MapCoordinates.SourceUnitMeters;
        float elevation=wide?1.53f:pitch*rad;
        float fov=wide?.8f:degrees*rad;
        annotationLens.FieldOfView=lens.FieldOfView=fov;
        float focal=Mid/MathF.Tan(fov/2);
        camera.ElevationRadians=elevation;
        camera.Distance=distance;
        camera.Target=new(center.X,center.Y,center.Z);
        overlay!.LocalPosition=camera.CameraPosition;
        float4.CreateFromYawPitchRoll(camera.YawRadians,-elevation,0,out var orientation);
        overlay.LocalOrientation=orientation;
        foreach(var pin in pins)pin.Enabled=false;
        for(int i=0;i<heroes.Length;i++){
            Hero h=heroes[i];
            int group=!h.Alive?3:h.Id==hero?2:h.Team==2?0:1;
            var pin=pins[group*10+i];
            pin.LocalPosition=new(h.Point.X,h.Point.Y,h.Point.Z);
            pin.LocalScale=float3.One*(distance*(wide?8f:11f)/focal);
            pin.Enabled=true;
        }
        dx.Pixels=null;
        var clock=Stopwatch.StartNew();
        core.Update(1d/match.Hz);core.Draw();
        double fps=1/clock.Elapsed.TotalSeconds;
        return(dx.Pixels??throw new InvalidOperationException("DX9 readback missing"),g=>{
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            using var panel=new SolidBrush(Color.FromArgb(219,6,16,25));
            List<RectangleF> occupied=[];
            List<Action> captions=[];
            PointF Project(Hero h){
                var delta=h.Point-center;
                float depth=distance+delta.X*MathF.Cos(elevation)-delta.Y*MathF.Sin(elevation);
                if(depth<=.5f)return new(-100,-100);
                float project=focal/depth;
                return new(Mid+delta.Z*project,Mid-(delta.X*MathF.Sin(elevation)+delta.Y*MathF.Cos(elevation))*project);
            }
            var visible=heroes.Select(h=>(h,pos:Project(h))).Where(e=>e.pos.X>=0&&e.pos.Y>=0&&e.pos.X<=Dx.Size&&e.pos.Y<=Dx.Size)
                .OrderByDescending(e=>e.h.Id==hero).ToList();
            foreach(var entry in visible)occupied.Add(new(entry.pos.X-12,entry.pos.Y-18,24,28));
            foreach(var (h,pos) in visible){
                float x=pos.X,y=pos.Y;
                var color=h.Team==2?radiant:dire;
                using var brush=new SolidBrush(!h.Alive?Color.Silver:color);
                using var pen=new Pen(h.Id==hero?focus:brush.Color,h.Id==hero?3:1.7f);
                int radius=wide?7:12;
                g.DrawEllipse(pen,x-radius,y-radius*.66f,2*radius,1.32f*radius);
                string text=wide?h.Slot.ToString():$"{h.Name}   {h.Level}";
                if(!h.Alive)text+=" ×";
                Font font=wide?overview:title;
                float w=g.MeasureString(text,font).Width+12,ht=wide?29:35;
                float left=Math.Clamp(x-w/2,2,Dx.Size-w-2);
                var box=new RectangleF(left,0,w,ht);
                for(int i=0;i<48;i++){
                    float dy=i/2*(ht+4);
                    box.Y=i%2==0?y-ht-radius*2-4-dy:y+radius+5+dy;
                    if(box.Top>=40&&box.Bottom<=Dx.Size-40&&!occupied.Any(r=>r.IntersectsWith(box)))break;
                    if(i==47)box.Y=Math.Clamp(y-ht-radius*2-4,40,Dx.Size-40-ht);
                }
                occupied.Add(box);
                g.DrawLine(pen,x,y-4,box.Left+w/2,box.Top+ht/2);
                captions.Add(()=>{
                    using var ink=new SolidBrush(h.Alive?color:Color.Silver);
                    g.FillRectangle(panel,box);
                    g.DrawString(text,font,ink,box.X+6,box.Y+1);
                    if(!wide&&h.Alive&&h.MaxHp>0)
                        g.FillRectangle(ink,box.X+5,box.Bottom-6,(w-10)*Math.Clamp((float)h.Hp/h.MaxHp,0,1),3);
                });
            }
            foreach(var caption in captions)caption();
            void Badge(string s,int y,bool right=false){
                float width=g.MeasureString(s,label).Width+18;
                float x=right?Dx.Size-8-width:8;
                g.FillRectangle(panel,x,y,width,26);g.DrawString(s,label,Brushes.White,x+9,y+4);
            }
            Badge($"DX9   {fps:0} FPS RENDER",8);
            Badge(dx.AdapterName,8,true);
            string axes=heroes.Length==0?"—":heroes.All(h=>h.RecordedZ)?"XYZ":"XY";
            Badge($"TICK {tick}   /   {match.Id}   /   {axes}",Dx.Size-34);
            Badge(wide?"MAPA  /  Nº NA TABELA":"SEGUIR  /  "+following!.Name,Dx.Size-34,true);
        });
    }
}
