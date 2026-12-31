using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using PlanetJem.Core;
using PlanetJem.GameCamera;
using PlanetJem.Roads;
using PlanetJem.Scenes;
using UnityEngine;
using UnityEngine.Bindings;
using Object = UnityEngine.Object;

internal sealed partial class HarunaWeather : IDisposable
{
    private readonly ConfigFile config;
    private readonly ManualLogSource log;
    private readonly Action changed;
    private readonly ConfigEntry<int> mode;
    private readonly ConfigEntry<int>[] levels;
    private readonly List<Object> owned = new();
    private readonly List<Action> restore = new();
    private RoadNetwork network;
    private bool rebuild, failed, atMeet;
    private float rescanAt;
    private readonly HashSet<IntPtr> covered = new();
    private readonly Dictionary<IntPtr,(Texture texture, HideFlags flags)> preserved = new();
    private readonly Dictionary<IntPtr,Texture> substitutes = new();
    private void SwapMap(Material mat, int id, Texture original, Texture substitute)
    {
        if (!preserved.ContainsKey(original.Pointer))
        {
            var flags=original.hideFlags;
            preserved.Add(original.Pointer,(original,flags));
            original.hideFlags=(HideFlags)((int)flags | (int)HideFlags.DontUnloadUnusedAsset);
        }
        substitutes[substitute.Pointer]=original;
        restore.Add(()=>{if(mat && original) mat.SetTexture(id,original);});
        mat.SetTexture(id,substitute);
    }
    private float nextScan;
    private int segment;
    private Material surface;
    private GameObject landscape;
    private Vector3 origin;

    internal int ClimateKey {get;private set;}
    internal int Mode => mode.Value;
    private int Level(int row) => Winter && row>=11 ? 31+row-11 : row >= 11 ? 22+(row-11) : row >= 4 ? (row*2+(Winter?1:0)) : (Mode - 1) * 4 + row;
    internal int Read(int row) => levels[Level(row)].Value;
    private bool Winter => Mode == 2;

    internal HarunaWeather(ConfigFile config, ManualLogSource log, Action changed)
    {
        this.config = config;
        this.log = log;
        this.changed = changed;
        mode = config.Bind("Weather", "Mode", 0, new ConfigDescription("0 original, 1 rain, 2 winter",
            new AcceptableValueRange<int>(0, 2)));
        var percent = new ConfigDescription("Percent", new AcceptableValueRange<int>(0, 100));
        ConfigEntry<int> Tune(string key,int start,int min=0,int max=150) =>
            config.Bind("Weather",key,start,new ConfigDescription("Percent",new AcceptableValueRange<int>(min,max)));
        levels = new[] {
            config.Bind("Weather", "Rain", 65, percent), config.Bind("Weather", "Puddles", 65, percent),
            config.Bind("Weather", "Wetness", 75, percent), config.Bind("Weather", "RainFog", 20, percent),
            config.Bind("Weather", "Snowfall", 65, percent), config.Bind("Weather", "Banks", 70, percent),
            config.Bind("Weather", "RoadSnow", 35, percent), config.Bind("Weather", "WinterFog", 35, percent),
            config.Bind("Weather", "RainSpeed", 190, new ConfigDescription("Rain speed in percent",new AcceptableValueRange<int>(75,300))),
            config.Bind("Weather", "Defoliation", 100, percent),
            config.Bind("Weather","LensRain",65,percent), Tune("SnowSpeed",100,25,200),
            Tune("DropSize",100,25,200),Tune("FlakeSize",100,25,200),
            Tune("DropBrightness",100),Tune("FlakeBrightness",100),
            Tune("RainWind",100,0,200),Tune("SnowWind",100,0,200),
            Tune("TireSpray",100),Tune("PowderTrail",100),
            Tune("RainHalo",85),Tune("SnowHalo",70),
            Tune("Splash",90),Tune("Gloss",85,0,100),
            Tune("AsphaltDarkening",65,0,100),
            Tune("RoadSSR",55,0,100),Tune("RaySteps",20,8,40),Tune("WiperCycles",45,0,120),
            Tune("WiperTrail",70,0,100),Tune("RainSound",45,0,100),Tune("RoofSound",40,0,100),
            Tune("TyreRuts",72,0,100),Tune("BranchSnow",76,0,100),Tune("BankRelief",85,0,100)
        };
    }

    internal void Select(int value)
    {
        mode.Value = value;
        config.Save();
        rebuild = true;
        failed = false;
    }

    internal void Adjust(int row, int value)
    {
        levels[Level(row)].Value = value;
        changed();
        if ((Winter && row>=11) || row < 4 || (Winter && row==4) || row==7 || row is 12 or 13) rebuild = true;
    }

