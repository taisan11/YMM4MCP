using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Ymm4Mcp.Server;

internal sealed class EditorTools(Func<string, JsonElement, CancellationToken, Task<JsonElement>> invoke)
{
    [McpServerTool(Name = "get_project", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Get the YMM4 version, active scene, frame rate, length and current playback frame.")]
    public Task<JsonElement> GetProject(CancellationToken cancellationToken) =>
        Call("get_project", new { }, cancellationToken);

    [McpServerTool(Name = "list_scenes", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("List all scenes in the open YMM4 project, including their IDs.")]
    public Task<JsonElement> ListScenes(CancellationToken cancellationToken) =>
        Call("list_scenes", new { }, cancellationToken);

    [McpServerTool(Name = "list_items", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("List timeline items in a scene (the active scene by default). Frames and layers are zero-based.")]
    public Task<JsonElement> ListItems(CancellationToken cancellationToken,
        [Description("Scene ID from list_scenes. Omit for the active scene.")] Guid? sceneId = null,
        [Description("Zero-based page offset.")] int offset = 0,
        [Description("Maximum number of items, 1 through 200.")] int limit = 50) =>
        Call("list_items", new { sceneId, offset, limit }, cancellationToken);

    [McpServerTool(Name = "seek", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Seek the active scene to an exact zero-based frame without snapping.")]
    public Task<JsonElement> Seek(int frame, CancellationToken cancellationToken) =>
        Call("seek", new { frame }, cancellationToken);

    [McpServerTool(Name = "add_text", Destructive = false, OpenWorld = false)]
    [Description("Add an undoable text item to the active scene. Returns the actual layer chosen by YMM4.")]
    public Task<JsonElement> AddText(
        [Description("Displayed text.")] string text,
        [Description("Zero-based start frame.")] int frame,
        [Description("Zero-based preferred layer, 0 through 999.")] int layer,
        [Description("Positive duration in frames.")] int length,
        CancellationToken cancellationToken) =>
        Call("add_text", new { text, frame, layer, length }, cancellationToken);

    [McpServerTool(Name = "update_text", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Replace text on an unlocked text item in the active scene. The change is undoable.")]
    public Task<JsonElement> UpdateText(
        [Description("Item ID returned by list_items or add_text in this YMM4 instance.")] Guid itemId,
        string text, CancellationToken cancellationToken) =>
        Call("update_text", new { itemId, text }, cancellationToken);

    [McpServerTool(Name = "delete_text", Destructive = true, OpenWorld = false)]
    [Description("Delete one unlocked text item from the active scene. The change is undoable.")]
    public Task<JsonElement> DeleteText(
        [Description("Item ID returned by list_items or add_text in this YMM4 instance.")] Guid itemId,
        CancellationToken cancellationToken) =>
        Call("delete_text", new { itemId }, cancellationToken);

    private async Task<JsonElement> Call(string name, object arguments, CancellationToken cancellationToken)
    {
        try
        {
            return await invoke(name, JsonSerializer.SerializeToElement(arguments), cancellationToken);
        }
        catch (ArgumentException exception)
        {
            throw new McpException(exception.Message);
        }
        catch (InvalidOperationException exception)
        {
            throw new McpException(exception.Message);
        }
    }
}
