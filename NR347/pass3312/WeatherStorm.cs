using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

internal sealed partial class HarunaWeather
{
    private AudioSource rainBed,roofBed;
    private bool audioFault,depthFault;
    private UniversalAdditionalCameraData depthCamera;
    private CameraOverrideOption oldOption;
    private float wipePhase;
    private void ResetCameraDepth(){
        if(depthCamera && depthCamera.requiresDepthOption==(CameraOverrideOption)CameraOverrideOption.On)
            depthCamera.requiresDepthOption=oldOption;
        depthCamera=null;
    }
    private void UpdateRainView(Camera camera,bool cabin,bool dry){
        float power=Read(14)*Read(2)*.0001f;
        bool needDepth=Read(1)>0 || power>0 || (cabin && !dry && (Read(16)>0 || Read(5)>0));
        try{
            if(depthCamera && (!needDepth || depthCamera.gameObject!=camera.gameObject)) ResetCameraDepth();
            if(needDepth && !depthFault && !depthCamera){
                depthCamera=camera.GetComponent<UniversalAdditionalCameraData>();
                if(depthCamera){
                    oldOption=depthCamera.requiresDepthOption;
                    depthCamera.requiresDepthOption=(CameraOverrideOption)CameraOverrideOption.On;
                }
            }
        }catch(Exception e){depthFault=true;depthCamera=null;log.LogWarning("Rain depth option: "+e.Message);}
        NativeHudCapture.RainEnabled=needDepth;
        var t=camera.transform;
        var a=NativeHudCapture.RainData;
        float rate=cabin && !dry?Read(16)/60f:0;
        wipePhase=rate>0?(wipePhase+Time.deltaTime*rate)%1f:0;
        lock(a){
            a[0]=power;a[1]=Read(15);a[2]=rate;a[3]=Read(17)*.01f;
            a[4]=camera.nearClipPlane;a[5]=camera.farClipPlane;
            a[6]=MathF.Tan(camera.fieldOfView*MathF.PI/360f);
            a[7]=t.right.y;a[8]=t.up.y;a[9]=t.forward.y;a[10]=wipePhase;
            RainSpace(camera,cabin&&!dry,a);
        }
    }
    private AudioSource Bed(bool roof){
        var samples=RainSynthesis.Render(roof,Read(0),System.Random.Shared.Next());
        int n=samples.Length/2,hz=RainSynthesis.Hz;
        var clip=Keep(AudioClip.Create(roof?"Roof taps":"Haruna showers",n,2,hz,false));
        if(!clip.SetData(new Il2CppStructArray<float>(samples),0))throw new Exception("SetData failed");
        var source=landscape.AddComponent<AudioSource>();
        source.clip=clip;source.loop=true;source.volume=0;source.Play();
        log.LogInfo($"Weather audio {clip.name} playing={source.isPlaying}");
        return source;
    }
    private void Quiet(){
        if(rainBed)rainBed.volume=0;
        if(roofBed)roofBed.volume=0;
    }
    private void RainAudio(bool cabin,bool mute){
        if(audioFault)return;
        try{
            float amount=mute?0:Read(0)*.01f;
            if(amount>0 && Read(18)>0 && !rainBed)rainBed=Bed(false);
            if(amount>0 && cabin && Read(19)>0 && !roofBed)roofBed=Bed(true);
            float step=1-MathF.Exp(-5*Time.unscaledDeltaTime);
            if(rainBed)rainBed.volume+=(RainSynthesis.Gain(amount,false,cabin,Read(18))-rainBed.volume)*step;
            if(roofBed)roofBed.volume+=(RainSynthesis.Gain(amount,true,cabin,Read(19))-roofBed.volume)*step;
        }catch(Exception e){audioFault=true;Quiet();log.LogWarning("Rain sound: "+e.Message);}
    }
}

