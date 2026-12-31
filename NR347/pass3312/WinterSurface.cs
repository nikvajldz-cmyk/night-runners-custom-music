using System;
using UnityEngine;
using static SnowPattern;

internal sealed partial class HarunaWeather
{
    private Texture2D SnowMap(int size,Color32[] pixels,bool linear=false){
        var tex=Keep(new Texture2D(size,size,(TextureFormat)TextureFormat.RGBA32,true,linear));
        tex.anisoLevel=4;
        tex.SetPixels32(pixels);
        tex.Apply(true,true);
        return tex;
    }

    private void BankMaterial(){
        const int n=256;
        var baseMap=new Color32[n*n];var normals=new Color32[n*n];var roughness=new Color32[n*n];
        var heights=new float[n*n];
        float amount=Read(13)*.01f;
        for(int y=0;y<n;y++)for(int x=0;x<n;x++){
            int i=y*n+x;
            float u=x/(float)n,v=y/(float)n;
            float h=Drift(u,v),grit=Field(x,y,256)-.5f;
            float dust=Fade((.46f-h)*6)*amount;
            heights[i]=h+.035f*grit+.045f*Field(16*u,128*v,16);
            float a=215+amount*(66*(h-.5f)+14*grit);
            baseMap[i]=new Color32(B(a-43*dust),B(a+6-54*dust),B(a+12-67*dust),255);
            roughness[i]=new Color32(0,0,0,B(132+amount*(68*dust-88*(h-.5f)+16*grit)));
        }
        for(int y=0;y<n;y++)for(int x=0;x<n;x++){
            int i=y*n+x;
            float du=heights[y*n+((x-1)&255)]-heights[y*n+((x+1)&255)];
            float dv=heights[((y-1)&255)*n+x]-heights[((y+1)&255)*n+x];
            float nx=amount*1.32f*du, ny=amount*1.32f*dv;
            float scale=127f/MathF.Sqrt(1+nx*nx+ny*ny);
            normals[i]=new Color32(B(128+nx*scale),B(128+ny*scale),B(128+scale),255);
        }
        surface.color=new Color(.48f,.51f,.55f);
        surface.SetTexture(Id("_BaseMap"),SnowMap(n,baseMap));
        surface.SetTexture(Id("_BumpMap"),SnowMap(n,normals,true));
        surface.SetFloat(Id("_BumpScale"),.8f);
        surface.SetTexture(Id("_MetallicGlossMap"),SnowMap(n,roughness,true));
        surface.SetFloat(Id("_Smoothness"),.26f);
        Enable(surface,"_NORMALMAP");Enable(surface,"_METALLICSPECGLOSSMAP");
    }

    // Preserve alpha-cutout silhouettes. Snow settles on upper edges of each
    // branch cluster, not uniformly across the entire billboard or trunk.
    private void Canopy(Span<Color32> pixels,int w,int h,string atlas,bool pine,bool backdrop,int removal){
        var alpha=new byte[pixels.Length];
        for(int i=0;i<alpha.Length;i++)alpha[i]=pixels[i].a;
        float snowfall=Read(12)*.01f;
        bool grass=atlas.Contains("grass");
        for(int i=0;i<pixels.Length;i++){
            ref var c=ref pixels[i];if(c.a==0)continue;
            int x=i%w,y=i/w;
            float l=(c.r*.26f+c.g*.59f+c.b*.15f);
            float foliage=Fade((c.g-c.r*.87f+3)/19f)*Fade((c.g-c.b*.85f+5)/20f);
            float tuft=.68f*Field(x*.071f,y*.113f)+.32f*Field(x*.264f,y*.31f);
            float thin=removal*.01f*foliage*(grass?.94f:.71f);
            if(thin>0 && !backdrop && !pine && tuft<thin*.69f){c.a=0;continue;}
            int next=i+w,far=i+4*w;
            float open=1-((y+1<h?alpha[next]:0)*.65f+(y+4<h?alpha[far]:0)*.35f)/255f;
            float crown=Fade((tuft-.38f)*3.7f);
            float cap=Fade(open*1.5f+.65f*crown+.24f*foliage-.37f);
            float exposure=open;
            if(x>0 && x+1<w && y+1<h) exposure=.6f*open+.4f*(1-(alpha[next-1]+alpha[next+1])/510f);
            float coat=Math.Clamp((cap*.78f+.48f*exposure*Fade((tuft-.12f)*2.1f))*falloff(pine,backdrop)*snowfall,0,1);
            float shade=(pine?.68f:.58f)*l+9;
            float tint=foliage*(pine?.48f:.18f);
            float ice=132+39*tuft+22*open;
            c.r=B((shade+(c.r-l)*tint)*(1-coat)+ice*coat);
            c.g=B((shade+3+(c.g-l)*tint)*(1-coat)+(ice+8)*coat);
            c.b=B((shade+7+(c.b-l)*tint)*(1-coat)+(ice+19)*coat);
        }
        static float falloff(bool evergreen,bool distant)=>distant?.52f:evergreen?.93f:.79f;
    }
}
