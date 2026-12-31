using System;
using UnityEngine;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using static SnowPattern;
using V3=System.Numerics.Vector3;

// A fixed ring of short ground-conforming strips per wheel. Coordinates are
// relative to the same floating origin as the road network and the banks.
internal sealed partial class HarunaWeather
{
    const int Sections=256, Across=6, Stride=2*Across;
    sealed class Rut {
        internal Mesh mesh;
        internal Il2CppStructArray<Vector3> vertices;
        internal V3 point,axis,normal;
        internal bool valid;
        internal int tail;
    }
    Rut[] ruts;
    float sampleAfter;
    bool loggedRuts;
    private void PrepareRuts(Shader shader){
        var mat=Keep(new Material(shader));
        mat.SetFloat(Id("_Surface"),1);mat.SetFloat(Id("_SrcBlend"),5);
        mat.SetFloat(Id("_DstBlend"),10);mat.SetFloat(Id("_ZWrite"),0);
        mat.SetFloat(Id("_Cull"),0);mat.SetFloat(Id("_Smoothness"),.16f);
        mat.SetFloat(Id("_Metallic"),0);mat.renderQueue=2996;
        Enable(mat,"_SURFACE_TYPE_TRANSPARENT");
        mat.color=new Color(.59f,.62f,.68f,Math.Min(.94f,Read(11)*.0094f*MathF.Sqrt(Read(2)*.01f)));
        var px=new Color32[128*128];
        for(int y=0;y<128;y++)for(int x=0;x<128;x++){
            float t=(x+.5f)/64-1,a=Math.Abs(t);
            float tooth=Fade((MathF.Cos((y/128f*6-a*.83f)*6.283185f)-.08f)*2.2f);
            float grain=Field(x*.25f,y*.25f,32);
            float rim=Fade((a-.54f)*8);
            float value=48+27*tooth+22*grain+rim*136;
            float opacity=Fade((1-a)*5.5f)*(.84f+.16f*grain);
            px[y*128+x]=new Color32(B(value),B(value+5),B(value+12),B(255*opacity));
        }
        mat.SetTexture(Id("_BaseMap"),SnowMap(128,px));
        int[] tris=new int[Sections*(Across-1)*6];
        var uv=new Vector2[Sections*Stride];
        var ns=new Vector3[uv.Length];
        Array.Fill(ns,Vector3.up);
        int z=0;
        for(int k=0;k<Sections;k++){
            for(int j=0;j<Across;j++){
                int a=k*Stride+j,b=a+Across;
                uv[a]=new Vector2(j/5f,0);uv[b]=new Vector2(j/5f,1);
                if(j==Across-1)continue;
                tris[z++]=a;tris[z++]=b;tris[z++]=a+1;
                tris[z++]=a+1;tris[z++]=b;tris[z++]=b+1;
            }
        }
        ruts=new Rut[4];sampleAfter=0;loggedRuts=false;
        for(int i=0;i<4;i++){
            var mesh=MakeMesh("Snow rut "+i,mat,new Vector3[uv.Length],tris,out var tr);
            tr.SetParent(landscape.transform,false);mesh.uv=uv;mesh.normals=ns;mesh.MarkDynamic();
            ruts[i]=new Rut{mesh=mesh,vertices=new Il2CppStructArray<Vector3>(uv.Length)};
        }
    }
    private static void Stamp(Span<V3> points,V3 p,V3 axis,V3 up,int wheel){
        for(int j=0;j<Across;j++){
            float lift=(j==1||j==4?.023f:j==0||j==5?.006f:.009f)+(wheel<2?0:.002f);
            points[j]=p+axis*((j-2.5f)*.063f)+up*lift;
        }
    }
    private void SnowTracks(RCC_CarControllerV3 car,bool meet){
        if(ruts==null)return;
        if(meet||!car||!car.rigid||car.rigid.linearVelocity.sqrMagnitude<.18f||sheltered&&precipitation){
            foreach(var line in ruts)line.valid=false;
            return;
        }
        float now=Time.time;if(now<sampleAfter)return;
        sampleAfter=now+Math.Clamp(.34f/Math.Max(.1f,car.rigid.linearVelocity.magnitude),.013f,.078f);
        var shift=V(network.transform.position-origin);
        for(int i=0;i<4;i++){
            var line=ruts[i];
            var wheel=i switch{0=>car.FrontLeftWheelCollider,1=>car.FrontRightWheelCollider,2=>car.RearLeftWheelCollider,_=>car.RearRightWheelCollider};
            if(!wheel||!wheel.grounded||!Physics.Raycast(wheel.transform.position+Vector3.up*.12f,Vector3.down,out var hit,1.15f,
                (1<<15)|(1<<17),(QueryTriggerInteraction)QueryTriggerInteraction.Ignore)||hit.normal.y<.54f){
                line.valid=false;continue;
            }
            var p=V(hit.point)-shift;
            var n=V(hit.normal);
            var axis=V3.Cross(n,V(car.transform.forward));
            if(axis.LengthSquared()<.01f){line.valid=false;continue;}
            axis=V3.Normalize(axis);
            float d=V3.Distance(line.point,p);
            if(line.valid&&d<.18f)continue;
            if(line.valid&&d<4.2f&&Math.Abs(p.Y-line.point.Y)<1.2f&&V3.Dot(line.axis,axis)>.45f){
                var data=System.Runtime.InteropServices.MemoryMarshal.Cast<Vector3,V3>(line.vertices.AsSpan());
                int k=line.tail*Stride;line.tail=(line.tail+1)%Sections;
                Stamp(data.Slice(k,Across),line.point,line.axis,line.normal,i);
                Stamp(data.Slice(k+Across,Across),p,axis,n,i);
                line.mesh.vertices=line.vertices;
                line.mesh.bounds=new Bounds(new Vector3(p.X,p.Y,p.Z),new Vector3(600,200,600));
                if(!loggedRuts){log.LogInfo("Winter: first persistent tyre strip on Haruna.");loggedRuts=true;}
            }
            line.valid=true;line.point=p;line.normal=n;line.axis=axis;
        }
    }
}

