using System;
using HarmonyLib;
using RimUnity.Runtime;
using Verse;
using Waylith;

namespace RimUnity;

//直接订阅 Waylith 主循环，在宿主更新之后、InputSystem.BeginFrame 清空边沿输入与冻结绘制队列之前推进自有运行时。
internal static class HostFrame
{
    private static EngineApplication application;
    private static Game lastGame;
    private static bool framePending;
    private static float effectsTime;
    private static int lastUpdatedFrame = -1;
    //帧调度安装后，内容模组才可以创建运行时对象。
    internal static bool IsInstalled => application != null;
    //调试场景仅在启用期间订阅，生成测试实例发生在本帧模拟之前。
    internal static event Action BeforeSimulation;

    //加载完成后在游戏主线程安装一次帧回调。
    internal static void Install()
    {
        if (!UnityData.IsInMainThread) throw new InvalidOperationException("RimUnity 帧调度必须在游戏主线程安装。");
        if (application != null) return;
        NativeRuntime.InitializeOnCurrentThread();
        application = EngineApplication.Instance ?? throw new InvalidOperationException("Waylith 主循环尚未创建。");
        NativeRuntime.SceneOwnerProvider = () => Current.Game;
        NativeRuntime.ExceptionRaised += Report;
        NativeRuntime.WarningRaised += ReportWarning;
        NativeRuntime.HierarchyChanged += UI.Runtime.UguiDirty.Mark;
        application.OnUpdate += UpdateFallback;
        application.FrameEnqueued += FinishFrame;
        application.BeforeGraphicsShutdown += Shutdown;
        Rendering.ParticleBatchShaders.RegisterCoreEffects();
        RenderPipeline.RenderPipelineManager.Install(application);
        Rendering.LoadingWarmup.Install(application);
        lastGame = Current.Game;
    }

    //RimWorld 1.7.5014 rev1195 在 app.OnUpdate 末尾调用 InputSystem.BeginFrame 清除边沿输入；
    //优先在宿主 UnityRuntime.Update 结束后立即推进，确保 RimUnity 脚本在清理前读取 GetKeyDown / GetMouseButtonDown。
    [HarmonyPatch(typeof(Waylith.UnityCompat.UnityRuntime), nameof(Waylith.UnityCompat.UnityRuntime.Update))]
    private static class UnityRuntimeUpdatePatch
    {
        private static void Postfix() => UpdateOncePerFrame();
    }

    private static void UpdateFallback() => UpdateOncePerFrame();

    private static void UpdateOncePerFrame()
    {
        if (application == null) return;
        int frame = Waylith.Time.FrameCount;
        if (lastUpdatedFrame == frame) return;
        lastUpdatedFrame = frame;
        Update();
    }

    //退出或更换游戏时释放场景实例，模板和共享资源保留在资源缓存中。
    private static void Update()
    {
        //读档与地图生成会在后台重建世界数据，完成前不推进脚本或提交地图绘制。
        if (LongEventHandler.AnyEventNowOrWaiting) return;
        using var labWindow = Diagnostics.LabCpuMetrics.BridgeWindow();
        //最小化窗口时没有绘制快照，在下一次更新前结束未提交的帧。
        FinishFrame(application);
        if (!ReferenceEquals(lastGame, Current.Game))
        {
            ScreenEfx.EfxPlayer.SynchronizeSession();
            effectsTime = 0;
            NativeRuntime.ClearScene(lastGame);
            ParticleDrawBatch.Clear();
            TrailRenderer.ClearGeometryCache();
            Assets.AssetLoader.EvictTextures();
            lastGame = Current.Game;
        }
        BeforeSimulation?.Invoke();
        using var cpu = Diagnostics.LabCpuMetrics.Measure(Diagnostics.LabCpuStage.BridgeUpdate);
        HostCamera.Synchronize();
        NativeRuntime.BeginFrame(Waylith.Time.DeltaTime);
        framePending = true;
        try
        {
            NativeRuntime.Update();
            Tweening.DOTween.Update();
            NativeRuntime.LateUpdate();
            float realDelta = Time.unscaledDeltaTime;
            var tickManager = Current.Game?.tickManager;
            //准备开局时游戏对象可能已创建，但暂停判断依赖的世界界面尚未就绪。
            float gameDelta = Current.ProgramState != ProgramState.Playing || tickManager == null
                || Find.World?.UI?.tilePicker == null || tickManager.Paused
                ? 0 : realDelta * tickManager.TickRateMultiplier;
            effectsTime += gameDelta;
            ScreenEfx.EfxPlayer.Update(new(gameDelta, realDelta, effectsTime, Time.unscaledTime));
            ParticleFrame.Draw();
        }
        catch
        {
            FinishFrame(application);
            throw;
        }
        if (application.Headless) FinishFrame(application);
    }

    //绘制数据冻结后再执行帧尾协程和释放资源。
    private static void FinishFrame(EngineApplication app)
    {
        if (!framePending) return;
        framePending = false;
        NativeRuntime.EndFrame();
    }

    //将脚本异常明确交给游戏日志，保留对象与堆栈信息。
    private static void Report(Exception error, Object context)
        => Log.Error($"[RimUnity] {context?.name ?? "运行时"}：{error}");
    private static void ReportWarning(string message)
        => Log.Warning($"[RimUnity] {message}");

    //GPU 设备销毁前清理自有场景并解除订阅。
    private static void Shutdown(EngineApplication app)
    {
        FinishFrame(app);
        //宿主已等待渲染线程和 GPU 并释放管线，先丢弃取消的加载快照，再处理片段释放回调。
        Rendering.LoadingWarmup.Shutdown(app);
        RenderPipeline.RenderPipelineManager.Shutdown();
        Rendering.HdrDrawFrame.ClearWorkspaces();
        Diagnostics.DpaDiagnostics.SetEnabled(false);
        Diagnostics.DpaDiagnostics.Reset();
        ScreenEfx.EfxPlayer.Clear();
        ScreenEfx.EfxPlayer.Drain();
        ScreenEfx.EfxFrameBuilder.Shutdown();
        NativeRuntime.ClearScene();
        ParticleDrawBatch.Clear();
        TrailRenderer.ClearGeometryCache();
        Tweening.DOTween.Clear();
        app.OnUpdate -= UpdateFallback;
        app.FrameEnqueued -= FinishFrame;
        app.BeforeGraphicsShutdown -= Shutdown;
        NativeRuntime.ExceptionRaised -= Report;
        NativeRuntime.WarningRaised -= ReportWarning;
        NativeRuntime.HierarchyChanged -= UI.Runtime.UguiDirty.Mark;
        NativeRuntime.SceneOwnerProvider = null;
        lastUpdatedFrame = -1;
        application = null;
    }
}
