using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RimUnity;

public sealed partial class ParticleSystemRenderer
{
    // Simple world geometry shares one renderer scratch buffer. Submit copies
    // into an owned page before reuse by the next mesh, billboard or trail.
    private readonly List<ParticleVertex> billboardVertices = new();
    private bool packedBillboards;
    private int GeometryVertexCount => packedBillboards ? billboardVertices.Count : vertices.Count;

    private bool WorldOutput => uiEntry == null && cameraUiEntry == null && !Diagnostics.ParticleDebugWindow.Capturing;
    private bool CanPackWorld => streamPacking != StreamPacking.General && WorldOutput;

    private bool CanPackBillboards(ParticleSystem system)
        => renderMode != ParticleSystemRenderMode.Mesh && CanPackWorld
            && (!system.textureSheetAnimation.enabled || system.textureSheetAnimation.mode != ParticleSystemAnimationMode.Sprites);

    // Exactly four vertices per particle. Sprite callbacks and variable-length meshes
    // never enter this loop, so no submission or resize can invalidate these spans.
    private void AppendPackedQuads(ParticleSystem system, in ParticleCameraState cameraState,
        in ParticleSystem.DrawSpace drawSpace, bool sorted, int count)
    {
        int vertexStart = billboardVertices.Count, indexStart = indices.Count;
        bool complete = false;
        try
        {
            var output = AppendSlots(billboardVertices, checked(count * 4));
            var triangles = AppendSlots(indices, checked(count * 6));
            for (int i = 0; i < count; i++)
            {
                streamParticleIndex = sorted ? order[i] : i;
                AppendParticleCore(system, system.particles[streamParticleIndex], in cameraState, in drawSpace, false,
                    output.Slice(i * 4, 4), triangles.Slice(i * 6, 6), vertexStart + i * 4);
            }
            complete = true;
        }
        finally
        {
            if (!complete)
            {
                CollectionsMarshal.SetCount(billboardVertices, vertexStart);
                CollectionsMarshal.SetCount(indices, indexStart);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteSimpleVertex(ref ParticleVertex vertex, Vector3 position, Vector2 uvValue,
        Color32 color, Vector4 c1, Vector4 c2, bool zeroUV)
    {
        vertex.Position = position; vertex.Normal = streamNormal; vertex.Tangent = streamTangent; vertex.Color = color;
        vertex.UV0 = zeroUV ? default : new Vector4(uvValue.x, uvValue.y, 0, 0);
        vertex.UV1 = c1; vertex.UV2 = c2;
    }
}
