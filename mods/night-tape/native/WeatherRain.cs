using System;
using UnityEngine;
using Vec=System.Numerics.Vector3;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

internal sealed partial class HarunaWeather
{
    private Vec? priorLocal;
    private Vec motion;
    private Mesh splashes;
    private Il2CppStructArray<Vector3> impactPoints;
    private readonly System.Random scatter=new(681);
    private readonly float[] born=new float[64];
    private readonly Vec[] centers=new Vec[64], slopes=new Vec[64];
    private readonly Vec[] rebound=new Vec[192];
    private readonly float[] widths=new float[192];
    private int cursor;
    private float nextDrop;

    private void WaterMask(Material mat,bool impact,bool mist=false)
    {
        mat.SetFloat(Id("_Surface"),1);
        mat.SetFloat(Id("_SrcBlend"),5);
        mat.SetFloat(Id("_DstBlend"),10);
        mat.SetFloat(Id("_ZWrite"),0);
        mat.renderQueue=impact?2999:2998;
        Enable(mat,"_SURFACE_TYPE_TRANSPARENT");
        var tex=Keep(new Texture2D(64,64,(TextureFormat)TextureFormat.RGBA32,false,false));
        var pixels=new Color32[4096];
        for(int i=0;i<4096;i++)
        {
            float x=(i%64-31.5f)/32, y=(i/64-31.5f)/32;
            float radius=MathF.Sqrt(x*x+y*y);
            float a=impact ? MathF.Exp(-3.8f*radius*radius)*Math.Clamp((1-radius)*5,0,1)
                : mist ? MathF.Exp(-2.6f*radius*radius)*Math.Clamp((1-radius)*4,0,1)
                : Math.Clamp((.96f-radius)*3,0,1);
            pixels[i]=new Color32(255,255,255,(byte)(a*255));
        }
        tex.SetPixels32(pixels);
        tex.Apply(false,true);
        mat.SetTexture(Id("_BaseMap"),tex);
    }

    private void PreparePools()
    {
        surface.color=new Color(.055f,.071f,.086f,.83f);
        WaterMask(surface,false);
    }

    private void CreateSplashes(Shader lit)
    {
        var mat=Keep(new Material(lit));
        mat.SetFloat(Id("_Cull"),0);
        mat.color=new Color(.42f,.48f,.53f,.36f);
        mat.SetFloat(Id("_Smoothness"),.08f);
        mat.SetFloat(Id("_SpecularHighlights"),0);
        mat.SetFloat(Id("_EnvironmentReflections"),0);
        WaterMask(mat,true);
        int[] tris=new int[1152];
        var uv=new Vector2[768];
        var normals=new Vector3[768];
        for(int i=0;i<192;i++)
        {
            int k=4*i;
            Array.Copy(new[]{k,k+1,k+2,k+2,k+1,k+3},0,tris,6*i,6);
            for(int j=0;j<4;j++) uv[k+j]=new Vector2(j>>1,j&1);
        }
        Array.Fill(normals,Vector3.up);
        Array.Fill(born,-100f);
        splashes=MakeMesh("Road rain impacts",mat,new Vector3[768],tris,out var root);
        root.SetParent(anchor,false);
        splashes.MarkDynamic();
        splashes.normals=normals;
        splashes.uv=uv;
        impactPoints=new Il2CppStructArray<Vector3>(768);
        nextDrop=Time.time;
        motion=Vec.Zero;
    }

    private void RainImpacts(Vector3 eye,Vector3 forward,Vec right,Vec up,float time)
    {
        forward.y=0;
        forward=forward.normalized;
        var side=Vector3.Cross(Vector3.up,forward);
        var shift=network.transform.position;
        int budget=4;
        float rate=.0001f*Read(0)*Read(11);
        if(rate<=0)nextDrop=time+.1f;
        while(time>=nextDrop && budget-->0)
        {
            nextDrop+=1/(145*rate);
            float distance=Math.Max(clearance,2)+scatter.NextSingle()*10;
            var q=eye+forward*distance+side*((scatter.NextSingle()-.5f)*distance*1.6f);
            if(!Physics.Raycast(q+Vector3.up*2,Vector3.down,out var hit,9,(1<<15)|(1<<17),
                (QueryTriggerInteraction)QueryTriggerInteraction.Ignore) || hit.normal.y<.85f) continue;
            var pos=hit.point-shift;
            var n=hit.normal;
            centers[cursor]=new Vec(pos.x,pos.y+.003f,pos.z);
            slopes[cursor]=new Vec(-n.x/n.y,0,-n.z/n.y);
            float angle=6.283185f*scatter.NextSingle();
            for(int j=0;j<3;j++){
                int index=3*cursor+j;
                angle+=1.55f+scatter.NextSingle();
                float speed=.09f+.24f*scatter.NextSingle();
                rebound[index]=new Vec(speed*MathF.Cos(angle),.27f+.39f*scatter.NextSingle(),speed*MathF.Sin(angle));
                widths[index]=.004f+.006f*scatter.NextSingle();
            }
            born[cursor]=time;
            cursor=(cursor+1)%64;
        }
        if(nextDrop<time)nextDrop=time;
        var buffer=System.Runtime.InteropServices.MemoryMarshal.Cast<Vector3,Vec>(impactPoints.AsSpan());
        var offset=new Vec(shift.x-eye.x,shift.y-eye.y,shift.z-eye.z);
        for(int i=0;i<192;i++)
        {
            int hit=i/3,k=i*4;
            float age=time-born[hit];
            var v=rebound[i];
            float height=age*(v.Y-4.905f*age);
            if(rate<=0 || age<0 || height<0){buffer.Slice(k,4).Clear();continue;}
            var c=centers[hit]+offset+v*age;
            c.Y+=age*(Vec.Dot(slopes[hit],v)-4.905f*age);
            float radius=widths[i]*Math.Clamp((v.Y-4.905f*age)*6,0,1);
            var x=right*radius;
            var y=up*(radius*(1+MathF.Abs(v.Y-9.81f*age)));
            buffer[k]=c-x-y; buffer[k+1]=c-x+y;
            buffer[k+2]=c+x-y; buffer[k+3]=c+x+y;
        }
        splashes.vertices=impactPoints;
        splashes.bounds=new Bounds(Vector3.zero,new Vector3(66,24,66));
    }
}
