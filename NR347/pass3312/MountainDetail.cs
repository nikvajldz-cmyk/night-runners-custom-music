using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Bindings;
using UnityEngine.Rendering;
using PlanetJem.Rendering;
using Obj=UnityEngine.Object;
internal sealed class MountainDetail{
 internal readonly ConfigEntry<float>[] color;
 internal readonly ConfigEntry<bool> grade;
 internal readonly ConfigEntry<bool> enabled,front;
 internal readonly ConfigEntry<bool>[] flags;
 internal readonly ConfigEntry<bool> soft,trees,surfaces,normals,rough,dome;
 internal readonly ConfigEntry<float> dry,snow;
 int mode=-1;
 float next;
 IntPtr scene;
 bool failed;
 internal MountainDetail(ConfigFile cfg){
 ConfigEntry<bool> Flag(string name,bool value=true)=>cfg.Bind("MountainPass",name,value,"Enable "+name);
 grade=Flag("Grade");soft=Flag("SoftShadows");trees=Flag("Trees");surfaces=Flag("Pavement");normals=Flag("Normals");rough=Flag("Roughness");dome=Flag("ExperimentalSky",false);
 enabled=Flag("Enabled");front=Flag("FrontWheelPowder");
 flags=new[]{grade,soft,trees,surfaces,normals,rough,front,dome};
 dry=cfg.Bind("MountainPass","DryDetail",.052f,"0..0.25");
 snow=cfg.Bind("MountainPass","SnowDetail",.12f,"0..0.25");
 string[] keys={"Amount","Exposure","Contrast","Saturation","Temperature","Tint","Curve","Red","Green","Blue","ShadowR","ShadowG","ShadowB","LightR","LightG","LightB"};
 float[] defaults={.78f,0,1,1,0,0,.05f,1,1,1,0,0,0,0,0,0};
 color=new ConfigEntry<float>[keys.Length];
 for(int i=0;i<keys.Length;i++)color[i]=cfg.Bind("MountainPass",keys[i],defaults[i],"Mountain Pass "+keys[i]);
 }
 readonly List<Action> undo=new();
 readonly List<Obj> owned=new();
 T Keep<T>(T obj) where T:Obj {owned.Add(obj);return obj;}
 static unsafe int Id(string name){fixed(char* p=name){var s=new ManagedSpanWrapper(p,name.Length);return Shader.PropertyToID_Injected(ref s);}}
 static unsafe void Keyword(Material m,string name,bool enable){fixed(char* p=name){var s=new ManagedSpanWrapper(p,name.Length);if(enable)Material.EnableKeyword_Injected(m.m_CachedPtr,ref s);else Material.DisableKeyword_Injected(m.m_CachedPtr,ref s);}}
 internal void Clear(){
 failed=false;
 for(int i=undo.Count-1;i>=0;i--)try{undo[i]();}catch(Exception ex){Debug.LogWarning(ex.Message);}
 undo.Clear();
 foreach(var item in protectedTextures.Values)if(item.tex)item.tex.hideFlags=item.flags;
 protectedTextures.Clear();
 foreach(var o in owned)if(o)Obj.Destroy(o);
 cache.Clear();texels=0;owned.Clear();pending.Clear();mode=-1;scene=IntPtr.Zero;
 sky=null;lastHour=-99;
 }
 internal void Prepare(int target){if(mode>=0 && mode!=target)Clear();}
 internal void Tick(int target){


 if(!enabled.Value||failed)return;
 try{
 float t=Time.unscaledTime;
 var god=GodConstant.Instance;
 var drive=god?god.floatingPoint_drivingScene:null;
 if(!drive||god.quittingGame||god.loading_StayInLoadingScreen||drive.player_changeScene||(int)god.scene_currentType!=GodConstant.Scene_currentType.FREEROAM){
 if(mode>=0)Clear();return;}
 if(scene!=drive.Pointer||t>=next){
 next=t+1;
 
 if(scene!=drive.Pointer||target!=mode){
 Clear();scene=drive.Pointer;mode=target;
 Setup();
 Debug.Log($"Mountain Pass season={mode} hour={SkySystem.TimeOfDay} candidates={pending.Count}");
 }}
 if(pending.Count>0){var mat=pending.Dequeue();if(mat)Detail(mat);}
 if(dome.Value)Sky(Camera.main,SkySystem.TimeOfDay);
 }catch(Exception ex){failed=true;Debug.LogError("Mountain Pass reverting: "+ex);Clear();}
 }
 readonly Queue<Material> pending=new();
 void Setup(){
 if(soft.Value)foreach(var light in Obj.FindObjectsOfType<Light>()){
 if(!light||light.type!=(LightType)LightType.Directional||light.shadows!=(LightShadows)LightShadows.Hard)continue;
 undo.Add(()=>{if(light&&light.shadows==(LightShadows)LightShadows.Soft)light.shadows=(LightShadows)LightShadows.Hard;});
 light.shadows=(LightShadows)LightShadows.Soft;
 }
 foreach(var m in Resources.FindObjectsOfTypeAll<Material>()){
 if(!m||!m.shader)continue;
 string n=m.name.ToLowerInvariant().Split('.')[0].Replace(" (instance)","");
 if(trees.Value&&m.shader.name=="PlanetJem/Foliage"||surfaces.Value&&(n is "generic_road" or "mh_road_blank" or "m_roadseamless" or "mh_genericsurface" or "mh_lower_surface" or "mh_lower_area_surface" or "mh_generic_surface test"))pending.Enqueue(m);
 }
 }
 internal static float Noise(int x,int y){
 uint v=unchecked((uint)x*0x7feb352du+(uint)y*0x846ca68bu+32507u);
 v=(v^(v>>16))*0x7feb352du;v=(v^(v>>15))*0x846ca68bu;
 return ((v^(v>>16))&65535)/32767.5f-1;
 }
 static byte Byte(float v)=>(byte)Math.Clamp((int)(v+.5f),0,255);
 void Swap(Material m,int key,Texture2D tex){
 var before=m.GetTexture(key);
 if(before&&!protectedTextures.ContainsKey(before.Pointer)){
    var flags=before.hideFlags;
    protectedTextures.Add(before.Pointer,(before,flags));
    before.hideFlags=(HideFlags)((int)flags|(int)HideFlags.DontUnloadUnusedAsset);
 }
 tex.hideFlags=(HideFlags)((int)tex.hideFlags|(int)HideFlags.DontUnloadUnusedAsset);
 undo.Add(()=>{if(m&&m.GetTexture(key)==tex)m.SetTexture(key,before);});m.SetTexture(key,tex);}
 void Scalar(Material m,int key,float value){
 if(!m.HasProperty(key))return;
 float old=m.GetFloat(key);undo.Add(()=>{if(m&&Math.Abs(m.GetFloat(key)-value)<.0001f)m.SetFloat(key,old);});m.SetFloat(key,value);}
 readonly Dictionary<(IntPtr,bool),Texture2D> cache=new();
 readonly Dictionary<IntPtr,(Texture tex,HideFlags flags)> protectedTextures=new();
 long texels;
 void Detail(Material m){
 if(m.shader.name=="PlanetJem/Terrain Blend"){
 foreach(string slot in new[]{"_TexA","_TexB","_TexC"})Map(m,Id(slot));return;}
 Map(m,m.HasProperty(Id("_BaseMap"))?Id("_BaseMap"):Id("_MainTex"));
 }
 void Map(Material m,int key){
 bool tree=m.shader.name=="PlanetJem/Foliage";

 if(!m.HasProperty(key))return;
 var source=m.GetTexture(key);if(!source||source.width<32||source.height<32)return;
 int w=source.width,h=source.height;
 float k=Math.Clamp(mode==2?snow.Value:dry.Value,0,.25f);
 if(cache.TryGetValue((source.Pointer,tree),out var ready))Swap(m,key,ready);
 else if(w<=2048&&h<=2048&&k>0&&texels+w*h<=12582912){
 texels+=w*h;
 var tex=Keep(new Texture2D(w,h,(TextureFormat)TextureFormat.RGBA32,true,false));
 var rt=RenderTexture.GetTemporary(w,h,0,(RenderTextureFormat)RenderTextureFormat.ARGB32,(RenderTextureReadWrite)RenderTextureReadWrite.sRGB);
 var old=RenderTexture.active;
 try{Graphics.Blit(source,rt);RenderTexture.active=rt;tex.ReadPixels(new Rect(0,0,w,h),0,0,false);}
 finally{RenderTexture.active=old;RenderTexture.ReleaseTemporary(rt);}
 var a=tex.GetPixels32();var pixels=a.AsSpan();
 for(int i=0;i<pixels.Length;i++){
 int x=i%w,y=i/w;var c=pixels[i];
 float v=.55f*Noise(x,y)+.45f*Noise(x>>2,y>>2);
 float gain=(1+k*v)*(mode==1&&!tree?.85f:1);
 float frost=0;
 pixels[i]=new Color32(Byte(c.r*gain*(1-frost)+frost*154),Byte(c.g*gain*(1-frost)+frost*166),Byte(c.b*gain*(1-frost)+frost*179),c.a);
 }
 tex.SetPixels32(a);tex.wrapMode=source.wrapMode;tex.anisoLevel=source.anisoLevel;tex.Apply(true,true);cache[(source.Pointer,tree)]=tex;Swap(m,key,tex);
 }
 if(tree||mode==0||m.shader.name=="PlanetJem/Terrain Blend")return;
 bool lit=m.shader.name=="Universal Render Pipeline/Lit";
 
 if(!lit)return;
 for(int layer=0;layer<2;layer++){
 bool normal=layer==0;
 int slot=Id(normal?"_BumpMap":"_MetallicGlossMap");
 if(!m.HasProperty(slot)||m.GetTexture(slot)||!(normal?normals.Value:rough.Value))continue;
 if(!normal&&(!m.HasProperty(Id("_Metallic"))||m.GetFloat(Id("_Metallic"))>.01f||m.GetFloat(Id("_SmoothnessTextureChannel"))!=0))continue;
 var map=Keep(new Texture2D(256,256,(TextureFormat)TextureFormat.RGBA32,true,true));
 var buf=map.GetPixels32();var span=buf.AsSpan();
 float H(int x,int y)=>Noise(x&255,y&255)*.32f+Noise((x&255)>>2,(y&255)>>2)*.68f;
 for(int j=0;j<span.Length;j++){
 int x=j&255,y=j>>8;float amp=mode==1?12:36;
 span[j]=normal?new Color32(Byte(128+amp*(H(x-1,y)-H(x+1,y))),Byte(128+amp*(H(x,y-1)-H(x,y+1))),255,255):new Color32(0,0,0,Byte(206+47*H(x,y)));
 }
 map.SetPixels32(buf);map.Apply(true,true);Swap(m,slot,map);
 string keyword=normal?"_NORMALMAP":"_METALLICSPECGLOSSMAP";
 if(!m.IsKeywordEnabled(keyword)){undo.Add(()=>{if(m)Keyword(m,keyword,false);});Keyword(m,keyword,true);}
 Debug.Log("Mountain Pass assigned "+keyword+" to "+m.name);
 }
 }
 GameObject sky;
 float lastHour=-99;
 Texture2D radiance;
 const int W=256,H=128;
 readonly Color[] colors=new Color[W*H];
 void Sky(Camera camera,float hour){
 if(!camera||camera.farClipPlane<200||!float.IsFinite(hour))return;
 if(!sky){
 var sh=Shader.Find("Universal Render Pipeline/Unlit");if(!sh||!sh.isSupported)return;
 sky=Keep(new GameObject("Pass338 sky dome"));
 var mesh=Keep(new Mesh());var pts=new Vector3[65*33];var uv=new Vector2[pts.Length];var tris=new int[64*32*6];
 for(int j=0;j<pts.Length;j++){
 int x=j%65,y=j/65;float a=MathF.PI*2*x/64,b=MathF.PI*(y/32f-.5f);
 pts[j]=new Vector3(MathF.Cos(a)*MathF.Cos(b),MathF.Sin(b),MathF.Sin(a)*MathF.Cos(b));uv[j]=new Vector2(x/64f,y/32f);
 if(x<64&&y<32){int t=(y*64+x)*6;tris[t]=j;tris[t+1]=j+1;tris[t+2]=j+65;tris[t+3]=j+65;tris[t+4]=j+1;tris[t+5]=j+66;}
 }
 mesh.vertices=pts;mesh.uv=uv;mesh.triangles=tris;mesh.RecalculateBounds();
 sky.AddComponent<MeshFilter>().sharedMesh=mesh;
 var r=sky.AddComponent<MeshRenderer>();r.shadowCastingMode=(ShadowCastingMode)ShadowCastingMode.Off;r.receiveShadows=false;
 var m=Keep(new Material(sh));m.SetFloat(Id("_Cull"),0);m.SetFloat(Id("_ZWrite"),0);m.renderQueue=2499;
 radiance=Keep(new Texture2D(W,H,(TextureFormat)TextureFormat.RGBAHalf,false,true));radiance.wrapModeV=(TextureWrapMode)TextureWrapMode.Clamp;
 m.SetTexture(Id("_BaseMap"),radiance);r.sharedMaterial=m;lastHour=-99;
 }
 sky.transform.position=camera.transform.position;sky.transform.localScale=Vector3.one*(camera.farClipPlane*.988f);
 if(Math.Abs(lastHour-hour)<.015f)return;
 lastHour=hour;
 float angle=(hour-6)*MathF.PI/12;
 float sun=MathF.Sin(angle),day=Math.Clamp((sun+.13f)*2.7f,0,1);
 float glow=MathF.Exp(-sun*sun*24);
 for(int y=0;y<H;y++){
 float b=((y+.5f)/H-.5f)*MathF.PI,h=MathF.Sin(b);
 var horizon=Color.Lerp(new Color(.008f,.011f,.025f),new Color(.63f,.75f,.91f),day);
 var baseColor=Color.Lerp(horizon,Color.Lerp(new Color(.001f,.002f,.009f),new Color(.07f,.24f,.52f),day),MathF.Sqrt(Math.Abs(h)));
 for(int x=0;x<W;x++){
 float a=(x+.5f)*MathF.PI*2/W;
 float d=MathF.Cos(a)*MathF.Cos(b)*MathF.Cos(angle)+h*sun;
 var c=baseColor+new Color(1,.31f,.083f)*glow*MathF.Exp(-Math.Abs(h)*5)*(.36f+.64f*Math.Max(d,0))+new Color(6,4.4f,3)*day*MathF.Pow(Math.Max(d,0),580);
 c.a=1;colors[y*W+x]=c;
 }}
 radiance.SetPixels(colors);radiance.Apply(false,false);
 }
}




