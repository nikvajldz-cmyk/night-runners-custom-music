using System;
using UnityEngine;
using Vec=System.Numerics.Vector3;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

internal sealed partial class HarunaWeather
{
    private Mesh spray;
    private Transform mistOrigin;
    private Il2CppStructArray<Vector3> mistPoints;

    private void SoftDisc(Material mat,Mesh mesh,int count,float opacity)
    {
        WaterMask(mat,false,mesh==spray);
        var tint=mat.color;
        tint.a=opacity;
        mat.color=tint;
        var uv=new Vector2[count*4];
        var normals=new Vector3[count*4];
        Array.Fill(normals,Vector3.up);
        for(int j=0;j<uv.Length;j++) uv[j]=new Vector2((j>>1)&1,j&1);
        mesh.uv=uv;
        mesh.normals=normals;
    }

    private void BuildSpray(Shader lit)
    {
        var mat=Keep(new Material(lit));
        mat.SetFloat(Id("_Cull"),0);
        mat.color=Winter?new Color(.73f,.81f,.89f):new Color(.39f,.46f,.51f);
        if(!Winter) Glow(mat,new Color(.035f,.04f,.05f));
        else mat.SetFloat(Id("_Smoothness"),.08f);
        int[] tris=new int[1152];
        for(int i=0;i<192;i++)
        {
            int k=4*i;
            Array.Copy(new[]{k,k+1,k+2,k+2,k+1,k+3},0,tris,6*i,6);
        }
        spray=MakeMesh("Wheel contact mist",mat,new Vector3[768],tris,out mistOrigin);
        mistOrigin.SetParent(landscape.transform,true);
        spray.MarkDynamic();
        SoftDisc(mat,spray,192,Winter?.108f:.076f);
        mistPoints=new Il2CppStructArray<Vector3>(768);
        mistOrigin.gameObject.SetActive(false);
        ClearTrail();
    }

    private static Vec V(Vector3 p)=>new Vec(p.x,p.y,p.z);
    private struct Track {
        internal Vec point, normal;
        internal float time;
    }
    private readonly Track[] tracks=new Track[192];
    private readonly int[] head=new int[4];
    private bool reportedContact;
    private void ClearTrail(){
        for(int i=0;i<tracks.Length;i++)tracks[i].time=-100;
        Array.Clear(head);
    }
    private bool Contact(RCC_WheelCollider wheel,Vec shift,int index,float time){
        if(!wheel||!wheel.grounded)return false;
        var hub=wheel.transform.position;
        if(!Physics.Raycast(hub+Vector3.up*.12f,Vector3.down,out var hit,1.15f,
            (1<<15)|(1<<17),(QueryTriggerInteraction)QueryTriggerInteraction.Ignore) || hit.normal.y<.45f)return false;
        Vec point=V(hit.point);
        int offset=48*index;
        var last=tracks[offset+head[index]];
        float distance=Vec.Distance(point-shift,last.point);
        int steps=last.time>time-.14f && distance<6 ? Math.Clamp((int)(distance/.08f),1,12):1;
        for(int j=1;j<=steps;j++){
            float fraction=j/(float)steps;
            head[index]=(head[index]+1)%48;
            tracks[offset+head[index]]=new Track{
                point=j==steps?point-shift:Vec.Lerp(last.point,point-shift,fraction),
                normal=V(hit.normal),time=j==steps?time:last.time+(time-last.time)*fraction
            };
        }
        return true;
    }
    private void UpdateSpray(Camera camera,RCC_CarControllerV3 car,bool meet)
    {
        float speed=!meet && car && car.rigid ? car.rigid.linearVelocity.magnitude:0;
        var driver=PlanetJem.GameCamera.DrivingCamera.Current;
        bool visible=speed>4 && speed<135 && car.RearLeftWheelCollider && car.RearRightWheelCollider &&
            driver && !driver.IsCockpitView && Read(9)>0;
        if(!visible){
            if(mistOrigin.gameObject.activeSelf){mistOrigin.gameObject.SetActive(false);ClearTrail();}
            return;
        }
        float time=Time.time;
        Vec shift=V(network.transform.position);
        bool left=Contact(car.RearLeftWheelCollider,shift,0,time);
        bool right=Contact(car.RearRightWheelCollider,shift,1,time);
        bool four=Winter&&(!Mountain.enabled.Value||Mountain.front.Value);
        bool frontLeft=four&&Contact(car.FrontLeftWheelCollider,shift,2,time);
        bool frontRight=four&&Contact(car.FrontRightWheelCollider,shift,3,time);
        if(left && right && (!four||frontLeft&&frontRight) && !reportedContact){
            log.LogInfo((four?"Mountain Pass: four contacts at ":"Weather: rear contacts at ")+speed+" m/s");
            reportedContact=true;
        }
        var center=car.transform.position;
        mistOrigin.position=center;
        Vec local=V(center)-shift;
        Vec side=V(camera.transform.right),vertical=V(camera.transform.up),across=V(car.transform.right);
        var data=System.Runtime.InteropServices.MemoryMarshal.Cast<Vector3,Vec>(mistPoints.AsSpan());
        data.Clear();
        float strength=Math.Min(1,(speed-4)/16)*MathF.Sqrt(Read(2)*Read(9)*.0001f);
        float extent=Math.Clamp(speed*.22f,1.4f,4.7f);
        int drawn=0;
        for(int i=0;i<192;i++){
            int lane=i/48;if(lane>=2&&!four)break;
            var t=tracks[i];
            float age=time-t.time;
            if(age<0 || age>.29f)continue;
            var delta=t.point-tracks[lane*48+head[lane]].point;
            float distance=delta.Length();
            if(distance>extent)continue;
            float u=distance/extent;
            float drift=MathF.Sin(i*71.37f+t.time*9.7f);
            float wake=Math.Clamp((distance-.8f)/1.8f,0,1);
            float lift=.012f+Math.Min(.036f,distance*.06f)+wake*(Winter?.135f:.24f)*(1+.45f*drift);
            if(Winter){
                float life=age/.29f;
                lift=.012f+life*(1-life)*(.20f+.52f*wake)*(.9f+.33f*drift);
            }
            float spread=Winter?.018f+.14f*u+.09f*wake:.035f+u*.14f+wake*.24f;
            float outward=((lane&1)==0?-1:1)*(.04f+.23f*wake);
            Vec pos=t.point-local+t.normal*lift+across*(drift*spread+outward);
            float size=(lane>=2?.66f:1f)*(.016f+.022f*u+wake*(Winter?.14f:.20f))*(1-u*u)*(1-age/.29f)*strength;
            var dx=side*size;
            var dy=vertical*Math.Min(lift*.85f,size*(Winter?.54f:.8f));
            int k=i*4;
            data[k]=pos-dx-dy;data[k+1]=pos-dx+dy;data[k+2]=pos+dx-dy;data[k+3]=pos+dx+dy;
            drawn++;
        }
        if(mistOrigin.gameObject.activeSelf!=(drawn>0))mistOrigin.gameObject.SetActive(drawn>0);
        spray.vertices=mistPoints;
        spray.bounds=new Bounds(Vector3.zero,new Vector3(22,8,22));
    }
}
