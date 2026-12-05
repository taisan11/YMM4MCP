using System.Windows;
using System.Windows.Controls;
using YukkuriMovieMaker.Views;

namespace Ymm4Mcp;

public partial class McpToolView : UserControl
{
    public McpToolView() => InitializeComponent();

    private ServerSession? Session => (DataContext as McpToolViewModel)?.Session;

    private async void Start(object sender, RoutedEventArgs e)
    {
        if (Session is not { } session)
            return;

        var owner = Window.GetWindow(this);
        while (owner is not null && owner is not MainView)
            owner = owner.Owner;
        if (owner is not null)
            await session.StartAsync(owner);
        else
            MessageBox.Show("メインウィンドウにドッキングしてから開始してください。", "YMM4 MCP");
    }

    private async void Stop(object sender, RoutedEventArgs e)
    {
        if (Session is { } session)
            await session.StopAsync();
    }

    private void CopyToken(object sender, RoutedEventArgs e)
    {
        if (Session is not { Token.Length: > 0 } session)
            return;
        try
        {
            Clipboard.SetText(session.Token);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            MessageBox.Show("クリップボードが使用中です。もう一度お試しください。", "YMM4 MCP");
        }
    }
}
