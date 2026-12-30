using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Veylit.Models;

namespace Veylit.Services;

/// <summary>
/// Event-driven local bridge for Google Antigravity hooks (http://127.0.0.1:48912/antigravity/)
/// and Brain Markdown task/plan artifact step counting. Zero polling loops when idle.
/// </summary>
public sealed partial class AntigravityBridgeService : IDisposable
{
    public const string HookEndpointPrefix = "http://127.0.0.1:48912/antigravity/";
    public const string PhoneEndpointPrefix = "http://127.0.0.1:48912/phone/";

    private static readonly TimeSpan StaleSessionTimeout = TimeSpan.FromMinutes(15);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly Dispatcher _dispatcher;
    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<string, DispatcherTimer> _settleTimers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DispatcherTimer> _debounceTimers = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _staleCleanupTimer;

    private HttpListener? _listener;
    private FileSystemWatcher? _brainWatcher;

    public ObservableCollection<AntigravityProjectStatus> Projects { get; } = [];

    public event Action? StateChanged;
    public event Action<AntigravityProjectStatus>? ProjectCompletedAllSteps;
    public event Action<PhoneWebhookPayload>? PhoneWebhookReceived;

    public AntigravityBridgeService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;

        _staleCleanupTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMinutes(1)
        };
        _staleCleanupTimer.Tick += OnStaleCleanupTick;

        EnsureHookScriptExists();
        StartHttpReceiver();
        StartBrainArtifactWatcher();
    }

    private void StartHttpReceiver()
    {
        try
        {
            var listener = new HttpListener();
            listener.Prefixes.Add(HookEndpointPrefix);
            listener.Prefixes.Add(PhoneEndpointPrefix);
            listener.Start();
            _listener = listener;
            _ = Task.Run(() => AcceptLoopAsync(listener, _cts.Token));
        }
        catch (Exception ex)
        {
            LogDiagnostic($"HttpListener unavailable on {HookEndpointPrefix}: {ex.Message}");
        }
    }

    private async Task AcceptLoopAsync(HttpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext? context = null;
            try
            {
                context = await listener.GetContextAsync().ConfigureAwait(false);
                _ = Task.Run(() => HandleRequestAsync(context), ct);
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch
            {
                try { context?.Response.Close(); } catch { }
            }
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext context)
    {
        try
        {
            // Browsers attach Origin to cross-site POSTs; local hook scripts do not.
            if (context.Request.Headers["Origin"] is not null ||
                context.Request.ContentLength64 > 64 * 1024 ||
                context.Request.ContentLength64 < 0 && context.Request.HasEntityBody)
            {
                context.Response.StatusCode = 403;
                return;
            }

            if (string.Equals(context.Request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
            {
                using var reader = new StreamReader(context.Request.InputStream, context.Request.ContentEncoding ?? Encoding.UTF8);
                string body = await reader.ReadToEndAsync().ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(body))
                {
                    string rawUrl = context.Request.RawUrl ?? string.Empty;
                    if (rawUrl.StartsWith("/phone", StringComparison.OrdinalIgnoreCase))
                    {
                        var phonePayload = JsonSerializer.Deserialize<PhoneWebhookPayload>(body, JsonOptions);
                        if (phonePayload is not null)
                        {
                            PhoneWebhookReceived?.Invoke(phonePayload);
                        }
                    }
                    else
                    {
                        var payload = JsonSerializer.Deserialize<AntigravityHookPayload>(body, JsonOptions);
                        if (payload is not null)
                        {
                            await _dispatcher.InvokeAsync(() => ApplyHookPayload(payload));
                        }
                    }
                }
            }

            context.Response.StatusCode = 200;
            context.Response.ContentType = "application/json";
            byte[] ok = "{\"ok\":true}"u8.ToArray();
            context.Response.ContentLength64 = ok.Length;
            await context.Response.OutputStream.WriteAsync(ok).ConfigureAwait(false);
        }
        catch
        {
            try { context.Response.StatusCode = 400; } catch { }
        }
        finally
        {
            try { context.Response.Close(); } catch { }
        }
    }

    private void ApplyHookPayload(AntigravityHookPayload payload)
    {
        string projectName = ResolveProjectName(payload);
        var project = FindOrCreateProject(projectName, payload.SessionId);

        project.LastUpdated = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(payload.SessionId))
        {
            project.SessionId = payload.SessionId;
        }

        string eventType = (payload.EventType ?? string.Empty).Trim();
        if (eventType.Equals("PreToolUse", StringComparison.OrdinalIgnoreCase))
        {
            StopSettleTimer(project.ProjectName);
            project.IsLoading = true;
            project.CurrentAction = FormatToolAction(payload.ToolName);
        }
        else if (eventType.Equals("PostToolUse", StringComparison.OrdinalIgnoreCase))
        {
            project.CurrentAction = FormatCompletedToolAction(payload.ToolName);
            ScheduleSettleToIdle(project);
        }
        else if (eventType.Equals("SessionStart", StringComparison.OrdinalIgnoreCase))
        {
            StopSettleTimer(project.ProjectName);
            project.IsLoading = false;
            project.CurrentAction = "Session ready";
        }
        else if (eventType.Equals("Stop", StringComparison.OrdinalIgnoreCase) ||
                 eventType.Equals("SessionEnd", StringComparison.OrdinalIgnoreCase))
        {
            StopSettleTimer(project.ProjectName);
            project.IsLoading = false;
            project.CurrentAction = "Ready";
        }
        else
        {
            project.CurrentAction = FormatToolAction(payload.ToolName);
        }

        EnsureStaleTimerState();
        StateChanged?.Invoke();
    }

    private void ScheduleSettleToIdle(AntigravityProjectStatus project)
    {
        if (!_settleTimers.TryGetValue(project.ProjectName, out DispatcherTimer? timer))
        {
            timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(700)
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                project.IsLoading = false;
                if (project.TotalSteps > 0)
                {
                    project.CurrentAction = $"{project.CompletedSteps}/{project.TotalSteps} steps";
                }
                else
                {
                    project.CurrentAction = "Ready";
                }
                StateChanged?.Invoke();
            };
            _settleTimers[project.ProjectName] = timer;
        }

        timer.Stop();
        timer.Start();
    }

    private void StopSettleTimer(string projectName)
    {
        if (_settleTimers.TryGetValue(projectName, out DispatcherTimer? timer))
        {
            timer.Stop();
        }
    }

    private void StartBrainArtifactWatcher()
    {
        string brainDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".gemini",
            "antigravity",
            "brain");

        if (!Directory.Exists(brainDir))
        {
            return;
        }

        try
        {
            // Seed any recently active task/plan markdown files from the last 15 minutes.
            DateTime cutoff = DateTime.UtcNow - StaleSessionTimeout;
            foreach (string file in Directory.EnumerateFiles(brainDir, "*.md", SearchOption.AllDirectories))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) >= cutoff && IsChecklistArtifact(file))
                    {
                        ProcessBrainMarkdownFile(file);
                    }
                }
                catch { }
            }

            _brainWatcher = new FileSystemWatcher(brainDir, "*.md")
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.Size,
                EnableRaisingEvents = true
            };

            _brainWatcher.Changed += OnBrainFileEvent;
            _brainWatcher.Created += OnBrainFileEvent;
            _brainWatcher.Renamed += OnBrainFileRenamed;
        }
        catch (Exception ex)
        {
            LogDiagnostic($"Brain FileSystemWatcher failed: {ex.Message}");
        }
    }

    private void OnBrainFileEvent(object sender, FileSystemEventArgs e) => ScheduleMarkdownDebounce(e.FullPath);
    private void OnBrainFileRenamed(object sender, RenamedEventArgs e) => ScheduleMarkdownDebounce(e.FullPath);

    private void ScheduleMarkdownDebounce(string filePath)
    {
        if (_cts.IsCancellationRequested || !IsChecklistArtifact(filePath)) return;

        _dispatcher.BeginInvoke(() =>
        {
            if (_cts.IsCancellationRequested) return;

            if (!_debounceTimers.TryGetValue(filePath, out DispatcherTimer? timer))
            {
                timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
                {
                    Interval = TimeSpan.FromMilliseconds(250)
                };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    _ = Task.Run(() =>
                    {
                        var parsed = ParseMarkdownSteps(filePath);
                        if (parsed is { } counts && counts.Total > 0)
                        {
                            _dispatcher.BeginInvoke(() => ApplyParsedArtifactSteps(filePath, counts.Completed, counts.InProgress, counts.Total));
                        }
                    });
                };
                _debounceTimers[filePath] = timer;
            }

            timer.Stop();
            timer.Start();
        });
    }

    private void ProcessBrainMarkdownFile(string filePath)
    {
        var parsed = ParseMarkdownSteps(filePath);
        if (parsed is { } counts && counts.Total > 0)
        {
            _dispatcher.BeginInvoke(() => ApplyParsedArtifactSteps(filePath, counts.Completed, counts.InProgress, counts.Total));
        }
    }

    private void ApplyParsedArtifactSteps(string filePath, int completed, int inProgress, int total)
    {
        string? sessionUuid = ExtractBrainSessionUuid(filePath);
        AntigravityProjectStatus? target = null;

        if (!string.IsNullOrEmpty(sessionUuid))
        {
            target = Projects.FirstOrDefault(p => string.Equals(p.SessionId, sessionUuid, StringComparison.OrdinalIgnoreCase));
        }

        target ??= Projects.OrderByDescending(p => p.LastUpdated).FirstOrDefault();

        if (target is null)
        {
            string fallbackName = !string.IsNullOrEmpty(sessionUuid) && sessionUuid.Length >= 8
                ? $"Agent {sessionUuid[..8]}"
                : "Antigravity";
            target = FindOrCreateProject(fallbackName, sessionUuid);
            target.CurrentAction = inProgress > 0 ? "Executing step..." : "Plan updated";
        }
        else if (string.IsNullOrEmpty(target.SessionId) && !string.IsNullOrEmpty(sessionUuid))
        {
            target.SessionId = sessionUuid;
        }

        target.CompletedSteps = completed;
        target.TotalSteps = total;
        target.LastUpdated = DateTime.UtcNow;

        if (total > 0 && completed >= total)
        {
            target.CurrentAction = "All steps done";
            if (!target.Celebrated100Percent)
            {
                target.Celebrated100Percent = true;
                ProjectCompletedAllSteps?.Invoke(target);
            }
        }
        else
        {
            target.Celebrated100Percent = false;
        }

        EnsureStaleTimerState();
        StateChanged?.Invoke();
    }

    private AntigravityProjectStatus FindOrCreateProject(string projectName, string? sessionId)
    {
        AntigravityProjectStatus? match = null;
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            match = Projects.FirstOrDefault(p => string.Equals(p.SessionId, sessionId, StringComparison.OrdinalIgnoreCase));
        }

        match ??= Projects.FirstOrDefault(p => string.Equals(p.ProjectName, projectName, StringComparison.OrdinalIgnoreCase));

        if (match is not null)
        {
            if (!string.IsNullOrWhiteSpace(projectName) && !string.Equals(match.ProjectName, projectName, StringComparison.Ordinal))
            {
                match.ProjectName = projectName;
            }
            return match;
        }

        var created = new AntigravityProjectStatus
        {
            ProjectName = projectName,
            SessionId = sessionId,
            LastUpdated = DateTime.UtcNow
        };
        Projects.Insert(0, created);
        return created;
    }

    private void OnStaleCleanupTick(object? sender, EventArgs e)
    {
        DateTime cutoff = DateTime.UtcNow - StaleSessionTimeout;
        bool removed = false;

        for (int i = Projects.Count - 1; i >= 0; i--)
        {
            if (Projects[i].LastUpdated < cutoff)
            {
                StopSettleTimer(Projects[i].ProjectName);
                Projects.RemoveAt(i);
                removed = true;
            }
        }

        EnsureStaleTimerState();
        if (removed)
        {
            StateChanged?.Invoke();
        }
    }

    private void EnsureStaleTimerState()
    {
        if (Projects.Count > 0 && !_staleCleanupTimer.IsEnabled)
        {
            _staleCleanupTimer.Start();
        }
        else if (Projects.Count == 0 && _staleCleanupTimer.IsEnabled)
        {
            _staleCleanupTimer.Stop();
        }
    }

    private static string ResolveProjectName(AntigravityHookPayload payload)
    {
        if (!string.IsNullOrWhiteSpace(payload.ProjectName))
        {
            return payload.ProjectName.Trim();
        }

        if (!string.IsNullOrWhiteSpace(payload.WorkspacePath))
        {
            string? leaf = Path.GetFileName(payload.WorkspacePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (!string.IsNullOrWhiteSpace(leaf)) return leaf;
        }

        return "Antigravity";
    }

    private static string FormatToolAction(string? toolName)
    {
        if (string.IsNullOrWhiteSpace(toolName)) return "Working...";
        string t = toolName.Trim();
        return t.ToLowerInvariant() switch
        {
            "run_command" or "bash" or "terminal" => "Running command...",
            "edit_file" or "write_file" or "replace_file_content" => "Editing file...",
            "read_file" or "view_file" => "Reading code...",
            "search_web" => "Searching web...",
            "invoke_subagent" => "Running subagent...",
            "browser" or "browser_subagent" => "Browsing web...",
            _ => $"{t}..."
        };
    }

    private static string FormatCompletedToolAction(string? toolName)
    {
        if (string.IsNullOrWhiteSpace(toolName)) return "Step updated";
        string t = toolName.Trim();
        return t.ToLowerInvariant() switch
        {
            "run_command" or "bash" or "terminal" => "Command finished",
            "edit_file" or "write_file" or "replace_file_content" => "File updated",
            "read_file" or "view_file" => "Analyzed file",
            _ => $"Done: {t}"
        };
    }

    private static bool IsChecklistArtifact(string filePath)
    {
        string name = Path.GetFileName(filePath);
        if (string.IsNullOrEmpty(name)) return false;
        return name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) &&
               !filePath.Contains(".system_generated", StringComparison.OrdinalIgnoreCase);
    }

    private static string? ExtractBrainSessionUuid(string filePath)
    {
        try
        {
            string brainRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".gemini",
                "antigravity",
                "brain");
            string relative = Path.GetRelativePath(brainRoot, filePath);
            string[] parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (parts.Length >= 2 && Guid.TryParse(parts[0], out _))
            {
                return parts[0];
            }
        }
        catch { }
        return null;
    }

    private static (int Completed, int InProgress, int Total)? ParseMarkdownSteps(string filePath)
    {
        try
        {
            if (!File.Exists(filePath)) return null;

            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);

            int completed = 0;
            int inProgress = 0;
            int remaining = 0;

            while (reader.ReadLine() is { } line)
            {
                if (CompletedCheckboxRegex().IsMatch(line)) completed++;
                else if (InProgressCheckboxRegex().IsMatch(line)) inProgress++;
                else if (RemainingCheckboxRegex().IsMatch(line)) remaining++;
            }

            int total = completed + inProgress + remaining;
            return total > 0 ? (completed, inProgress, total) : null;
        }
        catch
        {
            return null;
        }
    }

    private static void EnsureHookScriptExists()
    {
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "VeylitWindows");
            Directory.CreateDirectory(dir);
            string hookPath = Path.Combine(dir, "ag_hook.ps1");

            const string script = """
                $ErrorActionPreference = 'SilentlyContinue'
                try {
                    $raw = [Console]::In.ReadToEnd()
                    if ([string]::IsNullOrWhiteSpace($raw)) { exit 0 }
                    $in = $raw | ConvertFrom-Json

                    $cwd = if ($in.cwd) { $in.cwd } elseif ($in.workspace_roots -and $in.workspace_roots.Count -gt 0) { $in.workspace_roots[0] } else { '' }
                    $project = if ($in.projectName) { $in.projectName } elseif ($cwd) { Split-Path -Leaf $cwd } else { 'Antigravity' }
                    $eventType = if ($in.eventType) { $in.eventType } elseif ($in.hook_event_name) { $in.hook_event_name } else { 'PreToolUse' }
                    $toolName = if ($in.toolName) { $in.toolName } elseif ($in.tool_name) { $in.tool_name } else { '' }
                    $sessionId = if ($in.sessionId) { $in.sessionId } elseif ($in.session_id) { $in.session_id } else { $null }

                    $payload = @{
                        projectName   = $project
                        eventType     = $eventType
                        toolName      = $toolName
                        sessionId     = $sessionId
                        workspacePath = $cwd
                        timestamp     = [DateTime]::UtcNow.ToString('o')
                    } | ConvertTo-Json -Compress

                    $req = [System.Net.HttpWebRequest]::Create('http://127.0.0.1:48912/antigravity/')
                    $req.Method = 'POST'
                    $req.ContentType = 'application/json'
                    $req.Timeout = 150
                    $req.ReadWriteTimeout = 150
                    $bytes = [System.Text.Encoding]::UTF8.GetBytes($payload)
                    $req.ContentLength = $bytes.Length
                    $stream = $req.GetRequestStream()
                    $stream.Write($bytes, 0, $bytes.Length)
                    $stream.Close()
                    $resp = $req.GetResponse()
                    $resp.Close()
                } catch {
                    # Fail silently so Antigravity is never blocked if Veylit is closed.
                }
                exit 0
                """;

            File.WriteAllText(hookPath, script + Environment.NewLine, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch (Exception ex)
        {
            LogDiagnostic($"Failed writing ag_hook.ps1: {ex.Message}");
        }
    }

    private static void LogDiagnostic(string message)
    {
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "VeylitWindows");
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "storage.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] Bridge: {message}{Environment.NewLine}");
        }
        catch { }
    }

    [GeneratedRegex(@"^\s*[-*]\s*\[[xX]\]")]
    private static partial Regex CompletedCheckboxRegex();

    [GeneratedRegex(@"^\s*[-*]\s*\[/\]")]
    private static partial Regex InProgressCheckboxRegex();

    [GeneratedRegex(@"^\s*[-*]\s*\[\s\]")]
    private static partial Regex RemainingCheckboxRegex();

    public void Dispose()
    {
        _cts.Cancel();
        _staleCleanupTimer.Stop();

        foreach (var t in _settleTimers.Values) t.Stop();
        _settleTimers.Clear();

        foreach (var t in _debounceTimers.Values) t.Stop();
        _debounceTimers.Clear();

        if (_brainWatcher is not null)
        {
            _brainWatcher.EnableRaisingEvents = false;
            _brainWatcher.Dispose();
            _brainWatcher = null;
        }

        if (_listener is not null)
        {
            try { _listener.Stop(); } catch { }
            try { _listener.Close(); } catch { }
            _listener = null;
        }

        _cts.Dispose();
    }
}
