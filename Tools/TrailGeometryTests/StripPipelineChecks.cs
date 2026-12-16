using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using RimUnity;
using Object = RimUnity.Object;

internal static partial class GeometryPipelineChecks
{
    private static void Channel<T>(object buffer, string name) where T : unmanaged
    {
        var data = (List<T>)Get(buffer, name);
        Add(data.Count);
        Hash.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(data)));
    }

    private static void StripSnapshot(Mesh mesh)
    {
        var type = typeof(TrailRenderer).GetNestedType("StripBuffer", BindingFlags.NonPublic);
        var buffer = type.GetField("spare", Static).GetValue(null);
        Channel<Vector3>(buffer, "vertices"); Channel<Color>(buffer, "colors");
        Channel<Vector2>(buffer, "uv"); Channel<Vector3>(buffer, "normals");
        Channel<Vector4>(buffer, "tangents"); Channel<int>(buffer, "indices");
        type.GetMethod("FillMesh", Instance).Invoke(buffer, new object[] { mesh });
        if (mesh.vertexCount < 4) throw new Exception("No strip generated");
        Native(mesh);
        Bounds bounds = mesh.bounds;
        mesh.RecalculateBounds();
        if (!MemoryMarshal.AsBytes(new[] { bounds }.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(new[] { mesh.bounds }.AsSpan())))
            throw new Exception("Second bounds pass changed the first result");
    }

    private static void Strips(Camera camera)
    {
        var root = new GameObject("strip parent");
        var child = new GameObject("strip geometry");
        child.transform.SetParent(root.transform, false);
        root.transform.localScale = new Vector3(-2, .5f, 1);
        root.transform.localRotation = Quaternion.Euler(17, -60, 4);
        child.transform.localRotation = Quaternion.Euler(6, 90, 18);
        var line = child.AddComponent<LineRenderer>();
        var trail = root.AddComponent<TrailRenderer>();
        var mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
        var update = typeof(TrailRenderer).GetMethod("LateUpdate", Instance).CreateDelegate<Action>(trail);
        var drawTrail = typeof(TrailRenderer).GetMethod("Draw", Instance).CreateDelegate<Action<Camera>>(trail);
        var drawLine = typeof(LineRenderer).GetMethod("Draw", Instance).CreateDelegate<Action<Camera>>(line);
        // One null material runs the entire geometry stage but skips GPU submission.
        line.sharedMaterials = trail.sharedMaterials = new Material[1];
        trail.emitting = false;
        trail.widthCurve = line.widthCurve = AnimationCurve.Linear(0, .6f, 1, .1f);
        trail.textureScale = line.textureScale = new Vector2(.3f, -2);
        trail.colorGradient.SetKeys(new[] { new GradientColorKey(Color.red, 0), new GradientColorKey(Color.blue, 1) },
            new[] { new GradientAlphaKey(.2f, 0), new GradientAlphaKey(.7f, 1) });
        line.colorGradient = trail.colorGradient;
        int snapshots = 0;
        try
        {
            foreach (int count in new[] { 2, 16, 128, 1024 })
            {
                var points = new Vector3[count];
                for (int i = 0; i < count; i++) points[i] = new Vector3(i * .01f, i % 3, i * .12f);
                if (count > 2) { points[1] = points[0]; points[2] = Vector3.forward; points[3] = Vector3.forward * 2; }
                line.positions = points;
                trail.SetPositions(points);
                foreach (int view in new[] { 0, 1, 2 })
                foreach (bool lit in new[] { false, true })
                foreach (int corners in new[] { 0, 3 })
                foreach (int caps in new[] { 0, 2 })
                foreach (var texture in Enum.GetValues<LineTextureMode>())
                {
                    camera.orthographic = view == 0;
                    line.alignment = trail.alignment = view == 2 ? LineAlignment.TransformZ : LineAlignment.View;
                    line.generateLightingData = trail.generateLightingData = lit;
                    line.numCornerVertices = trail.numCornerVertices = corners;
                    line.numCapVertices = trail.numCapVertices = caps;
                    line.textureMode = trail.textureMode = texture;
                    drawTrail(camera); StripSnapshot(mesh); snapshots++;
                    if (texture is LineTextureMode.Stretch or LineTextureMode.Tile ||
                        texture == LineTextureMode.RepeatPerSegment && count == 2)
                    {
                        foreach (bool world in new[] { false, true })
                        {
                            line.useWorldSpace = world;
                            drawLine(camera); StripSnapshot(mesh); snapshots++;
                        }
                    }
                }
                camera.orthographic = true;
                line.alignment = trail.alignment = LineAlignment.View;
                line.textureMode = trail.textureMode = LineTextureMode.Stretch;
                line.numCapVertices = trail.numCapVertices = line.numCornerVertices = trail.numCornerVertices = 0;
                line.generateLightingData = trail.generateLightingData = true;
                int iterations = Math.Max(128, 32000 / count);
                Measure($"strip-{count}", () => drawTrail(camera), iterations);
                foreach (bool world in new[] { false, true })
                {
                    line.useWorldSpace = world;
                    Measure($"line-{count}-{(world ? "world" : "local")}", () => drawLine(camera), iterations);
                }
                trail.time = .125f;
                Advance(.25f);
                void Expire() { trail.SetPositions(points); update(); }
                Expire();
                if (trail.positionCount != 0) throw new Exception("Bulk expiry left points");
                Measure($"expire-{count}", Expire, iterations);
            }
            // A single tick exactly at cutoff keeps the final sample, even for tied births.
            trail.time = .25f;
            trail.SetPositions(new[] { Vector3.zero, Vector3.right, Vector3.up });
            update();
            if (trail.positionCount != 1 || !trail.GetPosition(0).Equals(Vector3.up)) throw new Exception("Expiry equality");
            update();
            if (trail.positionCount != 0) throw new Exception("Strict single point expiry");
            trail.Clear(); trail.emitting = true; trail.minVertexDistance = .5f; trail.time = 10;
            root.transform.position = Vector3.zero; update();
            root.transform.position = new Vector3(MathF.BitDecrement(.5f), 0); update();
            if (trail.positionCount != 1) throw new Exception("Subthreshold sample");
            Advance(0);
            Measure("stationary", update, 100000);
            Advance(.25f);
            // Restore a short fresh history for the interpolation and exact threshold checks.
            trail.Clear(); root.transform.position = Vector3.zero; update();
            root.transform.position = new Vector3(.5f, 0); update();
            if (trail.positionCount != 2) throw new Exception("Exact threshold sample");
            trail.time = .375f; trail.emitting = false; update();
            trail.textureMode = LineTextureMode.Static;
            drawTrail(camera); StripSnapshot(mesh); snapshots++;
            Console.WriteLine($"PASS {snapshots} strip/line snapshots and expiry boundaries");
        }
        finally { Object.DestroyImmediate(mesh); Object.DestroyImmediate(root); }
    }
}
