using System.Text.Json;
using POE2Radar.Core;
using POE2Radar.Core.Game;

namespace POE2Radar.Overlay.Platform;

internal static class AtlasCatalog
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    static readonly object Gate = new();
    static string lastWritten = "";
    static long lastWrite;
    public static string FilePath => Poe1Paths.AtlasMapsFile;

    public static string[] Read()
    {
        lock (Gate)
        {
            try
            {
                return ReadUnlocked().Concat(Poe1Live.AtlasEncounterNames())
                    .Where(n => n is { Length: > 0 and <= 64 }).Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                return Poe1Live.AtlasEncounterNames();
            }
        }
    }

    public static void Remember(Poe1Live.PanelSnapshot? panels)
    {
        if (panels == null) return;
        var names = panels.Nodes.Where(n => n.Panel == "Atlas" && n.Path.StartsWith("0/"))
            .Select(Poe1Live.AtlasDisplayName)
            .Where(n => n is { Length: > 1 and <= 64 })
            .Select(n => n!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length < 2) return;
        lock (Gate)
        {
            try
            {
                var merged = ReadUnlocked().Concat(names).Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
                string payload = JsonSerializer.Serialize(merged, Json);
                long now = Environment.TickCount64;
                if (payload == lastWritten || now - lastWrite < 750) return;
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                string tmp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllText(tmp, payload);
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
                lastWritten = payload;
                lastWrite = now;
            }
            catch (Exception)
            {
                lastWrite = Environment.TickCount64;
            }
        }
    }

    static string[] ReadUnlocked()
    {
        try
        {
            if (!File.Exists(FilePath)) return [];
            return JsonSerializer.Deserialize<string[]>(File.ReadAllText(FilePath), Json)?
                .Where(n => n is { Length: > 0 and <= 64 }).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray() ?? [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }
}
