using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Simd = System.Numerics.Vector;
using SimdVector3 = System.Numerics.Vector3;

namespace RimUnity;

//把已经生成的世界空间粒子几何直接追加到同一网格，避免中间 Mesh 和二次拷贝。
public sealed partial class Mesh
{
    private readonly List<Bounds> particleSubmeshBounds = new();
    private bool particleBoundsValid;
    //目标应为空网格或相同粒子布局；索引按追加前的顶点数偏移。
    public void AppendParticleGeometry(List<Vector3> vertices, List<Vector3> normals, List<Vector4> tangents,
        List<Color32> colors, List<Vector4> uv0, List<Vector4> uv1, List<Vector4> uv2, List<int> indices)
        => AppendParticleGeometryCore(vertices, normals, tangents, colors, uv0, uv1, uv2, indices, 0, true);

    // Separate ordered draw ranges may share one upload. Each range keeps its own bounds.
    public void AppendParticleGeometry(List<Vector3> vertices, List<Vector3> normals, List<Vector4> tangents,
        List<Color32> colors, List<Vector4> uv0, List<Vector4> uv1, List<Vector4> uv2, List<int> indices, int submesh)
        => AppendParticleGeometryCore(vertices, normals, tangents, colors, uv0, uv1, uv2, indices, submesh, false);

    private void AppendParticleGeometryCore(List<Vector3> vertices, List<Vector3> normals, List<Vector4> tangents,
        List<Color32> colors, List<Vector4> uv0, List<Vector4> uv1, List<Vector4> uv2, List<int> indices, int submesh, bool singleRange, List<ParticleVertex> packed = null)
    {
        int count, offset;
#if RIMUNITY_PARTICLE_ANALYSIS
        using (ParticleMeshProbe.Measure(ParticleMeshStage.Validate))
#endif
        {
            Runtime.NativeRuntime.AssertThread();
            ArgumentNullException.ThrowIfNull(indices);
            if (packed == null)
            {
                ArgumentNullException.ThrowIfNull(vertices); ArgumentNullException.ThrowIfNull(normals);
                ArgumentNullException.ThrowIfNull(tangents); ArgumentNullException.ThrowIfNull(colors);
                ArgumentNullException.ThrowIfNull(uv0); ArgumentNullException.ThrowIfNull(uv1); ArgumentNullException.ThrowIfNull(uv2);
            }
            count = packed?.Count ?? vertices.Count; offset = vertexCount;
            if (submesh < 0 || submesh > activeSubmeshes) throw new ArgumentOutOfRangeException(nameof(submesh));
            if (packed == null && (normals.Count != count || tangents.Count != count || colors.Count != count
                || uv0.Count != count || uv1.Count != count || uv2.Count != count))
                throw new ArgumentException("粒子顶点通道数量不一致。");
            if (offset != 0 && (particleVertices.Count == 0 && (normalData.Count != offset || tangentData.Count != offset || colorData.Count != offset
                || texcoords[0]?.Count != offset || texcoords[1]?.Count != offset || texcoords[2]?.Count != offset)
                || singleRange && activeSubmeshes != 1))
                throw new InvalidOperationException("只能追加到相同布局的粒子几何。");
            if (indices.Count % 3 != 0) throw new ArgumentException("粒子三角形索引数量必须是 3 的倍数。", nameof(indices));
            ValidateParticleIndices(CollectionsMarshal.AsSpan(indices), count);
            if (count == 0) return;
            // After validation, every rebased index is below this checked vertex count.
            _ = checked(offset + count);
        }
        bool emptyRange;
#if RIMUNITY_PARTICLE_ANALYSIS
        using (ParticleMeshProbe.Measure(ParticleMeshStage.Prepare))
#endif
        {
            // The existing overload collapses an empty mesh's predeclared submeshes to one.
            if (singleRange && activeSubmeshes > 1) subMeshCount = 1;
            emptyRange = PrepareRange(submesh, offset);
        }
        Vector3 min = default, max = default;
        bool boundsCalculated = false;
#if RIMUNITY_PARTICLE_ANALYSIS
        using (ParticleMeshProbe.Measure(ParticleMeshStage.CopyVertices))
#endif
        {
            if (packed != null && (offset == 0 || particleVertices.Count != 0)) particleVertices.AddRange(packed);
            else if (packed != null) AppendParticleChannels(CollectionsMarshal.AsSpan(packed));
            else if (particleVertices.Count != 0)
            {
                (min, max) = AppendUnpackedParticleVertices(vertices, normals, tangents, colors, uv0, uv1, uv2);
                boundsCalculated = true;
            }
            else
            {
                positions.AddRange(vertices); normalData.AddRange(normals); tangentData.AddRange(tangents); colorData.AddRange(colors);
                (texcoords[0] ??= new()).AddRange(uv0); (texcoords[1] ??= new()).AddRange(uv1); (texcoords[2] ??= new()).AddRange(uv2);
            }
        }
#if RIMUNITY_PARTICLE_ANALYSIS
        using (ParticleMeshProbe.Measure(ParticleMeshStage.CopyIndices))
#endif
        {
            AppendRangeIndices(submesh, indices, offset);
        }
#if RIMUNITY_PARTICLE_ANALYSIS
        using (ParticleMeshProbe.Measure(ParticleMeshStage.Bounds))
#endif
        {
            if (packed != null)
            {
                (min, max) = PackedParticleBounds(CollectionsMarshal.AsSpan(packed));
            }
            else if (!boundsCalculated)
            {
                var source = CollectionsMarshal.AsSpan(vertices);
                min = max = source[0];
                foreach (var vertex in source) { min = Vector3.Min(min, vertex); max = Vector3.Max(max, vertex); }
            }
            ExtendRangeBounds(submesh, offset, emptyRange, min, max);
        }
    }

