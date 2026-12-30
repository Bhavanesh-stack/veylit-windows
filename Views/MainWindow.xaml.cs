using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using Veylit.Interop;
using Veylit.Models;
using Veylit.Services;
using Veylit.ViewModels;

namespace Veylit.Views;

/// <summary>
/// Fixed 540x240 transparent, topmost, tool-window shell hosting the Dynamic Island pill.
/// Supports Edge-Peek auto-hide, horizontal drag repositioning, WinEvent fullscreen hide,
/// global summon/privacy hotkeys, and per-pixel alpha click-through outside the pill.
/// </summary>
public partial class MainWindow : Window
{
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int HotKeyPrivacyId = 9001;
    private const int HotKeySummonId = 9002;

    private readonly MainViewModel _viewModel;
    private readonly Action<string, string>? _showTrayNotification;

    private IntPtr _hwnd;
    private IntPtr _previousForegroundHwnd;
    private HwndSource? _hwndSource;
    private FullscreenMonitorService? _fullscreenMonitor;
    private bool _privacyHotKeyRegistered;
    private bool _summonHotKeyRegistered;

    // Horizontal drag & focus grace state
    private bool _isPotentialDrag;
    private bool _isDragging;
    private NativeMethods.POINT _dragStartScreenPx;
    private double _dragStartWindowLeft;
    private DateTime _ignoreDeactivateUntilUtc = DateTime.MinValue;
    private bool _isScrubbingMedia;

    public MainWindow(MainViewModel viewModel, Action<string, string>? showTrayNotification = null)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _showTrayNotification = showTrayNotification;
        DataContext = _viewModel;

