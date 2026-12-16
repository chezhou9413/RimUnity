using System;
using System.Runtime.InteropServices;
using Waylith.Graphics.Meshes;

namespace RimUnity;

//粒子固定布局按顶点连续写入，减少逐通道跨步访问 CPU 上传缓冲。
public sealed partial class Mesh
{
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct StripVertex
    {
        internal Vector3 Position;
        internal Color32 Color;
        internal Vector4 UV;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct LitStripVertex
    {
        internal Vector3 Position, Normal;
        internal Vector4 Tangent;
        internal Color32 Color;
        internal Vector4 UV;
    }

    // 只在布局变化时核对宿主偏移。其他布局或非紧密排列仍按属性写入。
    private static bool MatchesStripLayout(VertexLayout layout, int mask)
    {
        bool At(VertexAttributeSemantic semantic, int offset) =>
            layout.TryGetAttribute(semantic, out var slot) && slot.Stream == 0 && slot.OffsetBytes == offset;
        return mask is 12 or 15 && At(VertexAttributeSemantic.Position, 0)
            && (mask == 12 || At(VertexAttributeSemantic.Normal, 12) && At(VertexAttributeSemantic.Tangent, 24))
            && At(VertexAttributeSemantic.Color, mask == 12 ? 12 : 40)
            && At(VertexAttributeSemantic.TexCoord0, mask == 12 ? 16 : 44);
    }

    private unsafe bool UploadParticleVertices(byte* target, int mask, int stride)
    {
#if RIMUNITY_PARTICLE_ANALYSIS
        using var detail = ParticleMeshProbe.Measure(ParticleMeshStage.PackVertices);
#endif
        if (stripLayout) return UploadStripVertices(target, mask, stride);
        if (mask != 63 || stride != sizeof(ParticleVertex)) return false;
        if (particleVertices.Count != 0)
        {
            CollectionsMarshal.AsSpan(particleVertices).CopyTo(new Span<ParticleVertex>(target, particleVertices.Count));
            return true;
        }
        var output = (ParticleVertex*)target;
        var position = CollectionsMarshal.AsSpan(positions);
        var normal = CollectionsMarshal.AsSpan(normalData);
        var tangent = CollectionsMarshal.AsSpan(tangentData);
        var color = CollectionsMarshal.AsSpan(colorData);
        var uv0 = CollectionsMarshal.AsSpan(texcoords[0]);
        var uv1 = CollectionsMarshal.AsSpan(texcoords[1]);
        var uv2 = CollectionsMarshal.AsSpan(texcoords[2]);
        for (int i = 0; i < position.Length; i++)
        {
            ref var vertex = ref output[i];
            vertex.Position = position[i]; vertex.Normal = normal[i]; vertex.Tangent = tangent[i];
            vertex.Color = color[i]; vertex.UV0 = uv0[i]; vertex.UV1 = uv1[i]; vertex.UV2 = uv2[i];
        }
        return true;
    }

    private unsafe bool UploadStripVertices(byte* target, int mask, int stride)
    {
        var position = CollectionsMarshal.AsSpan(positions);
        var color = CollectionsMarshal.AsSpan(colorData);
        var uv = CollectionsMarshal.AsSpan(texcoords[0]);
        if (mask == 12 && stride == sizeof(StripVertex))
        {
            var output = (StripVertex*)target;
            for (int i = 0; i < position.Length; i++)
            {
                ref var vertex = ref output[i];
                vertex.Position = position[i]; vertex.Color = color[i]; vertex.UV = uv[i];
            }
            return true;
        }
        if (mask != 15 || stride != sizeof(LitStripVertex)) return false;
        var lit = (LitStripVertex*)target;
        var normal = CollectionsMarshal.AsSpan(normalData);
        var tangent = CollectionsMarshal.AsSpan(tangentData);
        for (int i = 0; i < position.Length; i++)
        {
            ref var vertex = ref lit[i];
            vertex.Position = position[i]; vertex.Normal = normal[i]; vertex.Tangent = tangent[i];
            vertex.Color = color[i]; vertex.UV = uv[i];
        }
        return true;
    }
}
