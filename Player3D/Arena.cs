using System.Drawing.Imaging;
using System.Text.Json;
using helengine.directx9;
using Heldota.Player;

namespace Heldota.Replay3D;

sealed class Dx : DirectX9Renderer3D
{
    public const int Size=800;
    ReplayReadback? reader;
    public byte[]? Pixels;
    protected override void OnUnpresentedFrame(DirectX9Surface surface)
        => (reader??=new ReplayReadback(surface,Size,Size)).Send(surface,data=>Pixels=data);
    public void Finish()=>reader?.Dispose();
}

sealed partial class Arena(Core core,Dx dx) : IDisposable
{
    readonly Stack<Action> release=new();
    readonly Dictionary<string,RuntimeTexture> textures=new();
    readonly MapCameraComponent camera=new(){YawRadians=-MathF.PI/2};
    readonly CameraComponent lens=new(){LayerMask=1,Viewport=new(0,0,1,1),FieldOfView=.8f,
        NearPlaneDistance=.5f,FarPlaneDistance=1500,
        ClearSettings=new CameraClearSettings(true,new(.034f,.054f,.074f,1),true,1,false,0)};
    Entity Node(string name,ushort layer=1)
    {
        var e=core.EntityFactory.Create(name);
        e.LayerMask=layer;
        e.InitComponents();e.InitChildren();
        e.LocalScale=float3.One;e.LocalOrientation=float4.Identity;
        release.Push(e.Dispose);
        return e;
    }

    unsafe RuntimeTexture LoadPng(string path)
    {
        if(textures.TryGetValue(path,out var existing))return existing;
        using var image=new Bitmap(path);
        int w=image.Width,h=image.Height;
        var data=image.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        using var raw=new TextureAsset{Width=checked((ushort)w),Height=checked((ushort)h),
            ColorFormat=TextureAssetColorFormat.Rgba32,Colors=new byte[checked(w*h*4)]};
        try {
            int k=0;
            for(int y=0;y<h;y++){
                byte* row=(byte*)data.Scan0+y*data.Stride;
                for(int x=0;x<w;x++,row+=4){
                    raw.Colors[k++]=row[2];raw.Colors[k++]=row[1];
                    raw.Colors[k++]=row[0];raw.Colors[k++]=row[3];
                }
            }
        } finally {image.UnlockBits(data);}
        var tex=core.RenderManager2D.BuildTextureFromRaw(raw);
        textures.Add(path,tex);
        release.Push(()=>core.RenderManager2D.ReleaseTexture(tex));
        return tex;
    }

    RuntimeMaterial Material(string root,JsonElement entry)
    {
        using var input=File.OpenRead(Path.Combine(root,entry.GetProperty("nativeMaterial").GetString()!));
        var fields=helengine.editor.MaterialAssetCommonSettingsDocumentBinarySerializer.Deserialize(input).Processor.FieldValues;
        var mat=new RuntimeMaterial {LightingModel=RuntimeMaterialLightingModel.MetalRoughPbr};
        mat.RenderState.CullMode=MaterialCullMode.None;
        release.Push(mat.Dispose);
        string name=entry.GetProperty("name").GetString()!;
        if(name.StartsWith("water_generic_") || name is "riverflow" or "water_flow"){
            mat.RenderState.BlendMode=MaterialBlendMode.AlphaBlend;
            mat.RenderState.DepthWriteEnabled=false;
            dx.SetBaseColor(mat,new(.12f,.45f,.56f,.48f));
        }else if(fields.TryGetValue("texture-id",out var path)&&path.Length>0){
            mat.SetPrimaryTexture(LoadPng(Path.Combine(root,path)));
            dx.EnableBinaryMask(mat);
            // The import has a single grayscale layer where Source combines several
            // terrain layers. Tint only these slots to keep both sides legible.
            if(name.StartsWith("mod_radiant_")||name.StartsWith("mod_dire_")){
                bool light=name.StartsWith("mod_radiant_"),pathway=name.Contains("path")||name.Contains("base");
                dx.SetBaseColor(mat,(light,pathway) switch{
                    (true,false)=>new(.38f,.57f,.35f,1),
                    (true,true)=>new(.68f,.64f,.49f,1),
                    (false,false)=>new(.38f,.32f,.38f,1),
                    _=>new(.59f,.49f,.49f,1)});
            }
        }else dx.SetBaseColor(mat,new(.35f,.38f,.4f,1));
        return mat;
    }

