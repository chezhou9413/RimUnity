using System;
using System.Collections.Generic;
using System.Reflection;
using RimUnity;

internal static partial class GeometryPipelineChecks
{
    // Run Draw with a null material slot so the actual strip is built without a graphics device.
    internal static void LineModes()
    {
        RimUnity.Runtime.NativeRuntime.InitializeOnCurrentThread();
        var root = new GameObject("line regression");
        try
        {
            var line = root.AddComponent<LineRenderer>();
            line.sharedMaterials = new Material[1];
            var draw = typeof(LineRenderer).GetMethod("Draw", Instance).CreateDelegate<Action<Camera>>(line);
            var spare = typeof(TrailRenderer).GetNestedType("StripBuffer", BindingFlags.NonPublic).GetField("spare", Static);
            List<T> Read<T>(string name) => (List<T>)Get(spare.GetValue(null), name);
            var rectangle = new[] { Vector3.zero, new Vector3(3, 0, 0), new Vector3(3, 4, 0), new Vector3(0, 4, 0) };
            line.positions = rectangle;
            line.textureScale = new Vector2(2, 1);
            line.widthCurve = AnimationCurve.Linear(0, .2f, 1, .6f);
            line.startColor = Color.red;
            line.endColor = Color.blue;
            foreach (var mode in Enum.GetValues<LineTextureMode>())
            foreach (bool loop in new[] { false, true })
            {
                line.loop = loop;
                line.textureMode = mode;
                draw(null);
                var uv = Read<Vector2>("uv");
                int segments = loop ? 4 : 3;
                if (uv.Count != (segments + 1) * 2 || Read<int>("indices").Count != segments * 6)
                    throw new Exception($"Missing segments {mode} loop={loop}");
                float[] arc = { 0, 3, 7, 10, 14 };
                for (int i = 0; i <= segments; i++)
                {
                    float u = mode switch
                    {
                        LineTextureMode.Stretch => arc[i] / arc[segments],
                        LineTextureMode.DistributePerSegment => (float)i / segments,
                        LineTextureMode.RepeatPerSegment => i,
                        _ => arc[i]
                    };
                    if (uv[i * 2].x != 2 * u || uv[i * 2 + 1].x != 2 * u)
                        throw new Exception($"Incorrect U {mode} at {i}");
                }
            }

            line.loop = true;
            line.generateLightingData = true;
            line.numCapVertices = 5;
            foreach (int corners in new[] { 0, 3 })
            foreach (bool explicitEnd in new[] { false, true })
            {
                line.numCornerVertices = corners;
                line.positions = explicitEnd ? new[] { rectangle[0], rectangle[1], rectangle[1], rectangle[2], rectangle[3], rectangle[0] } : rectangle;
                draw(null);
                var positions = Read<Vector3>("vertices");
                var indices = Read<int>("indices");
                var colors = Read<Color>("colors");
                int n = positions.Count;
                if (indices.Count != 24 + (corners == 0 ? 0 : 12 * (corners + 1)) ||
                    !positions[0].Equals(positions[^2]) || !positions[1].Equals(positions[^1]) ||
                    colors[0].r != 1 || colors[^1].b != 1 || Read<Vector3>("normals").Count != n ||
                    Read<Vector4>("tangents").Count != n || indices.Exists(index => index < 0 || index >= n))
                    throw new Exception($"Broken loop seam, caps or lighting (corners={corners}, explicit={explicitEnd})");
            }
            // A two-point loop draws once. Reuse the same buffer immediately for a normal open line.
            line.numCornerVertices = line.numCapVertices = 0;
            line.positions = new[] { Vector3.zero, Vector3.right, Vector3.zero };
            draw(null);
            if (Read<int>("indices").Count != 6) throw new Exception("Double-drawn degenerate loop");
            line.loop = false;
            line.positions = rectangle;
            line.textureMode = (LineTextureMode)99;
            draw(null);
            if (Read<int>("indices").Count != 18 || Read<Vector2>("uv")[2].x != .6f)
                throw new Exception("Unexpected texture fallback or stale closure");
            Console.WriteLine("PASS: open/closed LineRenderer, five UV modes, seams, caps, duplicates and pooled reuse.");
        }
        finally { RimUnity.Object.DestroyImmediate(root); }
    }
}
