using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Project;
using YukkuriMovieMaker.Project.Items;
using YukkuriMovieMaker.Settings;

namespace Ymm4Mcp;

internal sealed class Editor
{
    private readonly ConditionalWeakTable<IItem, ItemId> itemIds = new();

    public TimelineToolInfo? Info { get; set; }
    public Window? Owner { get; set; }

    public Task<JsonElement> InvokeAsync(string name, JsonElement args, CancellationToken cancellationToken) =>
        (Owner?.Dispatcher ?? Application.Current.Dispatcher)
        .InvokeAsync(() => JsonSerializer.SerializeToElement(Invoke(name, args)), DispatcherPriority.Background, cancellationToken).Task;

    private object Invoke(string name, JsonElement args)
    {
        var info = Info ?? throw new InvalidOperationException("No project is available.");
        var active = info.Timeline ?? throw new InvalidOperationException("No active scene is available.");
        var scenes = info.Scenes.Timelines;
        if (info.AsyncAwaitStatus.IsBusy && name is not ("get_project" or "list_scenes" or "list_items"))
            throw new InvalidOperationException("YMM4 is busy. Try again once the current operation finishes.");

        switch (name)
        {
            case "get_project":
                return new { version = typeof(Timeline).Assembly.GetName().Version?.ToString(), activeScene = DescribeScene(active), currentFrame = active.CurrentFrame, sceneCount = scenes.Count };
            case "list_scenes":
                return new { activeSceneId = active.ID, scenes = scenes.Select(DescribeScene).ToArray() };
            case "list_items":
                var sceneId = args.GetProperty("sceneId");
                var scene = sceneId.ValueKind == JsonValueKind.Null
                    ? active
                    : scenes.FirstOrDefault(s => s.ID == sceneId.GetGuid())
                      ?? throw new ArgumentException("No scene with that ID exists in the open project.");
                var offset = args.GetProperty("offset").GetInt32();
                var limit = args.GetProperty("limit").GetInt32();
                if (offset < 0 || limit is < 1 or > 200)
                    throw new ArgumentException("offset must be non-negative and limit must be between 1 and 200.");
                return new { sceneId = scene.ID, offset, total = scene.Items.Count, items = scene.Items.Skip(offset).Take(limit).Select(DescribeItem).ToArray() };
            case "seek":
                var frame = args.GetProperty("frame").GetInt32();
                if (frame < 0 || frame > active.Length)
                    throw new ArgumentException($"frame must be between 0 and {active.Length}.");
                var command = (ICommandId<int>)Commands.SeekWithoutSnap;
                if (Owner is null || !CommandRegistry.CanExecute(command, frame, Owner))
                    throw new InvalidOperationException("The YMM4 seek command is not available.");
                CommandRegistry.Execute(command, frame, Owner);
                return new { requestedFrame = frame };
            case "add_text":
                var start = args.GetProperty("frame").GetInt32();
                var layer = args.GetProperty("layer").GetInt32();
                var length = args.GetProperty("length").GetInt32();
                if (start < 0 || layer is < 0 or > Timeline.LayerLimit || length < 1 || start > int.MaxValue - length)
                    throw new ArgumentException("Use a non-negative frame, a valid layer and a positive duration within the timeline frame range.");
                var added = new TextItem { Text = ReadText(args), Length = length };
                if (!active.TryAddItems([added], start, layer, isItemSelectionEnabled: false))
                    throw new InvalidOperationException("YMM4 could not find a free layer at the requested frame.");
                info.UndoRedoManager.Record();
                return DescribeItem(added);
            case "update_text":
                var updated = FindTextItem(active, args);
                updated.Text = ReadText(args);
                info.UndoRedoManager.Record();
                return DescribeItem(updated);
            case "delete_text":
                var deleted = FindTextItem(active, args);
                active.DeleteItems([deleted]);
                info.UndoRedoManager.Record();
                return new { itemId = GetId(deleted), deleted = true };
            default:
                throw new ArgumentException("Unknown editor operation.");
        }
    }

    private static object DescribeScene(Timeline timeline) => new
    {
        id = timeline.ID,
        name = timeline.Name,
        fps = timeline.VideoInfo.FPS,
        length = timeline.Length,
        width = timeline.VideoInfo.Width,
        height = timeline.VideoInfo.Height,
    };

    private object DescribeItem(IItem item) => new
    {
        id = GetId(item),
        type = item.GetType().Name,
        label = item.Label,
        frame = item.Frame,
        layer = item.Layer,
        length = item.Length,
        locked = item.IsLocked,
        text = (item as TextItem)?.Text,
    };

    private Guid GetId(IItem item) => itemIds.GetValue(item, _ => new ItemId(Guid.NewGuid())).Value;

    private TextItem FindTextItem(Timeline timeline, JsonElement args)
    {
        var id = args.GetProperty("itemId").GetGuid();
        var item = timeline.Items.FirstOrDefault(i => itemIds.TryGetValue(i, out var entry) && entry.Value == id);
        if (item is not TextItem text)
            throw new ArgumentException("No text item with that ID exists in the active scene. Run list_items again.");
        if (item.IsLocked)
            throw new InvalidOperationException("The text item is locked.");
        return text;
    }

    private static string ReadText(JsonElement args)
    {
        var text = args.GetProperty("text").GetString();
        return text is { Length: <= 4096 } ? text : throw new ArgumentException("text must be a string of at most 4096 characters.");
    }

    private sealed record ItemId(Guid Value);
}
