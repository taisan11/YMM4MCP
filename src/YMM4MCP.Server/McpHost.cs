using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Ymm4Mcp.Server;

public static class McpHost
{
    public static async Task<Func<Task>> StartAsync(int port, string token, Func<string, JsonElement, CancellationToken, Task<JsonElement>> invoke)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Listen(IPAddress.Loopback, port);
            options.Limits.MaxRequestBodySize = 1024 * 1024;
        });

        builder.Services.AddSingleton(invoke);
        builder.Services.AddMcpServer(options =>
        {
            options.ServerInfo = new() { Name = "YMM4 MCP", Version = typeof(McpHost).Assembly.GetName().Version!.ToString(3) };
        }).WithHttpTransport().WithTools<EditorTools>();

        var application = builder.Build();
        var expected = Encoding.UTF8.GetBytes("Bearer " + token);
        application.Use(async (context, next) =>
        {
            if (context.Request.Host.Host != "127.0.0.1" ||
                context.Request.Host.Port != port ||
                context.Request.Headers.ContainsKey("Origin"))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            if (!CryptographicOperations.FixedTimeEquals(expected, Encoding.UTF8.GetBytes(context.Request.Headers.Authorization.ToString())))
            {
                context.Response.Headers.WWWAuthenticate = "Bearer";
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            await next(context);
        });
        application.MapMcp("/mcp");

        try
        {
            await application.StartAsync();
        }
        catch
        {
            await application.DisposeAsync();
            throw;
        }

        return async () =>
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await application.StopAsync(timeout.Token);
            }
            finally
            {
                await application.DisposeAsync();
            }
        };
    }
}
