using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

namespace Ymm4Mcp;

internal static class McpServer
{
    private delegate Task<Func<Task>> StartServer(int port, string token,
        Func<string, JsonElement, CancellationToken, Task<JsonElement>> invoke);

    private static readonly Lazy<StartServer> StartImplementation = new(LoadServer);

    public static Task<Func<Task>> StartAsync(int port, string token,
        Func<string, JsonElement, CancellationToken, Task<JsonElement>> invoke) =>
        StartImplementation.Value(port, token, invoke);

    private static StartServer LoadServer()
    {
        var directory = Path.Combine(Path.GetDirectoryName(typeof(McpServer).Assembly.Location)!, "server");
        var context = new ServerLoadContext(directory);
        var assembly = context.LoadFromAssemblyName(new AssemblyName("YMM4MCP.Server"));
        return assembly.GetType("Ymm4Mcp.Server.McpHost", throwOnError: true)!
            .GetMethod("StartAsync")!.CreateDelegate<StartServer>();
    }

    private sealed class ServerLoadContext(string directory) : AssemblyLoadContext("YMM4 MCP")
    {
        protected override Assembly? Load(AssemblyName assemblyName)
        {
            var file = Path.Combine(directory, assemblyName.Name + ".dependency");
            return File.Exists(file) ? LoadFromAssemblyPath(file) : null;
        }
    }
}
