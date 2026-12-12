using System;
using UnityEngine;
using PlanetJem.GameCamera;

internal sealed partial class HarunaWeather
{
    private CarLight exterior;
    private RCC_CarControllerV3 lightCar;
    private float nextLookup;
    private bool lightWarning;
    private static void Put(float[] data,int at,Vector3 value,float w){
        data[at]=value.x;data[at+1]=value.y;data[at+2]=value.z;data[at+3]=w;
    }
    internal void RefreshVehicleLight(){
        if(!NativeHudCapture.RainEnabled || Mode!=1)return;
        var a=NativeHudCapture.RainData;
        try{
            var game=GodConstant.Instance;
            var car=game?game.playerCar:null;
            var camera=CameraSystem.WorldCamera;
            if(!car || !car.carLocal || !camera){
                lock(a)Array.Clear(a,11,16);
                return;
            }
            if(lightCar!=car || (!exterior && Time.unscaledTime>=nextLookup)){
                lightCar=car;
                nextLookup=Time.unscaledTime+2;
                exterior=car.GetComponentInChildren<CarLight>(true);
                if(!exterior)exterior=car.carLocal.GetComponentInChildren<CarLight>(true);
            }
            var view=camera.transform;
            var body=car.transform;
            var plate=car.carLocal.numberPlateRear;
            var rear=plate?view.InverseTransformPoint(plate.position):Vector3.zero;
            var center=view.InverseTransformPoint(body.position);
            var axis=view.InverseTransformDirection(body.forward);
            var neon=exterior?exterior.NeonLight:null;
            bool on=neon && neon.isActiveAndEnabled && exterior.NeonOn && neon.intensity>.001f;
            var tint=on?neon.color:Color.black;
            float intensity=on?neon.intensity:0;
            lock(a){
                Put(a,11,rear,plate && rear.z>.1f?1:0);
                Put(a,15,center,1);
                Put(a,19,axis,Read(12)*.01f);
                Put(a,23,new Vector3(tint.r,tint.g,tint.b),intensity);
            }
        }catch(Exception e){
            lock(a)Array.Clear(a,11,16);
            if(!lightWarning){lightWarning=true;log.LogWarning("Rain vehicle reflection: "+e.Message);}
        }
    }
}
