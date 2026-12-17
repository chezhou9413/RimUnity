using System.Numerics;
using System.Reflection;
using Brutal.VulkanApi;
using Waylith;
using Waylith.Graphics.Meshes;
using Waylith.Rendering;

// Real indexed host mesh and real registered shaders. Geometry is generated here
// so the invariant does not depend on any Nivarian resource name or art parameter.
internal sealed class RuntimeGeometry : IDisposable
{
    private readonly Mesh mesh;
    private readonly MeshDrawGeometry geometry;
    private readonly MaterialBinding gamma, transparent, visible, additive, shade;
    private readonly MaterialBinding depthWriter, behind, depthReader, depthLight, cutout;
    private readonly byte mapPass;
    private delegate FinalDrawItem RentDraw(Matrix4x4 matrix, byte passId, MeshDrawGeometry mesh, MaterialBinding binding,
        bool hasOverride, in MaterialUniformBytes uniforms, in MaterialTextureResourceSet<Texture> resources,
        int order, int queue, InstancedDrawInfo instancing, int layer, ushort hostOrder, InstanceStorageBinding[] storage);
    private readonly RentDraw rent;
    private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
    internal static readonly Vector3 VisibleLinear = new(.01f, .04f, .09f);

    internal unsafe RuntimeGeometry(EngineApplication app, Assembly runtime, string scratch)
    {
        mapPass = (byte)AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "RimWorld")
            .GetType("RimWorldWaylith.Rendering.RenderPassIds").GetField("MapMain", Flags).GetValue(null);
        rent = typeof(FinalDrawItem).GetMethod("Rent", Flags).CreateDelegate<RentDraw>();
        var storage = new CpuMeshData();
        storage.SetVertexLayout(VertexLayout.Empty, 3);
        storage.SetIndexBufferParams(3, MeshIndexFormat.UInt16);
        var indices = (ushort*)storage.GetIndexBuffer().Pointer;
        indices[0] = 0; indices[1] = 1; indices[2] = 2;
        storage.SetSubMeshCount(1); storage.SetSubMesh(0, new SubMesh(0, 3));
        mesh = new Mesh(storage) { DebugName = "ColorTest.Fullscreen" };
        mesh.MarkCpuStorageChanged(); app.GraphicsDevice.MeshUploads.Upload(mesh);
        var gpu = mesh.GpuResource;
        geometry = new MeshDrawGeometry(mesh.Id, 0, gpu.VertexStreams.ToArray(), mesh.DebugName, gpu.Layout,
            gpu.IndexBuffer, VkIndexType.UInt16, 3, 0, 0, MeshTopology.Triangles, gpu.Bounds);
        gamma = Binding("GammaZero", "vec4(1,1,1,0)", false, BlendState.Alpha);
        transparent = Binding("LinearZero", "vec4(10,0,0,0)", true, BlendState.Alpha);
        visible = Binding("LinearVisible", "vec4(.01,.04,.09,.5)", true, BlendState.Alpha);
        // Experiment only captures true additive blends; Alpha coverage stays on the host.
        additive = Binding("LinearAdditive", "vec4(.01,.04,.09,1)", true, BlendState.Additive);
        shade = Binding("NativeShade", "vec4(.5,.5,.5,1)", false, BlendState.MultiplyDestination);

        depthWriter = Binding("MapDepthWriter", "vec4(.25,.5,.75,1)", false, BlendState.Alpha, ".75", true);
        cutout = Binding("DepthCutout", "vec4(1)", false, BlendState.Alpha, ".5", true, discardBottom: true);
        behind = Binding("MapBehind", "vec4(1,0,0,1)", false, BlendState.Alpha, ".25");
        depthReader = Binding("DepthReader", "vec4(vec3(RU_GroundDepth_0(gl_FragCoord.xy/8.0)),1)", true, BlendState.Alpha, reader: true);
        depthLight = Binding("DepthLight", "vec4(vec3(RU_GroundDepth_0(gl_FragCoord.xy/8.0))*.1,1)", true, BlendState.Additive, reader: true);

