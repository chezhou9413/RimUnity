using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using HarmonyLib;
using Verse;
using Waylith;
using R=RimUnity;

namespace FullVerify;

[StaticConstructorOnStartup]
static partial class Runner
{
    static string path;
    static readonly Harmony hooks=new("chezhou.fullverify");
    static IEnumerator<int> steps;
    static int delay;
    static float dt;
    static bool? bloom;
    static void ApplyLayer(ref bool __1){if(bloom.HasValue)__1=bloom.Value;}
    static void Origin(){
        foreach(string prop in new[]{"time","unscaledTime","smoothDeltaTime"})AccessTools.Property(typeof(R.Time),prop).SetValue(null,0f);
    }
    static bool lab;
    static string page="";
    static readonly JsonSerializerOptions opts=new(){IncludeFields=false};
    static Runner()
    {
        if(!GenCommandLine.CommandLineArgPassed("fullverify") || !GenCommandLine.TryGetCommandLineArg("savedatafolder",out _)) return;
        if(GenCommandLine.CommandLineArgPassed("lockUniforms"))
        {
            Patch(typeof(R.ParticleSystem),"ResetPlayback",nameof(Seed));
            Patch(typeof(R.Time),"Advance",nameof(Clock));
        }
        LongEventHandler.ExecuteWhenFinished(()=> EngineApplication.Instance.PrePollEvents+=Poll);
    }
    static void Write(string file,object obj)=>File.WriteAllText(Path.Combine(path,file),JsonSerializer.Serialize(obj,opts));
    static void Poll(EngineApplication app)
    {
        try{
            if(LongEventHandler.AnyEventNowOrWaiting || Current.ProgramState!=ProgramState.Playing || Find.CurrentMap==null || !R.RimUnityMod.IsRuntimeReady) return;
            path=GenFilePaths.SaveDataFolderPath;
            Find.TickManager.CurTimeSpeed=TimeSpeed.Paused;
            if(delay-->0)return;
            steps??=Sequence().GetEnumerator();
            if(steps.MoveNext()){delay=steps.Current;return;}
            File.WriteAllText(Path.Combine(path,"done"),"ok");
        }catch(Exception ex){Log.Error("[FullVerify] "+ex);File.WriteAllText(Path.Combine(path,"failed"),ex.ToString());}
        app.PrePollEvents-=Poll;
        app.RequestShutdown("FullVerify");
    }
    static void Identity()
    {
        var target=JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(Path.Combine(path,"expected.json")));
        var rows=target.Select(pair=>{
            var a=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name==pair.Key);
            var sha=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(a.Location)));
            if(sha!=pair.Value)throw new Exception(a.Location+" hash "+sha);
            return new{pair.Key,a.Location,sha};
        }).ToArray();
        var id=new {rows,R.RuntimeInfo.IsStandalone,R.RuntimeInfo.Provider,R.RuntimeInfo.ResourceRoot,R.RuntimeInfo.EmbeddedCopies,R.RuntimeInfo.Version,
        mods=LoadedModManager.RunningModsListForReading.Select(m=>m.PackageId).ToArray()};
        Write("identity.json",id);Log.Message("[FullVerify] "+JsonSerializer.Serialize(id));
        if(!R.RuntimeInfo.IsStandalone)throw new Exception("Not standalone");
    }
    static void Clock(ref float __0)=>__0=dt;
    static bool Ui()
    {
        if(page.Length>0){
            for(int i=0;i<12;i++){
                float w=UI.screenWidth/4f,h=UI.screenHeight/3f;
                float x=i%4*w,y=i/4*h;
                Widgets.DrawBoxSolid(new UnityEngine.Rect(x,y,w,1),UnityEngine.Color.gray);
                Widgets.DrawBoxSolid(new UnityEngine.Rect(x,y,1,h),UnityEngine.Color.gray);
                Widgets.Label(new UnityEngine.Rect(x+8,y+4,w-16,25),page+" "+(i+1).ToString("00"));
            }
        }
        return false;
    }
    static void Patch(Type type,string name,string method,bool post=false)
    {
        var m=new HarmonyMethod(typeof(Runner),method);
        hooks.Patch(AccessTools.Method(type,name),post?null:m,post?m:null);
    }
    static IEnumerable<int> Sequence()
    {
        Identity();Install();
        if(GenCommandLine.CommandLineArgPassed("lockUniforms"))InstrumentClocks();
        lab=GenCommandLine.CommandLineArgPassed("quicktest");
        if(!GenCommandLine.CommandLineArgPassed("lockUniforms"))Patch(typeof(R.Time),"Advance",nameof(Clock));
        Patch(typeof(R.Rendering.BloomSettings),"SetLayerEnabled",nameof(ApplyLayer));
        Origin();
        Patch(typeof(RimWorld.UIRoot_Play),"UIRootOnGUI",nameof(Ui));
        yield return 40;
        var map=Find.CurrentMap;
        var cell=map.mapPawns.FreeColonistsSpawned.FirstOrDefault()?.Position??map.Center;
        Find.CameraDriver.SetRootPosAndSize(cell.ToVector3Shifted(),14);
        yield return 24;
        Log.Message("[FullVerify] "+R.Camera.main.transform.position+" "+R.Camera.main.orthographicSize+" "+R.Camera.main.pixelRect.width);
        foreach(int x in Scene())yield return x;
    }
    static IEnumerable<int> Pair(string name)
    {
        dt=0;
        foreach(bool on in new[]{true,false}){
            bloom=on;
            var b=R.RimUnityMod.Bloom;
            b.enabled=on;b.layerMask=on?-1:0;
            for(int i=0;i<32;i++) b.SetLayerEnabled(i,on);
            string key=name+(on?"-on":"-off");
            yield return 4;
            Begin();yield return 0;Snapshot(key);
            if(b.EffectiveLayerMask!=(on?-1:0))throw new InvalidOperationException("Unexpected bloom layer mask "+b.EffectiveLayerMask);
            var file=Path.Combine(path,"shots",key+".png");
            UnityEngine.ScreenCapture.CaptureScreenshot(file);
            yield return 3;
            for(int i=0;i<100&&!File.Exists(file);i++)yield return 1;
            if(!File.Exists(file))throw new Exception(file+" missing");
        }
    }
}
