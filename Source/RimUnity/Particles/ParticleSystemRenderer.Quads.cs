using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace RimUnity;

public sealed partial class ParticleSystemRenderer
{
    // Default/UV-only/zero layouts have no per-corner stream evaluation.
    // Reserve four numeric slots per channel and write the original corner order.
    // General layouts use the same stream plan on either page layout.
    private void AppendSimpleBillboard(Vector3 center, Vector3 x, Vector3 y, Rect rect, Color32 color, Vector4 c1, Vector4 c2)
        => WriteSimpleBillboard(center, x, y, rect, color, c1, c2, default);

    private void WriteSimpleBillboard(Vector3 center, Vector3 x, Vector3 y, Rect rect, Color32 color, Vector4 c1, Vector4 c2,
        Span<ParticleVertex> output)
    {
#if RIMUNITY_PARTICLE_ANALYSIS
        using var particleDetailScope = Diagnostics.LabParticleDetail.Measure(Diagnostics.ParticleDetailStage.VertexWrite);
#endif

        Vector2 t0 = new(rect.xMin, rect.yMin), t1 = new(rect.xMin, rect.yMax),
            t2 = new(rect.xMax, rect.yMax), t3 = new(rect.xMax, rect.yMin);
        if (packedBillboards)
        {
            if (output.IsEmpty) output = FourSlots(billboardVertices);
            bool zeroUV = streamPacking == StreamPacking.Zero;
            Vector4 customA = streamPacking == StreamPacking.Default ? c1 : default;
            Vector4 customB = streamPacking == StreamPacking.Default ? c2 : default;
            WriteSimpleVertex(ref output[0], center - x - y, t0, color, customA, customB, zeroUV);
            WriteSimpleVertex(ref output[1], center - x + y, t1, color, customA, customB, zeroUV);
            WriteSimpleVertex(ref output[2], center + x + y, t2, color, customA, customB, zeroUV);
            WriteSimpleVertex(ref output[3], center + x - y, t3, color, customA, customB, zeroUV);
            return;
        }
        AppendFour(vertices, center - x - y, center - x + y, center + x + y, center + x - y);
        AppendFour(uv, t0, t1, t2, t3);
        if (streamPacking == StreamPacking.Zero) FourSlots(packedUV).Clear();
        else AppendFour(packedUV, new(t0.x, t0.y, 0, 0), new(t1.x, t1.y, 0, 0), new(t2.x, t2.y, 0, 0), new(t3.x, t3.y, 0, 0));
        FourSlots(custom1).Fill(streamPacking == StreamPacking.Default ? c1 : default);
        FourSlots(custom2).Fill(streamPacking == StreamPacking.Default ? c2 : default);
        FourSlots(colors).Fill(color);
        FourSlots(normals).Fill(streamNormal);
        FourSlots(tangents).Fill(streamTangent);
    }

    // Sprite, UI and split-page quads use the same prepared values and corner order.
    // Reserve only this quad, since the next sprite may submit and clear the lists.
    private void WriteSplitGeneralQuad(Vector3 center, Vector3 x, Vector3 y, Rect rect, Color32 color, ref StreamValues corner)
    {
#if RIMUNITY_PARTICLE_ANALYSIS
        using var write = Diagnostics.LabParticleDetail.Measure(Diagnostics.ParticleDetailStage.VertexWrite);
#endif
        AppendFour(vertices, center - x - y, center - x + y, center + x + y, center + x - y);
        FourSlots(colors).Fill(color);
        FourSlots(normals).Fill(streamNormal);
        FourSlots(tangents).Fill(streamTangent);
        var coords = FourSlots(uv);
        coords[0] = new(rect.xMin, rect.yMin); coords[1] = new(rect.xMin, rect.yMax);
        coords[2] = new(rect.xMax, rect.yMax); coords[3] = new(rect.xMax, rect.yMin);
        var first = FourSlots(packedUV);
        var second = FourSlots(custom1);
        var third = FourSlots(custom2);
        for (int i = 0; i < 4; i++)
        {
#if RIMUNITY_PARTICLE_ANALYSIS
            using var pack = Diagnostics.LabParticleDetail.Measure(Diagnostics.ParticleDetailStage.StreamPack);
#endif
            streamVertexId = i;
            PackCorner(ref corner, coords[i], out first[i], out second[i], out third[i]);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteGeneralCorner(ref ParticleVertex vertex, Vector3 position, Vector2 coord, Color32 color, int id, ref StreamValues corner)
    {
#if RIMUNITY_PARTICLE_ANALYSIS
        using var write = Diagnostics.LabParticleDetail.Measure(Diagnostics.ParticleDetailStage.VertexWrite);
#endif
        streamVertexId = id;
        vertex.Position = position; vertex.Normal = streamNormal; vertex.Tangent = streamTangent; vertex.Color = color;
#if RIMUNITY_PARTICLE_ANALYSIS
        using var pack = Diagnostics.LabParticleDetail.Measure(Diagnostics.ParticleDetailStage.StreamPack);
#endif
        PackCorner(ref corner, coord, out vertex.UV0, out vertex.UV1, out vertex.UV2);
    }

    // All four corners overwrite exactly the same offsets. Unchanged components
    // come from one numeric template per quad, including the atlas tail channels.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void PackCorner(ref StreamValues corner, Vector2 coord, out Vector4 first, out Vector4 second, out Vector4 third)
    {
        Span<float> values = corner;
        Span<Vector4> channels = MemoryMarshal.Cast<float, Vector4>(values);
        if (atlasPrefix)
        {
            Vector4 next = NextFrameUV(coord);
            first = new(coord.x, coord.y, next.x, next.y);
        }
        else
        {
            if (uvVertexIdOffset >= 2)
            {
                values[0] = coord.x; values[1] = coord.y;
                values[uvVertexIdOffset] = streamVertexId;
            }
            else WriteVertexStreams(values, coord);
            first = channels[0];
        }
        second = channels[1]; third = channels[2];
    }

    private static void AppendFour<T>(List<T> target, T a, T b, T c, T d) where T : unmanaged
    {
        Span<T> slots = FourSlots(target);
        slots[0] = a; slots[1] = b; slots[2] = c; slots[3] = d;
    }

    // Spans never escape the synchronous write or cross a resize of this list.
    // All four slots are initialized before any mesh submission can observe them.
    private static Span<T> FourSlots<T>(List<T> target) where T : unmanaged => AppendSlots(target, 4);

    // Numeric storage only; the caller initializes the whole slice synchronously.
    private static Span<T> AppendSlots<T>(List<T> target, int length) where T : unmanaged
    {
        int start = target.Count, count = checked(start + length);
#if RIMUNITY_PARTICLE_ANALYSIS
        if (target.Capacity < count) Diagnostics.LabParticleDetail.Work(Diagnostics.ParticleDetailWork.BufferGrowths);
#endif
        // SetCount grows the backing array when required.
        CollectionsMarshal.SetCount(target, count);
        return CollectionsMarshal.AsSpan(target).Slice(start, length);
    }
}
