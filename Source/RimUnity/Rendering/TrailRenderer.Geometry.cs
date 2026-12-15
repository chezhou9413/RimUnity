using System;
using System.Runtime.InteropServices;
using System.Collections.Generic;

namespace RimUnity;

//条带共享内侧接缝，圆角和端帽使用额外三角形，避免透明接头重复叠画。
public sealed partial class TrailRenderer
{
    private Mesh batch;

    internal static void ClearGeometryCache() => StripBuffer.ClearCache();

    internal void Draw(Camera camera)
    {
        if (!isActiveAndEnabled || sharedMaterials.Length == 0) return;
        if (points.Count == 0) return;
        using var buffer = StripBuffer.Rent();
        VisiblePoints(buffer.visible);
        if (buffer.visible.Count >= 2) DrawStrip(camera, false, buffer);
    }

    private void DrawStrip(Camera camera, bool line, StripBuffer buffer)
    {
        buffer.Build(this, camera);
        if (buffer.indices.Count == 0) return;
        bool capture = Diagnostics.ParticleDebugWindow.Capturing || Diagnostics.RenderDebugReport.HdrTracing;
        bool filled = false;
        int layer = gameObject.layer;
        foreach (Material material in sharedMaterials)
        {
            if (material == null) continue;
            bool hidden = !line && Diagnostics.ParticleDebugWindow.IsMaterialHidden(material);
            if (!capture && (hidden || ParticleDrawBatch.TryAppendStrip(material, layer, buffer.vertices,
                generateLightingData ? buffer.normals : null, generateLightingData ? buffer.tangents : null, buffer.colors, buffer.uv, buffer.indices))) continue;

            // Only diagnostics and incompatible draws need a per-renderer mesh.
            if (capture) ParticleDrawBatch.Flush();
            if (!filled)
            {
                batch ??= new Mesh { name = line ? "RimUnity LineRenderer" : "RimUnity TrailRenderer", indexFormat = IndexFormat.UInt32 };
                buffer.FillMesh(batch);
                filled = true;
            }
            if (capture)
                Diagnostics.RendererDebugCapture.Capture(this, batch, material, line ? "LineRenderer" : "TrailRenderer", widthMultiplier, buffer.colors);
            if (!hidden) Graphics.DrawMesh(batch, Matrix4x4.identity, material, layer);
        }
    }

    private sealed class StripBuffer : IDisposable
    {
        internal readonly List<Vector3> vertices = new(), normals = new();
        internal readonly List<Vector4> tangents = new();
        internal readonly List<Vector2> uv = new();
        internal readonly List<Color> colors = new();
        internal readonly List<int> indices = new();
        private struct Section { internal Vector3 center, side, direction, facing; internal float halfWidth, u; internal Color color; internal int inMinus, inPlus, outMinus, outPlus; }
        private readonly List<(int inMinus, int inPlus, int outMinus, int outPlus)> sections = new();

        internal readonly List<TrailPoint> visible = new();
        private Vector2 textureScale;
        private bool generateLightingData;
        private int numCornerVertices, numCapVertices;
        private static StripBuffer spare;

        // Submissions copy all channels before return. A nested draw cannot borrow an active buffer.
        internal static StripBuffer Rent()
        {
            var buffer = spare ?? new StripBuffer();
            spare = null;
            return buffer;
        }

        public void Dispose()
        {
            visible.Clear();
            spare = this;
        }

        internal static void ClearCache() => spare = null;

