using System.IO;

namespace Veylit.Services;

/// <summary>
/// Thread-safe diagnostic logger writing to %LocalAppData%\VeylitWindows\services.log.
/// </summary>
public static class ServiceLog
{
    private static readonly object SyncLock = new();

    public static string LogFilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VeylitWindows",
        "services.log");

    public static void Info(string service, string message) => Write("INFO", service, message);

    public static void Error(string service, string context, Exception ex) =>
        Write("ERROR", service, $"{context}: {ex.GetType().Name} (0x{ex.HResult:X8}) — {ex.Message}");

    private static void Write(string level, string service, string message)
    {
        lock (SyncLock)
        {
            try
            {
                string? dir = Path.GetDirectoryName(LogFilePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] [{service}] {message}{Environment.NewLine}";
                File.AppendAllText(LogFilePath, line);
            }
            catch
            {
                // Avoid secondary exceptions if logging path is unavailable.
            }
        }
    }
}