    internal void Tick(bool adjusting)
    {
        try
        {
            if (failed || (adjusting && rebuild)) return;
            ClimateKey=0;
            NativeHudCapture.RainEnabled=false;
            var god = GodConstant.Instance;
            bool meet=god && !god.quittingGame && TapeStudioRuntime.IsParking(god);
            bool outdoors = Mode != 0 && god && !god.quittingGame && god.floatingPoint_drivingScene &&
                ((int)god.scene_currentType == GodConstant.Scene_currentType.FREEROAM ||
                 meet) &&
                GameMaster.Scenes != null && (int)GameMaster.Scenes.CurrentSceneId == SceneId.MountHaruna;
            if (outdoors)
            {
                var dash=god.UI_Data;
                bool transitioning = (!meet && god.floatingPoint_drivingScene.player_changeScene) || god.loading_StayInLoadingScreen ||
                    (dash && dash.uiLoadingScreen && (dash.loading_fadingToBlack || dash.loading_screenIsBlack));
                if (transitioning)
                {
                    outdoors=false;
                    nextScan=Time.unscaledTime+.35f;
                }
            }
            if (network && (!landscape || !surface || !surface.shader || !surface.shader.isSupported ||
                (drops>0 && (!anchor || !precipitation)))) rebuild=true;
            if (rebuild || !outdoors || !network)
            {
                if (owned.Count != 0 || restore.Count != 0) Dispose();
                rebuild = false;
                if (!outdoors || Time.unscaledTime < nextScan) return;
                nextScan = Time.unscaledTime + 1;
                foreach (var candidate in Resources.FindObjectsOfTypeAll<RoadNetwork>())
                {
                    if (!candidate || !candidate.isActiveAndEnabled || candidate.segments_ == null || candidate.segments_.Count == 0) continue;
                    network = candidate;
                    break;
                }
                if (!network) return;
                Begin();
            }

            if (atMeet != meet)
            {
                atMeet=meet;
                rescanAt=Time.unscaledTime+1;
            }
            if (rescanAt>0 && Time.unscaledTime>=rescanAt && (meet || !god.floatingPoint_drivingScene.player_changeScene))
            {
                rescanAt=0;
                UpdateScenery(true);
            }
            var car=god.playerCar;
            bool staging=!meet && !god.gameIsPaused && god.cinematic_playing && (!car || !car.canControl);
            if (landscape.activeSelf==staging) landscape.SetActive(!staging);
            if (staging)
            {
                if (anchor && anchor.gameObject.activeSelf) anchor.gameObject.SetActive(false);
                Quiet();
                checkRoof=0;
                return;
            }
            landscape.transform.position = network.transform.position - origin;
            if (pending == null && segment < network.segments_.Count) pending = BuildRoad();
            if (pending != null && !pending.MoveNext()) pending = null;
            var camera = CameraSystem.WorldCamera;
            if (camera && precipitation) Animate(camera);
            if(camera && !Winter) {
                var driver=DrivingCamera.Current;
                bool cabin=!meet && driver && driver.IsCockpitView && !driver.IsLookingBack && driver.worldView_!=null && CameraSystem.instance_?.appliedView_?.Pointer==driver.worldView_.Pointer;
                bool dry=!precipitation || sheltered;
                RainAudio(cabin,dry || god.gameIsPaused);
                UpdateRainView(camera,cabin,dry);
                if(!dry || NativeHudCapture.RainEnabled)
                    ClimateKey=(dry?0:Read(0))|(cabin?256:0)|(Read(5)<<9)|(Read(3)<<16)|(Read(10)<<23)|int.MinValue;
            } else {
                Quiet();
                if(camera && precipitation && !sheltered) ClimateKey=Read(0)|128|(Read(3)<<16)|(Read(10)<<23);
            }
            if(camera && spray) UpdateSpray(camera,car,meet);
            if(Winter && ruts!=null)SnowTracks(car,meet);
        }
        catch (Exception ex)
        {
            failed = true;
            log.LogWarning($"Weather stopped: {ex}");
            Dispose();
        }
    }

    private T Keep<T>(T obj) where T : Object
    {
        owned.Add(obj);
        if (obj is Material || obj is Mesh || obj is Texture)
            obj.hideFlags=(HideFlags)((int)obj.hideFlags | (int)HideFlags.DontUnloadUnusedAsset);
        return obj;
    }

