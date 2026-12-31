using System;

// Pure PCM renderer shared by the Unity source and the offline listening test.
internal static class RainSynthesis
{
    internal const int Hz=24000;
    internal static float Gain(float rain,bool roof,bool cabin,int slider) =>
        rain<=0?0:slider*.01f*(roof?(cabin?.61f:0)*(.38f+.62f*MathF.Sqrt(rain))
                                    :(cabin?.115f:.76f)*MathF.Pow(rain,.73f));

    internal static float[] Render(bool roof,int percent,int seed)
    {
        float rain=Math.Clamp(percent,0,100)*.01f;
        int n=Hz*(roof?17:13);
        var mix=new float[n*2];
        if(rain==0)return mix;
        var rng=new Random(seed);
        float Unit()=>rng.NextSingle();
        float Noise()=>2*Unit()-1;
        // Broad swells are periodic across the loop boundary.
        float Swell(int i){
            float t=6.2831853f*i/n;
            return 1+.17f*MathF.Sin(7*t)+.125f*MathF.Sin(13*t+.4f)+.09f*MathF.Sin(31*t);
        }
        if(!roof){
            for(int c=0;c<2;c++){
                float low=0,body=0,mid=0,slow=0;
                for(int i=-1000;i<n;i++){
                    float white=Noise();
                    mid+=.27f*(white-mid);
                    body+=.145f*(mid-body);
                    low+=.032f*(body-low);
                    slow+=.016f*(low-slow);
                    if(i>=0)mix[i*2+c]=(.42f*(low-slow)+.21f*(body-low)+.025f*(mid-body))*Swell(i);
                }
            }
        }
        // Short noise bursts excite damped modes of the same steel panel.
        float[] hz={60,117,196,282,403,566,709,854,997,1170,1520,1910,2450,3150,4200};
        float[] weight={.065f,.08f,.224f,.23f,.19f,.20f,.19f,.19f,.22f,.21f,.17f,.13f,.10f,.081f,.045f};
        int length=roof?1440:360;
        var hits=new float[64][];
        for(int h=0;h<hits.Length;h++){
            var hit=hits[h]=new float[length];
            if(roof)for(int m=0;m<hz.Length;m++){
                float w=hz[m]*(1+.035f*Noise())*MathF.PI*2/Hz;
                float decay=MathF.Exp(-1/(Hz*(.011f-.00054f*m)));
                float k=2*decay*MathF.Cos(w),k2=decay*decay;
                float a=0,b=0,env=1;
                float drive=MathF.Sin(w)*weight[m]*.31f;
                for(int j=0;j<length;j++){
                    float next=k*b-k2*a+(j<340?drive*Noise()*env:0);
                    a=b;b=next;
                    hit[j]+=b;
                    env*=.981f;
                }
            }
            float smooth=0,slow=0,tail=1;
            for(int j=0;j<length;j++){
                smooth+=.38f*(Noise()-smooth);
                slow+=.29f*(smooth-slow);
                hit[j]=(hit[j]+tail*(roof?.48f*slow+.12f*smooth:.55f*slow+.12f*smooth))*
                    Math.Min(1,j/6f)*Math.Min(1,(length-j)/64f);
                tail*=roof?.984f:.978f;
            }
        }
        int count=(int)((double)n/Hz*(roof?10*rain+52*rain*rain:460*rain));
        for(int i=0;i<count;i++){
            int start=rng.Next(n),delay=rng.Next(0,3);
            float pan=.71f*Noise(),size=Unit();
            float amp=(roof?.165f:.066f)*(.48f+.77f*size*size)*(.8f+.2f*rain)*Swell(start);
            if(roof && size>.935f)amp*=1.45f;
            var hit=hits[rng.Next(hits.Length)];
            for(int j=0;j<length;j++){
                float v=amp*hit[j];
                mix[2*((start+j+(pan>0?delay:0))%n)]+=v*(1-pan);
                mix[2*((start+j+(pan<0?delay:0))%n)+1]+=v*(1+pan);
            }
        }
        for(int i=0;i<mix.Length;i++)mix[i]=MathF.Tanh(mix[i]*1.07f);
        return mix;
    }
}

