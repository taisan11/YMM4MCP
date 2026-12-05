using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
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

    [McpServerTool(Name = "get_item", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Get a timeline item's native .ymmp JSON, including $type and nested effect and animation settings.")]
    public Task<JsonElement> GetItem(Guid itemId, CancellationToken cancellationToken, Guid? sceneId = null) =>
        Call("get_item", new { itemId, sceneId }, cancellationToken);

    [McpServerTool(Name = "list_item_types", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("List built-in YMM4 timeline item types and their native JSON type identifiers.")]
    public Task<JsonElement> ListItemTypes(CancellationToken cancellationToken) =>
        Call("list_item_types", new { }, cancellationToken);

    [McpServerTool(Name = "get_item_template", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Get default native JSON for a built-in item. Pass the name returned by list_item_types, e.g. ShapeItem.")]
    public Task<JsonElement> GetItemTemplate(string type, CancellationToken cancellationToken) =>
        Call("get_item_template", new { type }, cancellationToken);

    [McpServerTool(Name = "add_item", Destructive = false)]
    [Description("Add an undoable item using its native .ymmp JSON. The requested Frame and Layer must be free. Use get_item_template for defaults.")]
    public Task<JsonElement> AddItem(
        [Description("Native YMM4 item object with $type, not a JSON string.")] JsonElement item,
        CancellationToken cancellationToken, Guid? sceneId = null) =>
        Call("add_item", new { item, sceneId }, cancellationToken);

    [McpServerTool(Name = "update_item", Destructive = true)]
    [Description("Merge native JSON properties into an unlocked item without changing its ID or type. Objects merge; arrays and scalar values replace. Set Frame or Layer to move it. Undoable.")]
    public Task<JsonElement> UpdateItem(Guid itemId,
        [Description("Object containing the .ymmp properties to change, e.g. { \"Frame\": 120 }.")] JsonElement patch,
        CancellationToken cancellationToken, Guid? sceneId = null) =>
        Call("update_item", new { itemId, patch, sceneId }, cancellationToken);

    [McpServerTool(Name = "delete_item", Destructive = true, OpenWorld = false)]
    [Description("Delete one unlocked item of any type. The change is undoable.")]
    public Task<JsonElement> DeleteItem(Guid itemId, CancellationToken cancellationToken, Guid? sceneId = null) =>
        Call("delete_item", new { itemId, sceneId }, cancellationToken);

    [McpServerTool(Name = "get_preview_screenshot", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Render the current YMM4 preview frame as a PNG image (no UI overlays), at project resolution up to 8,294,400 pixels. Pause and use seek first to capture another frame.")]
    public async Task<CallToolResult> GetPreviewScreenshot(CancellationToken cancellationToken,
        [Description("Preserve the transparent background when the project has one.")] bool alpha = false)
    {
        var png = await Call("get_preview_screenshot", new { alpha }, cancellationToken);
        return new CallToolResult { Content = [ImageContentBlock.FromBytes(png.GetBytesFromBase64(), "image/png")] };
    }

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