    internal void AppendStripGeometry(List<Vector3> vertices, List<Vector3> normals, List<Vector4> tangents,
        List<Color> colors, List<Vector2> uv, List<int> indices, int submesh)
    {
        Runtime.NativeRuntime.AssertThread();
        int count = vertices.Count, offset = vertexCount;
        if (submesh < 0 || submesh > activeSubmeshes) throw new ArgumentOutOfRangeException(nameof(submesh));
        if (colors.Count != count || uv.Count != count || (normals == null) != (tangents == null)
            || normals != null && (normals.Count != count || tangents.Count != count) || indices.Count % 3 != 0)
            throw new ArgumentException("Invalid strip geometry.");
        if (offset != 0 && (positions.Count != offset || colorData.Count != offset || texcoords[0]?.Count != offset
            || texcoords[1]?.Count > 0 || normalData.Count != (normals == null ? 0 : offset) || tangentData.Count != normalData.Count))
            throw new InvalidOperationException("Incompatible strip page layout.");
        ValidateParticleIndices(CollectionsMarshal.AsSpan(indices), count);
        if (count == 0) return;
        _ = checked(offset + count);
        bool emptyRange = PrepareRange(submesh, offset);
        positions.AddRange(vertices);
        if (normals != null) { normalData.AddRange(normals); tangentData.AddRange(tangents); }
        // Match SetColors and SetUVs without allocating intermediate channel lists.
        var output = texcoords[0] ??= new();
        int colorStart = colorData.Count, uvStart = output.Count;
        colorData.EnsureCapacity(checked(colorStart + count));
        output.EnsureCapacity(checked(uvStart + count));
        CollectionsMarshal.SetCount(colorData, colorStart + count);
        CollectionsMarshal.SetCount(output, uvStart + count);
        var targetColors = CollectionsMarshal.AsSpan(colorData).Slice(colorStart);
        var targetUV = CollectionsMarshal.AsSpan(output).Slice(uvStart);
        var sourceColors = CollectionsMarshal.AsSpan(colors);
        var sourceUV = CollectionsMarshal.AsSpan(uv);
        var sourcePositions = CollectionsMarshal.AsSpan(vertices);
        Vector3 min = sourcePositions[0], max = min;
        for (int i = 0; i < count; i++)
        {
            targetColors[i] = sourceColors[i];
            targetUV[i] = new(sourceUV[i].x, sourceUV[i].y);
            min = Vector3.Min(min, sourcePositions[i]);
            max = Vector3.Max(max, sourcePositions[i]);
        }
        AppendRangeIndices(submesh, indices, offset);
        ExtendRangeBounds(submesh, offset, emptyRange, min, max);
    }

    private bool PrepareRange(int submesh, int offset)
    {
        if (!particleBoundsValid)
        {
            particleSubmeshBounds.Clear();
            for (int i = 0; i < activeSubmeshes; i++) particleSubmeshBounds.Add(meshBounds);
        }
        bool newRange = submesh == activeSubmeshes;
        if (newRange) { subMeshCount = submesh + 1; particleSubmeshBounds.Add(default); }
        return offset == 0 || newRange || submeshes[submesh].Count == 0;
    }