        _viewModel.EffectiveVisibilityChanged += OnEffectiveVisibilityChanged;
        _viewModel.ScreenSharePrivacyChanged += OnScreenSharePrivacyChanged;
        _viewModel.SummonHotkeyChanged += OnSummonHotkeyChanged;
        _viewModel.PositionResetRequested += PositionAtTopWithOffset;
        _viewModel.ExpandedRequested += OnExpandedRequested;
        _viewModel.CollapsedRequested += OnCollapsedRequested;

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        Closing += (_, _) => _viewModel.FlushSave();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.ApplyToolWindowStyle(_hwnd);
        NativeMethods.SetScreenSharePrivacy(_hwnd, _viewModel.IsPrivacyMode);

        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);

        _privacyHotKeyRegistered = NativeMethods.RegisterHotKey(
            _hwnd,
            HotKeyPrivacyId,
            NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT,
            NativeMethods.VK_H);

        RegisterSummonHotkeyWithFallback(_viewModel.SummonHotkey, notifyOnFallback: true);

        _fullscreenMonitor = new FullscreenMonitorService(_hwnd, Dispatcher);
        _fullscreenMonitor.FullscreenChanged += isFs => _viewModel.SetFullscreenHidden(isFs);
        _fullscreenMonitor.EvaluateForegroundWindow();

        PositionAtTopWithOffset();
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.FlushSave();

        if (_hwnd != IntPtr.Zero)
        {
            if (_privacyHotKeyRegistered)
            {
                NativeMethods.UnregisterHotKey(_hwnd, HotKeyPrivacyId);
                _privacyHotKeyRegistered = false;
            }
            if (_summonHotKeyRegistered)
            {
                NativeMethods.UnregisterHotKey(_hwnd, HotKeySummonId);
                _summonHotKeyRegistered = false;
            }
        }

        _fullscreenMonitor?.Dispose();
        _fullscreenMonitor = null;

        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _viewModel.EffectiveVisibilityChanged -= OnEffectiveVisibilityChanged;
        _viewModel.ScreenSharePrivacyChanged -= OnScreenSharePrivacyChanged;
        _viewModel.SummonHotkeyChanged -= OnSummonHotkeyChanged;
        _viewModel.PositionResetRequested -= PositionAtTopWithOffset;
        _viewModel.ExpandedRequested -= OnExpandedRequested;
        _viewModel.CollapsedRequested -= OnCollapsedRequested;
        _hwndSource?.RemoveHook(WndProc);

        base.OnClosed(e);
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        await _viewModel.InitializeServicesAsync();

        _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
            NativeMethods.TrimWorkingSet();
        });
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_MOUSEACTIVATE && !IsActive)
        {
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg != IntPtr.Zero && fg != _hwnd)
            {
                _previousForegroundHwnd = fg;
            }
        }
        else if (msg == NativeMethods.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (id == HotKeyPrivacyId)
            {
                _viewModel.TogglePrivacyMode();
                handled = true;
            }
            else if (id == HotKeySummonId)
            {
                _viewModel.HandleSummonHotkey();
                handled = true;
            }
        }

        return IntPtr.Zero;
    }

    private void OnSummonHotkeyChanged(SummonHotkeyOption option)
    {
        if (_hwnd != IntPtr.Zero)
        {
            RegisterSummonHotkeyWithFallback(option, notifyOnFallback: true);
        }
    }

    private void RegisterSummonHotkeyWithFallback(SummonHotkeyOption requested, bool notifyOnFallback)
    {
        if (_summonHotKeyRegistered && _hwnd != IntPtr.Zero)
        {
            NativeMethods.UnregisterHotKey(_hwnd, HotKeySummonId);
            _summonHotKeyRegistered = false;
        }

        if (requested == SummonHotkeyOption.Disabled || _hwnd == IntPtr.Zero)
        {
            return;
        }

        if (TryRegisterHotkey(requested))
        {
            _summonHotKeyRegistered = true;
            return;
        }

        // Automatic fallback if requested shortcut is already claimed by another app
        SummonHotkeyOption[] fallbacks =
        [
            SummonHotkeyOption.CtrlShiftV,
            SummonHotkeyOption.CtrlAltSpace,
            SummonHotkeyOption.AltSpace
        ];

        foreach (var candidate in fallbacks)
        {
            if (candidate == requested) continue;
            if (TryRegisterHotkey(candidate))
            {
                _summonHotKeyRegistered = true;
                _viewModel.UpdateSummonHotkeyFromFallback(candidate);
                if (notifyOnFallback)
                {
                    _showTrayNotification?.Invoke(
                        "Veylit Shortcut",
                        $"{FormatHotkey(requested)} is already in use. Switched summon hotkey to {FormatHotkey(candidate)}.");
                }
                return;
            }
        }

        _viewModel.UpdateSummonHotkeyFromFallback(SummonHotkeyOption.Disabled);
        if (notifyOnFallback)
        {
            _showTrayNotification?.Invoke(
                "Veylit Shortcut",
                $"{FormatHotkey(requested)} and fallback shortcuts are unavailable.");
        }
    }

    private bool TryRegisterHotkey(SummonHotkeyOption option)
    {
        (uint mods, uint vk) = option switch
        {
            SummonHotkeyOption.CtrlShiftV => (NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT, NativeMethods.VK_V),
            SummonHotkeyOption.AltSpace => (NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT, NativeMethods.VK_SPACE),
            SummonHotkeyOption.CtrlAltSpace => (NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT, NativeMethods.VK_SPACE),
            _ => (0u, 0u)
        };

        return mods != 0 && NativeMethods.RegisterHotKey(_hwnd, HotKeySummonId, mods, vk);
    }

    private static string FormatHotkey(SummonHotkeyOption option) => option switch
    {
        SummonHotkeyOption.CtrlShiftV => "Ctrl+Shift+V",
        SummonHotkeyOption.AltSpace => "Alt+Space",
        SummonHotkeyOption.CtrlAltSpace => "Ctrl+Alt+Space",
        _ => "Disabled"
    };

    private static double GetCenteredLeft()
    {
        double screenWidthDips = SystemParameters.PrimaryScreenWidth;
        return Math.Round((screenWidthDips - IslandMetrics.WindowWidth) / 2.0);
    }

    private static double ClampLeft(double left)
    {
        double maxLeft = Math.Max(0, SystemParameters.PrimaryScreenWidth - IslandMetrics.WindowWidth);
        return Math.Clamp(Math.Round(left), 0, maxLeft);
    }

    private void PositionAtTopWithOffset()
    {
        Left = ClampLeft(GetCenteredLeft() + _viewModel.WindowLeftOffset);
        Top = IslandMetrics.WindowTop;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            PositionAtTopWithOffset();
            _fullscreenMonitor?.EvaluateForegroundWindow();
        });
    }

    private void OnEffectiveVisibilityChanged(bool visible)
    {
        if (visible)
        {
            PositionAtTopWithOffset();
            Show();
        }
        else
        {
            Hide();
        }
    }

    private void OnScreenSharePrivacyChanged(bool enabled)
    {
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetScreenSharePrivacy(_hwnd, enabled);
        }
    }

    private void OnExpandedRequested()
    {
        _ignoreDeactivateUntilUtc = DateTime.UtcNow.AddMilliseconds(250);
        if (!IsActive)
        {
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg != IntPtr.Zero && fg != _hwnd)
            {
                _previousForegroundHwnd = fg;
            }
            NativeMethods.SetForegroundWindow(_hwnd);
            Activate();
        }
        Focus();
    }

    private void OnCollapsedRequested(bool restoreFocus)
    {
        if (restoreFocus && _previousForegroundHwnd != IntPtr.Zero && _previousForegroundHwnd != _hwnd)
        {
            NativeMethods.SetForegroundWindow(_previousForegroundHwnd);
        }
        _previousForegroundHwnd = IntPtr.Zero;
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            if (_viewModel.Mode != IslandMode.Expanded) _fullscreenMonitor?.Reevaluate();
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
            NativeMethods.TrimWorkingSet();
        });
    }

    private void IslandPill_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Notch geometry & clip are bound smoothly through NotchGeometryConverter.
    }

    private void IslandPill_MouseEnter(object sender, MouseEventArgs e)
    {
        _viewModel.OnPillMouseEnter();
    }

    private void IslandPill_MouseMove(object sender, MouseEventArgs e)
    {
        _viewModel.OnPillMouseMove(e.GetPosition(IslandPill), IslandPill.ActualWidth, IslandPill.ActualHeight);

        if (_isPotentialDrag && e.LeftButton == MouseButtonState.Pressed)
        {
            NativeMethods.GetCursorPos(out var currentPx);
            double dpiScaleX = VisualTreeHelper.GetDpi(this).DpiScaleX;
            if (dpiScaleX <= 0) dpiScaleX = 1.0;

            double dxDips = (currentPx.X - _dragStartScreenPx.X) / dpiScaleX;
            if (!_isDragging && Math.Abs(dxDips) > IslandMetrics.DragThresholdDips)
            {
                _isDragging = true;
                _viewModel.SetDragging(true);
                if (!IslandPill.IsMouseCaptured)
                {
                    IslandPill.CaptureMouse();
                }
            }

            if (_isDragging)
            {
                Left = ClampLeft(_dragStartWindowLeft + dxDips);
            }
        }
    }

    private void IslandPill_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_isDragging)
        {
            _viewModel.OnPillMouseLeave();
        }
    }

    private void IslandPill_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_viewModel.Mode != IslandMode.Expanded)
        {
            _viewModel.OnPillMouseWheel(e.Delta);
            e.Handled = true;
        }
    }

    private void IslandPill_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel.Mode == IslandMode.Expanded) return;
        if (e.OriginalSource is DependencyObject source && FindAncestor<ButtonBase>(source) is not null)
        {
            return;
        }

        _isPotentialDrag = true;
        _isDragging = false;
        NativeMethods.GetCursorPos(out _dragStartScreenPx);
        _dragStartWindowLeft = Left;
    }

    private void IslandPill_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (IslandPill.IsMouseCaptured)
        {
            IslandPill.ReleaseMouseCapture();
        }

        if (_isDragging)
        {
            _isDragging = false;
            _isPotentialDrag = false;
            _viewModel.CommitWindowLeftOffset(Left - GetCenteredLeft());
            _viewModel.SetDragging(false);
            e.Handled = true;
            return;
        }

        _isPotentialDrag = false;
        if (_viewModel.Mode != IslandMode.Expanded)
        {
            _viewModel.OnPillClick();
            e.Handled = true;
        }
    }

    private void EdgePeekHitCushion_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel.Mode != IslandMode.Expanded)
        {
            _viewModel.OnPillClick();
            e.Handled = true;
        }
    }

    private void PillOrCushion_TouchUp(object sender, TouchEventArgs e)
    {
        if (_viewModel.Mode != IslandMode.Expanded && !_isDragging)
        {
            _isPotentialDrag = false;
            _viewModel.OnPillClick();
            e.Handled = true;
        }
    }

    private void IslandPill_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_isDragging)
        {
            _isDragging = false;
            _viewModel.CommitWindowLeftOffset(Left - GetCenteredLeft());
            _viewModel.SetDragging(false);
        }
        _isPotentialDrag = false;
    }

    private static T? FindAncestor<T>(DependencyObject current) where T : DependencyObject
    {
        DependencyObject? node = current;
        while (node is not null)
        {
            if (node is T match) return match;
            node = VisualTreeHelper.GetParent(node);
        }
        return null;
    }

    private void AddTaskTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _viewModel.AddTaskFromInput();
            e.Handled = true;
        }
    }

    private void LinkInputTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _viewModel.AddLinkFromInputs();
            e.Handled = true;
        }
    }

    private void LinkPill_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            (FindAncestor<ButtonBase>(source) is not null || FindAncestor<TextBox>(source) is not null))
        {
            return;
        }

        if (sender is FrameworkElement fe && fe.DataContext is LinkItemViewModel link && !link.IsEditing)
        {
            _viewModel.OpenLinkCommand.Execute(link);
            e.Handled = true;
        }
    }

    private void LinkPill_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is LinkItemViewModel link)
        {
            _viewModel.BeginEditLink(link);
            e.Handled = true;
        }
    }

    private void LinkEditTextBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox tb && e.NewValue is true)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                tb.Focus();
                tb.SelectAll();
            });
        }
    }

    private void LinkEditTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.DataContext is not LinkItemViewModel link)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            _viewModel.CommitLinkEdit(link);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _viewModel.CancelLinkEdit(link);
            e.Handled = true;
        }
    }

    private void LinkEditTextBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is LinkItemViewModel link)
        {
            _viewModel.CommitLinkEdit(link);
        }
    }

    private void FloatingNavDock_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            var duration = TimeSpan.FromMilliseconds(210);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            FloatingNavDock.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, duration) { EasingFunction = ease });
            DockSlideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-8.0, 0.0, duration) { EasingFunction = ease });
        }
        else
        {
            FloatingNavDock.BeginAnimation(OpacityProperty, null);
            DockSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        }
    }

    private void MediaScrubSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isScrubbingMedia = true;
        _viewModel.BeginMediaScrub();
    }

    private void MediaScrubSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isScrubbingMedia)
        {
            _viewModel.PreviewMediaScrub(e.NewValue);
        }
    }

    private void MediaScrubSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isScrubbingMedia && sender is Slider slider)
        {
            _isScrubbingMedia = false;
            _viewModel.CommitMediaScrub(slider.Value);
        }
    }

    private void EyeGridDay_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is EyeGridDayViewModel day)
        {
            _viewModel.CycleEyeGridDayMood(day);
            e.Handled = true;
        }
    }

    private void EyeGridDay_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is EyeGridDayViewModel day)
        {
            _viewModel.ClearEyeGridDay(day);
            e.Handled = true;
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText))
        {
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        bool added = false;
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files &&
            files.Length > 0)
        {
            _viewModel.AddDroppedFiles(files);
            added = true;
        }
        else if (e.Data.GetDataPresent(DataFormats.UnicodeText) &&
                 e.Data.GetData(DataFormats.UnicodeText) is string text)
        {
            added = _viewModel.TryAddUrlOrText(text);
        }

        if (added)
        {
            if (_viewModel.Mode != IslandMode.Expanded)
            {
                _viewModel.OnPillClick();
            }
            _viewModel.SelectTab(IslandTab.Links);
        }
        e.Handled = true;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        _viewModel.RecordInteraction();

        if (e.Key == Key.Escape &&
            Keyboard.FocusedElement is TextBox { DataContext: LinkItemViewModel { IsEditing: true } editing })
        {
            _viewModel.CancelLinkEdit(editing);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && _viewModel.Mode != IslandMode.Compact)
        {
            _viewModel.Collapse(restoreFocus: true);
            e.Handled = true;
            return;
        }

        if (_viewModel.Mode == IslandMode.Expanded &&
            _viewModel.SelectedTab == IslandTab.Links &&
            e.Key == Key.V &&
            (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control &&
            Keyboard.FocusedElement is not TextBox)
        {
            try
            {
            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList();
                var list = new string[files.Count];
                files.CopyTo(list, 0);
                _viewModel.AddDroppedFiles(list);
                e.Handled = true;
            }
            else if (Clipboard.ContainsText())
            {
                if (_viewModel.TryAddUrlOrText(Clipboard.GetText()))
                {
                    e.Handled = true;
                }
            }
            }
            catch (System.Runtime.InteropServices.ExternalException ex)
            {
                ServiceLog.Error("MainWindow", "Clipboard paste failed", ex);
            }
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (DateTime.UtcNow < _ignoreDeactivateUntilUtc)
        {
            return;
        }

        if (_viewModel.Mode == IslandMode.Expanded)
        {
            _viewModel.Collapse(restoreFocus: false);
        }
    }
}
