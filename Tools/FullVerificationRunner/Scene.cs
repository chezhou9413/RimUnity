using System.Text.Json;
using RimUnity;
using HarmonyLib;
using V=RimUnity.Vector3;
using PS=RimUnity.ParticleSystem;
using Obj=RimUnity.Object;

namespace FullVerify;
static partial class Runner
{
    static readonly List<Action<int>> move=new();
    static Material alpha,add;
    static Material MaterialFor(string name)=>(Material)AccessTools.Method(typeof(PS).Assembly.GetType("RimUnity.Diagnostics.LabStressScenario"),"MakeMaterial").Invoke(null,new object[]{name});
    static V Center(int i)=>new(120.5f+((i%4)-1.5f)*112/9,9,120.5f+(1-i/4)*28/2.76f);
    static void StageCamera(){
        var cam=Verse.Find.CameraDriver.MyCamera;
        cam.transform.rotation=UnityEngine.Quaternion.Euler(67,0,0);
        cam.transform.position=new UnityEngine.Vector3(120.5f,9,120.5f)-cam.transform.forward*28;
        cam.orthographicSize=14;cam.nearClipPlane=.2f;cam.farClipPlane=90;
    }
    static bool HideMap()=>false;
    static void Board(){
        Patch(typeof(Verse.Map),"MapUpdate",nameof(HideMap));
        Patch(typeof(Verse.CameraDriver),"ApplyPositionToGameObject",nameof(StageCamera),true);
        Patch(typeof(Verse.CameraDriver),"Update",nameof(StageCamera),true);
        Patch(typeof(PS).Assembly.GetType("RimUnity.HostCamera"),"Synchronize",nameof(StageCamera));
        alpha=MaterialFor("RimUnity_WorldParticleAlpha");
        add=MaterialFor("RimUnity_WorldParticleAdditive");
        add.color=new Color(2.8f,1.9f,1.2f,1);
        var board=new GameObject("Board");
        board.transform.position=new V(120.5f,4,120.5f);
        var mesh=new Mesh();
        mesh.vertices=new[]{new V(-29,0,-18),new V(-29,0,18),new V(29,0,18),new V(29,0,-18)};
        mesh.uv=new[]{Vector2.zero,Vector2.up,Vector2.one,Vector2.right};mesh.colors=Enumerable.Repeat(Color.white,4).ToArray();
        mesh.triangles=new[]{0,1,2,0,2,3};
        board.AddComponent<MeshFilter>().sharedMesh=mesh;
        var mat=new Material(alpha);mat.color=new Color(.022f,.034f,.065f,1);mat.renderQueue=3000;
        board.AddComponent<MeshRenderer>().sharedMaterial=mat;
    }
    static void Production(){
        var mod=Verse.LoadedModManager.RunningModsListForReading.Single(m=>m.PackageId.ToLowerInvariant()=="keeptpa.nivarianrace");
        var paths=JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(path,"presets.json")));
        int i=0;
        foreach(var logical in paths){
            var pos=Center(i);
            var prefab=RimUnity.Assets.PrefabLoader.Load(mod,logical);
            var root=Obj.Instantiate(prefab,pos,prefab.transform.rotation);
            root.SetActive(false);
            cells[root]=++i;
            float scale=i switch{6=>.38f,8=>.32f,2=>1.9f,_=>1.1f};
            root.transform.localScale*=scale;
            uint seed=(uint)(100*i);
            foreach(var ps in root.GetComponentsInChildren<PS>(true)){
                ps.Stop(false,ParticleSystemStopBehavior.StopEmittingAndClear);
                ps.useAutoRandomSeed=false;ps.randomSeed=++seed;
            }
            root.SetActive(true);
            foreach(var ps in root.GetComponentsInChildren<PS>())if(ps.main.playOnAwake&&!ps.isPlaying)ps.Play(false);
            foreach(var line in root.GetComponentsInChildren<LineRenderer>()){
                line.useWorldSpace=true;line.positionCount=2;
                line.SetPositions(new[]{pos-new V(3,0,1),pos+new V(3,0,1)});
            }
            if(i>10)move.Add(t=>root.transform.position=pos+new V(3*MathF.Sin(t*.07f),0,1.9f*MathF.Cos(t*.12f)));
        }
    }
    static IEnumerable<int> Scene(){
        bool control=Verse.GenCommandLine.CommandLineArgPassed("caseControl");
        if(!lab){
            foreach(int z in Pair("Colony00"))yield return z;
            bool fixedTicks=Verse.GenCommandLine.CommandLineArgPassed("lockUniforms");
            if(fixedTicks)Verse.Rand.PushState(439018);
            try{for(int i=0;i<12;i++)Verse.Find.TickManager.DoSingleTick();}
            finally{if(fixedTicks)Verse.Rand.PopState();}
            foreach(int z in Pair("Colony12"))yield return z;
            if(control){
                hiddenControl=true;
                try{foreach(int z in Pair("NoFx12"))yield return z;}
                finally{hiddenControl=false;}
            }
        }
        Verse.Find.CameraDriver.SetRootPosAndSize(new UnityEngine.Vector3(120.5f,0,120.5f),14);
        yield return 24;
        if(Verse.GenCommandLine.CommandLineArgPassed("lockUniforms"))IsolateDisplay();
        Board();
        if(Verse.GenCommandLine.CommandLineArgPassed("fullverifyAux"))Pages=new[]{"Switch","Blend","Light"};
        foreach(string title in lab?Pages:new[]{"Mod"}){
            Origin();
            page=title;
            cells.Clear();move.Clear();events.Clear();
            if(lab)Configure(title);
            else if(control){
                // Consume holes from optional background asset warm-up before activating the real prefabs.
                // Do not sort or replace the runtime registry. Remove all empty placeholders before a draw.
                var pad=new GameObject("Registration guard");
                try{
                    for(int j=0;j<256;j++){
                        var ps=Child(pad,"empty").AddComponent<PS>();
                        ps.main.playOnAwake=false;ps.emission.enabled=false;
                    }
                    Production();
                }finally{Obj.DestroyImmediate(pad);}
            }
            else Production();
            dt=0;yield return 1;
            for(int t=1;t<=150;t++){
                foreach(var action in move)action(t);
                dt=1f/60;yield return 0;
                if(t==15||t==60||t==150){
                    if(!lab&&Verse.GenCommandLine.CommandLineArgPassed("lockUniforms")){
                        if(t==15)foreach(int z in Pair("Raw015"))yield return z;
                        pinned=true;
                    }
                    foreach(int z in Pair(page+t.ToString("D3")))yield return z;
                }
            }
            foreach(var root in cells.Keys)if(root)Obj.DestroyImmediate(root);
            yield return 1;
        }
    }
}
