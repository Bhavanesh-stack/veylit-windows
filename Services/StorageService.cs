using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Veylit.Models;

namespace Veylit.Services;

/// <summary>
/// Persisted task item for Tasks tab.
/// </summary>
public sealed class TaskLogItem
{
    public string Title { get; set; } = string.Empty;
    public string TimeLabel { get; set; } = string.Empty;
    public bool IsCompleted { get; set; }
    public string? CompletedOn { get; set; }
}

/// <summary>
/// Single persisted daily mood, sprite face index, and task count for the Eye Grid calendar.
/// </summary>
public sealed class EyeGridLogEntry
{
    public MiniEyeMood? Mood { get; set; }
    public int TasksDone { get; set; }
    public int? FaceIndex { get; set; }
}

/// <summary>
/// Persisted user state stored at %LocalAppData%\VeylitWindows\data.json.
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
    public IslandTab SelectedTab { get; set; } = IslandTab.Tasks;
    public bool? LaunchAtStartup { get; set; }
    public List<TaskLogItem>? Tasks { get; set; }
    public List<LinkItem>? Links { get; set; }
    public Dictionary<string, EyeGridLogEntry> EyeGridEntries { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// Atomic JSON persistence helper for Veylit with error logging to storage.log.
/// </summary>
public static class StorageService
{
    private static readonly object SyncLock = new();

    private static readonly string DataDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VeylitWindows");

    private static readonly string DataFilePath = Path.Combine(DataDirectory, "data.json");
    private static readonly string TempFilePath = Path.Combine(DataDirectory, "data.json.tmp");
    private static readonly string LogFilePath = Path.Combine(DataDirectory, "storage.log");

    // Set when an unreadable data.json could not be preserved; saving would destroy it.
    private static bool _saveBlocked;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static VeylitStorageData Load()
    {
        lock (SyncLock)
        {
            try
            {
                Directory.CreateDirectory(DataDirectory);
                if (!File.Exists(DataFilePath))
                {
                    return new VeylitStorageData();
                }

                string json = File.ReadAllText(DataFilePath);
                var data = JsonSerializer.Deserialize<VeylitStorageData>(json, JsonOptions) ?? new VeylitStorageData();
                data.EyeGridEntries ??= new Dictionary<string, EyeGridLogEntry>(StringComparer.Ordinal);
                return data;
            }
            catch (Exception ex)
            {
                LogError("Load", ex);
                PreserveUnreadableFile();
                return new VeylitStorageData();
            }
        }
    }

    public static void Save(VeylitStorageData data)
    {
        lock (SyncLock)
        {
            if (_saveBlocked) return;

            try
            {
                Directory.CreateDirectory(DataDirectory);
                string json = JsonSerializer.Serialize(data, JsonOptions);
                File.WriteAllText(TempFilePath, json);
                File.Move(TempFilePath, DataFilePath, overwrite: true);
            }
            catch (Exception ex)
            {
                LogError("Save", ex);
            }
        }
    }

    private static void PreserveUnreadableFile()
    {
        try
        {
            if (!File.Exists(DataFilePath)) return;
            string backup = $"{DataFilePath}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss-fff}";
            File.Copy(DataFilePath, backup, overwrite: false);
        }
        catch (Exception ex)
        {
            _saveBlocked = true;
            LogError("Backup", ex);
        }
    }

    private static void LogError(string operation, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {operation} failed: {ex}{Environment.NewLine}";
            File.AppendAllText(LogFilePath, entry);
        }
        catch
        {
            // Last-resort guard if disk itself is inaccessible.
        }
    }
}
