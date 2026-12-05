using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Newtonsoft.Json.Serialization;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Controls;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Project.Items;
using JsonProperty = Newtonsoft.Json.Serialization.JsonProperty;

namespace Ymm4Mcp;

internal static class TypeDiscovery
{
    private static readonly DefaultContractResolver Resolver = new();
    private static readonly JsonSerializerOptions ResponseOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static IEnumerable<Type> ItemTypes() => PluginLoader.GetDerivedTypesOf<IItem>()
        .Where(t => t.IsVisible && !t.ContainsGenericParameters && t.GetConstructor(Type.EmptyTypes) is not null)
        .OrderBy(t => t.Name, StringComparer.Ordinal).ThenBy(TypeId, StringComparer.Ordinal);

    public static object ListItems() =>
        new { types = ItemTypes().Select(t => new { name = t.Name, type = TypeId(t) }).ToArray() };

    public static object ItemTemplate(string name, int fps)
    {
        var type = FindType(ItemTypes(), name, "list_item_types");
        var item = (IItem)Activator.CreateInstance(type)!;
        item.SetFPS(fps);
        return new { item = ItemJson.Write(item) };
    }

    public static object ListEffects(string? kind)
    {
        if (kind is not (null or "video" or "audio"))
            throw new ArgumentException("kind must be video or audio.");

        return JsonSerializer.SerializeToElement(new
        {
            types = Effects()
                .Where(e => kind is null || e.Kind == kind)
                .Select(e => new EffectEntry(TypeId(e.Type), e.Kind, e.Info.Name, e.Info.Categories,
                    e.Info.IsUserEffect, e.Info.IsObsolete))
                .OrderBy(e => e.Kind, StringComparer.Ordinal).ThenBy(e => e.Name, StringComparer.Ordinal)
                .ThenBy(e => e.Type, StringComparer.Ordinal).ToArray()
        }, ResponseOptions);
    }

    public static object EffectTemplate(string name)
    {
        var type = FindType(PluginLoader.VideoEffects.Concat(PluginLoader.AudioEffects), name, "list_effect_types");
        if (PluginLoader.VideoEffects.Contains(type))
            return new { kind = "video", effect = ItemJson.Write(new VideoEffectFactory(type).Create()) };
        return new { kind = "audio", effect = ItemJson.Write(new AudioEffectFactory(type).Create()) };
    }

    public static object Describe(string name)
    {
        var type = FindType(ItemTypes().Concat(PluginLoader.VideoEffects).Concat(PluginLoader.AudioEffects)
            .Concat(ItemJson.GetParameterTypes()).Append(typeof(Animation)), name, "list_item_types or list_effect_types");
        var contract = Resolver.ResolveContract(type) as JsonObjectContract
            ?? throw new ArgumentException("This type does not have a JSON object contract.");

        return JsonSerializer.SerializeToElement(new TypeDescription(TypeId(type), contract.Properties
            .Where(p => !p.Ignored && p.Readable && p.PropertyType is not null)
            .Select(DescribeField).ToArray()), ResponseOptions);
    }

    private static FieldDescription DescribeField(JsonProperty property)
    {
        var type = property.PropertyType!;
        var valueType = Nullable.GetUnderlyingType(type) ?? type;
        var attributes = property.AttributeProvider?.GetAttributes(true);
        var display = attributes?.OfType<DisplayAttribute>().FirstOrDefault();
        var range = attributes?.OfType<RangeAttribute>().FirstOrDefault();
        var animationSlider = attributes?.OfType<AnimationSliderAttribute>().FirstOrDefault();
        var textSlider = attributes?.OfType<TextBoxSliderAttribute>().FirstOrDefault();
        var editors = attributes?.Where(a => a is PropertyEditorAttribute or PropertyEditorAttribute2)
            .Select(a => a.GetType().Name).ToArray() ?? [];
        var animatable = typeof(Animation).IsAssignableFrom(valueType);
        return new FieldDescription(property.PropertyName!, type.ToString(), animatable, property.Writable,
            display is null ? null : Localize(display.GetName, display.Name),
            display is null ? null : Localize(display.GetDescription, display.Description),
            range?.Minimum, range?.Maximum, animationSlider?.DefaultMin ?? textSlider?.DefaultMin,
            animationSlider?.DefaultMax ?? textSlider?.DefaultMax, editors,
            valueType.IsEnum ? Enum.GetNames(valueType) : null);
    }

    private static string? Localize(Func<string?>? getValue, string? fallback)
    {
        try { return getValue?.Invoke(); }
        catch (InvalidOperationException) { return fallback; }
    }

    private static IEnumerable<(Type Type, string Kind, IEffectInfo Info)> Effects() =>
        PluginLoader.VideoEffects.Select(t => (t, "video", (IEffectInfo)new VideoEffectFactory(t)))
            .Concat(PluginLoader.AudioEffects.Select(t => (t, "audio", (IEffectInfo)new AudioEffectFactory(t))));

    private static Type FindType(IEnumerable<Type> allowed, string name, string discovery)
    {
        var types = allowed.Distinct().ToArray();
        var exact = types.FirstOrDefault(t => TypeId(t) == name);
        if (exact is not null)
            return exact;
        var matches = types.Where(t => t.Name == name).Take(2).ToArray();
        return matches.Length switch
        {
            1 => matches[0],
            2 => throw new ArgumentException("This type name is ambiguous. Pass the full YMM4 $type."),
            _ => throw new ArgumentException($"Unknown YMM4 type. Run {discovery} or copy the $type from an item.")
        };
    }

    private static string TypeId(Type type) => $"{type.FullName}, {type.Assembly.GetName().Name}";

    private sealed record EffectEntry([property: JsonPropertyName("$type")] string Type, string Kind, string Name,
        string[] Categories, bool IsPlugin, bool Obsolete);

    private sealed record TypeDescription([property: JsonPropertyName("$type")] string Type, FieldDescription[] Fields);

    private sealed record FieldDescription(string Name, string DotNetType, bool Animatable, bool HasSetter,
        string? DisplayName, string? Description, object? Min, object? Max, double? SliderMin, double? SliderMax,
        string[] Editors, string[]? EnumOptions);
}