    private void Begin()
    {
#if NIGHT_TAPE_LAB
        try {
            var depth=Shader.GetGlobalTexture(Id("_CameraDepthTexture"));
            log.LogInfo($"Weather depth: {depth?.name} {depth?.width} {depth?.height} {depth?.GetNativeTexturePtr()}");
        } catch(Exception e) { log.LogInfo($"Weather depth unavailable: {e.Message}"); }
#endif
        origin = network.transform.position;
        landscape = Keep(new GameObject("Haruna seasonal surfaces"));
        segment = 0;
        var lit = Shader.Find("Universal Render Pipeline/Lit");
        if (!lit || !lit.isSupported) throw new InvalidOperationException("URP Lit unavailable");
        surface = Keep(new Material(lit));
        surface.color = Winter ? new Color(.26f,.28f,.31f) : new Color(.075f,.096f,.12f);
        surface.SetFloat(Id("_Smoothness"), Winter ? .18f : .4f+.006f*Read(12));
        surface.SetFloat(Id("_Metallic"), Winter ? 0 : .36f);
        surface.SetFloat(Id("_Cull"), 0);
        if (Winter){
            surface.SetFloat(Id("_SpecularHighlights"), 0);
            if(Read(1)>0)BankMaterial();
            if(Read(2)>0 && Read(11)>0)PrepareRuts(lit);
        }

        UpdateScenery();
        if(Read(2)>0) BuildSpray(lit);
        if (Read(0) > 0) CreatePrecipitation(lit);
        if (!Winter || Read(1) == 0) segment = network.segments_.Count;
        log.LogInfo($"Weather {(Winter ? "winter" : "rain")} ready: {network.segments_.Count} road segments, {drops} particles.");
    }

    private static unsafe int Id(string name)
    {
        fixed (char* chars = name)
        {
            var span = new ManagedSpanWrapper(chars, name.Length);
            return Shader.PropertyToID_Injected(ref span);
        }
    }

    private static unsafe void Glow(Material material, Color tint)
    {
        material.SetColor(Id("_EmissionColor"), tint);
        Enable(material, "_EMISSION");
    }

    private static unsafe void Enable(Material material, string keyword)
    {
        fixed (char* chars = keyword)
        {
            var span = new ManagedSpanWrapper(chars, keyword.Length);
            Material.EnableKeyword_Injected(material.m_CachedPtr, ref span);
        }
    }

    private void UpdateScenery(bool refresh=false)
    {
        int road = 0, ground = 0, trees = 0;
        var cache = new Dictionary<(IntPtr,bool,bool), Texture2D>();
        var powder = new Dictionary<(IntPtr,bool), Texture2D>();
        foreach (var mat in Resources.FindObjectsOfTypeAll<Material>())
        {
            if (!mat || !mat.shader) continue;
            var name = mat.name.ToLowerInvariant().Split('.')[0].Replace(" (instance)", "");
            bool asphalt = name is "generic_road" or "mh_road_blank" or "m_roadseamless";
            bool snow = Winter && name is "generic_grass" or "mh_grass" or "mh_grass_mid" or "mh_grass_far" or "mh_rockface";
            bool tree = Winter && mat.shader.name == "PlanetJem/Foliage";
            if (name is "mh_generic_surface test" or "mh_genericsurface" or "mh_lower_area_surface" or "mh_lower_surface") asphalt=true;
            if ((!asphalt && !snow && !tree) || !covered.Add(mat.Pointer)) continue;
            if (tree || snow)
            {
                var maps = mat.shader.name == "PlanetJem/Terrain Blend"
                    ? new[] { "_TexA", "_TexB", "_TexC" }
                    : new[] { mat.HasProperty(Id("_BaseMap")) ? "_BaseMap" : "_MainTex" };
                foreach (string key in maps)
                {
                    int map = Id(key);
                    if (!mat.HasProperty(map)) continue;
                    var original = mat.GetTexture(map);
                    if (!original || substitutes.ContainsKey(original.Pointer)) continue;
                    bool birch = name.Contains("birch");
                    var cacheKey = (original.Pointer,tree,birch);
                    if (!cache.TryGetValue(cacheKey, out var replacement))
                        cache.Add(cacheKey, replacement = Frost(original, tree));
                    SwapMap(mat,map,original,replacement);
                    if (tree) trees++; else ground++;
                }
            }
            if (!asphalt || Read(2) == 0) continue;
            float amount = Read(2) * .01f;
            if (Winter)
            {
                CoverPavement(mat,amount,powder);
                road++;
                continue;
            }
            int color = Id("_BaseColor"), gloss = Id("_Smoothness");
            if (mat.HasProperty(color))
            {
                var old = mat.GetColor(color);
                restore.Add(() => { if (mat) mat.SetColor(color, old); });
                var tint = new Color(old.r*.52f,old.g*.59f,old.b*.68f,old.a);
                mat.SetColor(color, Color.Lerp(old, tint, Math.Min(1,amount*Read(13)*.015f)));
                road++;
            }
            if (mat.HasProperty(gloss))
            {
                var old = mat.GetFloat(gloss);
                restore.Add(() => { if (mat) mat.SetFloat(gloss, old); });
                mat.SetFloat(gloss, old + (.96f - old) * amount*Read(12)*.01f);
                int bump=Id("_BumpScale");
                if(mat.HasProperty(bump))
                {
                    float depth=mat.GetFloat(bump);
                    restore.Add(()=>{if(mat)mat.SetFloat(bump,depth);});
                    mat.SetFloat(bump,depth*(1-.66f*amount));
                }
            }
        }
        log.LogInfo($"Weather materials: road={road}, ground={ground}, foliage={trees}.");
        if (refresh || Read(3) == 0) return;
        bool fog = RenderSettings.fog;
        var density = RenderSettings.fogDensity;
        var colorBefore = RenderSettings.fogColor;
        var fogMode = RenderSettings.fogMode;
        restore.Add(() => {
            RenderSettings.fog = fog;
            RenderSettings.fogMode = fogMode;
            RenderSettings.fogDensity = density;
            RenderSettings.fogColor = colorBefore;
        });
        RenderSettings.fog = true;
        RenderSettings.fogMode = (FogMode)FogMode.ExponentialSquared;
        RenderSettings.fogColor = Winter ? new Color(.12f,.15f,.2f) : new Color(.055f,.07f,.09f);
        RenderSettings.fogDensity = .00008f * Read(3);
    }

