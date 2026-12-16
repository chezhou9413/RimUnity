namespace RimUnity;

//按视口比例限制粒子面片尺寸，不改变模拟尺寸、网格粒子或拖尾宽度。
public sealed partial class ParticleSystemRenderer
{
    public float minParticleSize;
    public float maxParticleSize = .5f;

    private Vector2 BillboardSizeLimits()
    {
        float maximum = Mathf.Max(0, maxParticleSize);
        return new Vector2(Mathf.Clamp(minParticleSize, 0, maximum), maximum);
    }

    //沿两个面片轴计算屏幕覆盖范围，统一缩放以保留长宽比和旋转。
    private void ClampBillboardSize(Vector3 center, in ParticleCameraState cameraState, ref Vector3 x, ref Vector3 y)
    {
#if RIMUNITY_PARTICLE_ANALYSIS
        using var particleDetailScope = Diagnostics.LabParticleDetail.Measure(Diagnostics.ParticleDetailStage.Projection);
#endif

        if (uiEntry == null && !cameraState.HasCamera) return;
        Vector2 horizontal = cameraState.ViewportPoint(center + x) - cameraState.ViewportPoint(center - x);
        Vector2 vertical = cameraState.ViewportPoint(center + y) - cameraState.ViewportPoint(center - y);
        float extent = Mathf.Max(Mathf.Abs(horizontal.x) + Mathf.Abs(vertical.x), Mathf.Abs(horizontal.y) + Mathf.Abs(vertical.y));
        if (extent <= 0) return;
        Vector2 limits = cameraState.SizeLimits ?? BillboardSizeLimits();
        float scale = Mathf.Clamp(extent, limits.x, limits.y) / extent;
        x *= scale;
        y *= scale;
    }
}
