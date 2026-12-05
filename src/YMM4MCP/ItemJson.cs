using System.IO;
using System.Reflection;
using System.Text.Json;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Plugin.Brush;
using YukkuriMovieMaker.Plugin.Effects;
using YukkuriMovieMaker.Plugin.Shape;
using YukkuriMovieMaker.Plugin.Tachie;
using YukkuriMovieMaker.Plugin.Transition;
using YukkuriMovieMaker.Plugin.Voice;
using YukkuriMovieMaker.Project;
using YukkuriMovieMaker.Project.Items;
using NativeJson = YukkuriMovieMaker.Json.Json;

namespace Ymm4Mcp;

internal static class ItemJson
{
    private static readonly Type[] ParameterContracts =
    [
        typeof(IItem), typeof(IVideoEffect), typeof(IAudioEffect), typeof(IBrushParameter),
        typeof(IShapeParameter), typeof(IAudioSpectrumParameter), typeof(ITransitionParameter),
        typeof(ITachieCharacterParameter), typeof(ITachieFaceParameter), typeof(ITachieItemParameter),
        typeof(IVoiceParameter), typeof(IVoicePronounce)
    ];

    private static readonly Type[] PluginContracts =
    [
        typeof(IShapePlugin), typeof(IAudioSpectrumPlugin), typeof(IBrushPlugin),
        typeof(ITransitionPlugin), typeof(ITachiePlugin), typeof(IVoicePlugin)
    ];

    private static readonly JsonSerializerSettings ReadSettings = new()
    {
        TypeNameHandling = TypeNameHandling.Auto,
        MetadataPropertyHandling = MetadataPropertyHandling.ReadAhead,
        MissingMemberHandling = MissingMemberHandling.Error,
        SerializationBinder = new ItemBinder(),
        Converters = { new StringEnumConverter(), new PluginTypeConverter() }
    };

    public static IEnumerable<Type> GetParameterTypes() =>
        ParameterContracts.Skip(3).SelectMany(YukkuriMovieMaker.Plugin.PluginLoader.GetDerivedTypesOf).Distinct();

    public static JsonElement Write<T>(T value)
    {
        using var document = JsonDocument.Parse(NativeJson.GetJsonText<T[]>([value]));
        return document.RootElement[0].Clone();
    }

    public static IItem Read(JsonElement json, IItem? original = null)
    {
        try
        {
            var input = ReadObject(json);
            var data = original is null ? input : ReadObject(Write(original));
            if (original is not null)
            {
                if (input.TryGetValue("$type", out var type) && !JToken.DeepEquals(type, data["$type"]))
                    throw new ArgumentException("update_item cannot change the item type.");
                Merge(data, input);
            }

            if (data["$type"] is not JValue { Type: JTokenType.String })
                throw new ArgumentException("item must contain the YMM4 $type from get_item or a .ymmp file.");

            var item = data.ToObject<IItem>(Newtonsoft.Json.JsonSerializer.Create(ReadSettings))
                ?? throw new ArgumentException("YMM4 item JSON did not contain an item.");
            RestoreCharacter(item);
            if (original is VoiceItem source && item is VoiceItem replacement)
                VoiceRuntime.CopyIfSourceUnchanged(source, replacement);
            return item;
        }
        catch (Newtonsoft.Json.JsonException exception)
        {
            throw new ArgumentException($"Invalid YMM4 item JSON: {exception.GetBaseException().Message}", exception);
        }
    }

    private static JObject ReadObject(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("YMM4 item JSON must be an object.");

        using var reader = new JsonTextReader(new StringReader(json.GetRawText()))
        {
            DateParseHandling = DateParseHandling.None
        };
        var data = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
        if (data.Descendants().OfType<JProperty>().Any(p => p.Name is "$ref" or "$id" or "$values" or "$value"))
            throw new ArgumentException("YMM4 item JSON does not support reference metadata.");
        return data;
    }

    private static void Merge(JObject data, JObject patch)
    {
        foreach (var (key, value) in patch)
        {
            if (data[key] is JObject current && value is JObject nested &&
                (!nested.TryGetValue("$type", out var type) || JToken.DeepEquals(current["$type"], type)))
                Merge(current, nested);
            else
                data[key] = value?.DeepClone();
        }
    }

