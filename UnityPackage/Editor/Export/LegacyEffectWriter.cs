using System;
using System.Collections.Generic;
using System.Linq;
using RimUnity.Serialization;
using UnityEditor;
using UnityEngine;

namespace RimUnity.Editor
{
    //Legacy 动画与拖尾使用明确的组件数据。
    internal static class LegacyEffectWriter
    {
        internal static void Animation(UnityEngine.Animation source, ComponentData data, ValueWriter writer, string path)
        {
            if (source.animatePhysics) throw new NotSupportedException(path + "：暂不支持 Legacy Animation 的物理时钟模式（Animate Physics）。");
            if (source.cullingType != AnimationCullingType.AlwaysAnimate && source.cullingType != AnimationCullingType.BasedOnRenderers)
                throw new NotSupportedException(path + "：不支持的 Legacy Animation 裁剪模式：" + source.cullingType);
            if (source.cullingType == AnimationCullingType.BasedOnRenderers)
                foreach (Renderer renderer in source.GetComponentsInChildren<Renderer>(true))
                {
                    if (renderer is UnityEngine.ParticleSystemRenderer particles)
                    {
                        if (particles.renderMode == ParticleSystemRenderMode.Mesh || particles.GetComponent<ParticleSystem>().trails.enabled
                            || particles.GetComponentInParent<Canvas>() != null)
                            throw new NotSupportedException(path + "：Legacy Animation 的粒子可见性裁剪暂不支持网格、拖尾或 Canvas。");
                    }
                    else if (!(renderer is UnityEngine.MeshRenderer) && !(renderer is UnityEngine.SkinnedMeshRenderer))
                        throw new NotSupportedException(path + "：Legacy Animation 可见性裁剪暂不支持此渲染器：" + renderer.GetType().Name);
                }
            var entries = new List<ValueData>();
            foreach (UnityEngine.AnimationState state in source)
            {
                UnityEngine.AnimationClip clip = state.clip;
                if (clip == null) throw new InvalidOperationException(path + "：Legacy 动画状态缺少 Clip：" + state.name);
                if (state.layer != 0 || state.blendMode != AnimationBlendMode.Blend)
                    throw new NotSupportedException(path + "：暂不支持 Legacy Animation 分层或加法混合。");
                if (AnimationUtility.GetAnimationEvents(clip).Length != 0)
                    throw new NotSupportedException(path + "：暂不支持 Legacy Animation 事件。");
                entries.Add(new ValueData { kind = "data", fields = new List<MemberData>
                {
                    Field("name", writer.Write(state.name, path)), Field("clip", writer.Write(clip, path)),
                    Field("wrapMode", writer.Write(state.wrapMode, path)), Field("speed", writer.Write(state.speed, path))
                } });
            }
            data.type = "RimUnity.Animation";
            data.members.Add(writer.Property(source, "clip", path));
            data.members.Add(writer.Property(source, "playAutomatically", path));
            data.members.Add(writer.Property(source, "wrapMode", path));
            data.members.Add(writer.Property(source, "cullingType", path));
            data.members.Add(Field("states", new ValueData { kind = "array", items = entries }));
        }

        //保留纹理模式、对齐、端帽及颜色与 Alpha 的全部关键点。
        internal static void Trail(UnityEngine.TrailRenderer source, ComponentData data, ValueWriter writer, string path)
        {
            if (source.textureMode != LineTextureMode.Stretch && source.textureMode != LineTextureMode.Tile)
                throw new NotSupportedException(path + "：TrailRenderer 当前仅支持 Stretch 和 Tile 贴图模式。");
            if (source.maskInteraction != SpriteMaskInteraction.None)
                throw new NotSupportedException(path + "：暂不支持 TrailRenderer 的 SpriteMask 交互。");
            if (source.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off
                || source.receiveShadows && source.sharedMaterials.Any(material => !ProvenUnlitSurface(material)))
                throw new NotSupportedException(path + "：暂不支持 TrailRenderer 阴影。");
            if (source.lightProbeUsage != UnityEngine.Rendering.LightProbeUsage.Off || source.reflectionProbeUsage != UnityEngine.Rendering.ReflectionProbeUsage.Off)
                throw new NotSupportedException(path + "：暂不支持 TrailRenderer 的光照/反射探针。");
            if (source.sortingLayerID != 0) throw new NotSupportedException(path + "：暂不支持 TrailRenderer 自定义 Sorting Layer。");
            if (source.GetComponentInParent<Canvas>() != null) throw new NotSupportedException(path + "：暂不支持在 Canvas 内使用 TrailRenderer。");
            data.type = "RimUnity.TrailRenderer";
            foreach (string name in new[] { "sharedMaterials", "time", "minVertexDistance", "widthMultiplier", "widthCurve", "colorGradient",
                "emitting", "autodestruct", "numCornerVertices", "numCapVertices", "alignment", "textureMode", "textureScale", "generateLightingData", "sortingOrder", "enabled" })
                data.members.Add(writer.Property(source, name, path));
        }

