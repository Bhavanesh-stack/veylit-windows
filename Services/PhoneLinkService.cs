using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using System.Xml.Linq;
using Veylit.ViewModels;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Veylit.Services;

/// <summary>
/// Single notification entry mirrored from Windows Phone Link.
/// </summary>
public sealed class PhoneNotificationItem : ObservableObject
{
    public uint NotificationId { get; init; }
    public string AppName { get; init; } = "Phone Link";
    public string Sender { get; init; } = string.Empty;
    public string Preview { get; init; } = string.Empty;
    public string TimestampText { get; init; } = string.Empty;
}

/// <summary>
/// Optional JSON POST payload for testing/mirroring Phone Link calls and notifications on 127.0.0.1:48912/phone/.
/// </summary>
public sealed class PhoneWebhookPayload
{
    public string? AppName { get; set; }
    public string? Sender { get; set; }
    public string? Message { get; set; }
    public bool? IsCall { get; set; }
}

/// <summary>
/// Connects to Windows Phone Link notifications via WinRT UserNotificationListener (when Sparse MSIX
/// Package Identity is registered) and falls back cleanly to an event-driven FileSystemWatcher +
/// read-only winsqlite3 reader on wpndatabase.db when running unpackaged (0% idle CPU).
/// Logs all diagnostics to %LocalAppData%\VeylitWindows\services.log.
/// </summary>
public sealed class PhoneLinkService : IDisposable
{
    private const string LogTag = "PhoneLinkService";
    private const int MaxStoredNotifications = 5;
    private const int SqliteOpenReadOnly = 1;
    private const int SqliteRow = 100;

    private static readonly string[] CallKeywords =
    [
        "incoming call",
        "calling",
        "ringing",
        "video call"
    ];

    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _callTimeoutTimer;
    private readonly DispatcherTimer _dbDebounceTimer;
    private readonly string _wpnDbDirectory;
    private readonly string _wpnDbPath;

    private UserNotificationListener? _listener;
    private FileSystemWatcher? _dbWatcher;
    private long _highestSeenOrder;
    private long _clearedOrderFloor;
    private bool _hasSeededDb;
    private bool _initialized;
    private bool _disposed;

    public ObservableCollection<PhoneNotificationItem> Notifications { get; } = [];

    public bool IsAccessAllowed { get; private set; }
    public string StatusMessage { get; private set; } = "Checking Phone Link access...";
    public bool HasIncomingCall { get; private set; }
    public string CallerName { get; private set; } = string.Empty;
    public string CallSubtitle { get; private set; } = "Incoming Phone Link call";

    public event Action? StateChanged;
    public event Action<string>? IncomingCallDetected;

