using System;
using System.Collections.Generic;

namespace RimUnity;

//跨纹理 Sprite 按排序后的连续段拆批，每段独立网格，保持透明绘制顺序。
public sealed partial class ParticleSystemRenderer
{
    private readonly List<(Mesh mesh, int frame)> spriteBatches = new();
    private readonly Dictionary<Texture, SpriteMaterialCache> spriteMaterials = new();
    private readonly List<Texture> expiredSpriteTextures = new();
    private int lastSpriteTrim;
    private Material spriteSource;
    private readonly HashSet<Texture> preparedSpriteTextures = new();

    //短期空闲保留以应对连续爆发，长期不用的批次和材质才回收。
    private sealed class SpriteMaterialCache
    {
        internal Material material;
        internal int frame;
    }

    //连续纹理段独立提交，不重排透明粒子来压低绘制调用。
    private void DrawParticleBatches(ParticleSystem system, Camera camera, in ParticleCameraState cameraState,
        in ParticleSystem.DrawSpace drawSpace, bool sorted)
    {
#if RIMUNITY_PARTICLE_ANALYSIS
        using var particleDetailScope = Diagnostics.LabParticleDetail.Measure(Diagnostics.ParticleDetailStage.Geometry, system.GetInstanceID());
#endif

        using var cpu = Diagnostics.LabCpuMetrics.Measure(Diagnostics.LabCpuStage.ParticleGeometry);
        int count = system.count;
        if (!system.textureSheetAnimation.enabled || system.textureSheetAnimation.mode != ParticleSystemAnimationMode.Sprites)
        {
            // Keep the page layout chosen by its first input. General quads can
            // join a packed page directly without changing later inputs' routes.
            packedBillboards = renderMode == ParticleSystemRenderMode.Mesh
                ? CanPackWorld && ParticleDrawBatch.PreferPackedVertices
                : streamPacking == StreamPacking.General
                    ? WorldOutput && ParticleDrawBatch.HasPackedPage
                    : CanPackBillboards(system);
            if (packedBillboards && renderMode != ParticleSystemRenderMode.Mesh)
                AppendPackedQuads(system, in cameraState, in drawSpace, sorted, count);
            else
            {
                for (int index = 0; index < count; index++)
                {
                    int particleIndex = sorted ? order[index] : index;
                    streamParticleIndex = particleIndex;
                    AppendParticle(system, system.particles[particleIndex], in cameraState, in drawSpace);
                }
            }
            Submit(ref batch, sharedMaterial, camera); return;
        }
        if (spriteSource != sharedMaterial) { ReleaseSpriteBatches(); spriteSource = sharedMaterial; }
        preparedSpriteTextures.Clear();
        Material current = null; int group = 0;
        for (int index = 0; index < count; index++)
        {
            int i = sorted ? order[index] : index;
            ref readonly var particle = ref system.particles[i];
            UV(system, particle);
            Sprite[] frames = system.textureSheetAnimation.sprites;
            Texture texture = frames[Math.Min(frames.Length - 1, Mathf.FloorToInt(streamFrame))].texture;
            // The first texture bind can call public TextureChanged handlers.
            // Preserve the original particle and resample the atlas across that boundary.
            bool bind = preparedSpriteTextures.Add(texture);
            ParticleSystem.Particle saved = default;
            if (bind) saved = particle;
            Material material = SpriteMaterial(texture, bind);
            if (current != null && material != current) { SubmitSpriteBatch(group++, current, camera); ClearMesh(); }
            current = material;
            // ClearMesh resets geometry and directions but retains the selected atlas frame.
            streamParticleIndex = i;
            if (bind) AppendParticle(system, saved, in cameraState, in drawSpace);
            else AppendParticleCore(system, particle, in cameraState, in drawSpace, true);
        }
        if (current != null) SubmitSpriteBatch(group, current, camera);
    }

    //同帧每张贴图只复制一次动态材质参数，资源依赖依旧共享。
    private Material SpriteMaterial(Texture texture, bool bind)
    {
        using var cpu = Diagnostics.LabCpuMetrics.Measure(Diagnostics.LabCpuStage.SpriteMaterial);
        if (!spriteMaterials.TryGetValue(texture, out var cached))
        {
            cached = new SpriteMaterialCache { material = new Material(sharedMaterial) };
            spriteMaterials.Add(texture, cached);
        }
        cached.frame = Time.frameCount;
        Material material = cached.material;
        if (bind) { material.CopyPropertiesFromMaterial(sharedMaterial); material.mainTexture = texture; }
        return material;
    }
    //网格列表按峰值扩张，时间戳用于回收后续未再使用的尾部。
    private void SubmitSpriteBatch(int index, Material material, Camera camera)
    {
        while (spriteBatches.Count <= index) spriteBatches.Add(default);
        Mesh target = spriteBatches[index].mesh;
        Submit(ref target, material, camera); spriteBatches[index] = (target, Time.frameCount);
    }

    //每隔 120 帧清理一次；同帧其他相机已用过的资源保持有效。
    private void TrimSpriteBatches()
    {
        int frame = Time.frameCount;
        if (unchecked(frame - lastSpriteTrim) < 120) return;
        lastSpriteTrim = frame;
        int retained = spriteBatches.Count;
        while (retained > 0 && unchecked(frame - spriteBatches[retained - 1].frame) >= 120)
        {
            Mesh mesh = spriteBatches[--retained].mesh;
            if (mesh != null) Destroy(mesh);
        }
        if (retained < spriteBatches.Count) spriteBatches.RemoveRange(retained, spriteBatches.Count - retained);
        foreach (var pair in spriteMaterials)
            if (unchecked(frame - pair.Value.frame) >= 120) expiredSpriteTextures.Add(pair.Key);
        foreach (Texture texture in expiredSpriteTextures)
        {
            ReleaseSpriteMaterial(spriteMaterials[texture].material);
            spriteMaterials.Remove(texture);
        }
        expiredSpriteTextures.Clear();
        if (spriteBatches.Count == 0 && spriteMaterials.Count == 0) spriteSource = null;
    }

    //Sprite 材质的 UI 变体也由当前渲染器持有，必须同步释放。
    private void ReleaseSpriteMaterial(Material material)
    {
        if (uiMaterials.Remove(material, out var ui)) Destroy(ui);
        Destroy(material);
    }

    //源材质切换或组件销毁时释放全部派生资源。
    private void ReleaseSpriteBatches()
    {
        foreach (var item in spriteBatches) if (item.mesh != null) Destroy(item.mesh);
        spriteBatches.Clear();
        foreach (var item in spriteMaterials.Values) ReleaseSpriteMaterial(item.material);
        spriteMaterials.Clear(); preparedSpriteTextures.Clear(); expiredSpriteTextures.Clear(); spriteSource = null;
    }
}
