using System.Reflection;
using RimUnity;
using RimUnity.Serialization;
using Obj = RimUnity.Object;

internal static class PrefabCloneChecks
{
    private static MemberData Field(string name, ValueData value, bool property = false) =>
        new() { name = name, value = value, property = property };
    private static ValueData Data(params MemberData[] fields) => new() { kind = "data", fields = fields.ToList() };
    private static ValueData Number(float value) => new() { kind = "number", number = value };
    private static ValueData Items(params ValueData[] items) => new() { kind = "array", items = items.ToList() };

    private static NodeData Node(string id, string parent = null) => new()
    {
        id = id, parent = parent, name = id, transformId = id + "-transform",
        position = [0, 0, 0], rotation = [0, 0, 0, 1], scale = [1, 1, 1],
        components = { new ComponentData { id = id + "-system", type = typeof(ParticleSystem).FullName } }
    };

    internal static void Run()
    {
        RimUnity.Runtime.NativeRuntime.InitializeOnCurrentThread();
        var root = Node("root");
        var child = Node("child", "root");
        var main = Data(
            Field("startSpeed", Data(Field("constantMax", Number(7)))),
            Field("startSize", Data(Field("curveMax", Data(Field("keys",
                Items(Data(Field("value", Number(3)))), true))))),
            Field("startColor", Data(Field("gradientMax", Data(Field("alphaKeys",
                Items(Data(Field("alpha", Number(.25f)))), true))))));
        root.components[0].members.Add(Field("main", main));
        root.components[0].members.Add(Field("subEmitters", Data(Field("entries",
            Items(Data(Field("system", new ValueData { kind = "object", text = "child-system" })))))));
        child.components[0].members.Add(Field("main", Data(Field("customSimulationSpace",
            new ValueData { kind = "object", text = "root-transform" }))));
        var build = typeof(ParticleSystem).Assembly.GetType("RimUnity.Assets.PrefabBuilder", true)
            .GetMethod("Template", BindingFlags.NonPublic | BindingFlags.Static);
        var template = (GameObject)build.Invoke(null, [null, new PrefabData { nodes = { root, child } }]);
        var first = Obj.Instantiate(template);
        var a = first.GetComponent<ParticleSystem>();
        a.main.startSize.curveMax.keys = [];
        a.main.startColor.gradientMax.alphaKeys = [];
        a.main.startSpeed.constantMax = 42;
        a.subEmitters.entries[0].system = null;
        var second = Obj.Instantiate(template);
        var b = second.GetComponent<ParticleSystem>();
        var target = second.transform.GetChild(0).GetComponent<ParticleSystem>();
        if (b.main.startSpeed.constantMax != 7 || b.main.startSize.curveMax[0].value != 3 ||
            b.main.startColor.gradientMax.alphaKeys[0].alpha != .25f || b.subEmitters.entries[0].system != target ||
            target.main.customSimulationSpace != second.transform)
            throw new Exception("Clone data or internal references leaked between instances");
        var subtree = Obj.Instantiate(target.gameObject);
        if (subtree.GetComponent<ParticleSystem>().main.customSimulationSpace != second.transform)
            throw new Exception("Subtree lost its external transform");
        Obj.DestroyImmediate(second);
        var orphan = Obj.Instantiate(subtree);
        if (orphan.GetComponent<ParticleSystem>().main.customSimulationSpace is not null)
            throw new Exception("Destroyed external transform retained");
        foreach (var go in new[] { orphan, subtree, first, template }) Obj.DestroyImmediate(go);
        Console.WriteLine("PASS prefab clone isolation, curve and gradient keys, local subemitters and weak subtree references");
    }
}