        MaterialBinding Binding(string name, string color, bool linear, BlendState blend, string z = "0", bool write = false,
            bool reader = false, bool discardBottom = false)
        {
            string vertex = "#version 450\nvoid main(){vec2 p=vec2((gl_VertexIndex<<1)&2,gl_VertexIndex&2);gl_Position=vec4(p*2-1,0,1);}";
            vertex = vertex.Replace("p*2-1,0,1", "p*2-1," + z + ",1");
            string fragment = "#version 450\nlayout(location=0) out vec4 c;\n"
                + (reader ? "float RU_GroundDepth_0(vec2 uv_2) { return .125; }\n" : "")
                + "vec3 RU_Encode(vec3 v){return mix(v*12.92,1.055*pow(max(v,vec3(0)),vec3(1.0/2.4))-.055,step(vec3(.0031308),v));}\n"
                + "void RU_SourceMain(){" + (discardBottom ? "if(gl_FragCoord.y>=4.0) discard;" : "")
                + "c=" + color + ";}\nvoid main(){RU_SourceMain();"
                + (linear ? "c.rgb=RU_Encode(c.rgb);" : "") + "}\n// @rimunity-linear-program 1\n";
            var layout = MaterialLayout.Empty();
            var resources = new MaterialTextureResourceSet<Texture>();
            if (reader)
            {
                fragment = (string)runtime.GetType("RimUnity.Rendering.MapDepthShader", true).GetMethod("Upgrade", Flags)
                    .Invoke(null, new object[] { vertex, fragment });
                layout = ShaderMetadataParser.ExtractMaterialLayout(fragment, name, 2);
            }
            string vertPath = Path.Combine(scratch, name + ".vert.glsl"), fragPath = Path.Combine(scratch, name + ".frag.glsl");
            File.WriteAllText(vertPath, vertex); File.WriteAllText(fragPath, fragment);
            var pipeline = new PipelineState(blend, new DepthState(z != "0", write), FaceCull.None);
            var definition = new ShaderProgramDefinition { vertexShaderFileName = vertPath, fragmentShaderFileName = fragPath,
                useTexture = reader, transparent = true, depthTest = z != "0", depthWrite = write, cullMode = FaceCull.None };
            var stages = new PrecompiledShaderStages(
                RuntimeShaderCompiler.Compile(vertex, vertPath, "main", RuntimeShaderLanguage.Glsl, RuntimeShaderStage.Vertex),
                RuntimeShaderCompiler.Compile(fragment, fragPath, "main", RuntimeShaderLanguage.Glsl, RuntimeShaderStage.Fragment), false);
            var shader = new Shader("ColorTest." + name, fragPath, definition, materialLayout: layout,
                pipelineState: pipeline, vertexInputLayout: new ShaderVertexInputLayout(), precompiledStages: stages);
            if (shader.HasErrors) throw new Exception("Synthetic shader invalid: " + name);
            ShaderRegistry.Register(shader);
            if (reader)
            {
                var material = new Material(shader);
                Assembly.Load("RimUnity.Core").GetType("RimUnity.Material", true).GetMethod("BindSceneGrab", Flags)
                    .Invoke(null, new object[] { material });
                var slot = layout.TextureSlots.Single();
                resources.Set(slot.ResourceSlot, material.GetTexture(slot.PropertyId) ?? throw new Exception("Missing depth proxy"));
            }
            if (linear) runtime.GetType("RimUnity.Rendering.LinearShaderVariants", true).GetMethod("Register", Flags)
                .Invoke(null, new object[] { shader, fragment });
            return new MaterialBinding(shader.Id, shader.Id, 1, name, shader, layout, default, resources, 3001,
                new ShaderVariantKey(shader, 0, "", true), pipeline, null, false);
        }
    }

    internal void Add(MeshDrawFrame frame, int mode)
    {
        if (mode == 0) return;
        Add(gamma);
        Add(mode == 2 ? visible : transparent);
        Add(gamma);
        Add(transparent);
        void Add(MaterialBinding material) => AddDraw(frame, material);
    }

    //Additive linear draw used by Experiment capture-mode regressions.
    internal void AddAdditive(MeshDrawFrame frame, int queue = 3001) => AddDraw(frame, additive, queue);

    internal void AddShade(MeshDrawFrame frame, int queue) => AddDraw(frame, shade, queue);
    internal void AddWriter(MeshDrawFrame frame) => AddDraw(frame, depthWriter, 2900);
    internal void AddCutout(MeshDrawFrame frame) => AddDraw(frame, cutout, 2900);
    internal void AddBehind(MeshDrawFrame frame) => AddDraw(frame, behind, 3000);
    internal void AddDepthReader(MeshDrawFrame frame, int queue) => AddDraw(frame, depthReader, queue);
    internal void AddDepthLight(MeshDrawFrame frame) => AddDraw(frame, depthLight, 3000);
    internal void AddDepthSequence(MeshDrawFrame frame)
    {
        AddDraw(frame, cutout, 2900);
        AddDepthReader(frame, 3000);
        AddDraw(frame, depthWriter, 3002);
        AddDepthReader(frame, 3003);
    }

    private void AddDraw(MeshDrawFrame frame, MaterialBinding material, int queue = 3001)
    {
        int order = frame.Draws.Count;
        frame.Draws.Add(rent(Matrix4x4.Identity, mapPass, geometry, material, false,
            in material.Uniforms, in material.Resources, order, queue, null, 0, 0, null));
    }

    public void Dispose() => mesh.Dispose();
}