    private static void RestoreCharacter(IItem item)
    {
        var name = item switch
        {
            VoiceItem voice => voice.CharacterName,
            TachieItem tachie => tachie.CharacterName,
            TachieFaceItem face => face.CharacterName,
            _ => null
        };
        if (string.IsNullOrEmpty(name))
            return;

        var characterSettings = typeof(Character).Assembly.GetType("YukkuriMovieMaker.Settings.CharacterSettings");
        var settings = characterSettings?.BaseType?.GetProperty("Default", BindingFlags.Static | BindingFlags.Public)?.GetValue(null);
        var characters = settings is null ? null : characterSettings?.GetProperty("Characters")?.GetValue(settings) as IEnumerable<Character>;
        var character = characters?.FirstOrDefault(c => c.Name == name)
            ?? throw new ArgumentException($"Character '{name}' is not configured in YMM4.");
        switch (item)
        {
            case VoiceItem voice:
                voice.Character = character;
                break;
            case TachieItem tachie:
                tachie.Character = character;
                break;
            case TachieFaceItem face:
                face.Character = character;
                break;
        }
    }

    private static Type Resolve(string? assemblyName, string typeName, Type[] contracts)
    {
        if (typeName.IndexOfAny(['[', ']', '*', '&', '\\']) >= 0)
            throw new JsonSerializationException($"Unsupported YMM4 type '{typeName}'.");
        var simpleName = assemblyName is null ? null : new AssemblyName(assemblyName).Name;
        var match = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && a.GetName().Name == simpleName)
            .Select(a => a.GetType(typeName, throwOnError: false))
            .FirstOrDefault(t => t is { IsAbstract: false, IsInterface: false, ContainsGenericParameters: false }
                && contracts.Any(c => c.IsAssignableFrom(t)));
        return match ?? throw new JsonSerializationException($"Unsupported YMM4 type '{typeName}, {simpleName}'.");
    }

    private static class VoiceRuntime
    {
        private static readonly FieldInfo VoiceFile = typeof(VoiceItem).GetField("voiceFile", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private static readonly FieldInfo CustomVoiceFilePath = typeof(VoiceItem).GetField("customVoiceFilePath", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private static readonly PropertyInfo VoiceLength = typeof(VoiceItem).GetProperty(nameof(VoiceItem.VoiceLength))!;
        private static readonly PropertyInfo IsVoiceChanged = typeof(VoiceItem).GetProperty(nameof(VoiceItem.IsVoiceChanged))!;

        private static bool HasSameSource(VoiceItem source, VoiceItem replacement) =>
            ReferenceEquals(source.Character, replacement.Character) &&
            source.CharacterName == replacement.CharacterName &&
            source.Serif == replacement.Serif &&
            source.Hatsuon == replacement.Hatsuon &&
            source.VoiceCache.AsSpan().SequenceEqual(replacement.VoiceCache) &&
            JsonElement.DeepEquals(Write(source.VoiceParameter), Write(replacement.VoiceParameter)) &&
            JsonElement.DeepEquals(Write(source.Pronounce), Write(replacement.Pronounce));

        public static void CopyIfSourceUnchanged(VoiceItem source, VoiceItem replacement)
        {
            var path = source.FilePath;
            if (!File.Exists(path) || !HasSameSource(source, replacement))
                return;

            VoiceLength.SetValue(replacement, source.VoiceLength);
            IsVoiceChanged.SetValue(replacement, source.IsVoiceChanged);
            if (VoiceFile.GetValue(source) is TemporaryFile)
            {
                var copy = new TemporaryFile();
                try
                {
                    File.Copy(path, copy.FullName, overwrite: true);
                    VoiceFile.SetValue(replacement, copy);
                }
                catch
                {
                    copy.Dispose();
                    throw;
                }
            }
            else
            {
                CustomVoiceFilePath.SetValue(replacement, path);
            }
        }
    }

    private sealed class ItemBinder : ISerializationBinder
    {
        public Type BindToType(string? assemblyName, string typeName) => Resolve(assemblyName, typeName, ParameterContracts);

        public void BindToName(Type serializedType, out string? assemblyName, out string? typeName) =>
            throw new NotSupportedException();
    }

    private sealed class PluginTypeConverter : JsonConverter
    {
        public override bool CanConvert(Type objectType) => objectType == typeof(Type);

        public override object ReadJson(JsonReader reader, Type objectType, object? existingValue, Newtonsoft.Json.JsonSerializer serializer)
        {
            if (reader.Value is string value && value.IndexOf(',') is var separator && separator > 0)
                return Resolve(value[(separator + 1)..].Trim(), value[..separator], PluginContracts);
            throw new JsonSerializationException("Expected an assembly-qualified YMM4 plugin type.");
        }

        public override void WriteJson(JsonWriter writer, object? value, Newtonsoft.Json.JsonSerializer serializer) =>
            throw new NotSupportedException();
    }
}