    public PhoneLinkService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _wpnDbDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft",
            "Windows",
            "Notifications");
        _wpnDbPath = Path.Combine(_wpnDbDirectory, "wpndatabase.db");

        _callTimeoutTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromSeconds(30)
        };
        _callTimeoutTimer.Tick += (_, _) => DismissIncomingCall();

        _dbDebounceTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(220)
        };
        _dbDebounceTimer.Tick += (_, _) =>
        {
            _dbDebounceTimer.Stop();
            _ = QueryDatabaseNotificationsAsync(triggerWakeIfNewCall: true);
        };
    }

    /// <summary>
    /// Initializes WinRT UserNotificationListener (logging exact RequestAccessAsync result)
    /// and enables unpackaged notification DB fallback when running without Sparse MSIX identity.
    /// </summary>
    public async Task InitializeAsync()
    {
        if (_initialized || _disposed) return;
        _initialized = true;

        bool packaged = HasPackageIdentity();
        ServiceLog.Info(LogTag, $"Initializing PhoneLinkService (HasPackageIdentity={packaged})...");

        string winrtSummary = "No Package Identity";
        if (packaged)
        {
            try
            {
                var listener = UserNotificationListener.Current;
                var status = await listener.RequestAccessAsync();
                ServiceLog.Info(LogTag, $"UserNotificationListener.RequestAccessAsync() returned: {status}");

                if (_disposed) return;

                if (status == UserNotificationListenerAccessStatus.Allowed)
                {
                    _listener = listener;
                    _listener.NotificationChanged += OnNotificationChanged;

                    await GetUiDispatcher().InvokeAsync(() =>
                    {
                        IsAccessAllowed = true;
                        StatusMessage = "Connected";
                        StateChanged?.Invoke();
                    });

                    await SyncExistingNotificationsAsync(listener).ConfigureAwait(false);
                    return;
                }

                winrtSummary = $"Denied ({status}) — Run Register-SparsePackage.ps1";
            }
            catch (Exception ex)
            {
                ServiceLog.Error(LogTag, "WinRT UserNotificationListener failed", ex);
                winrtSummary = "Denied — Run Register-SparsePackage.ps1";
            }
        }
        else
        {
            try
            {
                var status = await UserNotificationListener.Current.RequestAccessAsync();
                ServiceLog.Info(LogTag, $"Unpackaged RequestAccessAsync() returned: {status} (WinRT events require Package Identity)");
            }
            catch (Exception ex)
            {
                ServiceLog.Error(LogTag, "Unpackaged RequestAccessAsync() check", ex);
            }
            winrtSummary = "No Package Identity — using Windows DB (or run Register-SparsePackage.ps1)";
        }

        if (_disposed) return;
        await StartUnpackagedNotificationDbWatcherAsync(winrtSummary).ConfigureAwait(false);
    }

    private async Task StartUnpackagedNotificationDbWatcherAsync(string fallbackStatusNote)
    {
        if (!File.Exists(_wpnDbPath))
        {
            ServiceLog.Info(LogTag, $"Unpackaged DB not found at '{_wpnDbPath}'. Status='{fallbackStatusNote}'");
            await GetUiDispatcher().InvokeAsync(() =>
            {
                IsAccessAllowed = false;
                StatusMessage = fallbackStatusNote;
                StateChanged?.Invoke();
            });
            return;
        }

        await QueryDatabaseNotificationsAsync(triggerWakeIfNewCall: false).ConfigureAwait(false);
        if (_disposed) return;

        try
        {
            _dbWatcher = new FileSystemWatcher(_wpnDbDirectory, "wpndatabase.db*")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                EnableRaisingEvents = true
            };
            _dbWatcher.Changed += OnNotificationDbChanged;
            _dbWatcher.Created += OnNotificationDbChanged;

            ServiceLog.Info(LogTag, $"Connected unpackaged Phone Link DB watcher on '{_wpnDbPath}'. Status='{fallbackStatusNote}'");
            await GetUiDispatcher().InvokeAsync(() =>
            {
                IsAccessAllowed = true;
                StatusMessage = $"Connected (DB) • {fallbackStatusNote}";
                StateChanged?.Invoke();
            });
        }
        catch (Exception ex)
        {
            ServiceLog.Error(LogTag, "FileSystemWatcher startup failed", ex);
            await GetUiDispatcher().InvokeAsync(() =>
            {
                IsAccessAllowed = false;
                StatusMessage = fallbackStatusNote;
                StateChanged?.Invoke();
            });
        }
    }

    private void OnNotificationDbChanged(object sender, FileSystemEventArgs e)
    {
        if (_disposed) return;
        _ = GetUiDispatcher().BeginInvoke(() =>
        {
            if (_disposed) return;
            _dbDebounceTimer.Stop();
            _dbDebounceTimer.Start();
        });
    }

    private Task QueryDatabaseNotificationsAsync(bool triggerWakeIfNewCall)
    {
        return Task.Run(async () =>
        {
            if (_disposed || !File.Exists(_wpnDbPath)) return;

            var rows = ReadLatestPhoneLinkRows(_wpnDbPath, _clearedOrderFloor);
            if (_disposed) return;
            // An empty first read must still count as seeded, or the first real call is treated as history.
            if (rows.Count == 0 && triggerWakeIfNewCall) return;

            await GetUiDispatcher().InvokeAsync(() =>
            {
                if (!_hasSeededDb)
                {
                    _hasSeededDb = true;
                    ServiceLog.Info(LogTag, $"Seeded {rows.Count} Phone Link notifications from wpndatabase.db.");
                    foreach (var row in rows.AsEnumerable().Reverse())
                    {
                        _highestSeenOrder = Math.Max(_highestSeenOrder, row.Order);
                        RecordNotificationInternal(
                            row.NotificationId,
                            row.AppName,
                            row.Sender,
                            row.Preview,
                            row.TimestampText,
                            row.IsCall,
                            triggerWakeIfCall: false);
                    }
                    return;
                }

                foreach (var row in rows.Where(r => r.Order > _highestSeenOrder).Reverse())
                {
                    _highestSeenOrder = Math.Max(_highestSeenOrder, row.Order);
                    ServiceLog.Info(LogTag, $"DB notification: handler='{row.HandlerId}', sender='{row.Sender}', isCall={row.IsCall}");
                    RecordNotificationInternal(
                        row.NotificationId,
                        row.AppName,
                        row.Sender,
                        row.Preview,
                        row.TimestampText,
                        row.IsCall,
                        triggerWakeIfCall: triggerWakeIfNewCall);
                }
            });
        });
    }

    private static List<ParsedDbToast> ReadLatestPhoneLinkRows(string dbPath, long minOrderExclusive)
    {
        var results = new List<ParsedDbToast>(MaxStoredNotifications);
        IntPtr db = IntPtr.Zero;
        IntPtr stmt = IntPtr.Zero;

        try
        {
            if (sqlite3_open_v2(dbPath, out db, SqliteOpenReadOnly, null) != 0 || db == IntPtr.Zero)
            {
                return results;
            }

            _ = sqlite3_busy_timeout(db, 150);

            const string sql =
                "SELECT n.[Order], n.Id, h.PrimaryId, n.ArrivalTime, CAST(n.Payload AS TEXT) " +
                "FROM Notification n " +
                "JOIN NotificationHandler h ON n.HandlerId = h.RecordId " +
                "WHERE n.Type = 'toast' " +
                "  AND n.[Order] > ?1 " +
                "  AND (h.PrimaryId LIKE '%YourPhone%' OR h.PrimaryId LIKE '%PhoneLink%' OR h.PrimaryId LIKE '%Microsoft.YourPhone%') " +
                "ORDER BY n.[Order] DESC " +
                "LIMIT 5;";

            if (sqlite3_prepare_v2(db, sql, -1, out stmt, IntPtr.Zero) != 0 || stmt == IntPtr.Zero)
            {
                return results;
            }

            _ = sqlite3_bind_int64(stmt, 1, minOrderExclusive);

            while (sqlite3_step(stmt) == SqliteRow)
            {
                long order = sqlite3_column_int64(stmt, 0);
                uint id = unchecked((uint)sqlite3_column_int64(stmt, 1));
                string handlerId = ReadUtf8Column(stmt, 2);
                long arrivalFileTime = sqlite3_column_int64(stmt, 3);
                string xml = ReadUtf8Column(stmt, 4);

                var parsed = ParseToastXml(order, id, handlerId, arrivalFileTime, xml);
                if (parsed is not null)
                {
                    results.Add(parsed);
                }
            }
        }
        catch (Exception ex)
        {
            ServiceLog.Error(LogTag, "ReadLatestPhoneLinkRows failed", ex);
        }
        finally
        {
            if (stmt != IntPtr.Zero) _ = sqlite3_finalize(stmt);
            if (db != IntPtr.Zero) _ = sqlite3_close(db);
        }

        return results;
    }

    private static ParsedDbToast? ParseToastXml(long order, uint id, string handlerId, long arrivalFileTime, string xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;

        try
        {
            var doc = XDocument.Parse(xml, LoadOptions.None);
            var toast = doc.Root;
            if (toast is null) return null;

            string scenario = (string?)toast.Attribute("scenario") ?? string.Empty;
            var texts = new List<string>();
            string? deviceAttribution = null;

            foreach (var elem in doc.Descendants("text"))
            {
                string value = elem.Value.Trim();
                if (string.IsNullOrWhiteSpace(value)) continue;

                string? placement = (string?)elem.Attribute("placement");
                if (string.Equals(placement, "attribution", StringComparison.OrdinalIgnoreCase))
                {
                    deviceAttribution = value;
                    continue;
                }

                texts.Add(value);
            }

            string appName = string.IsNullOrWhiteSpace(deviceAttribution) ? "Phone Link" : deviceAttribution;
            string sender = texts.Count > 0 ? texts[0] : appName;
            string preview = texts.Count > 1
                ? string.Join(" — ", texts.Skip(1))
                : (texts.Count == 1 ? texts[0] : "New notification");

            if (texts.Count == 1 && !string.IsNullOrWhiteSpace(deviceAttribution))
            {
                sender = deviceAttribution;
                preview = texts[0];
            }

            string timestamp = arrivalFileTime > 0
                ? DateTime.FromFileTime(arrivalFileTime).ToString("HH:mm")
                : DateTime.Now.ToString("HH:mm");

            bool isCall = scenario.Contains("incomingCall", StringComparison.OrdinalIgnoreCase) ||
                          handlerId.Contains("Calls", StringComparison.OrdinalIgnoreCase) ||
                          IsCallNotification($"{sender} {preview}");

            return new ParsedDbToast(order, id, handlerId, appName, sender, preview, timestamp, isCall);
        }
        catch
        {
            return null;
        }
    }

    private async Task SyncExistingNotificationsAsync(UserNotificationListener listener)
    {
        try
        {
            var list = await listener.GetNotificationsAsync(NotificationKinds.Toast);
            ServiceLog.Info(LogTag, $"Initial WinRT notification count: {list.Count}");
            foreach (var notification in list.TakeLast(12))
            {
                ProcessUserNotification(notification, triggerWakeIfCall: false);
            }
        }
        catch (Exception ex)
        {
            ServiceLog.Error(LogTag, "SyncExistingNotificationsAsync failed", ex);
        }
    }

    private void OnNotificationChanged(UserNotificationListener sender, UserNotificationChangedEventArgs args)
    {
        if (_disposed) return;

        if (args.ChangeKind == UserNotificationChangedKind.Removed)
        {
            _ = GetUiDispatcher().BeginInvoke(() =>
            {
                var existing = Notifications.FirstOrDefault(n => n.NotificationId == args.UserNotificationId);
                if (existing is not null)
                {
                    Notifications.Remove(existing);
                    StateChanged?.Invoke();
                }
            });
            return;
        }

        if (args.ChangeKind == UserNotificationChangedKind.Added)
        {
            try
            {
                var notification = sender.GetNotification(args.UserNotificationId);
                if (notification is not null)
                {
                    ProcessUserNotification(notification, triggerWakeIfCall: true);
                }
            }
            catch (Exception ex)
            {
                ServiceLog.Error(LogTag, "OnNotificationChanged failed", ex);
            }
        }
    }

    private void ProcessUserNotification(UserNotification notification, bool triggerWakeIfCall)
    {
        string aumid = string.Empty;
        string displayName = "Phone Link";
        try
        {
            aumid = notification.AppInfo?.AppUserModelId ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(notification.AppInfo?.DisplayInfo?.DisplayName))
            {
                displayName = notification.AppInfo.DisplayInfo.DisplayName;
            }
        }
        catch (Exception ex)
        {
            ServiceLog.Error(LogTag, "Reading notification.AppInfo failed", ex);
        }

        ServiceLog.Info(LogTag, $"Incoming notification: AppUserModelId='{aumid}', DisplayName='{displayName}', Id={notification.Id}");

        if (!IsPhoneLinkAppId(aumid) &&
            !displayName.Contains("Phone Link", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var lines = new List<string>();
        try
        {
            var binding = notification.Notification.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
            if (binding is not null)
            {
                foreach (var elem in binding.GetTextElements())
                {
                    if (!string.IsNullOrWhiteSpace(elem.Text))
                    {
                        lines.Add(elem.Text.Trim());
                    }
                }
            }
        }
        catch (Exception ex)
        {
            ServiceLog.Error(LogTag, "Extracting ToastGeneric text elements failed", ex);
        }

        string senderLine = lines.Count > 0 ? lines[0] : displayName;
        string previewLine = lines.Count > 1 ? string.Join(" — ", lines.Skip(1)) : (lines.Count == 1 ? lines[0] : "New notification");
        bool isCall = aumid.Contains("Calls", StringComparison.OrdinalIgnoreCase) ||
                      IsCallNotification($"{senderLine} {previewLine}");
        uint id = notification.Id;

        _ = GetUiDispatcher().BeginInvoke(() =>
        {
            RecordNotificationInternal(id, displayName, senderLine, previewLine, DateTime.Now.ToString("HH:mm"), isCall, triggerWakeIfCall);
        });
    }

    public void InjectWebhookNotification(PhoneWebhookPayload payload)
    {
        string appName = string.IsNullOrWhiteSpace(payload.AppName) ? "Phone Link" : payload.AppName.Trim();
        string sender = string.IsNullOrWhiteSpace(payload.Sender) ? "Unknown Caller" : payload.Sender.Trim();
        string message = string.IsNullOrWhiteSpace(payload.Message) ? "Incoming call" : payload.Message.Trim();
        bool isCall = payload.IsCall ?? IsCallNotification($"{sender} {message}");

        ServiceLog.Info(LogTag, $"Webhook notification injected: sender='{sender}', isCall={isCall}");
        _ = GetUiDispatcher().BeginInvoke(() =>
        {
            RecordNotificationInternal(
                (uint)Environment.TickCount,
                appName,
                sender,
                message,
                DateTime.Now.ToString("HH:mm"),
                isCall,
                triggerWakeIfCall: true);
        });
    }

    private void RecordNotificationInternal(
        uint id,
        string appName,
        string sender,
        string preview,
        string timestampText,
        bool isCall,
        bool triggerWakeIfCall)
    {
        var existing = Notifications.FirstOrDefault(n => n.NotificationId == id && id != 0);
        if (existing is not null)
        {
            Notifications.Remove(existing);
        }

        Notifications.Insert(0, new PhoneNotificationItem
        {
            NotificationId = id,
            AppName = appName,
            Sender = sender,
            Preview = preview,
            TimestampText = timestampText
        });

        while (Notifications.Count > MaxStoredNotifications)
        {
            Notifications.RemoveAt(Notifications.Count - 1);
        }

        if (isCall && triggerWakeIfCall)
        {
            HasIncomingCall = true;
            CallerName = ExtractCallerName(sender, preview);
            CallSubtitle = "Incoming Phone Link call";
            _callTimeoutTimer.Stop();
            _callTimeoutTimer.Start();

            StateChanged?.Invoke();
            IncomingCallDetected?.Invoke(CallerName);
            return;
        }

        StateChanged?.Invoke();
    }

    public void DismissIncomingCall()
    {
        _callTimeoutTimer.Stop();
        if (!HasIncomingCall) return;

        HasIncomingCall = false;
        CallerName = string.Empty;
        StateChanged?.Invoke();
    }

    public void ClearNotifications()
    {
        _clearedOrderFloor = _highestSeenOrder;
        Notifications.Clear();
        StateChanged?.Invoke();
    }

    public static void OpenPhoneLinkApp()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-phone:") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ServiceLog.Error(LogTag, "Failed opening ms-phone:", ex);
        }
    }

    private static bool IsPhoneLinkAppId(string aumid) =>
        aumid.Contains("YourPhone", StringComparison.OrdinalIgnoreCase) ||
        aumid.Contains("PhoneLink", StringComparison.OrdinalIgnoreCase) ||
        aumid.Contains("Microsoft.YourPhone", StringComparison.OrdinalIgnoreCase);

    private static bool IsCallNotification(string text)
    {
        foreach (string kw in CallKeywords)
        {
            if (text.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static string ExtractCallerName(string sender, string preview)
    {
        if (!string.IsNullOrWhiteSpace(sender) &&
            !sender.Contains("incoming call", StringComparison.OrdinalIgnoreCase) &&
            !sender.Contains("phone link", StringComparison.OrdinalIgnoreCase))
        {
            return sender;
        }

        return string.IsNullOrWhiteSpace(preview) ? "Incoming Caller" : preview;
    }

    private Dispatcher GetUiDispatcher() => Application.Current?.Dispatcher ?? _dispatcher;

    private static string ReadUtf8Column(IntPtr stmt, int col)
    {
        IntPtr ptr = sqlite3_column_text(stmt, col);
        if (ptr == IntPtr.Zero) return string.Empty;
        int len = 0;
        while (Marshal.ReadByte(ptr, len) != 0) len++;
        if (len == 0) return string.Empty;
        byte[] bytes = new byte[len];
        Marshal.Copy(ptr, bytes, 0, len);
        return Encoding.UTF8.GetString(bytes);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, StringBuilder? packageFullName);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string filename, out IntPtr db, int flags, string? zVfs);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr db);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_busy_timeout(IntPtr db, int ms);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    private static extern int sqlite3_prepare_v2(IntPtr db, string sql, int nByte, out IntPtr stmt, IntPtr pzTail);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_bind_int64(IntPtr stmt, int index, long value);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_step(IntPtr stmt);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_finalize(IntPtr stmt);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_column_text(IntPtr stmt, int col);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern long sqlite3_column_int64(IntPtr stmt, int col);

    private sealed record ParsedDbToast(
        long Order,
        uint NotificationId,
        string HandlerId,
        string AppName,
        string Sender,
        string Preview,
        string TimestampText,
        bool IsCall);

    private static bool HasPackageIdentity()
    {
        try
        {
            int len = 0;
            int rc = GetCurrentPackageFullName(ref len, null);
            return rc != 15700; // APPMODEL_ERROR_NO_PACKAGE
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _callTimeoutTimer.Stop();
        _dbDebounceTimer.Stop();

        if (_dbWatcher is not null)
        {
            _dbWatcher.EnableRaisingEvents = false;
            _dbWatcher.Dispose();
            _dbWatcher = null;
        }

        if (_listener is not null)
        {
            try { _listener.NotificationChanged -= OnNotificationChanged; } catch { }
            _listener = null;
        }
    }
}
