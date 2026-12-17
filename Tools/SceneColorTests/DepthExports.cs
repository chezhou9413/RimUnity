using System.Reflection;
using System.Text.Json;
using Waylith.Rendering;

internal static partial class Program
{
    //Read-only input. Compiler names use scratch paths so no cache can be written to the catalog.
    private static void CheckDepthExports(Assembly runtime)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var upgrade = runtime.GetType("RimUnity.Rendering.MapDepthShader", true).GetMethod("Upgrade", flags);
        var extract = runtime.GetType("RimUnity.Rendering.ShaderStorageLayout", true).GetMethod("Extract", flags);
        int count = 0;
        foreach (string file in Directory.EnumerateFiles(Path.Combine(depthCatalog, "exports"), "s_*.json", SearchOption.AllDirectories))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var data = doc.RootElement;
            if (!data.TryGetProperty("fragmentFile", out var path)) continue;
            string fragment = File.ReadAllText(Path.Combine(depthCatalog, path.GetString()));
            if (!fragment.Contains("RU_GroundDepth")) continue;
            string vertex = File.ReadAllText(Path.Combine(depthCatalog, data.GetProperty("vertexFile").GetString()));
            string name = data.GetProperty("sourceName").GetString();
            string upgraded = (string)upgrade.Invoke(null, new object[] { vertex, fragment });
            if (upgraded == null) throw new Exception("Unrecognized depth helper in " + name);
            var layout = (MaterialLayout)extract.Invoke(null, new object[] { upgraded, name });
            if (layout.HasErrors || !layout.TextureSlots.Any(slot => slot.PropertyName == "_RimUnityMapDepth"))
                throw new Exception("Depth layout failed for " + name);
            RuntimeShaderCompiler.Compile(upgraded, Path.Combine(scratch, $"depth{count}.frag.glsl"), "main",
                RuntimeShaderLanguage.Glsl, RuntimeShaderStage.Fragment);
            Console.WriteLine($"PASS depth layout and SPIR-V {name}");
            count++;
        }
        if (count == 0) throw new Exception("No exported depth programs found.");
    }
}
