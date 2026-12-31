using System;
using UnityEngine;
using PlanetJem.Rendering;

internal sealed partial class HarunaWeather
{
    private CarCabin glassCabin;
    private IntPtr glassCar;
    private float findCabinAt;
    private bool glassReported,glassFault;
    // Camera-space geometry. Never reuse the preceding vehicle's windscreen.
    private void RainSpace(Camera cam,bool cockpit,float[] a){
        var view=cam.transform;
        var p=view.position-network.transform.position;
        var x=view.InverseTransformDirection(Vector3.right);
        var z=view.InverseTransformDirection(Vector3.forward);
        Put(a,43,x,p.x);Put(a,47,z,p.z);
        a[51]=Read(1)*.01f;
        a[34]=0;
        if(!cockpit)return;
        try{
            var god=GodConstant.Instance;
            var car=god?god.playerCar:null;
            if(!car||!car.carLocal)return;
            if(glassCar!=car.Pointer){
                glassCar=car.Pointer;glassCabin=null;findCabinAt=0;glassReported=false;glassFault=false;
            }
            if(glassFault)return;
            if(!glassCabin){
                if(Time.unscaledTime<findCabinAt)return;
                findCabinAt=Time.unscaledTime+1;
                glassCabin=car.carLocal.GetComponentInChildren<CarCabin>(true);
                if(!glassCabin)glassCabin=car.GetComponentInChildren<CarCabin>(true);
                if(!glassCabin)return;
            }
            var geo=glassCabin.Geometry;
            var panes=geo?.Windows;
            int id=CarCabinGeometry.WINDSHIELD;
            if(panes==null||id<0||id>=panes.Length)return;
            var pane=panes[id];
            if(pane==null||!pane.HasRect||!pane.HasGlass)return;
            var ext=pane.HalfExtents;
            var u=pane.U*ext.x;var v=pane.V*ext.y;
            if(Math.Abs(u.x)<Math.Abs(v.x))(u,v)=(v,u);
            if(u.x<0)u=-u;
            if(v.y<0)v=-v;
            var root=glassCabin.transform;
            var center=view.InverseTransformPoint(root.TransformPoint(pane.RectCenter));
            var right=view.InverseTransformDirection(root.TransformVector(u));
            var up=view.InverseTransformDirection(root.TransformVector(v));
            float w=right.magnitude,h=up.magnitude;
            if(!(w>.34f&&w<1.24f&&h>.16f&&h<.89f&&center.z>.08f&&center.z<2.35f))return;
            Put(a,35,right/w,w);Put(a,39,up/h,h);Put(a,31,center,1);
            if(!glassReported){
                log.LogInfo($"Rain windshield: fitted {w*2:F2} x {h*2:F2} m, FOV {cam.fieldOfView:F0}");
                glassReported=true;
            }
        }catch(Exception ex){
            glassFault=true;a[34]=0;
            log.LogWarning("Windshield unavailable, skipping glass overlay: "+ex.Message);
        }
    }
}
