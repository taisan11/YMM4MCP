using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Windows;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Project;

namespace Ymm4Mcp;

internal sealed class McpToolPlugin : IToolPlugin
{
    public string Name => "YMM4 MCP";
    public Type ViewModelType => typeof(McpToolViewModel);
    public Type ViewType => typeof(McpToolView);
    public bool AllowMultipleInstances => false;
    public string DefaultGroupName => YukkuriMovieMaker.Resources.Localization.Texts.ToolGroupUtilityName;
    public int DefaultOrder => 595;
}

internal sealed class McpToolViewModel : Bindable, IToolViewModel, ITimelineToolViewModel
{
    private static readonly ConditionalWeakTable<Scenes, ServerSession> Sessions = new();

    public string Title => "YMM4 MCP";
    public bool CanSuspend => false;
    public event EventHandler<CreateNewToolViewRequestedEventArgs>? CreateNewToolViewRequested { add { } remove { } }

    public ServerSession? Session { get; private set => Set(ref field, value); }

    public ToolState SaveState() => new() { Title = Title };
    public void LoadState(ToolState stateData) { }

    public void SetTimelineToolInfo(TimelineToolInfo info)
    {
        var session = Sessions.GetValue(info.Scenes, _ => new ServerSession());
        session.Editor.Info = info;
        Session = session;
    }
}

internal sealed class ServerSession : Bindable
{
    private Func<Task>? stop;

    public Editor Editor { get; } = new();
    public string Port { get; set => Set(ref field, value); } = "58740";
    public string Status { get; private set => Set(ref field, value); } = "停止中";
    public string Endpoint { get; private set => Set(ref field, value); } = "";
    public string Token { get; private set => Set(ref field, value); } = "";
    public bool CanStart { get; private set => Set(ref field, value); } = true;
    public bool CanStop { get; private set => Set(ref field, value); }

    public async Task StartAsync(Window owner)
    {
        if (!CanStart)
            return;
        if (!int.TryParse(Port, NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1024 or > 65535)
        {
            Status = "ポートには 1024 ～ 65535 を指定してください。";
            return;
        }

        CanStart = false;
        Status = "起動中…";
        Editor.Owner = owner;
        owner.Closed += OwnerClosed;
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        try
        {
            stop = await Task.Run(() => McpServer.StartAsync(port, token, Editor.InvokeAsync));
            if (Editor.Owner is null)
            {
                await StopAsync();
                return;
            }
            Endpoint = $"http://127.0.0.1:{port}/mcp";
            Token = token;
            CanStop = true;
            Status = "起動中（接続可能）";
        }
        catch (Exception exception)
        {
            owner.Closed -= OwnerClosed;
            Editor.Owner = null;
            Status = $"起動できません: {exception.GetBaseException().Message}";
            CanStart = true;
        }
    }

    public async Task StopAsync()
    {
        var shutdown = stop;
        if (shutdown is null)
            return;

        stop = null;
        CanStop = false;
        Endpoint = "";
        Token = "";
        Status = "停止処理中…";
        try
        {
            await Task.Run(shutdown);
            Status = "停止中";
        }
        catch (Exception exception)
        {
            Status = $"停止処理のエラー: {exception.GetBaseException().Message}";
        }
        finally
        {
            if (Editor.Owner is { } owner)
                owner.Closed -= OwnerClosed;
            Editor.Owner = null;
            CanStart = true;
        }
    }

    private async void OwnerClosed(object? sender, EventArgs e)
    {
        if (sender is Window owner)
            owner.Closed -= OwnerClosed;
        Editor.Owner = null;
        await StopAsync();
    }
}
