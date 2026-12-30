using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;

namespace Veylit.Services;

/// <summary>
/// Event-driven WinRT GlobalSystemMediaTransportControls (SMTC) client with diagnostic logging,
/// live timeline interpolation, click/drag scrubbing, and strict zero-idle-CPU cutoff.
/// </summary>
public sealed class MediaSessionService : IDisposable
{
    private const string LogTag = "MediaSessionService";

    private readonly Dispatcher _dispatcher;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly DispatcherTimer _timelineTimer;

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _currentSession;
    private bool _initialized;
    private bool _disposed;
    private string _lastArtworkKey = string.Empty;
    private string _lastLoggedTrackKey = string.Empty;

    private TimeSpan _timelineStart;
    private TimeSpan _timelineEnd;
    private TimeSpan _timelinePosition;
    private DateTimeOffset _timelineLastUpdated;
    private bool _isExpandedVisible;
    private bool _isScrubbing;

    public bool HasSession { get; private set; }
    public bool IsPlaying { get; private set; }
    public string TrackTitle { get; private set; } = "Nothing Playing";
    public string ArtistName { get; private set; } = "Play music in Spotify or browser";
    public BitmapSource? AlbumArt { get; private set; }

    public string ElapsedText { get; private set; } = "0:00";
    public string RemainingText { get; private set; } = "-0:00";
    public double PlaybackProgress { get; private set; }
    public bool CanSeek { get; private set; }
    public bool IsLiveStream { get; private set; }

    public event Action? MediaStateChanged;
    public event Action? TimelineTicked;

    public MediaSessionService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;