    private void AppendRangeIndices(int submesh, List<int> indices, int offset)
    {
        var triangles = submeshes[submesh];
        int start = triangles.Count, end = checked(start + indices.Count);
        triangles.EnsureCapacity(end);
        // The source is validated above; fill only the newly owned destination slice.
        CollectionsMarshal.SetCount(triangles, end);
        var targetIndices = CollectionsMarshal.AsSpan(triangles).Slice(start, indices.Count);
        RebaseParticleIndices(CollectionsMarshal.AsSpan(indices), targetIndices, offset);
    }

    private void ExtendRangeBounds(int submesh, int offset, bool emptyRange, Vector3 min, Vector3 max)
    {
        Vector3 globalMin = offset == 0 ? min : Vector3.Min(meshBounds.min, min);
        Vector3 globalMax = offset == 0 ? max : Vector3.Max(meshBounds.max, max);
        meshBounds.SetMinMax(globalMin, globalMax); dirty = true;
        Bounds range = particleSubmeshBounds[submesh];
        min = emptyRange ? min : Vector3.Min(range.min, min); max = emptyRange ? max : Vector3.Max(range.max, max);
        range.SetMinMax(min, max); particleSubmeshBounds[submesh] = range; particleBoundsValid = true;
    }

    private static (Vector3 Min, Vector3 Max) PackedParticleBounds(ReadOnlySpan<ParticleVertex> vertices)
    {
        if (Vector128.IsHardwareAccelerated)
        {
            var min = Vector3.ToNumerics(vertices[0].Position);
            var max = min;
            for (int i = 1; i < vertices.Length; i++)
            {
                var position = Vector3.ToNumerics(vertices[i].Position);
                min = SimdVector3.Min(min, position);
                max = SimdVector3.Max(max, position);
            }
            if (!float.IsNaN(min.X) && !float.IsNaN(min.Y) && !float.IsNaN(min.Z))
                return (Vector3.FromNumerics(min), Vector3.FromNumerics(max));
        }

        // Keep scalar reduction without SIMD, and preserve operand order for NaN payloads.
        Vector3 scalarMin = vertices[0].Position, scalarMax = scalarMin;
        foreach (ref readonly var vertex in vertices)
        {
            scalarMin = Vector3.Min(scalarMin, vertex.Position);
            scalarMax = Vector3.Max(scalarMax, vertex.Position);
        }
        return (scalarMin, scalarMax);
    }

    private static void ValidateParticleIndices(ReadOnlySpan<int> indices, int count)
    {
        if (!IndicesInRange(indices, count)) throw new ArgumentOutOfRangeException(nameof(indices));
    }

    private static bool IndicesInRange(ReadOnlySpan<int> indices, int count)
    {
        if (Simd.IsHardwareAccelerated && indices.Length >= System.Numerics.Vector<int>.Count)
        {
            var limit = new System.Numerics.Vector<uint>((uint)count);
            var vectors = MemoryMarshal.Cast<int, System.Numerics.Vector<uint>>(indices);
            foreach (var vector in vectors)
                if (Simd.GreaterThanOrEqualAny(vector, limit)) return false;
            indices = indices.Slice(vectors.Length * System.Numerics.Vector<uint>.Count);
        }
        foreach (int index in indices)
            if ((uint)index >= count) return false;
        return true;
    }

    internal static void RebaseParticleIndices(ReadOnlySpan<int> source, Span<int> target, int offset)
    {
        if (offset == 0)
        {
            source.CopyTo(target);
            return;
        }
        if (Simd.IsHardwareAccelerated && source.Length >= System.Numerics.Vector<int>.Count)
        {
            var add = new System.Numerics.Vector<int>(offset);
            var input = MemoryMarshal.Cast<int, System.Numerics.Vector<int>>(source);
            var output = MemoryMarshal.Cast<int, System.Numerics.Vector<int>>(target);
            for (int i = 0; i < input.Length; i++) output[i] = input[i] + add;
            int processed = input.Length * System.Numerics.Vector<int>.Count;
            source = source.Slice(processed);
            target = target.Slice(processed);
        }
        for (int i = 0; i < source.Length; i++) target[i] = source[i] + offset;
    }
}
