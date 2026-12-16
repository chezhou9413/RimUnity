using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using HarmonyLib;
using RimUnity;
using PS=RimUnity.ParticleSystem;
using V=RimUnity.Vector3;

namespace FullVerify;
static partial class Runner
{
    static bool sample;
    static int current;
    static readonly Dictionary<GameObject,int> cells=new();
    static readonly List<object> uploads=new(),draws=new(),cameras=new();
    static readonly List<string> layouts=new();
    static readonly Dictionary<string,int> events=new();
    static readonly Dictionary<Mesh,int> meshes=new();
    static void Install()
    {
        var batch=typeof(PS).Assembly.GetType("RimUnity.ParticleDrawBatch");
        Patch(batch,"TryAppend",nameof(Input),true);
        Patch(batch,"TryAppendStrip",nameof(Input),true);
        Patch(typeof(Graphics),"DrawMesh",nameof(Draw),true);
        foreach(var t in new[]{typeof(ParticleSystemRenderer),typeof(TrailRenderer),typeof(LineRenderer)})Patch(t,"Draw",nameof(Owner));
        Patch(typeof(Camera),"Render",nameof(CameraOrder));
        Patch(typeof(PS),"TriggerAction",nameof(Kill));
        Patch(typeof(PS),"StartSubEmission",nameof(Sub));
        Patch(typeof(PS).Assembly.GetType("RimUnity.BridgeTime"),"Step",nameof(Step),true);
    }
    static void Step(ref float __result){if(page!="")__result=dt;}
    static int Id(Component c){
        for(var t=c.transform;t!=null;t=t.parent)if(cells.TryGetValue(t.gameObject,out int id))return id;
        return 0;
    }
    static void Kill(PS __instance,ParticleSystemOverlapAction __2){if(__2==ParticleSystemOverlapAction.Kill)Count(__instance,"kill",1);}
    static void Sub(PS __instance,PS.SubEmitter __1)=>Count(__instance,"sub"+__1.type,1);
    internal static void Count(Component c,string name,int n){
        string k=Id(c)+"-"+name;
        events[k]=events.GetValueOrDefault(k)+n;
    }
    static bool hiddenControl;
    static bool Owner(Component __instance){if(sample)current=Id(__instance);return !hiddenControl;}
    static void CameraOrder(Camera __instance){if(sample)cameras.Add(new{__instance.name,depth=__instance.depth.ToString()});}
    static object Mat(Material m)=>m==null?null:new{m.name,shader=m.shader.name,shaderKey=m.shader.EngineShader.Key,m.renderQueue,m.passCount};
    static string Hash<T>(T[] data) where T:unmanaged=>Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(data.AsSpan())));
    static byte[] Copy<T>(object data) where T:unmanaged=>MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan((List<T>)data)).ToArray();
    static byte[] Raw(object data)=> (byte[])typeof(Runner).GetMethod(nameof(Copy),BindingFlags.Static|BindingFlags.NonPublic).MakeGenericMethod(data.GetType().GenericTypeArguments[0]).Invoke(null,new[]{data});
    static float[] Vec(V v)=>new[]{v.x,v.y,v.z};
    static object Box(Bounds b)=>new{center=Vec(b.center),size=Vec(b.size)};
    static void Input(object[] __args,bool __result)
    {
        if(!sample)return;
        var a=__args;
        bool strip=a.Length==8;
        int start=strip?2:3;
        object packed=strip?null:a[11];
        layouts.Add(current+":"+(strip?a[3]==null?"strip":"lit":packed==null?"split":"packed"));
        var index=(List<int>)a[strip?7:10];
        int n=((IList)(packed??a[start])).Count;
        byte[] bytes;
        if(packed!=null)bytes=Raw(packed);
        else{
            var channels=a.Skip(start).Take(strip?5:7).Where(v=>v!=null).Select(Raw).ToArray();
            bytes=new byte[channels.Sum(ch=>ch.Length)];
            int offset=0;
            for(int i=0;i<n;i++)foreach(var ch in channels){
                int stride=ch.Length/n;
                Buffer.BlockCopy(ch,i*stride,bytes,offset,stride);offset+=stride;
            }
        }
        Bounds bounds=default;
        if(n>0){
            var stride=bytes.Length/n;
            bounds=new Bounds(MemoryMarshal.Read<V>(bytes),V.zero);
            for(int i=1;i<n;i++)bounds.Encapsulate(MemoryMarshal.Read<V>(bytes.AsSpan(i*stride)));
        }
        uploads.Add(new{cell=current,mat=Mat((Material)a[0]),layer=a[1],batch=__result,n,indices=index.Count,bounds=Box(bounds),v=Hash(bytes),i=Hash(index.ToArray())});
    }
    static unsafe string Digest(object b)
    {
        object Field(string k)=>b.GetType().GetProperty(k)?.GetValue(b)??AccessTools.Field(b.GetType(),k).GetValue(b);
        var ptr=Field("Pointer");
        void* p=ptr is IntPtr v?(void*)v:Pointer.Unbox(ptr);
        return Convert.ToHexString(SHA256.HashData(new ReadOnlySpan<byte>(p,(int)Field("LengthBytes"))));
    }
    static void Draw(Mesh mesh,Material material,int layer,int submesh,Matrix4x4 matrix)
    {
        if(!sample||!mesh||!material)return;
        var storage=mesh.EngineMesh.CpuStorage;
        bool first=meshes.TryAdd(mesh,meshes.Count);
        draws.Add(new{slot=meshes[mesh],submesh,layer,mat=Mat(material),transform=Hash(new[]{matrix}),vertices=first?mesh.vertexCount:0,
            indices=mesh.GetIndices(submesh).Length,bounds=Box(mesh.bounds),
            v=first?Digest(storage.GetVertexStream(0)):null,i=first?Digest(storage.GetIndexBuffer()):null});
    }
    static object State(PS ps)
    {
        int points=0,segments=0;
        foreach(var key in new[]{"trailStates","ribbons"}){
            var dict=(IDictionary)AccessTools.Field(typeof(PS),key).GetValue(ps);
            foreach(object trail in dict.Values){
                var n=((IList)AccessTools.Field(trail.GetType(),"points").GetValue(trail)).Count;
                points+=n;segments+=Math.Max(n-1,0);
            }
        }
        var p=new PS.Particle[ps.particleCount];ps.GetParticles(p);
        using var h=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Put<T>(T v) where T:unmanaged=>h.AppendData(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref v,1)));
        foreach(var q in p){Put(q.position);Put(q.velocity);Put(q.animatedVelocity);Put(q.rotation3D);Put(q.angularVelocity3D);
            Put(q.startSize3D);Put(q.startColor);Put(q.remainingLifetime);Put(q.startLifetime);Put(q.randomSeed);}
        return new{ps.particleCount,points,segments,space=ps.main.simulationSpace.ToString(),sha=Convert.ToHexString(h.GetHashAndReset())};
    }
    static void Begin(){
        bindings.Clear();uploads.Clear();draws.Clear();layouts.Clear();cameras.Clear();meshes.Clear();sample=true;
    }
    static void Snapshot(string key){
        sample=false;
        var objects=(List<GameObject>)AccessTools.Field(typeof(RimUnity.Runtime.NativeRuntime),"Objects").GetValue(null);
        var entities=new List<object>();
        foreach(var go in objects.ToArray())if(go)foreach(var c in go.GetComponents<MonoBehaviour>()){
            object info=c switch{
                PS ps=>State(ps),
                ParticleSystemRenderer r=>new{mat=Mat(r.sharedMaterial),trail=Mat(r.trailMaterial),mode=r.renderMode.ToString(),sort=r.sortMode.ToString(),align=r.alignment.ToString()},
                LineRenderer l=>new{mat=Mat(l.sharedMaterial),l.sortingOrder,l.positionCount,l.loop},
                TrailRenderer t=>new{mat=Mat(t.sharedMaterial),t.sortingOrder,t.positionCount,t.emitting},
                _=>null
            };
            if(info!=null)entities.Add(new{cell=Id(c),kind=c.GetType().Name,go.name,go.layer,active=c.isActiveAndEnabled,info});
        }
        Write(key+".json",new{entities,events,uploads,draws,cameras,position=Vec(Camera.main.transform.position),Camera.main.orthographicSize,mask=RimUnityMod.Bloom.EffectiveLayerMask});
        Write(key+".meta.json",new{layouts,bindings,clock=RimUnity.Time.time,projection=Vec(Camera.main.WorldToScreenPoint(Center(0))),tick=Verse.Find.TickManager.TicksGame});
    }
}