        _timelineTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _timelineTimer.Tick += (_, _) =>
        {
            if (!_isScrubbing)
            {
                ComputeInterpolatedTimeline();
                TimelineTicked?.Invoke();
            }
        };
    }

    /// <summary>
    /// Initializes WinRT SMTC asynchronously (called from Window.Loaded; never blocks UI thread).
    /// </summary>
    public async Task InitializeAsync()
    {
        if (_initialized || _disposed) return;
        _initialized = true;

        try
        {
            ServiceLog.Info(LogTag, "Requesting GlobalSystemMediaTransportControlsSessionManager...");
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_disposed) return;

            _manager = manager;
            _manager.CurrentSessionChanged += OnCurrentSessionChanged;
            _manager.SessionsChanged += OnSessionsChanged;

            var sessions = _manager.GetSessions();
            var initial = _manager.GetCurrentSession() ?? FindBestFallbackSession(sessions);
            ServiceLog.Info(LogTag, $"SMTC initialized. Active sessions={sessions.Count}, selected='{initial?.SourceAppUserModelId ?? "<none>"}'.");

            AttachSession(initial);
            await RefreshMediaAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ServiceLog.Error(LogTag, "InitializeAsync failed", ex);
        }
    }

    private static GlobalSystemMediaTransportControlsSession? FindBestFallbackSession(
        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions)
    {
        foreach (var s in sessions)
        {
            try
            {
                if (s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                {
                    return s;
                }
            }
            catch { }
        }
        return sessions.FirstOrDefault();
    }

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        if (_disposed) return;
        try
        {
            var next = sender.GetCurrentSession() ?? FindBestFallbackSession(sender.GetSessions());
            ServiceLog.Info(LogTag, $"CurrentSessionChanged -> '{next?.SourceAppUserModelId ?? "<none>"}'");
            AttachSession(next);
            _ = RefreshMediaAsync();
        }
        catch (Exception ex)
        {
            ServiceLog.Error(LogTag, "OnCurrentSessionChanged failed", ex);
        }
    }

    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
    {
        if (_disposed) return;
        try
        {
            var sessions = sender.GetSessions();
            var next = sender.GetCurrentSession() ?? FindBestFallbackSession(sessions);
            ServiceLog.Info(LogTag, $"SessionsChanged (count={sessions.Count}) -> '{next?.SourceAppUserModelId ?? "<none>"}'");
            AttachSession(next);
            _ = RefreshMediaAsync();
        }
        catch (Exception ex)
        {
            ServiceLog.Error(LogTag, "OnSessionsChanged failed", ex);
        }
    }

    private void AttachSession(GlobalSystemMediaTransportControlsSession? nextSession)
    {
        if (ReferenceEquals(_currentSession, nextSession)) return;

        if (_currentSession is not null)
        {
            try
            {
                _currentSession.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                _currentSession.PlaybackInfoChanged -= OnPlaybackInfoChanged;
                _currentSession.TimelinePropertiesChanged -= OnTimelinePropertiesChanged;
            }
            catch (Exception ex)
            {
                ServiceLog.Error(LogTag, "Detach old session events failed", ex);
            }
        }

        _currentSession = nextSession;

        if (_currentSession is not null)
        {
            try
            {
                _currentSession.MediaPropertiesChanged += OnMediaPropertiesChanged;
                _currentSession.PlaybackInfoChanged += OnPlaybackInfoChanged;
                _currentSession.TimelinePropertiesChanged += OnTimelinePropertiesChanged;
                ServiceLog.Info(LogTag, $"Attached SMTC session: SourceAppUserModelId='{_currentSession.SourceAppUserModelId}'");
            }
            catch (Exception ex)
            {
                ServiceLog.Error(LogTag, "Attach session events failed", ex);
            }
        }
    }

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
    {
        if (_disposed) return;
        _lastArtworkKey = string.Empty; // players often deliver the new cover after the new title
        _ = RefreshMediaAsync();
    }

    private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
    {
        if (!_disposed) _ = RefreshMediaAsync();
    }

    private void OnTimelinePropertiesChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args)
    {
        if (_disposed) return;
        try
        {
            var timeline = sender.GetTimelineProperties();
            _ = GetUiDispatcher().InvokeAsync(() =>
            {
                if (_disposed || !ReferenceEquals(_currentSession, sender)) return;
                ApplyTimelineSnapshot(timeline);
                if (!_isScrubbing)
                {
                    ComputeInterpolatedTimeline();
                    TimelineTicked?.Invoke();
                }
                UpdateTimelineTimerState();
            });
        }
        catch (Exception ex)
        {
            ServiceLog.Error(LogTag, "OnTimelinePropertiesChanged failed", ex);
        }
    }

    private async Task RefreshMediaAsync()
    {
        if (_disposed) return;
        await _refreshGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var session = _currentSession;
            if (session is null)
            {
                _lastLoggedTrackKey = string.Empty;
                await GetUiDispatcher().InvokeAsync(() =>
                {
                    HasSession = false;
                    IsPlaying = false;
                    TrackTitle = "Nothing Playing";
                    ArtistName = "Play music in Spotify or browser";
                    AlbumArt = null;
                    _lastArtworkKey = string.Empty;
                    ResetTimelineState();
                    UpdateTimelineTimerState();
                    MediaStateChanged?.Invoke();
                });
                return;
            }

            var playback = session.GetPlaybackInfo();
            bool isPlaying = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            GlobalSystemMediaTransportControlsSessionTimelineProperties? timeline = null;
            try { timeline = session.GetTimelineProperties(); } catch (Exception ex) { ServiceLog.Error(LogTag, "GetTimelineProperties", ex); }

            string title = "Unknown Track";
            string artist = "Unknown Artist";
            BitmapSource? artwork = AlbumArt;

            try
            {
                var props = await session.TryGetMediaPropertiesAsync();
                if (props is not null)
                {
                    if (!string.IsNullOrWhiteSpace(props.Title)) title = props.Title.Trim();
                    if (!string.IsNullOrWhiteSpace(props.Artist)) artist = props.Artist.Trim();
                    else if (!string.IsNullOrWhiteSpace(props.AlbumTitle)) artist = props.AlbumTitle.Trim();

                    string artworkKey = $"{session.SourceAppUserModelId}|{title}|{artist}";
                    if (!string.Equals(artworkKey, _lastArtworkKey, StringComparison.Ordinal) || artwork is null)
                    {
                        artwork = props.Thumbnail is not null
                            ? await LoadFrozenThumbnailAsync(props.Thumbnail).ConfigureAwait(false)
                            : null;
                        _lastArtworkKey = artworkKey;
                    }
                }
            }
            catch (Exception ex)
            {
                ServiceLog.Error(LogTag, $"TryGetMediaPropertiesAsync failed for '{session.SourceAppUserModelId}'", ex);
            }

            if (_disposed) return;

            string logKey = $"{session.SourceAppUserModelId}|{title}|{isPlaying}";
            if (!string.Equals(logKey, _lastLoggedTrackKey, StringComparison.Ordinal))
            {
                _lastLoggedTrackKey = logKey;
                ServiceLog.Info(LogTag, $"Session update: app='{session.SourceAppUserModelId}', title='{title}', artist='{artist}', playing={isPlaying}");
            }

            await GetUiDispatcher().InvokeAsync(() =>
            {
                HasSession = true;
                IsPlaying = isPlaying;
                TrackTitle = title;
                ArtistName = artist;
                AlbumArt = artwork;
                if (timeline is not null)
                {
                    ApplyTimelineSnapshot(timeline);
                }
                else
                {
                    ResetTimelineState();
                }

                if (!_isScrubbing)
                {
                    ComputeInterpolatedTimeline();
                }
                UpdateTimelineTimerState();
                MediaStateChanged?.Invoke();
            });
        }
        catch (Exception ex)
        {
            ServiceLog.Error(LogTag, "RefreshMediaAsync failed", ex);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    public void SetExpandedVisible(bool expanded)
    {
        if (_isExpandedVisible == expanded) return;
        _isExpandedVisible = expanded;
        if (expanded && HasSession && !_isScrubbing)
        {
            ComputeInterpolatedTimeline();
            TimelineTicked?.Invoke();
        }
        UpdateTimelineTimerState();
    }

    public void BeginScrubbing()
    {
        _isScrubbing = true;
        UpdateTimelineTimerState();
    }

    public void PreviewScrub(double progressRatio)
    {
        if (!HasSession || IsLiveStream || !CanSeek) return;

        double clamped = Math.Clamp(progressRatio, 0.0, 1.0);
        TimeSpan duration = _timelineEnd - _timelineStart;
        TimeSpan previewPos = _timelineStart + TimeSpan.FromTicks((long)(duration.Ticks * clamped));

        UpdateFormattedTimeline(previewPos, duration);
        TimelineTicked?.Invoke();
    }

    public async Task CommitScrubAsync(double progressRatio)
    {
        double clamped = Math.Clamp(progressRatio, 0.0, 1.0);
        try
        {
            if (_currentSession is { } session && !IsLiveStream && CanSeek)
            {
                TimeSpan duration = _timelineEnd - _timelineStart;
                if (duration > TimeSpan.Zero)
                {
                    TimeSpan target = _timelineStart + TimeSpan.FromTicks((long)(duration.Ticks * clamped));
                    _timelinePosition = target;
                    _timelineLastUpdated = DateTimeOffset.UtcNow;
                    UpdateFormattedTimeline(target, duration);
                    TimelineTicked?.Invoke();

                    await session.TryChangePlaybackPositionAsync(target.Ticks).AsTask().ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex)
        {
            ServiceLog.Error(LogTag, "TryChangePlaybackPositionAsync failed", ex);
        }
        finally
        {
            await GetUiDispatcher().InvokeAsync(() =>
            {
                _isScrubbing = false;
                UpdateTimelineTimerState();
            });
        }
    }

    private void ApplyTimelineSnapshot(GlobalSystemMediaTransportControlsSessionTimelineProperties timeline)
    {
        _timelineStart = timeline.StartTime < TimeSpan.Zero ? TimeSpan.Zero : timeline.StartTime;
        _timelineEnd = timeline.EndTime;
        _timelinePosition = timeline.Position;
        _timelineLastUpdated = timeline.LastUpdatedTime;
    }

    private void ResetTimelineState()
    {
        _timelineStart = TimeSpan.Zero;
        _timelineEnd = TimeSpan.Zero;
        _timelinePosition = TimeSpan.Zero;
        _timelineLastUpdated = DateTimeOffset.MinValue;
        IsLiveStream = false;
        CanSeek = false;
        ElapsedText = "0:00";
        RemainingText = "-0:00";
        PlaybackProgress = 0.0;
    }

    private void ComputeInterpolatedTimeline()
    {
        if (!HasSession)
        {
            ResetTimelineState();
            return;
        }

        TimeSpan duration = _timelineEnd - _timelineStart;
        if (_timelineEnd <= TimeSpan.Zero || duration <= TimeSpan.Zero)
        {
            IsLiveStream = true;
            CanSeek = false;
            ElapsedText = string.Empty;
            RemainingText = "LIVE";
            PlaybackProgress = 0.0;
            return;
        }

        IsLiveStream = false;
        CanSeek = true;

        TimeSpan pos = _timelinePosition;
        if (IsPlaying && _timelineLastUpdated > DateTimeOffset.UnixEpoch)
        {
            TimeSpan elapsedSinceUpdate = DateTimeOffset.UtcNow - _timelineLastUpdated;
            if (elapsedSinceUpdate > TimeSpan.Zero && elapsedSinceUpdate < TimeSpan.FromHours(12))
            {
                pos += elapsedSinceUpdate;
            }
        }

        if (pos < _timelineStart) pos = _timelineStart;
        if (pos > _timelineEnd) pos = _timelineEnd;

        UpdateFormattedTimeline(pos, duration);
    }

    private void UpdateFormattedTimeline(TimeSpan position, TimeSpan duration)
    {
        TimeSpan elapsed = position - _timelineStart;
        if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;

        TimeSpan remaining = _timelineEnd - position;
        if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;

        ElapsedText = FormatTimeSpan(elapsed);
        RemainingText = "-" + FormatTimeSpan(remaining);
        PlaybackProgress = duration.TotalSeconds > 0
            ? Math.Clamp(elapsed.TotalSeconds / duration.TotalSeconds, 0.0, 1.0)
            : 0.0;
    }

    private void UpdateTimelineTimerState()
    {
        bool shouldTick = !_disposed && IsPlaying && _isExpandedVisible && !_isScrubbing && !IsLiveStream && CanSeek;
        if (shouldTick && !_timelineTimer.IsEnabled)
        {
            _timelineTimer.Start();
        }
        else if (!shouldTick && _timelineTimer.IsEnabled)
        {
            _timelineTimer.Stop();
        }
    }

    private static string FormatTimeSpan(TimeSpan ts)
    {
        int totalSeconds = (int)Math.Max(0, ts.TotalSeconds);
        int hours = totalSeconds / 3600;
        int minutes = (totalSeconds % 3600) / 60;
        int seconds = totalSeconds % 60;
        return hours > 0
            ? $"{hours}:{minutes:D2}:{seconds:D2}"
            : $"{minutes}:{seconds:D2}";
    }

    private static async Task<BitmapSource?> LoadFrozenThumbnailAsync(Windows.Storage.Streams.IRandomAccessStreamReference thumbRef)
    {
        try
        {
            using var winrtStream = await thumbRef.OpenReadAsync();
            using var netStream = winrtStream.AsStreamForRead();
            using var ms = new MemoryStream();
            await netStream.CopyToAsync(ms).ConfigureAwait(false);
            ms.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 116;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex)
        {
            ServiceLog.Error(LogTag, "LoadFrozenThumbnailAsync failed", ex);
            return null;
        }
    }

    private Dispatcher GetUiDispatcher() => Application.Current?.Dispatcher ?? _dispatcher;

    public async Task TogglePlayPauseAsync()
    {
        var session = _currentSession;
        if (session is null) return;
        try { await session.TryTogglePlayPauseAsync(); }
        catch (Exception ex) { ServiceLog.Error(LogTag, "TryTogglePlayPauseAsync failed", ex); }
    }

    public async Task PreviousAsync()
    {
        var session = _currentSession;
        if (session is null) return;
        try { await session.TrySkipPreviousAsync(); }
        catch (Exception ex) { ServiceLog.Error(LogTag, "TrySkipPreviousAsync failed", ex); }
    }

    public async Task NextAsync()
    {
        var session = _currentSession;
        if (session is null) return;
        try { await session.TrySkipNextAsync(); }
        catch (Exception ex) { ServiceLog.Error(LogTag, "TrySkipNextAsync failed", ex); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timelineTimer.Stop();

        if (_manager is not null)
        {
            try
            {
                _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
                _manager.SessionsChanged -= OnSessionsChanged;
            }
            catch { }
            _manager = null;
        }

        AttachSession(null);
        _refreshGate.Dispose();
    }
}
