using System;

namespace RimUnity;

//显式线段只复用条带生成与材质提交，不进入拖尾的位置采样和寿命模拟。
public sealed partial class TrailRenderer
{
    internal void DrawLine(Vector3[] positions, bool useWorldSpace, Camera camera)
    {
        if (positions.Length < 2 || sharedMaterials.Length == 0) return;
        if (textureMode == LineTextureMode.RepeatPerSegment && positions.Length != 2)
            throw new NotSupportedException("RepeatPerSegment 当前只接通正式资源使用的单段直线。");
        using var buffer = StripBuffer.Rent();
        var visible = buffer.visible;
        foreach (Vector3 position in positions)
        {
            Vector3 world = useWorldSpace ? position : transform.TransformPoint(position);
            if (visible.Count == 0 || (visible[^1].position - world).sqrMagnitude > 1e-12f)
                visible.Add(new TrailPoint { position = world });
        }
        if (visible.Count < 2) return;
        DrawStrip(camera, true, buffer);
    }
}
