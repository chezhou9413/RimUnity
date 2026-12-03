using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

//用实际 CLR、游戏 Mod 工厂和发行版 DLL 检查启动顺序，禁止进入游戏渲染。
internal static class Harness
{
    private static readonly Harmony harmony = new("RimUnity.OfflineVerification");
    private static int runtimeInitializations, mounted, shaderRegistrations;
    private static string cache;
    private static readonly List<string> errors = new();
    private static readonly List<string> messages = new();
    private static string scenarioName;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Run(string[] args)
    {
        string repo = args[0], fixtures = args[3], scenario = args[4];
        scenarioName = scenario;
        cache = Path.Combine(fixtures, "Cache-" + scenario + "-" + Guid.NewGuid().ToString("N"));
        Patch(AccessTools.PropertyGetter(typeof(GenFilePaths), "SaveDataFolderPath"), nameof(CachePath));
        Patch(AccessTools.Method(typeof(Waylith.Assets.ContentPack), "Mount"), nameof(Mount));
        Patch(AccessTools.Method(typeof(ShaderDefRegistry), "RegisterShaderDirectories"), nameof(Shaders));
        Patch(AccessTools.PropertyGetter(typeof(GenTypes), "AllTypes"), nameof(Types));
        Patch(AccessTools.Method(typeof(DeepProfiler), "Start"), nameof(Defer));
        Patch(AccessTools.Method(typeof(DeepProfiler), "End"), nameof(Defer));
        foreach (var method in typeof(Log).GetMethods().Where(m => new[] { "Message", "Warning", "Error" }.Contains(m.Name) && m.GetParameters().FirstOrDefault()?.ParameterType == typeof(string)))
            Patch(method, nameof(LogLine));
        Patch(AccessTools.Method(typeof(LongEventHandler), "ExecuteWhenFinished"), nameof(Defer));
        //XML 原文读取不属于离线测试；其前置引导器仍按真实 Harmony 顺序执行。
        harmony.Patch(AccessTools.Method(typeof(LoadedModManager), "LoadModXML"), prefix: new HarmonyMethod(typeof(Harness), nameof(NoXml)) { priority = Priority.Last });
        AppDomain.CurrentDomain.AssemblyLoad += (_, e) =>
        {
            if (e.LoadedAssembly.GetName().Name == "RimUnity")
                Patch(e.LoadedAssembly.GetType("RimUnity.RimUnityMod").GetConstructor(new[] { typeof(ModContentPack) }), nameof(RuntimeConstructor));
        };
        var a = Mod(Path.Combine(fixtures, "A"), "test.a");
        var b = Mod(Path.Combine(fixtures, "B"), "test.b");
        bool workshop = scenario.Contains("workshop");
        bool renamed = scenario == "renamed-runtime-provider";
        bool incomplete = scenario == "incomplete-runtime-provider";
        bool missingResources = scenario == "missing-runtime-resources";
        bool ambiguous = scenario == "ambiguous-runtime-provider";
        bool failedMod = scenario.StartsWith("failed-mod") || scenario.StartsWith("coordinator-");
        string standaloneId = renamed ? "manager.renamed.provider__custom_suffix" : "Chezhou.RimUnity";
        var independent = Mod(Path.Combine(fixtures, scenario.StartsWith("actual-workshop") ? "Workshop" : "Standalone"),
            standaloneId.ToLowerInvariant() + (workshop ? "_steam" : ""), standaloneId);
        var c = Mod(Path.Combine(fixtures, "C"), "test.c");
        var ordinary = Mod(Path.Combine(fixtures, "Ordinary"), "test.ordinary");
        var mods = scenario switch
        {
            "legacy-first" => new[] { a, b },
            "legacy-last" => new[] { b, a },
            "selection-third" => new[] { a, b, c },
            "single" => new[] { a },
            "reverse" => new[] { b, a },
            "workshop-first" or "actual-workshop-first" or "workshop-legacy-first" or "workshop-legacy-last" => new[] { independent, a, b },
            "workshop-last" or "actual-workshop-last" => new[] { a, b, independent },
            "ordinary-workshop" or "actual-workshop-ordinary" => new[] { independent, ordinary, a, b },
            "renamed-runtime-provider" or "incomplete-runtime-provider" or "ambiguous-runtime-provider" or "missing-runtime-resources" => new[] { independent, a, b },
            "reload-standalone" => new[] { independent, a, b },
            "standalone-only" => new[] { independent },
            "ordinary-standalone" => new[] { independent, ordinary, a, b },
            "failed-mod-standalone" => new[] { independent, a, b },
            "ordinary-standalone-only" => new[] { independent, ordinary },
            "standalone-newer-payload" => new[] { independent, a, b },
            "standalone-conflicting-payloads" => new[] { independent, a, b },
            "standalone-first" => new[] { independent, a, b },
            "standalone-middle" => new[] { a, independent, b },
            "standalone-last" => new[] { b, a, independent },
            "incompatible-standalone" => new[] { a, independent, b },
            _ => new[] { a, b }
        };
        var active = LoadedModManager.RunningModsListForReading;
        active.AddRange(mods);
        if (scenario == "scale")
            for (int i = 0; i < 5000; i++)
            {
                var unrelated = Mod(Path.Combine(fixtures, "Unrelated", i.ToString()), "scale." + i);
                unrelated.assemblies.loadedAssemblies.Add(typeof(Harness).Assembly);
                active.Add(unrelated);
            }
        //等价于原版 ReloadAll：先 LoadFrom，再 GetTypes，最后登记。
        foreach (var mod in mods)
        foreach (string file in Directory.GetFiles(Path.Combine(mod.foldersToLoadDescendingOrder[0], "Assemblies"), "*.dll"))
        {
            var assembly = Assembly.LoadFrom(file);
            assembly.GetTypes();
            mod.assemblies.loadedAssemblies.Add(assembly);
        }
        if (failedMod)
        {
            var unrelated = Mod(Path.Combine(fixtures, "Failed"), "test.failed");
            unrelated.assemblies.loadedAssemblies.Add(typeof(FailingMod).Assembly);
            active.Add(unrelated);
        }
        if (missingResources) independent.foldersToLoadDescendingOrder.Clear();
        if (incomplete)
            independent.assemblies.loadedAssemblies.RemoveAll(x => x.GetName().Name == "RimUnity.Spine");
        if (ambiguous)
            a.assemblies.loadedAssemblies.AddRange(independent.assemblies.loadedAssemblies);
        Assert(!AppDomain.CurrentDomain.GetAssemblies().Any(x => x.GetName().Name == "EmbeddedFixture.Library"), "content is deferred before Mod construction");
        bool standalone = mods.Contains(independent);
        Assert(AppDomain.CurrentDomain.GetAssemblies().Any(x => x.GetName().Name == "RimUnity") == standalone,
            "standalone runtime is available during ordinary DLL scanning; embedded stays deferred");
        if (mods.Contains(ordinary))
        {
            var ordinaryAssembly = ordinary.assemblies.loadedAssemblies.Single(x => x.GetName().Name == "OrdinaryFixture");
            Assert(ordinaryAssembly.GetType("Fixture.OrdinaryScript").BaseType.FullName == "RimUnity.MonoBehaviour", "ordinary DLL inheritance resolves before Mod construction");
        }
        if (scenario.StartsWith("legacy") || scenario.StartsWith("workshop-legacy") || scenario.StartsWith("coordinator-") || scenario.StartsWith("scoped-"))
        {
            var first = scenario.EndsWith("first") ? a : b;
            var bootstrap = first.assemblies.loadedAssemblies.Single(x => x.GetName().Name.StartsWith("RimUnity.Embedded."))
                .GetType("RimUnity.Embedded.EmbeddedBootstrap", true);
            bootstrap.GetConstructor(new[] { typeof(ModContentPack) }).Invoke(new object[] { first });
            string owner = scenario.EndsWith("first")
                ? scenario.StartsWith("scoped-") ? "Chezhou.RimUnity.Embedded.ScopedCoordinator" : scenario.StartsWith("coordinator-") ? "Chezhou.RimUnity.Embedded.Coordinator"
                    : scenario.StartsWith("workshop-legacy") ? "Chezhou.RimUnity.Embedded.Deferred" : "Chezhou.RimUnity.Embedded"
                : "Chezhou.RimUnity.Embedded.TimestampCoordinator.";
            Assert(Harmony.GetPatchInfo(AccessTools.Method(typeof(LoadedModManager), "LoadModXML")).Prefixes.Any(p => p.owner.StartsWith(owner, StringComparison.Ordinal)), "requested bootstrap really constructs first");
        }
        LoadedModManager.CreateModClasses();
        if (failedMod)
        {
            Assert(FailingMod.Attempts == 1 && errors.Count == 1 && errors[0].Contains(FailingMod.Failure),
                "unrelated Mod fails once during the game's initial construction pass");
            errors.Clear();
        }
        if (mods.Contains(ordinary))
        {
            Assert(AppDomain.CurrentDomain.GetData("RimUnity.Test.OrdinaryConstructed") is string, "ordinary Mod accesses runtime before XML bootstrap");
            Assert(LoadedModManager.ModHandles.Single(m => m.GetType().FullName == "Fixture.OrdinaryMod").Content == ordinary, "ordinary Mod retains its owner");
        }
        var timer = System.Diagnostics.Stopwatch.StartNew();
        LoadedModManager.LoadModXML();
        Console.WriteLine($"TIMING {scenario}: {active.Count} active mods; bootstrap {timer.Elapsed.TotalMilliseconds:F2} ms");
        LoadedModManager.LoadModXML();
        if (failedMod)
        {
            Assert(FailingMod.Attempts == 1, "runtime, deferred scripts and repeated XML never retry an unrelated failed Mod");
            Assert(!LoadedModManager.ModHandles.Any(m => m is FailingMod), "failed Mod is not falsely registered as initialized");
        }
        string expectationPath = Path.Combine(fixtures, "selection-expectation.json");
        using var expectation = File.Exists(expectationPath) ? System.Text.Json.JsonDocument.Parse(File.ReadAllText(expectationPath)) : null;
        if (expectation != null && expectation.RootElement.TryGetProperty("error", out var expectedError))
        {
            Assert(errors.Any(e => e.Contains(expectedError.GetString())), "expected selection failure");
            if (expectation.RootElement.TryGetProperty("errorDetails", out var details))
                foreach (var detail in details.EnumerateArray())
                    Assert(errors.Any(e => e.Contains(detail.GetString())), "aggregated rejected candidate: " + detail.GetString());
            int expectedInitializations = expectation.RootElement.TryGetProperty("initializations", out var init) ? init.GetInt32() : 0;
            Assert(runtimeInitializations == expectedInitializations, "no fallback runtime initialization");
            Assert(!AppDomain.CurrentDomain.GetAssemblies().Any(x => x.GetName().Name == "EmbeddedFixture.Library"), "content not loaded after failure");
            return;
        }
        if (scenario == "incompatible-standalone" || incomplete || ambiguous || missingResources)
        {
            string expected = missingResources ? "runtime resources are missing" : incomplete ? "assembly ownership conflict" : ambiguous ? "runtime owner is ambiguous" : "Update standalone RimUnity";
            Assert(errors.Count == 1 && errors[0].Contains(expected), "explicit error: " + scenario);
            Assert(mounted == 0 && !Directory.Exists(cache), "failure never mounts or extracts fallback resources");
            Assert(runtimeInitializations == (standalone ? 1 : 0), "no extra runtime on failure");
            Assert(!AppDomain.CurrentDomain.GetAssemblies().Any(x => x.GetName().Name == "EmbeddedFixture.Library"), "incompatible content not loaded");
            return;
        }
        if (errors.Count > 0) throw new Exception(string.Join("\n", errors));
        var selectedRuntime = AppDomain.CurrentDomain.GetAssemblies().Single(x => x.GetName().Name == "RimUnity");
        Assert((bool)selectedRuntime.GetType("RimUnity.RuntimeInfo").GetProperty("IsStandalone").GetValue(null) == standalone, "standalone is used when enabled; otherwise embedded supplies runtime");
        string resourceRoot = (string)selectedRuntime.GetType("RimUnity.RuntimeInfo").GetProperty("ResourceRoot").GetValue(null);
        if (standalone && scenario != "standalone-only" && scenario != "ordinary-standalone-only")
            Assert(resourceRoot == Path.Combine(independent.RootDir, "1.7"), "runtime and resources retain actual standalone owner");
        Assert(runtimeInitializations == 1, "one runtime initialization across repeated XML calls");
        Assert(mounted == 0, "loose runtime resources require no native asset-pack mount");
        Assert(shaderRegistrations == (standalone ? 0 : 1), "shader registration matches selected source");
        Assert(active.Sum(m => m.foldersToLoadDescendingOrder.Count - 1) == (standalone ? 0 : 1), "one Def resource folder, independent content folders preserved");
        bool expectsCache = !standalone && Path.GetFullPath(resourceRoot).StartsWith(cache + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        Assert(Directory.Exists(cache) == expectsCache, "only the selected legacy archive extracts files");
        if (!standalone && scenario is "single" or "duplicates" or "directory-fallback")
            Assert(resourceRoot == Path.Combine(scenario == "directory-fallback" ? b.RootDir : a.RootDir, "1.7", "RimUnityRuntime"),
                "directory payload loads directly from the selected mod folder");
        foreach (string name in new[] { "RimUnity", "RimUnity.Core", "RimUnity.Spine" })
            Assert(AppDomain.CurrentDomain.GetAssemblies().Count(x => x.GetName().Name == name) == 1, "unique CLR identity: " + name);
        if (scenario == "standalone-only" || scenario == "ordinary-standalone-only") { Console.WriteLine("PASS scenario " + scenario); return; }
        var library = a.assemblies.loadedAssemblies.Single(x => x.GetName().Name == "EmbeddedFixture.Library");
        if (expectation != null)
        {
            string provider = (string)selectedRuntime.GetType("RimUnity.RuntimeInfo").GetProperty("Provider").GetValue(null);
            Assert(provider == expectation.RootElement.GetProperty("provider").GetString(), "deterministic selected provider");
            if (expectation.RootElement.TryGetProperty("coordinator", out var coordinator))
                Assert(messages.Any(m => m.Contains("Embedded coordinator: " + coordinator.GetString() + ";")), "newest coordinator wins independently of runtime payload");
            if (expectation.RootElement.TryGetProperty("warning", out var warning))
                Assert(messages.Any(m => m.Contains(warning.GetString())), "selection warning identifies ambiguity or rejected candidate");
        }
        if (scenario == "newest")
            Assert((string)AppDomain.CurrentDomain.GetAssemblies().Single(x => x.GetName().Name == "RimUnity").GetType("RimUnity.RuntimeInfo").GetProperty("Provider").GetValue(null) == "test.b", "newer compatible payload wins over first-loaded container");
        Assert(library.GetType("Fixture.BaseScript").BaseType.FullName == "RimUnity.MonoBehaviour", "MonoBehaviour inheritance resolves to real Core");
        Assert(LoadedModManager.ModHandles.Single(m => m.GetType().FullName == "Fixture.LibraryMod").Content == a, "library Mod retains owner");
        if (mods.Contains(b))
        {
            var consumer = b.assemblies.loadedAssemblies.Single(x => x.GetName().Name == "EmbeddedFixture.Consumer");
            Assert(consumer.GetType("Fixture.DerivedScript").BaseType == library.GetType("Fixture.BaseScript"), "cross-assembly inheritance shares type identity");
            Assert(LoadedModManager.ModHandles.Single(m => m.GetType().FullName == "Fixture.ConsumerMod").Content == b, "consumer Mod retains owner");
        }
        if (scenario.StartsWith("reload-"))
            VerifyReload(mods, a, b, standalone, scenario == "reload-inactive-content");
        Console.WriteLine("PASS scenario " + scenario);
    }

    private static void VerifyReload(ModContentPack[] mods, ModContentPack a, ModContentPack b, bool standalone, bool excludeConsumer)
    {
        var active = LoadedModManager.RunningModsListForReading;
        var runtimeMod = LoadedModManager.ModHandles.Single(m => m.GetType().FullName == "RimUnity.RimUnityMod");
        var libraryMod = LoadedModManager.ModHandles.Single(m => m.GetType().FullName == "Fixture.LibraryMod");
        var consumerMod = LoadedModManager.ModHandles.Single(m => m.GetType().FullName == "Fixture.ConsumerMod");
        var originalRuntimeOwner = runtimeMod.Content;
        var resourceRoot = (string)runtimeMod.GetType().Assembly.GetType("RimUnity.RuntimeInfo").GetProperty("ResourceRoot").GetValue(null);
        int shadersBefore = shaderRegistrations;
        var runtimeAssemblies = originalRuntimeOwner.assemblies.loadedAssemblies
            .Where(asm => asm.GetName().Name is "RimUnity" or "RimUnity.Core" or "RimUnity.Spine").ToArray();
        foreach (var handle in new[] { libraryMod, consumerMod })
        {
            harmony.Patch(handle.GetType().GetConstructor(new[] { typeof(ModContentPack) }),
                prefix: new HarmonyMethod(typeof(Harness), nameof(CountContentConstruction)));
        }

        //ClearDestroy 清空活动内容包和类型缓存，但保留 Mod 实例。原版重扫只登记普通 DLL。
        active.Clear();
        GenTypes.ClearCache();
        var replacements = mods.ToDictionary(old => old, old => Mod(old.RootDir, old.PackageId, old.PackageIdPlayerFacing));
        var newB = replacements[b];
        if (excludeConsumer)
            newB.foldersToLoadDescendingOrder[0] += "-disabled";
        foreach (var pack in replacements.Values)
        {
            foreach (var folder in pack.foldersToLoadDescendingOrder)
            {
                string directory = Path.Combine(folder, "Assemblies");
                if (!Directory.Exists(directory)) continue;
                foreach (var file in Directory.GetFiles(directory, "*.dll"))
                {
                    pack.assemblies.loadedAssemblies.Add(Assembly.LoadFrom(file));
                }
            }
            active.Add(pack);
        }
        //同包 ID 不同安装目录、同目录不同包 ID 均不能借走原有程序集。
        var wrongRoot = Mod(b.RootDir + "-other", b.PackageId, b.PackageIdPlayerFacing);
        wrongRoot.foldersToLoadDescendingOrder.Add(Path.Combine(b.RootDir, "1.7"));
        var wrongId = Mod(b.RootDir, "test.other");
        active.InsertRange(0, new[] { wrongRoot, wrongId });
        LoadedModManager.CreateModClasses();
        Assert(!typeof(Mod).AllSubclasses().Contains(libraryMod.GetType()), "host type cache initially lacks deferred content");
        LoadedModManager.LoadModXML();
        var newOwner = replacements[originalRuntimeOwner];
        Assert(runtimeAssemblies.Length == 3 && runtimeAssemblies.All(asm => newOwner.assemblies.loadedAssemblies.Count(x => x == asm) == 1),
            "fresh runtime owner has each original CLR assembly exactly once");
        Assert(runtimeMod.Content == newOwner && LoadedModManager.GetMod(runtimeMod.GetType()) == runtimeMod,
            "runtime Mod instance binds to its fresh content pack");
        Assert(newOwner.foldersToLoadDescendingOrder.Count(path => path == resourceRoot) == 1, "runtime resource folder restored exactly once");
        Assert(libraryMod.Content == replacements[a] && replacements[a].assemblies.loadedAssemblies.Count(x => x == libraryMod.GetType().Assembly) == 1,
            "library assembly and existing Mod follow the new A pack");
        var consumerAssembly = consumerMod.GetType().Assembly;
        Assert(!wrongRoot.assemblies.loadedAssemblies.Contains(consumerAssembly) && !wrongId.assemblies.loadedAssemblies.Contains(consumerAssembly),
            "same ID at another root and another ID at same root never acquire content");
        Assert(newB.assemblies.loadedAssemblies.Count(x => x == consumerAssembly) == (excludeConsumer ? 0 : 1)
            && (consumerMod.Content == newB) == !excludeConsumer, "consumer ownership follows the effective load folders");
        var cachedTypes = typeof(Mod).AllSubclasses();
        Assert(cachedTypes.Contains(libraryMod.GetType()) && cachedTypes.Contains(consumerMod.GetType()) == !excludeConsumer,
            "host subclass cache sees only restored active content");
        Assert(LoadedModManager.GetMod(libraryMod.GetType()) == libraryMod && LoadedModManager.GetMod(consumerMod.GetType()) == consumerMod,
            "host retains original content Mod instances");
        Assert(shaderRegistrations == shadersBefore + (standalone ? 0 : 1), "only a restored embedded resource folder registers shaders");
        var assemblies = active.Select(pack => pack.assemblies.loadedAssemblies.ToArray()).ToArray();
        var folders = active.Select(pack => pack.foldersToLoadDescendingOrder.ToArray()).ToArray();
        int registered = shaderRegistrations;
        LoadedModManager.LoadModXML(true);
        Assert(active.Select((pack, i) => pack.assemblies.loadedAssemblies.SequenceEqual(assemblies[i])
            && pack.foldersToLoadDescendingOrder.SequenceEqual(folders[i])).All(same => same), "repeated reload preserves assembly and folder lists");
        Assert(ReferenceEquals(cachedTypes, typeof(Mod).AllSubclasses()) && shaderRegistrations == registered,
            "repeated reload leaves live type cache and shader registration untouched");
        Assert(runtimeInitializations == 1 && contentReconstructions == 0 && mounted == 0 && errors.Count == 0,
            "reload never reconstructs Mods, remounts or reports an error");
        if (scenarioName == "reload-embedded")
            VerifyPackMount(resourceRoot, registered);
    }

    private static void VerifyPackMount(string root, int expectedShaders)
    {
        //只在本场景的临时解包缓存中创建真实 ZIP，由 Waylith 管理映射及释放。
        string path = Path.Combine(root, "Assets.zip");
        using (var archive = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
        {
            using var entry = archive.CreateEntry("test.txt", System.IO.Compression.CompressionLevel.NoCompression).Open();
            entry.WriteByte(42);
        }
        try
        {
            var pack = Waylith.Assets.AssetPack.TryOpen(path);
            var existing = Waylith.Assets.ContentPack.Mount(root, pack, Waylith.Assets.AssetPackManifest.ReadStamps(path));
            int before = mounted;
            LoadedModManager.LoadModXML(true);
            Assert(mounted == before && Waylith.Assets.ContentPack.Mounts.Contains(existing), "existing Assets.zip mount is kept, not replaced");
            Waylith.Assets.ContentPack.Unmount(root);
            LoadedModManager.LoadModXML(true);
            var restored = Waylith.Assets.ContentPack.Mounts.Single(m => m.Root == existing.Root);
            Assert(mounted == before + 1 && restored != existing && restored.Pack.Read("test.txt").SequenceEqual(new byte[] { 42 }), "unmounted Assets.zip reopens and serves the original entries");
            LoadedModManager.LoadModXML(true);
            Assert(mounted == before + 1 && Waylith.Assets.ContentPack.Mounts.Contains(restored) && shaderRegistrations == expectedShaders,
                "restored Assets.zip is not mounted twice and does not register shaders twice");
        }
        finally
        {
            Waylith.Assets.ContentPack.Unmount(root);
            File.Delete(path);
        }
    }

    private static int contentReconstructions;
    private static void CountContentConstruction() => contentReconstructions++;

    //避免构造 ModContentPack 时调用原生内容系统，字段结构来自当前游戏源码。
    private static ModContentPack Mod(string root, string id, string declaredId = null)
    {
        var mod = (ModContentPack)RuntimeHelpers.GetUninitializedObject(typeof(ModContentPack));
        AccessTools.Field(typeof(ModContentPack), "rootDirInt").SetValue(mod, new DirectoryInfo(root));
        AccessTools.Field(typeof(ModContentPack), "packageIdInt").SetValue(mod, id);
        AccessTools.Field(typeof(ModContentPack), "packageIdPlayerFacingInt").SetValue(mod, declaredId ?? id);
        AccessTools.Field(typeof(ModContentPack), "nameInt").SetValue(mod, id);
        mod.foldersToLoadDescendingOrder = new() { Path.Combine(root, "1.7") };
        mod.assemblies = new ModAssemblyHandler(mod);
        return mod;
    }

    //实际工厂仍构造 Mod，只有需要原生宿主的运行时初始化被隔离。
    private static bool RuntimeConstructor(Mod __instance, ModContentPack content)
    {
        runtimeInitializations++;
        if (scenarioName == "commit-failure") throw new InvalidOperationException("Injected runtime initialization failure after assembly load");
        AccessTools.Field(typeof(Mod), "intContent").SetValue(__instance, content);
        return false;
    }
    private static void Patch(MethodBase target, string prefix) => harmony.Patch(target, prefix: new HarmonyMethod(typeof(Harness), prefix));
    private static bool CachePath(ref string __result) { __result = cache; return false; }
    private static bool Mount() { mounted++; return scenarioName == "reload-embedded"; }
    private static bool Shaders() { shaderRegistrations++; return false; }
    private static bool Types(ref List<Type> __result) { __result = LoadedModManager.RunningMods.SelectMany(m => m.assemblies.loadedAssemblies).Distinct().SelectMany(a => a.GetTypes()).Where(t => t != typeof(FailingMod) || LoadedModManager.RunningMods.Any(m => m.PackageId == "test.failed")).ToList(); return false; }
    private static bool LogLine(MethodBase __originalMethod, string __0) { messages.Add(__0); if (__originalMethod.Name == "Error") errors.Add(__0); Console.WriteLine(__0); return false; }
    private static bool Defer() => false;
    private static bool NoXml(ref List<LoadableXmlAsset> __result) { __result = new(); return false; }
    private static void Assert(bool value, string message) { if (!value) throw new Exception("FAIL " + message); Console.WriteLine("PASS " + message); }
}