        //LineLaser 的两个本地点、逐段 UV 和渐变原样保存
        internal static void Line(UnityEngine.LineRenderer source, ComponentData data, ValueWriter writer, string path)
        {
            if (source.loop) throw new NotSupportedException(path + "：暂不支持 LineRenderer 闭合循环（Loop）。");
            if (source.textureMode != LineTextureMode.Stretch && source.textureMode != LineTextureMode.Tile
                && source.textureMode != LineTextureMode.RepeatPerSegment)
                throw new NotSupportedException(path + "：LineRenderer 当前仅支持 Stretch、Tile 和两点 RepeatPerSegment 模式。");
            if (source.textureMode == LineTextureMode.RepeatPerSegment && source.positionCount != 0 && source.positionCount != 2)
                throw new NotSupportedException(path + "：RepeatPerSegment 当前仅支持两点直线。");
            if (source.maskInteraction != SpriteMaskInteraction.None || source.sortingLayerID != 0)
                throw new NotSupportedException(path + "：暂不支持 LineRenderer 的 SpriteMask 和自定义 Sorting Layer。");
            if (source.receiveShadows || source.lightProbeUsage != UnityEngine.Rendering.LightProbeUsage.Off
                || source.reflectionProbeUsage != UnityEngine.Rendering.ReflectionProbeUsage.Off)
                throw new NotSupportedException(path + "：暂不支持 LineRenderer 接收阴影或光照/反射探针。");
            if (source.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly)
                throw new NotSupportedException(path + "：暂不支持 LineRenderer 的仅阴影模式（ShadowsOnly）。");
            if (source.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off
                && source.sharedMaterials.Any(material => material != null && material.FindPass("ShadowCaster") >= 0))
                throw new NotSupportedException(path + "：暂不支持 LineRenderer 材质的 ShadowCaster Pass。");
            if (source.GetComponentInParent<Canvas>() != null) throw new NotSupportedException(path + "：暂不支持在 Canvas 内使用 LineRenderer。");
            var positions = new Vector3[source.positionCount]; source.GetPositions(positions);
            data.type = "RimUnity.LineRenderer";
            data.members.Add(Field("positions", writer.Write(positions, path + ".positions")));
            foreach (string name in new[] { "sharedMaterials", "useWorldSpace", "loop", "widthMultiplier", "widthCurve", "colorGradient",
                "numCornerVertices", "numCapVertices", "alignment", "textureMode", "textureScale", "generateLightingData", "sortingOrder", "enabled" })
                data.members.Add(writer.Property(source, name, path));
        }

        private static MemberData Field(string name, ValueData value) => new MemberData { name = name, value = value };

        //接收阴影标记对纯 Emission 的 Surface 无影响，离线编译器还会完整检查该函数。
        private static bool ProvenUnlitSurface(Material material)
        {
            if (material == null) return true;
            string file = AssetDatabase.GetAssetPath(material.shader);
            if (!file.EndsWith(".shader", StringComparison.OrdinalIgnoreCase)) return false;
            string source = System.IO.File.ReadAllText(file);
            return System.Text.RegularExpressions.Regex.IsMatch(source,
                @"LightingUnlit\s*\(\s*SurfaceOutput\s+(\w+)\s*,\s*half3\s+\w+\s*,\s*half\s+\w+\s*\)\s*\{\s*return\s+half4\s*\(\s*0\s*,\s*0\s*,\s*0\s*,\s*\1\.Alpha\s*\)\s*;\s*\}");
        }
    }
}
