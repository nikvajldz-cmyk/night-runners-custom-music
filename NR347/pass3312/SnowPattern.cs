using System;

internal static class SnowPattern
{
    static float V(int x,int y,int mask){
        uint h=unchecked((uint)(x&mask)*0x9e3779b9u+(uint)(y&mask)*0x85ebca6bu+1721u);
        h=unchecked((h^(h>>15))*0x7feb352du);
        return ((h^(h>>16))&65535)/65535f;
    }
    internal static float Fade(float x){x=Math.Clamp(x,0,1);return x*x*(3-2*x);}
    internal static float Field(float x,float y,int period=65536){
        int a=(int)MathF.Floor(x),b=(int)MathF.Floor(y),mask=period-1;
        float u=Fade(x-a),v=Fade(y-b);
        float p=V(a,b,mask),q=V(a,b+1,mask);
        return (p+(V(a+1,b,mask)-p)*u)*(1-v)+(q+(V(a+1,b+1,mask)-q)*u)*v;
    }
    internal static float Drift(float u,float v)=>
        .49f*Field(u*8,v*8,8)+.27f*Field(u*32,v*32,32)+.16f*Field(u*64,v*64,64)+.08f*Field(u*256,v*256,256);
    internal static float Profile(float t,float crest){
        float r=(t-crest)/(t<crest?crest:1-crest);
        float cap=Math.Max(0,1-r*r);
        return cap*cap*(1+.42f*r*r);
    }
    internal static byte B(float v)=>(byte)Math.Clamp((int)(v+.5f),0,255);
}
