using System.Reflection;
using System.Runtime.Loader;

//离线加载游戏程序集，在临时目录验证资源挂载，由夹具接管图形和运行时初始化。
AppDomain.CurrentDomain.AssemblyResolve += (_, request) =>
{
    string name = new AssemblyName(request.Name).Name;
    string path = name == "0Harmony" ? args[2] : Path.Combine(args[1], name + ".dll");
    return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
};
Harness.Run(args);