    private void CoverPavement(Material mat, float amount, Dictionary<(IntPtr,bool),Texture2D> powder)
    {
        bool terrain = mat.shader.name == "PlanetJem/Terrain Blend";
        bool apron = terrain || mat.name.Contains("blank", StringComparison.OrdinalIgnoreCase) || mat.name.Contains("seamless", StringComparison.OrdinalIgnoreCase);
        foreach (var key in terrain ? new[]{"_TexA","_TexB","_TexC"} : new[]{"_BaseMap"})
        {
            int id=Id(key);
            if (!mat.HasProperty(id)) continue;
            var original=mat.GetTexture(id);
            if (!original || substitutes.ContainsKey(original.Pointer)) continue;
            if (!powder.TryGetValue((original.Pointer,apron),out var snow))
                powder.Add((original.Pointer,apron),snow=Frost(original,false,amount,apron));
            SwapMap(mat,id,original,snow);
        }
        foreach (var key in new[]{"_Metallic","_Smoothness","_SmoothnessA","_SmoothnessB","_SmoothnessC","_BumpScale"})
        {
            int id=Id(key);
            if (!mat.HasProperty(id)) continue;
            float old=mat.GetFloat(id);
            restore.Add(()=>{if(mat) mat.SetFloat(id,old);});
            float limit=key=="_BumpScale"?.4f:key=="_Metallic"?0:.09f;
            mat.SetFloat(id,old+(Math.Min(old,limit)-old)*amount);
        }
        int tint=Id("_BaseColor");
        if (!mat.HasProperty(tint)) return;
        var before=mat.GetColor(tint);
        restore.Add(()=>{if(mat) mat.SetColor(tint,before);});
        var lot = mat.name.Contains("blank", StringComparison.OrdinalIgnoreCase) ||
                  mat.name.Contains("surface", StringComparison.OrdinalIgnoreCase);
        var snowTint=lot ? new Color(.82f,.89f,.99f,before.a) : new Color(.72f,.74f,.76f,before.a);
        mat.SetColor(tint,Color.Lerp(before,snowTint,amount));
    }

