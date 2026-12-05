#:property TargetFramework=net11.0-windows
#:property UseWPF=true
#:property PublishAot=false

using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

var ymm = Environment.GetEnvironmentVariable("YMM4_PATH")
    ?? throw new InvalidOperationException("Set YMM4_PATH to the extracted YMM4 directory.");
var pluginPath = Path.GetFullPath(args.Single());
AssemblyLoadContext.Default.Resolving += (context, name) =>
{
    var path = Path.Combine(ymm, name.Name + ".dll");
    return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
};
var plugin = AssemblyLoadContext.Default.LoadFromAssemblyPath(pluginPath);
var model = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(ymm, "YukkuriMovieMaker.dll"));
var api = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(ymm, "YukkuriMovieMaker.Plugin.dll"));
var voice = model.GetType("YukkuriMovieMaker.Project.Items.VoiceItem", throwOnError: true)!;
var source = Activator.CreateInstance(voice)!;
var read = plugin.GetType("Ymm4Mcp.ItemJson", throwOnError: true)!.GetMethod("Read")!;
var audioFile = voice.GetField("voiceFile", BindingFlags.NonPublic | BindingFlags.Instance)!;
var filePath = voice.GetProperty("FilePath")!;
var voiceLength = voice.GetProperty("VoiceLength")!;
var duration = TimeSpan.FromSeconds(1);
var tempFile = api.GetType("YukkuriMovieMaker.Commons.TemporaryFile", throwOnError: true)!;
using var audio = (IDisposable)Activator.CreateInstance(tempFile, "tmp")!;
var path = (string)tempFile.GetProperty("FullName")!.GetValue(audio)!;
var fixture = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Alarm01.wav");
File.Copy(fixture, path, overwrite: true);
audioFile.SetValue(source, audio);
voiceLength.SetValue(source, duration);

var updated = Update(new { Remark = "Metadata edit" });
var updatedPath = (string?)filePath.GetValue(updated);
try
{
    if (updatedPath is null || updatedPath == path ||
        !File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(updatedPath)) ||
        !Equals(voiceLength.GetValue(updated), duration) ||
        !Equals(voice.GetProperty("Remark")!.GetValue(updated), "Metadata edit"))
        throw new InvalidOperationException("A metadata edit must keep equivalent, independently owned audio.");

    var changed = Update(new { Hatsuon = "different pronunciation" });
    if (!string.IsNullOrEmpty((string?)filePath.GetValue(changed)))
        throw new InvalidOperationException("A pronunciation edit must not inherit old audio.");
    Console.WriteLine("Voice metadata edit preserved the generated-file bytes and duration; pronunciation edit did not retain stale audio.");

    var lowercase = Update(new { hatsuon = "lowercase pronunciation patch" });
    try
    {
        if (!Equals(voice.GetProperty("Hatsuon")!.GetValue(lowercase), "lowercase pronunciation patch"))
            throw new InvalidOperationException("The lowercase JSON key must update Hatsuon.");
        if (!string.IsNullOrEmpty((string?)filePath.GetValue(lowercase)))
            throw new InvalidOperationException("The lowercase pronunciation edit inherited stale audio.");
        Console.WriteLine("Lowercase hatsuon updated pronunciation without reusing stale audio.");
    }
    finally
    {
        (audioFile.GetValue(lowercase) as IDisposable)?.Dispose();
    }
}
finally
{
    (audioFile.GetValue(updated) as IDisposable)?.Dispose();
}

object Update(object patch) =>
    read.Invoke(null, [JsonSerializer.SerializeToElement(patch), source])!;
