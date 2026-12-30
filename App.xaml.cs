using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Veylit.Services;
using Veylit.ViewModels;
using Veylit.Views;

namespace Veylit;

/// <summary>
/// Application entry point managing single-instance guard, dynamic accent theme,
/// MainWindow, and TrayIconService.
/// </summary>
public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private MainViewModel? _viewModel;
    private MainWindow? _mainWindow;
    private TrayIconService? _trayIconService;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, "Local\\VeylitWindowsDynamicIslandMutex", out _ownsMutex);
        if (!_ownsMutex)
        {
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            // A tray utility should log and carry on rather than vanish.
            ServiceLog.Error("App", "Unhandled UI exception", args.Exception);
            args.Handled = true;
        };

        _viewModel = new MainViewModel();
        ApplyAccentColor(_viewModel.SelectedAccentHex, animate: false);

        _viewModel.AccentHexChanged += hex => ApplyAccentColor(hex, animate: true);

        _trayIconService = new TrayIconService(_viewModel, Shutdown);
        _mainWindow = new MainWindow(_viewModel, (title, msg) => _trayIconService.ShowNotification(title, msg));

        MainWindow = _mainWindow;
        _mainWindow.Show();
    }

    public void ApplyAccentColor(string hex, bool animate)
    {
        Color target;
        try
        {
            target = (Color)ColorConverter.ConvertFromString(hex);
        }
        catch
        {
            target = Color.FromRgb(0x00, 0xD2, 0xFF);
        }

        Color full = Color.FromArgb(0xFF, target.R, target.G, target.B);
        Color transparent = Color.FromArgb(0x00, target.R, target.G, target.B);
        Color soft = Color.FromArgb(0x28, target.R, target.G, target.B);
        Color focusBorder = Color.FromArgb(0x88, target.R, target.G, target.B);
        Color rimGlow = Color.FromArgb(0x7A, target.R, target.G, target.B);
        Color whisperCenter = Color.FromArgb(0x1C, target.R, target.G, target.B);
        Color whisperMid = Color.FromArgb(0x0A, target.R, target.G, target.B);

        Resources["AccentColor"] = full;

        var duration = TimeSpan.FromMilliseconds(animate ? 240 : 0);
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };

        AnimateBrush(Resources["AccentBrush"] as SolidColorBrush, full, duration, ease, animate);
        AnimateBrush(Resources["AccentSoftBrush"] as SolidColorBrush, soft, duration, ease, animate);
        AnimateBrush(Resources["AccentFocusBorderBrush"] as SolidColorBrush, focusBorder, duration, ease, animate);

        if (Resources["BottomGlowLineBrush"] is LinearGradientBrush lineBrush && lineBrush.GradientStops.Count >= 4)
        {
            AnimateStop(lineBrush.GradientStops[0], transparent, duration, ease, animate);
            AnimateStop(lineBrush.GradientStops[1], rimGlow, duration, ease, animate);
            AnimateStop(lineBrush.GradientStops[2], rimGlow, duration, ease, animate);
            AnimateStop(lineBrush.GradientStops[3], transparent, duration, ease, animate);
        }

        if (Resources["BottomGlowWashBrush"] is RadialGradientBrush washBrush && washBrush.GradientStops.Count >= 3)
        {
            AnimateStop(washBrush.GradientStops[0], whisperCenter, duration, ease, animate);
            AnimateStop(washBrush.GradientStops[1], whisperMid, duration, ease, animate);
            AnimateStop(washBrush.GradientStops[2], transparent, duration, ease, animate);
        }
    }

    private static void AnimateStop(GradientStop stop, Color target, TimeSpan duration, IEasingFunction ease, bool animate)
    {
        if (stop.IsFrozen) return;
        if (!animate)
        {
            stop.BeginAnimation(GradientStop.ColorProperty, null);
            stop.Color = target;
        }
        else
        {
            stop.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(target, duration) { EasingFunction = ease });
        }
    }

    private static void AnimateBrush(SolidColorBrush? brush, Color target, TimeSpan duration, IEasingFunction ease, bool animate)
    {
        if (brush is null || brush.IsFrozen) return;
        if (!animate)
        {
            brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            brush.Color = target;
        }
        else
        {
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(target, duration) { EasingFunction = ease });
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _viewModel?.FlushSave();
        _trayIconService?.Dispose();
        _viewModel?.Dispose();
        if (_ownsMutex)
        {
            _singleInstanceMutex?.ReleaseMutex();
        }
        _singleInstanceMutex?.Dispose();

        base.OnExit(e);
    }
}
