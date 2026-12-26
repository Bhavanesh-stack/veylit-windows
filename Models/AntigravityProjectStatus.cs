using Veylit.ViewModels;

namespace Veylit.Models;

/// <summary>
/// Live status model for a Google Antigravity workspace/session tracked by Veylit.
/// </summary>
public sealed class AntigravityProjectStatus : ObservableObject
{
    private string _projectName = string.Empty;
    private string? _sessionId;
    private bool _isLoading;
    private string _currentAction = "Idle";
    private int _completedSteps;
    private int _totalSteps;
    private DateTime _lastUpdated = DateTime.UtcNow;

    internal bool Celebrated100Percent { get; set; }

    public required string ProjectName
    {
        get => _projectName;
        set => SetProperty(ref _projectName, value);
    }

    public string? SessionId
    {
        get => _sessionId;
        set => SetProperty(ref _sessionId, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            if (SetProperty(ref _isLoading, value))
            {
                OnPropertyChanged(nameof(ProgressRatio));
            }
        }
    }

    public string CurrentAction
    {
        get => _currentAction;
        set => SetProperty(ref _currentAction, value);
    }

    public int CompletedSteps
    {
        get => _completedSteps;
        set
        {
            if (SetProperty(ref _completedSteps, value))
            {
                OnPropertyChanged(nameof(StepRatioText));
                OnPropertyChanged(nameof(ProgressRatio));
            }
        }
    }

    public int TotalSteps
    {
        get => _totalSteps;
        set
        {
            if (SetProperty(ref _totalSteps, value))
            {
                OnPropertyChanged(nameof(StepRatioText));
                OnPropertyChanged(nameof(ProgressRatio));
                OnPropertyChanged(nameof(HasSteps));
            }
        }
    }

    public DateTime LastUpdated
    {
        get => _lastUpdated;
        set => SetProperty(ref _lastUpdated, value);
    }

    public bool HasSteps => _totalSteps > 0;

    public string StepRatioText => _totalSteps > 0 ? $"{_completedSteps}/{_totalSteps}" : string.Empty;

    public double ProgressRatio => _totalSteps > 0
        ? Math.Clamp((double)_completedSteps / _totalSteps, 0.0, 1.0)
        : (_isLoading ? 0.35 : 0.0);
}

/// <summary>
/// JSON POST payload sent by ag_hook.ps1 to http://127.0.0.1:48912/antigravity/.
/// </summary>
public sealed class AntigravityHookPayload
{
    public string? ProjectName { get; set; }
    public string? EventType { get; set; }
    public string? ToolName { get; set; }
    public string? Timestamp { get; set; }
    public string? SessionId { get; set; }
    public string? WorkspacePath { get; set; }
}