        internal void Build(TrailRenderer owner, Camera camera)
        {
            textureScale = owner.textureScale;
            generateLightingData = owner.generateLightingData;
            numCornerVertices = owner.numCornerVertices;
            numCapVertices = owner.numCapVertices;
            vertices.Clear(); normals.Clear(); tangents.Clear(); uv.Clear(); colors.Clear(); indices.Clear(); sections.Clear();
            if (numCornerVertices < 0 || numCapVertices < 0) throw new InvalidOperationException("轨迹圆角与端帽顶点数不能为负。");
            Section first = default, last = default;
            var points = CollectionsMarshal.AsSpan(visible);
            int count = points.Length;
            bool perspective = owner.alignment != LineAlignment.TransformZ && camera != null && !camera.orthographic;
            Vector3 eye = perspective ? camera.transform.position : default;
            Vector3 fixedFacing = owner.alignment == LineAlignment.TransformZ ? owner.transform.forward
                : camera == null || perspective ? Vector3.forward : camera.transform.forward;
            float total = 0, distance = 0;
            for (int i = 1; i < count; i++) total += Vector3.Distance(points[i - 1].position, points[i].position);
            Vector3 after = default, previousSide = default;
            float segmentLength = 0;
            for (int i = 0; i < count; i++)
            {
                Vector3 center = points[i].position;
                Vector3 before = after;
                distance += segmentLength;
                if (i + 1 < count)
                {
                    Vector3 delta = points[i + 1].position - center;
                    segmentLength = delta.magnitude;
                    after = segmentLength > 1e-5f ? delta / segmentLength : Vector3.zero;
                }
                if (i == 0) before = after;
                float t = total > 0 ? distance / total : 0;
                Vector3 facing = perspective ? (center - eye).normalized : fixedFacing;
                Vector3 sideAfter = Vector3.Cross(after, facing).normalized;
                Vector3 sideBefore = i == 0 ? sideAfter : perspective ? Vector3.Cross(before, facing).normalized : previousSide;
                // Save the raw side before applying endpoint-specific fallbacks.
                previousSide = sideAfter;
                if (sideBefore.sqrMagnitude < 1e-10f) sideBefore = camera != null ? camera.transform.right : owner.transform.right;
                if (sideAfter.sqrMagnitude < 1e-10f) sideAfter = sideBefore;
                Vector3 miter = (sideBefore + sideAfter).normalized;
                if (miter.sqrMagnitude < 1e-10f) miter = sideAfter;
                float half = Mathf.Max(0, owner.widthCurve.Evaluate(t) * owner.widthMultiplier) * .5f;
                float u = owner.textureMode switch
                {
                    LineTextureMode.Stretch => t,
                    LineTextureMode.Tile => distance,
                    LineTextureMode.DistributePerSegment => i / (float)(count - 1),
                    LineTextureMode.RepeatPerSegment => i,
                    LineTextureMode.Static => points[i].distance,
                    _ => throw new NotSupportedException("不支持的轨迹贴图模式：" + owner.textureMode)
                };
                var section = new Section { center = center, facing = facing, side = sideAfter, direction = after, halfWidth = half, u = u, color = owner.colorGradient.Evaluate(t) };
                float miterLength = half / Mathf.Max(.25f, Mathf.Abs(Vector3.Dot(miter, sideAfter)));
                // Without round corners the two indices are known immediately.
                // Round corners still generate all their triangles before the strip.
                if (numCornerVertices == 0)
                {
                    Vector3 offset = miter * miterLength;
                    int v = Vertex(section, center - offset, 0);
                    Vertex(section, center + offset, 1);
                    if (i > 0) { Triangle(v - 2, v - 1, v + 1); Triangle(v - 2, v + 1, v); }
                    if (i == 0) first = section;
                    if (i == count - 1) last = section;
                    continue;
                }
                float turn = Vector3.Dot(Vector3.Cross(before, after), facing);
                if (i > 0 && i + 1 < visible.Count && numCornerVertices > 0 && Mathf.Abs(turn) > .0001f)
                    RoundCorner(ref section, sideBefore, sideAfter, miter * miterLength, turn);
                else
                {
                    section.inMinus = section.outMinus = Vertex(section, center - miter * miterLength, 0);
                    section.inPlus = section.outPlus = Vertex(section, center + miter * miterLength, 1);
                }
                if (i == 0) first = section;
                if (i == visible.Count - 1) last = section;
                sections.Add((section.inMinus, section.inPlus, section.outMinus, section.outPlus));
            }
            for (int i = 1; i < sections.Count; i++)
            {
                var a = sections[i - 1]; var b = sections[i];
                Triangle(a.outMinus, a.outPlus, b.inPlus); Triangle(a.outMinus, b.inPlus, b.inMinus);
            }
            if (numCapVertices > 0) { Cap(first, true); Cap(last, false); }
        }

        //外侧圆弧使用 numCornerVertices 个中间顶点，内侧接缝保持单一顶点。
        private void RoundCorner(ref Section section, Vector3 before, Vector3 after, Vector3 miter, float turn)
        {
            float sign = turn > 0 ? 1 : -1;
            int inner = Vertex(section, section.center - miter * sign, sign > 0 ? 0 : 1);
            Vector3 start = before * sign;
            float angle = Mathf.Atan2(Vector3.Dot(Vector3.Cross(before, after), section.facing), Vector3.Dot(before, after)) * Mathf.Rad2Deg;
            int first = -1, previous = -1;
            for (int i = 0; i <= numCornerVertices + 1; i++)
            {
                Vector3 side = Quaternion.AngleAxis(angle * i / (numCornerVertices + 1), section.facing) * start;
                int current = Vertex(section, section.center + side * section.halfWidth, sign > 0 ? 1 : 0);
                if (i == 0) first = current;
                else if (sign > 0) Triangle(inner, previous, current); else Triangle(inner, current, previous);
                previous = current;
            }
            if (sign > 0) { section.inMinus = section.outMinus = inner; section.inPlus = first; section.outPlus = previous; }
            else { section.inPlus = section.outPlus = inner; section.inMinus = first; section.outMinus = previous; }
        }

        //半圆端帽沿轨迹外侧展开，不在条带覆盖区域叠加半个圆盘。
        private void Cap(Section section, bool head)
        {
            Vector3 outward = (head ? -1 : 1) * section.direction;
            int center = Vertex(section, section.center, .5f), previous = -1;
            for (int i = 0; i <= numCapVertices + 1; i++)
            {
                float angle = Mathf.PI * i / (numCapVertices + 1);
                Vector3 offset = (-section.side * Mathf.Cos(angle) + outward * Mathf.Sin(angle)) * section.halfWidth;
                int current = Vertex(section, section.center + offset, .5f - .5f * Mathf.Cos(angle));
                if (i > 0) { if (head) Triangle(center, previous, current); else Triangle(center, current, previous); }
                previous = current;
            }
        }
        private int Vertex(in Section section, Vector3 point, float across)
        {
            int index = vertices.Count; vertices.Add(point); colors.Add(section.color);
            uv.Add(new Vector2(section.u * textureScale.x, across * textureScale.y));
            if (generateLightingData)
            {
                normals.Add(-section.facing);
                tangents.Add(new Vector4(section.direction.x, section.direction.y, section.direction.z, 1));
            }
            return index;
        }
        // Sections use Cross(direction, facing) for their side. Reverse the winding so
        // the geometric normal matches -facing and Cull Back materials face the camera.
        private void Triangle(int a, int b, int c) { indices.Add(a); indices.Add(c); indices.Add(b); }
        internal void FillMesh(Mesh mesh)
        {
            mesh.Clear(); mesh.SetVertices(vertices); mesh.SetColors(colors); mesh.SetUVs(0, uv); mesh.SetTriangles(indices, 0);
            if (generateLightingData) { mesh.SetNormals(normals); mesh.SetTangents(tangents); }
            mesh.RecalculateBounds();
        }
    }
}
