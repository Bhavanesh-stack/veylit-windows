using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Veylit.Models;

namespace Veylit.Services;

/// <summary>
/// Single persisted daily mood and task entry for the Eye Grid calendar.
/// </summary>
public sealed class EyeGridLogEntry
{
    public MiniEyeMood? Mood { get; set; }
    public int TasksDone { get; set; }
}

/// <summary>
/// Persisted user preferences and Eye Grid calendar history stored at %LocalAppData%\VeylitWindows\data.json.
/// </summary>
public sealed class VeylitStorageData
{
    public string SelectedAccentHex { get; set; } = "#00D2FF";
    public EyePack SelectedEyePack { get; set; } = EyePack.HandDrawnInk;
    public bool UnlockAllEyePacks { get; set; }
    public bool UseHandwritingFont { get; set; }
    public bool AutoHideEdgePeek { get; set; } = true;
    public double WindowLeftOffset { get; set; }
    public SummonHotkeyOption SummonHotkey { get; set; } = SummonHotkeyOption.CtrlShiftV;
    public bool? LaunchAtStartup { get; set; }
    public Dictionary<string, EyeGridLogEntry> EyeGridEntries { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// Lightweight JSON persistence helper for Veylit user preferences and Eye Grid history.
/// </summary>
public static class StorageService
{
    private static readonly string DataDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VeylitWindows");

    private static readonly string DataFilePath = Path.Combine(DataDirectory, "data.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static VeylitStorageData Load()
    {
        try
        {
            if (!File.Exists(DataFilePath))
            {
                return new VeylitStorageData();
            }

            string json = File.ReadAllText(DataFilePath);
            var data = JsonSerializer.Deserialize<VeylitStorageData>(json, JsonOptions) ?? new VeylitStorageData();
            data.EyeGridEntries ??= new Dictionary<string, EyeGridLogEntry>(StringComparer.Ordinal);
            return data;
        }
        catch
        {
            return new VeylitStorageData();
        }
    }

    public static void Save(VeylitStorageData data)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            string json = JsonSerializer.Serialize(data, JsonOptions);
            File.WriteAllText(DataFilePath, json);
        }
        catch
        {
            // Ignore transient IO failures so UI responsiveness is never affected.
        }
    }
}