    internal MountainDetail Mountain;
    private Texture2D Frost(Texture source, bool tree, float pavement=0, bool apron=false)
    {
        int limit=tree?1024:512;
        float ratio=Math.Min(1f,limit/(float)Math.Max(source.width,source.height));
        int w=Math.Max(1,(int)(source.width*ratio)),h=Math.Max(1,(int)(source.height*ratio));
        var target = RenderTexture.GetTemporary(w,h,0,(RenderTextureFormat)RenderTextureFormat.ARGB32,
            (RenderTextureReadWrite)RenderTextureReadWrite.sRGB);
        var previous = RenderTexture.active;
        var result = Keep(new Texture2D(w,h,(TextureFormat)TextureFormat.RGBA32,true,false));
        try
        {
            Graphics.Blit(source, target);
            RenderTexture.active = target;
            result.ReadPixels(new Rect(0,0,w,h),0,0,false);
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
        }
        var pixels = result.GetPixels32();
        var colors = pixels.AsSpan();
        string atlas = source.name.ToLowerInvariant();
        bool pine = atlas.StartsWith("pine_");
        bool distant = atlas.Contains("billboard") && !pine && !atlas.StartsWith("bush");
        // The viewpoint relies on the silhouette of the hedge and distant canopy.
        bool hedge=atlas.StartsWith("bush");
        bool backdrop=tree && (hedge || distant);
        if(tree){
            Canopy(colors,w,h,atlas,pine,backdrop,Read(4));
            result.wrapMode=source.wrapMode;
            result.anisoLevel=source.anisoLevel;
            result.SetPixels32(pixels);
            result.Apply(true,true);
            return result;
        }
        for (int i = 0; i < colors.Length; i++)
        {
            ref var c = ref colors[i];
            if (pavement>0)
            {
                float u=(i%w)*6.283185f/w, v=(i/w)*6.283185f/h;
                float patch=MathF.Sin(3*u+MathF.Sin(4*v))+MathF.Cos(5*v-2*u)+.45f*MathF.Sin(13*u+7*v);
                float blend=Math.Clamp(pavement+patch*.24f,0,1)*Math.Min(1,pavement*4);
                float grey=(c.r+c.g+c.b)/3f;
                float grains=SnowPattern.Drift((i%w)/(float)w,(i/w)/(float)h);
                float crust=Math.Clamp(91+grey*.25f+patch*6+(grains-.5f)*33,78,144);
                c.r=(byte)(c.r+(crust+(apron?17:0)-c.r)*blend);
                c.g=(byte)(c.g+(crust+(apron?23:4)-c.g)*blend);
                c.b=(byte)(c.b+(crust+(apron?31:9)-c.b)*blend);
                continue;
            }
            if (c.a == 0) continue;
            int shade = (c.r + c.g + c.b) / 3;
            float cover=SnowPattern.Field((i%w)*.036f,(i/w)*.061f);
            int ice = (int)(76+shade*.41f+74*cover);
            c.r = (byte)Math.Min(235, ice);
            c.g = (byte)Math.Min(245, ice + 9);
            c.b = (byte)Math.Min(255, ice + 21);
        }
        result.SetPixels32(pixels);
        result.Apply(true,true);
        return result;
    }

    public void Dispose()
    {
        Mountain?.Clear();
        Quiet();
        rainBed=roofBed=null;
        NativeHudCapture.RainEnabled=false;
        RestoreNeon();
        ResetCameraDepth();
        if (landscape) landscape.SetActive(false);
        if (anchor) anchor.gameObject.SetActive(false);
        foreach (var undo in restore)
        {
            try { undo(); } catch (Exception ex) { log.LogWarning(ex.Message); }
        }
        restore.Clear();
        // Catch material instances cloned while the weather textures were bound.
        if (substitutes.Count>0)
        {
            int[] ids={Id("_BaseMap"),Id("_TexA"),Id("_TexB"),Id("_TexC")};
            foreach(var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (!m || !m.shader) continue;
                string shader=m.shader.name;
                if (shader is not ("PlanetJem/Foliage" or "PlanetJem/Terrain Blend" or "Universal Render Pipeline/Lit")) continue;
                int count=shader=="PlanetJem/Terrain Blend"?4:1;
                for(int i=0;i<count;i++)
                {
                    if(!m.HasProperty(ids[i])) continue;
                    var current=m.GetTexture(ids[i]);
                    if(current && substitutes.TryGetValue(current.Pointer,out var source) && source)
                        m.SetTexture(ids[i],source);
                }
            }
        }
        int lost=0;
        foreach(var item in preserved.Values)
        {
            if(item.texture) item.texture.hideFlags=item.flags;
            else lost++;
        }
        if(preserved.Count>0) log.LogInfo($"Weather restore: {preserved.Count} original textures, {lost} lost.");
        preserved.Clear();
        substitutes.Clear();
        covered.Clear();
        atMeet=false;
        rescanAt=0;
        foreach (var obj in owned) if (obj) Object.Destroy(obj);
        owned.Clear();
        pending?.Dispose();
        pending = null;
        network = null;
        precipitation = null;
        splashes=null;
        impactPoints=null;
        glassCabin=null;glassCar=IntPtr.Zero;
        ruts=null;
        spray=null;
        mistPoints=null;
        ClimateKey=0;
        drops = 0;
        total = 0;
    }
}


