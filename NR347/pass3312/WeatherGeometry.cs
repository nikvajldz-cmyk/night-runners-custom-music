using System;
using Vec = System.Numerics.Vector3;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;

internal sealed partial class HarunaWeather
{
    private Mesh precipitation;
    private Transform anchor;
    private Il2CppStructArray<Vector3> vertices;
    private Vector3[] seeds;
    private int drops, total;
    private float checkRoof;
    private bool sheltered;
    private float clearance;
    private IEnumerator<int> pending;

    private Mesh MakeMesh(string name, Material material, Vector3[] points, int[] faces, out Transform transform)
    {
        var obj = Keep(new GameObject(name));
        transform = obj.transform;
        var mesh = Keep(new Mesh { name = name });
        mesh.vertices = points;
        mesh.triangles = faces;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        obj.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = obj.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = (ShadowCastingMode)ShadowCastingMode.Off;
        renderer.receiveShadows = Winter;
        return mesh;
    }

    private void CreatePrecipitation(Shader lit)
    {
        drops = Read(0) * (Winter ? 18 : 36);
        priorLocal=null;
        fall = 0;
        lastRainTime = Time.time;
        var random = new System.Random(348);
        seeds = new Vector3[drops];
        var indices = new int[drops * 6];
        for (int i = 0; i < drops; i++)
        {
            seeds[i] = new Vector3(random.NextSingle()*30,random.NextSingle()*15,random.NextSingle()*30);
            int k = i * 4;
            int j = i * 6;
            indices[j] = k;
            indices[j+1] = indices[j+3] = k+1;
            indices[j+2] = indices[j+5] = k+2;
            indices[j+4] = k+3;
        }
        var mat = Keep(new Material(lit));
        mat.SetFloat(Id("_Cull"), 0);
        mat.color = Winter ? new Color(.78f,.84f,.94f) : new Color(.22f,.3f,.39f);
        Glow(mat, Winter ? new Color(.14f,.16f,.19f) : new Color(.045f,.06f,.085f));
        precipitation = MakeMesh(Winter ? "Haruna snow" : "Haruna rain", mat, new Vector3[drops*4], indices, out anchor);
        float brightness=Read(7)*.01f;
        if(Winter) SoftDisc(mat,precipitation,drops,Math.Min(1,.74f*brightness));
        else
        {
            SoftenRain(mat);
            if(Read(2)>0 || Read(1)>0) CreateSplashes(lit);
        }
        precipitation.MarkDynamic();
        vertices = new Il2CppStructArray<Vector3>(drops*4);
        var normals = new Vector3[drops*4];
        Array.Fill(normals, Vector3.up);
        precipitation.normals = normals;
    }

    private float fall, lastRainTime;

    private void SoftenRain(Material mat)
    {
        mat.SetFloat(Id("_Surface"),1);
        mat.SetFloat(Id("_SrcBlend"),5);
        mat.SetFloat(Id("_DstBlend"),10);
        mat.SetFloat(Id("_ZWrite"),0);
        mat.SetFloat(Id("_Smoothness"),.25f);
        mat.renderQueue = 3000;
        Enable(mat,"_SURFACE_TYPE_TRANSPARENT");
        mat.color = new Color(.34f,.39f,.46f,.0055f*Read(7));
        var map = Keep(new Texture2D(8,32,(TextureFormat)TextureFormat.RGBA32,false,false));
        var pixels = new Color32[256];
        for (int i=0;i<256;i++)
        {
            float x=(i%8-3.5f)/4, y=(i/8+.5f)/32;
            float opacity = MathF.Exp(-3*x*x) * MathF.Min(1, y*9) * MathF.Pow(1-y,.7f);
            pixels[i]=new Color32(255,255,255,(byte)(opacity*255));
        }
        map.SetPixels32(pixels);
        map.Apply(false,true);
        mat.SetTexture(Id("_BaseMap"),map);
        var uv = new Vector2[4*drops];
        for (int j=0;j<uv.Length;j++) uv[j]=new Vector2((j>>1)&1,j&1);
        precipitation.uv=uv;
    }

    private static float Wrap(float v, float width) => v - width * MathF.Floor(v / width) - width * .5f;

