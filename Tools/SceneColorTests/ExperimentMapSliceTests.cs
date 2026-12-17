using System.Numerics;
using System.Reflection;
using Brutal.VulkanApi;
using Waylith.Rendering;

internal static partial class Program
{
    private sealed partial class GpuRunner
    {
        private void CheckExperimentMapSlices(Assembly runtime, RuntimeGeometry geometry)
        {
            const BindingFlags members = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
            const string patchId = "RimUnity.SceneColorTests.ExperimentMapSlices";
            const VkFormat color = VkFormat.R16G16B16A16SFloat;
            const VkFormat depth = VkFormat.D32SFloatS8UInt;
            var game = Assembly.Load("RimWorld");
            var sceneType = game.GetType("RimWorldWaylith.Rendering.SceneColorTargets", true);
            using var scenes = (IDisposable)Activator.CreateInstance(sceneType, app.GraphicsDevice, color, depth, "ColorTest.MapSlices");
            sceneType.GetMethod("EnsureSized", members).Invoke(scenes, new object[] { context.FramesInFlight, 8, 8 });
            var scene = (RenderTexture)sceneType.GetMethod("Current", members).Invoke(scenes, new object[] { 0 });
            using var grabs = new SceneGrabTargets(color);
            grabs.SetExtent(8, 8);
            var grab = (SceneGrabPoint)Activator.CreateInstance(typeof(SceneGrabPoint), members, null,
                new object[] { "ColorTest", 3000 }, null);
            var getGrabbed = typeof(SceneGrabTargets).GetMethod("GetOrCreateTarget", members);
            var mapType = game.GetType("RimWorldWaylith.Rendering.MapRenderFeature+MapMainPass", true);
            var host = new MeshBatchRenderer(app.GraphicsDevice, context);
            var water = new MeshBatchRenderer(app.GraphicsDevice, context);
            using var mapPass = (IDisposable)Activator.CreateInstance(mapType, host, water, null, scenes, grabs, null);
            var recordScene = mapType.GetMethod("RecordScene", members);

            var hooks = runtime.GetType("RimUnity.Rendering.HdrMapHooks", true);
            MethodInfo Hook(string type, string method) => hooks.GetNestedType(type, members).GetMethod(method, members);
            var settingsType = runtime.GetType("RimUnity.Rendering.BloomSettings", true);
            var settings = Activator.CreateInstance(settingsType);
            var mode = settingsType.GetField("mapHdrMode", members);
            var bloom = runtime.GetType("RimUnity.RimUnityMod", true).GetProperty("Bloom", members);
            var previous = bloom.GetValue(null);
            var harmonyType = Assembly.Load("0Harmony").GetType("HarmonyLib.Harmony", true);
            var harmony = Activator.CreateInstance(harmonyType, patchId);
            var processor = harmonyType.GetMethod("CreateClassProcessor", new[] { typeof(Type) })
                .Invoke(harmony, new object[] { hooks.GetNestedType("Slice", members) });
            try
            {
                processor.GetType().GetMethod("Patch", Type.EmptyTypes).Invoke(processor, null);
                bloom.SetValue(null, settings);
                var depthSwitch = settingsType.GetField("mapDepthEnabled", members);
                if (!(bool)depthSwitch.GetValue(settings)) throw new Exception("Map depth should default to enabled.");
                mode.SetValue(settings, Enum.Parse(mode.FieldType, "None"));
                var depthFrames = hooks.GetNestedType("Depth", members).GetField("DepthFrames", members).GetValue(null);
                GpuTextureAllocation DepthFrame(bool reader)
                {
                    var id = Matrix4x4.Identity;
                    using var map = new MeshDrawFrame(++frame, new CameraView(id, id, id, -1),
                        MeshDrawFrame.RentList(), MeshDrawFrame.RentList(), Vector3.UnitY) { SceneGrabs = new[] { grab } };
                    geometry.AddWriter(map);
                    if (reader) geometry.AddDepthReader(map, 3001);
                    Hook("Capture", "Postfix").Invoke(null, new object[] { map });
                    try
                    {
                        Submit(ctx => recordScene.Invoke(mapPass, new object[] { ctx, map }), frame % 3);
                        object[] lookup = { map, null };
                        if (!(bool)depthFrames.GetType().GetMethod("TryGetValue").Invoke(depthFrames, lookup)) return null;
                        return (GpuTextureAllocation)lookup[1].GetType().GetField("Image", members).GetValue(lookup[1]);
                    }
                    finally { Hook("ReleaseFrame", "Prefix").Invoke(null, new object[] { map }); }
                }
                var first = DepthFrame(true) ?? throw new Exception("Missing depth snapshot");
                for (int i = 0; i < 60; i++)
                    if (DepthFrame(false) != null) throw new Exception("Unexpected depth on an idle map");
                if (!ReferenceEquals(first, DepthFrame(true))) throw new Exception("Short idle reallocated depth");
                for (int i = 0; i < 179; i++) DepthFrame(false);
                if (first.IsDisposed) throw new Exception("Depth retired early");
                DepthFrame(false);
                if (!first.IsDisposed || DepthFrame(true) is not { IsDisposed: false } restored || ReferenceEquals(first, restored))
                    throw new Exception("Depth retirement or recreation failed");
                Console.WriteLine("PASS shared depth survives short idle, retires at frame 180 and recreates");
                foreach (string modeName in new[] { "None", "Legacy", "Experiment" })
                {
                    mode.SetValue(settings, Enum.Parse(mode.FieldType, modeName));
                    CheckQueuedDepth(geometry, modeName, (ctx, map) =>
                    {
                        Hook("Capture", "Postfix").Invoke(null, new object[] { map });
                        try { recordScene.Invoke(mapPass, new object[] { ctx, map }); }
                        finally { Hook("ReleaseFrame", "Prefix").Invoke(null, new object[] { map }); }
                    }, slot => (RenderTexture)sceneType.GetMethod("Current", members).Invoke(scenes, new object[] { slot }),
                        enabled => depthSwitch.SetValue(settings, enabled));
                }
                foreach (bool writer in new[] { false, true })
                {
                    mode.SetValue(settings, Enum.Parse(mode.FieldType, "None"));
                    var identity = Matrix4x4.Identity;
                    using var map = new MeshDrawFrame(++frame, new CameraView(identity, identity, identity, -1),
                        MeshDrawFrame.RentList(), MeshDrawFrame.RentList(), Vector3.UnitY) { SceneGrabs = new[] { grab } };
                    if (writer) geometry.AddWriter(map);
                    geometry.AddBehind(map);
                    Submit(ctx => recordScene.Invoke(mapPass, new object[] { ctx, map }));
                    Check($"MapMainPass reverse-Z across queue 3000, writer={writer}",
                        Read(Transfer(scene, 0)), writer ? Display : Vector3.UnitX);
                }
                foreach (string hdr in new[] { "None", "Legacy", "Experiment" })
                foreach (bool writer in new[] { true, false })
                foreach (int grabQueue in new[] { 0, 3000, 3001 })
                {
                    mode.SetValue(settings, Enum.Parse(mode.FieldType, hdr));
                    var identity = Matrix4x4.Identity;
                    using var map = new MeshDrawFrame(++frame, new CameraView(identity, identity, identity, -1),
                        MeshDrawFrame.RentList(), MeshDrawFrame.RentList(), Vector3.UnitY);
                    if (grabQueue != 0) map.SceneGrabs = new[] { grabQueue == 3000 ? grab :
                        (SceneGrabPoint)Activator.CreateInstance(typeof(SceneGrabPoint), members, null, new object[] { "AfterDepth", grabQueue }, null) };
                    if (writer) geometry.AddWriter(map);
                    if (hdr == "Experiment") geometry.AddAdditive(map, 2990);
                    geometry.AddDepthReader(map, 3001);
                    Hook("Capture", "Postfix").Invoke(null, new object[] { map });
                    try
                    {
                        int slot = grabQueue == 0 ? 0 : grabQueue - 2999;
                        var current = (RenderTexture)sceneType.GetMethod("Current", members).Invoke(scenes, new object[] { slot });
                        Submit(ctx => recordScene.Invoke(mapPass, new object[] { ctx, map }), slot);
                        Check($"depth {hdr} writer={writer} grab={grabQueue}", Read(Transfer(current, 0)),
                            Encode(new Vector3(writer ? .75f : .125f)));
                    }
                    finally { Hook("ReleaseFrame", "Prefix").Invoke(null, new object[] { map }); }
                }
                var middle = (SceneGrabPoint)Activator.CreateInstance(typeof(SceneGrabPoint), members, null,
                    new object[] { "BetweenReaders", 3001 }, null);
                foreach (string hdr in new[] { "None", "Legacy", "Experiment" })
                {
                    mode.SetValue(settings, Enum.Parse(mode.FieldType, hdr));
                    var identity = Matrix4x4.Identity;
                    using var map = new MeshDrawFrame(++frame, new CameraView(identity, identity, identity, -1),
                        MeshDrawFrame.RentList(), MeshDrawFrame.RentList(), Vector3.UnitY) { SceneGrabs = new[] { middle } };
                    geometry.AddDepthSequence(map);
                    if (hdr == "Experiment") geometry.AddAdditive(map, 3001);
                    Hook("Capture", "Postfix").Invoke(null, new object[] { map });
                    try
                    {
                        Submit(ctx => recordScene.Invoke(mapPass, new object[] { ctx, map }));
                        var grabbed = (RenderTexture)getGrabbed.Invoke(grabs, new object[] { middle });
                        grabbed.Color.SetMipLayout(0, grabbed.Color.CurrentLayout);
                        var pixels = Enumerable.Range(0, 64).Select(i => Encode(new Vector3(i < 32 ? .5f : .125f))).ToArray();
                        CheckImage($"depth {hdr} cutout and ground", grabbed, pixels);
                        CheckImage($"depth {hdr} snapshot survives later ZWrite", Transfer(scene, 0), pixels);
                    }
                    finally { Hook("ReleaseFrame", "Prefix").Invoke(null, new object[] { map }); }
                }
                foreach (bool early in new[] { false, true })
                {
                    mode.SetValue(settings, Enum.Parse(mode.FieldType, "Experiment"));
                    var identity = Matrix4x4.Identity;
                    using var map = new MeshDrawFrame(++frame, new CameraView(identity, identity, identity, -1),
                        MeshDrawFrame.RentList(), MeshDrawFrame.RentList(), Vector3.UnitY);
                    geometry.AddWriter(map);
                    if (early) geometry.AddDepthReader(map, 2999);
                    else geometry.AddDepthLight(map);
                    Hook("Capture", "Postfix").Invoke(null, new object[] { map });
                    try
                    {
                        Submit(ctx => recordScene.Invoke(mapPass, new object[] { ctx, map }));
                        Check($"depth Experiment early fallback={early}", Read(Transfer(scene, 0)),
                            Encode(early ? new Vector3(.125f) : Decode(Display) + new Vector3(.075f)));
                    }
                    finally { Hook("ReleaseFrame", "Prefix").Invoke(null, new object[] { map }); }
                }
                foreach (var (modeName, lightBeforeGrab) in new[] { ("Experiment", false), ("Experiment", true), ("None", false) })
                {
                    mode.SetValue(settings, Enum.Parse(mode.FieldType, modeName));
                    var identity = Matrix4x4.Identity;
                    using var map = new MeshDrawFrame(++frame, new CameraView(identity, identity, identity, -1),
                        MeshDrawFrame.RentList(), MeshDrawFrame.RentList(), Vector3.UnitY)
                    { BackgroundColor = new Vector4(Display, 1), SceneGrabs = new[] { grab } };
                    geometry.AddShade(map, 1000);
                    int lightQueue = lightBeforeGrab ? 2000 : 4000;
                    geometry.AddAdditive(map, lightQueue);
                    geometry.AddShade(map, lightQueue + 100);
                    geometry.AddAdditive(map, lightQueue + 200);
                    if (lightBeforeGrab) geometry.AddShade(map, 5000);

                    Vector3 AddLight(Vector3 value) => modeName == "Experiment"
                        ? Encode(Decode(value) + RuntimeGeometry.VisibleLinear)
                        : value + Encode(RuntimeGeometry.VisibleLinear);
                    var lit = AddLight(AddLight(Display * .5f) * .5f);
                    Hook("Capture", "Postfix").Invoke(null, new object[] { map });
                    try
                    {
                        // Record the installed game's scene-grab slices and all HDR runs in one command buffer.
                        Submit(ctx => recordScene.Invoke(mapPass, new object[] { ctx, map }));
                        var grabbed = (RenderTexture)getGrabbed.Invoke(grabs, new object[] { grab });
                        // RecordGrab updates CurrentLayout; the host readback uses the per-mip layout.
                        grabbed.Color.SetMipLayout(0, grabbed.Color.CurrentLayout);
                        Check($"actual {modeName} scene grab with lightBeforeGrab={lightBeforeGrab}",
                            Read(grabbed), lightBeforeGrab ? lit : Display * .5f);
                        Check($"actual {modeName} map output with lightBeforeGrab={lightBeforeGrab}",
                            Read(mapOnly ? Transfer(scene, 0) : NativeComposite(scene)), lightBeforeGrab ? lit * .5f : lit);
                    }
                    finally { Hook("ReleaseFrame", "Prefix").Invoke(null, new object[] { map }); }
                }
            }
            finally
            {
                Hook("Dispose", "Prefix").Invoke(null, new object[] { mapPass });
                harmonyType.GetMethod("UnpatchAll", new[] { typeof(string) }).Invoke(harmony, new object[] { patchId });
                bloom.SetValue(null, previous);
            }
        }
    }
}
