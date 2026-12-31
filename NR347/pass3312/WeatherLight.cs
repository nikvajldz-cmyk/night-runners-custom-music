using System;
using UnityEngine;
using PlanetJem.GameCamera;

internal sealed partial class HarunaWeather
{
    private CarLight exterior;
    private RCC_CarControllerV3 lightCar;
    private float nextLookup;
    private bool lightWarning;
    private Light maskedNeon;
    private int originalMask;
    private void RestoreNeon(){
        if(maskedNeon && maskedNeon.cullingMask==0)maskedNeon.cullingMask=originalMask;
        maskedNeon=null;
    }
    private void MaskNeon(Light neon){
        if(maskedNeon!=neon)RestoreNeon();
        if(!neon)return;
        if(!maskedNeon || neon.cullingMask!=0){
            originalMask=neon.cullingMask;
            maskedNeon=neon;
            neon.cullingMask=0;
        }
    }
    private static void Put(float[] data,int at,Vector3 value,float w){
        data[at]=value.x;data[at+1]=value.y;data[at+2]=value.z;data[at+3]=w;
    }
    internal void RefreshVehicleLight(){
        if(!NativeHudCapture.RainEnabled || Mode!=1){RestoreNeon();return;}
        var a=NativeHudCapture.RainData;
        try{
            var game=GodConstant.Instance;
            var car=game?game.playerCar:null;
            var camera=CameraSystem.WorldCamera;
            if(!car || !car.carLocal || !camera){
                RestoreNeon();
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
            // The shader supplies the whole neon footprint while wet reflections are active.
            MaskNeon(on && Read(14)>0 && Read(2)>0 ? neon : null);
            var tint=on?neon.color:Color.black;
            float intensity=on?neon.intensity:0;
            // Use the physical road plane, independent of the model pivot and suspension.
            var normal=Vector3.zero;
            float offset=0;
            if(Physics.Raycast(body.position+Vector3.up*.25f,Vector3.down,out var hit,2.25f,
                (1<<15)|(1<<17),(QueryTriggerInteraction)QueryTriggerInteraction.Ignore) && hit.normal.y>.65f){
                normal=view.InverseTransformDirection(hit.normal);
                offset=Vector3.Dot(view.InverseTransformPoint(hit.point),normal);
            }else intensity=0;
            lock(a){
                Put(a,27,normal,offset);
                Put(a,11,rear,plate && rear.z>.1f?1:0);
                Put(a,15,center,1);
                Put(a,19,axis,Read(12)*.01f);
                Put(a,23,new Vector3(tint.r,tint.g,tint.b),intensity);
            }
#if NIGHT_TAPE_LAB
            if(Time.frameCount%120==0)log.LogInfo($"Lamp: plate={rear} center={center} axis={axis} found={exterior!=null} neon={neon!=null} status={exterior?.NeonOn} wanted={exterior?.neonExtWanted_} enabled={neon?.isActiveAndEnabled} color={tint} intensity={neon?.intensity}");
#endif
        }catch(Exception e){
            RestoreNeon();
            lock(a)Array.Clear(a,11,16);
            if(!lightWarning){lightWarning=true;log.LogWarning("Rain vehicle reflection: "+e.Message);}
        }
    }
}