    private void Animate(Camera camera)
    {
        var transform = camera.transform;
        var p = transform.position;
        float time = Time.time;
        if (time >= checkRoof)
        {
            checkRoof = time + .18f;
            var look = transform.forward;
            look.y = 0;
            clearance = 0;
            for (float distance = 0; distance <= 12; distance += 3)
            {
                if (!Physics.Raycast(p + look * distance, Vector3.up, 16, (1<<15)|(1<<17))) break;
                clearance = distance + 2;
            }
            sheltered = clearance > 12;
            anchor.gameObject.SetActive(!sheltered);
        }
        if (sheltered) return;
        anchor.position = p;
        var local = network.transform.InverseTransformPoint(p);
        var r = transform.right;
        var u = transform.up;
        var right = new Vec(r.x,r.y,r.z);
        var up = new Vec(u.x,u.y,u.z);
        var here=new Vec(local.x,local.y,local.z);
        float dt=time-lastRainTime;
        var velocity=priorLocal.HasValue && dt>.001f ? (here-priorLocal.Value)/dt : Vec.Zero;
        priorLocal=here;
        if(velocity.LengthSquared()>11025) velocity=Vec.Zero;
        motion=Vec.Lerp(motion,velocity,Math.Clamp(dt*12,0,1));
        if(!Winter && splashes) RainImpacts(p,transform.forward,right,up,time);
        var buffer = System.Runtime.InteropServices.MemoryMarshal.Cast<Vector3,Vec>(vertices.AsSpan());
        bool winter = Winter;
        float speed=Read(winter?5:4)*.01f;
        float particleSize=Read(6)*.01f;
        float wind=Read(8)*.01f;
        fall += (time-lastRainTime)*speed;
        lastRainTime = time;
        float cutoff = Math.Max(3.5f, clearance*clearance);
        for (int i = 0; i < drops; i++)
        {
            var seed = seeds[i];
            float phase = seed.x * .033f;
            float drift = winter ? MathF.Sin(seed.z + time * .85f) * .55f : time * (1.3f + .4f*phase) + .36f*MathF.Sin(time*1.6f+seed.z*.16f);
            var center = new Vec(Wrap(seed.x + (drift + time * .85f)*wind - local.x,30),
                Wrap(seed.y - fall*(winter ? 1.15f+phase : 15+phase*4) - local.y,15),
                Wrap(seed.z - local.z,30));
            float size = Math.Clamp((center.LengthSquared() - cutoff)*.16f,0,1) * (.6f + phase*.7f);
            size*=particleSize;
            if(winter) size*=.5f+.48f*MathF.Abs(MathF.Sin(seed.z*44f));
            var dx = right * (size * (winter ? .021f : .008f));
            var dy = winter ? up*(size*.021f) :
                (new Vec((-2.15f-.4f*phase)*wind,(15+phase*4)*speed,0)+motion)*(.0048f*size);
            int k = i*4;
            buffer[k] = center - dx - dy;
            buffer[k+1] = center - dx + dy;
            buffer[k+2] = center + dx - dy;
            buffer[k+3] = center + dx + dy;
        }
        precipitation.vertices = vertices;
        precipitation.bounds = new Bounds(Vector3.zero, new Vector3(32,18,32));
    }

    private static bool Project(Vector3 point, out Vector3 projected)
    {
        if (Physics.Raycast(point + Vector3.up * 1.7f, Vector3.down, out var hit, 3.4f,
            (1<<15)|(1<<17)|1, (QueryTriggerInteraction)QueryTriggerInteraction.Ignore) && hit.normal.y > .72f)
        {
            projected = hit.point;
            return true;
        }
        projected = point;
        return false;
    }