    // Exported submeshes are per prop. Pack their index ranges per material within each batch.
    static void Pack(ModelAsset model)
    {
        var indices=model.Indices32 is {Length:>0} src?src:Array.ConvertAll(model.Indices16,i=>(uint)i);
        var packed=new uint[indices.Length];
        var groups=new List<ModelSubmeshAsset>();
        int start=0;
        foreach(var group in model.Submeshes.GroupBy(part=>part.MaterialSlotName)){
            int first=start;
            foreach(var part in group){
                Array.Copy(indices,part.IndexStart,packed,start,part.IndexCount);
                start+=part.IndexCount;
            }
            groups.Add(new(){MaterialSlotName=group.Key,IndexStart=first,IndexCount=start-first});
        }
        if(start!=indices.Length)throw new InvalidDataException("Incomplete geometry");
        model.Indices16=null;model.Indices32=packed;model.Submeshes=groups.ToArray();
    }

    RuntimeModel Upload(ModelAsset model)
    {
        var min=model.Positions[0];var max=min;
        foreach(var v in model.Positions){min=float3.Min(min,v);max=float3.Max(max,v);}
        model.BoundsMin=min;model.BoundsMax=max;
        var mesh=dx.BuildModelFromRaw(model);
        release.Push(()=>dx.ReleaseModel(mesh));
        return mesh;
    }

    public void Load(string root)
    {
        var eye=Node("Heldota.MapCamera");
        eye.AddComponent(lens);
        eye.AddComponent(camera);
        eye.InitializeHierarchy();
        var light=Node("Heldota.MapSun");
        float4.CreateFromYawPitchRoll(.4f,-.9f,0,out var sun);
        light.LocalOrientation=sun;
        light.AddComponent(new DirectionalLightComponent{Intensity=2,Color=new float4(1,.97f,.9f,1),ShadowsEnabled=false});
        light.InitializeHierarchy();
        using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"maps/import-manifest.json")));
        var manifest=doc.RootElement;
        if(!manifest.GetProperty("geometryValid").GetBoolean())throw new InvalidDataException("Map geometry");
        var mats=manifest.GetProperty("materials").EnumerateArray()
            .ToDictionary(m=>m.GetProperty("importedName").GetString()!,m=>Material(root,m));
        int vertices=0,indices=0,ranges=0,draws=0;
        foreach(var batch in manifest.GetProperty("batches").EnumerateArray()){
            var name=batch.GetProperty("model").GetString()!;
            using var stream=File.OpenRead(Path.Combine(root,name));
            using var model=(ModelAsset)helengine.files.AssetSerializer.Deserialize(stream);
            ranges+=model.Submeshes.Length;
            Pack(model);
            ground.Import(model);
            draws+=model.Submeshes.Length;
            vertices+=model.Positions.Length;indices+=model.Indices32.Length;
            var mesh=Upload(model);
            var node=Node(name);
            node.AddComponent(new MeshComponent{Model=mesh,Materials=model.Submeshes.Select(s=>mats[s.MaterialSlotName]).ToArray()});
            node.InitializeHierarchy();
        }
        if(vertices!=manifest.GetProperty("vertexCount").GetInt32()||indices!=manifest.GetProperty("indexCount").GetInt32())
            throw new InvalidDataException("Map import totals");
        Console.Error.WriteLine($"{dx.AdapterName} | {vertices} vertices, {indices/3} triangles, {ranges} -> {draws} draw ranges, {textures.Count} textures.");
    }

    public void Dispose(){while(release.TryPop(out var action))action();}
}
