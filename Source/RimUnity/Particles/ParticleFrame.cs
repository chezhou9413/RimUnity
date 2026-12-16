
using System;

namespace RimUnity;

//原生 LateUpdate 完成后提交，所有相机冻结绘制队列和上传网格之前完成。
internal static class ParticleFrame
{
    private static int frame = -1;
    internal static void Draw()
    {
        if (frame == Time.frameCount) return;
        frame = Time.frameCount;
        Rendering.ShaderGlobals.Update();
        Camera camera = Camera.main;
        if (camera == null) return;
        RenderOffscreen(static camera => camera.Render());
        Rendering.DirectionalShadow.Prepare(camera);
        DrawScene(camera);
        UI.Runtime.UguiRuntime.DrawWorld();
    }
    private static Camera[] spareCameras = Array.Empty<Camera>();

    private static void RenderOffscreen(Action<Camera> render)
    {
        int count = Camera.Active.Count;
        if (count == 0) return;
        bool any = false;
        foreach (var camera in Camera.Active)
        {
            if (camera.targetTexture == null || !camera.isActiveAndEnabled) continue;
            if (count == 1) { render(camera); return; }
            any = true;
            break;
        }
        if (!any) return;

        // Rent exclusively: Render may change Active, enable later targets or
        // schedule a nested draw. Sort all cameras before the first callback.
        var ordered = spareCameras.Length >= count ? spareCameras : new Camera[count];
        spareCameras = Array.Empty<Camera>();
        try
        {
            Camera.Active.CopyTo(ordered);
            for (int i = 1; i < count; i++)
            {
                var item = ordered[i];
                int j = i;
                // Strict CompareTo keeps equal depths and NaNs in enumeration order.
                while (j > 0 && ordered[j - 1].depth.CompareTo(item.depth) > 0)
                {
                    ordered[j] = ordered[j - 1];
                    j--;
                }
                ordered[j] = item;
            }
            for (int i = 0; i < count; i++)
            {
                var camera = ordered[i];
                if (camera.isActiveAndEnabled && camera.targetTexture != null) render(camera);
            }
        }
        finally
        {
            Array.Clear(ordered, 0, count);
            if (ordered.Length > spareCameras.Length) spareCameras = ordered;
        }
    }

    //各相机独立筛选图层，离屏与地图共享模型、粒子和拖尾绘制逻辑。
    internal static void DrawScene(Camera camera)
    {
        using var cpu = Diagnostics.LabCpuMetrics.Measure(Diagnostics.LabCpuStage.SceneDraw);
        bool Visible(Component component) => (camera.cullingMask & (1 << component.gameObject.layer)) != 0;
        foreach (var renderer in MeshRenderer.Active)
            if (Visible(renderer)) renderer.Draw(camera);
        ParticleDrawBatch.Begin();
        try
        {
            foreach (var system in ParticleSystem.Active)
                if (Visible(system) && system.GetComponentInParent<Canvas>() == null) system.GetComponent<ParticleSystemRenderer>()?.Draw(system, camera);
            ParticleDrawBatch.Flush();
            foreach (var renderer in SkinnedMeshRenderer.Active)
                if (Visible(renderer)) renderer.Draw(camera);
            foreach (var renderer in TrailRenderer.Active)
                if (Visible(renderer)) renderer.Draw(camera);
            foreach (var renderer in LineRenderer.Active)
                if (Visible(renderer)) renderer.Draw(camera);
            ParticleDrawBatch.Flush();
        }
        finally { ParticleDrawBatch.End(); }
    }
}