    private IEnumerator<int> BuildRoad()
    {
        var road = network.segments_[segment++];
        if (road == null || !road.RoadType || road.Length < (Winter ? 1f : 16f)) yield break;
        float length=road.Length;
        int slices=Math.Min(2900,(int)MathF.Ceiling(length/.88f));
        int batch = 0;
        var frame = network.transform;
        var points = new List<Vector3>();
        var faces = new List<int>();
        var tex = new List<Vector2>();
        var random = new System.Random(985 + segment);
        float halfWidth = Math.Max(2.6f,road.RoadType.TotalWidth * .5f);
        float amount = Read(1)*.01f;
        float relief=Winter?Read(13)*.01f:0;
        for (int side = -1; side <= 1; side += 2)
        {
            int previous = -1;
            float lastD=-10;
            int sampleIndex=0;
            Vector3 lastBase=default;
            for (float d = Winter ? .01f : 7; d < (Winter ? length : length - 7);
                 d = Winter ? (++sampleIndex > slices ? length : Math.Min(length-.01f,length*sampleIndex/slices)) : d+5f+random.NextSingle()*6)
            {
                if (++batch > (Winter ? 85 : 36))
                {
                    batch = 0;
                    yield return 0;
                }
                if (!road.TryGetCenterPose(d, out var position, out var tangent)) continue;
                var center = frame.TransformPoint(position);
                var forward = frame.TransformDirection(tangent).normalized;
                var lateral = Vector3.Cross(Vector3.up,forward).normalized * side;
                if (Winter)
                {
                    // Sample the verge and the inside shoulder separately on banked bends.
                    float width=halfWidth+.28f;
                    var edge=center+lateral*width;
                    if (!Project(center+lateral*(width-.85f),out var inner)) continue;
                    if (Math.Abs(inner.y-center.y)>1.05f) continue;
                    if (!Project(edge,out var basePoint) || Math.Abs(basePoint.y-inner.y)>.32f)
                        basePoint=inner+lateral*.85f;
                    var shift=frame.position-origin;
                    basePoint-=shift;
                    inner-=shift;
                    if (previous>=0 && d-lastD<5 && Math.Abs(basePoint.y-lastBase.y)<.8f)
                    {
                        float delta=Math.Clamp(basePoint.y-lastBase.y,-.28f*(d-lastD),.28f*(d-lastD));
                        basePoint.y=lastBase.y+delta;
                    }
                    const int cells=10;
                    float seed=segment*13+side*3;
                    float drift=SnowPattern.Field(d*.071f,seed);
                    float clump=SnowPattern.Field(d*.49f,seed+1);

                    float height=amount*(.17f+.34f*drift+.11f*clump);
                    float spread=(.91f+.46f*drift+.22f*clump)*(.68f+.32f*amount);
                    float crest=.43f+.17f*SnowPattern.Field(d*.17f,seed+4);
                    float toe=-.39f-.11f*drift-.06f*clump;
                    int start=points.Count;
                    for(int j=0;j<=cells;j++){
                        float t=j/(float)cells;
                        float shelf=SnowPattern.Profile(t,.24f+.07f*clump);
                        float ridge=SnowPattern.Profile(t,crest)*.90f+shelf*(.08f+.20f*clump);
                        float rough=(SnowPattern.Field(d*1.7f,t*6+seed)-.5f)*.14f*relief;
                        float x=toe+t*spread;
                        float y=height*ridge*(1+rough)-.046f*(1-ridge)-.13f*SnowPattern.Fade((t-.82f)/.18f);
                        var foot=x<0?Vector3.Lerp(basePoint,inner,-x/.85f):basePoint+lateral*x;
                        points.Add(foot+Vector3.up*y);
                        tex.Add(new Vector2(t*.74f+.09f*drift,d*.46f+seed+.14f*clump));
                    }
                    if (previous>=0 && d-lastD<5 && (lastBase-basePoint).sqrMagnitude<29 && Math.Abs(lastBase.y-basePoint.y)<1.1f)
                    {
                        for (int n=0;n<cells;n++)
                        {
                            int a=previous+n,b=start+n;
                            if (side>0) faces.AddRange(new[] {a,b,a+1,a+1,b,b+1});
                            else faces.AddRange(new[] {a,a+1,b,a+1,b+1,b});
                        }
                        total++;
                    }
                    lastBase=basePoint;
                    lastD=d;
                    previous=start;
                }
                else if (random.NextSingle() < amount)
                {
                    var spot = center + lateral * (halfWidth * (.25f + random.NextSingle()*.58f));
                    if (!Project(spot,out var basePoint)) continue;
                    int start = points.Count;
                    points.Add(basePoint + Vector3.up*.009f);
                    tex.Add(new Vector2(.5f,.5f));
                    float radius = .32f + random.NextSingle()*.63f;
                    for (int n=0; n<16; n++)
                    {
                        float angle = n * MathF.PI / 8;
                        float r = radius * (.74f + random.NextSingle()*.4f);
                        var sample = spot + forward*(2*r*MathF.Cos(angle)) + lateral*(r*MathF.Sin(angle));
                        if (!Project(sample,out var rim) || Math.Abs(rim.y-basePoint.y) > .4f) rim = basePoint;
                        points.Add(rim + Vector3.up*.008f);
                        tex.Add(new Vector2(.5f+.5f*MathF.Cos(angle),.5f+.5f*MathF.Sin(angle)));
                        int a = start+1+n, b = start+1+(n+1)%16;
                        faces.Add(start);
                        faces.Add(side > 0 ? a : b);
                        faces.Add(side > 0 ? b : a);
                    }
                    total++;
                }
            }
        }
        if (faces.Count > 0)
        {
            var sheet=MakeMesh(Winter ? "Snow banks" : "Rain pools", surface,points.ToArray(),faces.ToArray(),out var root);
            sheet.uv=tex.ToArray();
            if(Winter){
                try{sheet.RecalculateTangents();}catch(MissingMethodException){surface.SetFloat(Id("_BumpScale"),0);}
            }
            root.SetParent(landscape.transform,!Winter);
        }
        if (segment == network.segments_.Count) log.LogInfo($"Weather surfaces: {total} sections, sheltered={sheltered}.");
    }
}


