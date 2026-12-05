using System.IO;
using System.Reflection;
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
    private static readonly Type[] BuiltInItemTypes = typeof(TextItem).Assembly.GetTypes()
        .Where(t => t.IsPublic && !t.IsAbstract && typeof(IItem).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
        .OrderBy(t => t.Name).ToArray();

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
        if (info.AsyncAwaitStatus.IsBusy && name is not ("get_project" or "list_scenes" or "list_items" or "get_item" or "list_item_types"))
            throw new InvalidOperationException("YMM4 is busy. Try again once the current operation finishes.");

        switch (name)
        {
            case "get_project":
                return new { version = typeof(Timeline).Assembly.GetName().Version?.ToString(), activeScene = DescribeScene(active), currentFrame = active.CurrentFrame, sceneCount = scenes.Count };
            case "list_scenes":
                return new { activeSceneId = active.ID, scenes = scenes.Select(DescribeScene).ToArray() };
            case "list_items":
                var scene = FindScene(info, active, args);
                var offset = args.GetProperty("offset").GetInt32();
                var limit = args.GetProperty("limit").GetInt32();
                if (offset < 0 || limit is < 1 or > 200)
                    throw new ArgumentException("offset must be non-negative and limit must be between 1 and 200.");
                return new { sceneId = scene.ID, offset, total = scene.Items.Count, items = scene.Items.Skip(offset).Take(limit).Select(DescribeItem).ToArray() };
            case "get_item":
                var itemScene = FindScene(info, active, args);
                return DescribeJsonItem(itemScene, FindItem(itemScene, args));
            case "list_item_types":
                return new { types = BuiltInItemTypes.Select(t => new { name = t.Name, type = $"{t.FullName}, {t.Assembly.GetName().Name}" }).ToArray() };
            case "get_item_template":
                var typeName = args.GetProperty("type").GetString();
                var itemType = BuiltInItemTypes.FirstOrDefault(t => t.Name == typeName)
                    ?? throw new ArgumentException("Unknown built-in item type. Run list_item_types.");
                var template = (IItem)Activator.CreateInstance(itemType)!;
                template.SetFPS(active.VideoInfo.FPS);
                return new { item = ItemJson.Write(template) };
            case "add_item":
                var addScene = FindScene(info, active, args);
                var newItem = ItemJson.Read(args.GetProperty("item"));
                PlaceItem(addScene, newItem);
                info.UndoRedoManager.Record();
                return DescribeJsonItem(addScene, newItem);
            case "update_item":
                var updateScene = FindScene(info, active, args);
                var original = FindItem(updateScene, args);
                EnsureUnlocked(original);
                var replacement = ItemJson.Read(args.GetProperty("patch"), original);
                PlaceItem(updateScene, replacement, original);
                info.UndoRedoManager.Record();
                return DescribeJsonItem(updateScene, replacement);
            case "delete_item":
                var deleteScene = FindScene(info, active, args);
                var removed = FindItem(deleteScene, args);
                EnsureUnlocked(removed);
                deleteScene.DeleteItems([removed]);
                info.UndoRedoManager.Record();
                return new { itemId = GetId(removed), deleted = true };
            case "get_preview_screenshot":
                return CapturePreview(active, args.GetProperty("alpha").GetBoolean());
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

    private object DescribeJsonItem(Timeline timeline, IItem item) =>
        new { sceneId = timeline.ID, id = GetId(item), item = ItemJson.Write(item) };

    private static Timeline FindScene(TimelineToolInfo info, Timeline active, JsonElement args) =>
        args.GetProperty("sceneId") is { ValueKind: not JsonValueKind.Null } sceneId
            ? info.Scenes.Timelines.FirstOrDefault(s => s.ID == sceneId.GetGuid())
                ?? throw new ArgumentException("No scene with that ID exists in the open project.")
            : active;

    private IItem FindItem(Timeline timeline, JsonElement args)
    {
        var id = args.GetProperty("itemId").GetGuid();
        return timeline.Items.FirstOrDefault(i => itemIds.TryGetValue(i, out var entry) && entry.Value == id)
            ?? throw new ArgumentException("No item with that ID exists in the selected scene. Run list_items again.");
    }

    private TextItem FindTextItem(Timeline timeline, JsonElement args)
    {
        var item = FindItem(timeline, args);
        if (item is not TextItem text)
            throw new ArgumentException("No text item with that ID exists in the active scene. Run list_items again.");
        EnsureUnlocked(text);
        return text;
    }

    private static void EnsureUnlocked(IItem item)
    {
        if (item.IsLocked)
            throw new InvalidOperationException("The item is locked.");
    }

    private void PlaceItem(Timeline timeline, IItem item, IItem? original = null)
    {
        item.SetFPS(timeline.VideoInfo.FPS);
        if (item.Frame < 0 || item.Layer is < 0 or > Timeline.LayerLimit || item.Length < 1 || (long)item.Frame + item.Length > int.MaxValue)
            throw new ArgumentException("Use a non-negative frame, a valid layer and a positive duration within the timeline frame range.");
        if (timeline.Items.Any(other => !ReferenceEquals(other, original) && other.Layer == item.Layer &&
            (long)other.Frame < (long)item.Frame + item.Length && (long)item.Frame < (long)other.Frame + other.Length))
            throw new InvalidOperationException("An item already occupies that frame range on the requested layer.");

        if (original is null)
        {
            timeline.Items = timeline.Items.Add(item);
        }
        else
        {
            var selected = timeline.SelectedItems.Contains(original);
            var id = GetId(original);
            itemIds.Add(item, new ItemId(id));
            timeline.Items = timeline.Items.Replace(original, item);
            if (selected)
                timeline.SelectItems(timeline.SelectedItems.Add(item));
        }
        timeline.RefreshTimelineLengthAndMaxLayer();
    }

    private string CapturePreview(Timeline timeline, bool alpha)
    {
        if ((long)timeline.VideoInfo.Width * timeline.VideoInfo.Height > 3840L * 2160)
            throw new InvalidOperationException("Preview capture supports up to 8,294,400 pixels.");

        var main = Owner?.DataContext ?? throw new InvalidOperationException("The YMM4 preview is not available.");
        var getPreview = main.GetType().GetMethod("GetActivePreviewViewModel", BindingFlags.NonPublic | BindingFlags.Instance);
        var preview = getPreview?.Invoke(main, null);
        var saveImage = preview?.GetType().GetMethod("SaveImage", [typeof(string), typeof(bool)]);
        if (saveImage is null)
            throw new InvalidOperationException("The native preview renderer is not available in this YMM4 version.");

        var path = Path.Combine(Path.GetTempPath(), $"YMM4MCP-{Guid.NewGuid():N}.png");
        try
        {
            saveImage.Invoke(preview, [path, alpha]);
            return Convert.ToBase64String(File.ReadAllBytes(path));
        }
        catch (TargetInvocationException exception)
        {
            throw new InvalidOperationException("YMM4 could not render the preview frame.", exception.InnerException);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string ReadText(JsonElement args)
    {
        var text = args.GetProperty("text").GetString();
        return text is { Length: <= 4096 } ? text : throw new ArgumentException("text must be a string of at most 4096 characters.");
    }

    private sealed record ItemId(Guid Value);
}
