namespace RimUnity;

//显式线段只复用条带生成与材质提交，不进入拖尾的位置采样和寿命模拟。
public sealed partial class TrailRenderer
{
    internal void DrawLine(Vector3[] positions, bool useWorldSpace, Camera camera, bool loop)
    {
        if (positions.Length < 2 || sharedMaterials.Length == 0) return;
        using var buffer = StripBuffer.Rent();
        var visible = buffer.visible;
        Matrix4x4 localToWorld = useWorldSpace ? default : transform.localToWorldMatrix;
        foreach (Vector3 position in positions)
        {
            Vector3 world = useWorldSpace ? position : localToWorld.MultiplyPoint3x4(position);
            if (visible.Count == 0 || (visible[^1].position - world).sqrMagnitude > 1e-12f)
                visible.Add(new TrailPoint { position = world });
        }
        // 接缝仅保留一份首点。两点退化为单段，避免原路折返导致透明叠画。
        if (loop && visible.Count > 2)
        {
            if ((visible[^1].position - visible[0].position).sqrMagnitude <= 1e-12f)
                visible.RemoveAt(visible.Count - 1);
            if (visible.Count > 2)
            {
                buffer.closed = true;
                visible.Add(visible[0]); // 计入末段长度，但不重复构建首点圆角。
            }
        }
        if (visible.Count < 2) return;
        DrawStrip(camera, true, buffer);
    }
}
