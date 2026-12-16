using HarmonyLib;
using RimUnity;
using Waylith.Rendering;
namespace FullVerify;
static partial class Runner
{
    static readonly List<object> bindings=new();
    static bool pinned;
    static void Seed(ParticleSystem __instance)
    {
        if(!__instance.useAutoRandomSeed)return;
        uint hash=2166136261;
        for(var t=__instance.transform;t!=null;t=t.parent)
            foreach(char c in t.gameObject.name)hash=unchecked((hash^c)*16777619u);
        __instance.useAutoRandomSeed=false;
        __instance.randomSeed=hash|1;
    }
    static void IsolateDisplay()
    {
        // Runs only after both colony views have been taken in this temporary process.
        var scene=(List<GameObject>)AccessTools.Field(typeof(RimUnity.Runtime.NativeRuntime),"Objects").GetValue(null);
        foreach(var go in scene.ToArray())if(go)foreach(var c in go.GetComponents<MonoBehaviour>())
            if(c.isActiveAndEnabled && c is ParticleSystemRenderer or LineRenderer or TrailRenderer or MeshRenderer or SkinnedMeshRenderer)
                c.enabled=false;
    }
    static void InstrumentClocks()
    {
        var debug=typeof(ParticleSystem).Assembly.GetType("RimUnity.Diagnostics.ParticleDebugWindow");
        Patch(debug,"CaptureFinalFrame",nameof(FinalBindings));
        Patch(typeof(RimUnity.Graphics),"DrawMesh",nameof(SubmitClock));
    }
    static void SubmitClock(RimUnity.Material material)
    {
        if((!pinned && page!="")||!material||!material.HasProperty("_Time"))return;
        float t=RimUnity.Time.time;
        material.SetVector("_Time",new(t/20,t,2*t,3*t));
    }
    static void FinalBindings(MeshDrawFrame __0)
    {
        if(!sample||__0==null)return;
        foreach(var item in __0.Draws){
            var shader=item.Binding.Shader.Key;
            if(!shader.StartsWith("RimUnity"))continue;
            var u=item.HasOverride?item.Uniforms:item.Binding.Uniforms;
            foreach(var s in item.Binding.MaterialLayout.UniformSlots)
                if(s.PropertyName=="_Time"){
                    var v=u.ReadVector4(s.Offset);
                    bindings.Add(new{shader,t=v.Y,global=RimUnity.Shader.GetGlobalVector("_Time").y});
                }
        }
    }
}
