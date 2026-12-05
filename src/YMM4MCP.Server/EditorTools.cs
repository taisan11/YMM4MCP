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
    [Description("List constructible YMM4 timeline item types and their native JSON type identifiers.")]
    public Task<JsonElement> ListItemTypes(CancellationToken cancellationToken) =>
        Call("list_item_types", new { }, cancellationToken);

    [McpServerTool(Name = "get_item_template", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Get default native JSON for an item. Pass its native type identifier from list_item_types or an unambiguous short name, e.g. ShapeItem.")]
    public Task<JsonElement> GetItemTemplate(string type, CancellationToken cancellationToken) =>
        Call("get_item_template", new { type }, cancellationToken);

    [McpServerTool(Name = "list_effect_types", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("List registered YMM4 video/audio effects, including installed plugin effects, with their native $type, display name and categories.")]
    public Task<JsonElement> ListEffectTypes(CancellationToken cancellationToken,
        [Description("Filter to video or audio. Omit for both.")] string? kind = null) =>
        Call("list_effect_types", new { kind }, cancellationToken);

    [McpServerTool(Name = "get_effect_template", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Return the native default JSON for an effect. Use effect inside an item's VideoEffects or AudioEffects array.")]
    public Task<JsonElement> GetEffectTemplate([Description("Native $type from list_effect_types.")] string type,
        CancellationToken cancellationToken) =>
        Call("get_effect_template", new { type }, cancellationToken);

    [McpServerTool(Name = "describe_type", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Describe serialized field names, .NET types, animation support and available YMM4 editor metadata for an item, effect or supported parameter type.")]
    public Task<JsonElement> DescribeType([Description("Native $type or unambiguous short type name, e.g. TextItem or Animation.")] string type,
        CancellationToken cancellationToken) =>
        Call("describe_type", new { type }, cancellationToken);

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
