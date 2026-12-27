using System.Numerics;

namespace Heldota.Replay3D;

// Samples exported ground in metres. No trees, roofs or spell effects.
// Only a visualization estimate until the replay provides recorded Z.
sealed class Terrain
{
    const int Offset=280;
    const int N=Offset*2+1;
    readonly float[,] heights=new float[N,N];

    public Terrain(){for(int x=0;x<N;x++)for(int z=0;z<N;z++)heights[x,z]=float.NaN;}
    public void Import(ModelAsset model)
    {
        foreach(var part in model.Submeshes){
            string name=part.MaterialSlotName;
            if(!name.Contains("-mod_radiant_")&&!name.Contains("-mod_dire_")&&!name.Contains("-water_generic_"))continue;
            Vector3 Vertex(int n){
                var p=model.Positions[model.Indices32[n]];
                return new((float)p.X+Offset,(float)p.Y,(float)p.Z+Offset);
            }
            for(int k=part.IndexStart;k<part.IndexStart+part.IndexCount;k+=3){
                var a=Vertex(k);var b=Vertex(k+1);var c=Vertex(k+2);
                var min=Vector3.Max(Vector3.Zero,Vector3.Min(a,Vector3.Min(b,c)));
                var max=Vector3.Min(new(N-1),Vector3.Max(a,Vector3.Max(b,c)));
                var u=b-a;var v=c-a;
                float det=u.X*v.Z-u.Z*v.X;
                if(Math.Abs(det)<1e-5f)continue;
                for(int x=(int)MathF.Ceiling(min.X);x<=max.X;x++)
                for(int z=(int)MathF.Ceiling(min.Z);z<=max.Z;z++){
                    float s=((x-a.X)*v.Z-(z-a.Z)*v.X)/det;
                    float t=((z-a.Z)*u.X-(x-a.X)*u.Z)/det;
                    if(s<0||t<0||s+t>1)continue;
                    float y=a.Y+s*u.Y+t*v.Y;
                    if(float.IsNaN(heights[x,z])||y>heights[x,z])heights[x,z]=y;
                }
            }
        }
    }
    public float At(Vector3 p)
    {
        float total=0,weight=0;
        float u=p.X+Offset,v=p.Z+Offset;
        for(int x=(int)u-3;x<=(int)u+4;x++)
        for(int z=(int)v-3;z<=(int)v+4;z++){
            if((uint)x>=N||(uint)z>=N||float.IsNaN(heights[x,z]))continue;
            float w=Math.Max(0,13-(u-x)*(u-x)-(v-z)*(v-z));
            total+=w*heights[x,z];weight+=w;
        }
        return weight>0?total/weight:5;
    }
}
