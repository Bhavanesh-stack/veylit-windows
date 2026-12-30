using System.Runtime.InteropServices;
using System.Windows.Interop;
using Microsoft.Win32;
using Veylit.Interop;
using Veylit.Models;
using Veylit.ViewModels;

namespace Veylit.Services;

/// <summary>
/// Pure Win32 system tray icon and popup context menu using Shell_NotifyIconW.
/// Supports Toggle Island, Auto-Hide (Edge Peek), Reset Position, Summon Hotkey,
/// Eye Pack switcher, Unlock All Packs, Hide from Screen Share, and Exit.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private const int CallbackMessageId = NativeMethods.WM_APP + 1;
    private const int TrayIconId = 1;

    private const uint CmdToggleIsland = 1001;
    private const uint CmdTogglePrivacy = 1002;
    private const uint CmdExit = 1003;
    private const uint CmdAutoHideEdgePeek = 1004;
    private const uint CmdResetPosition = 1005;
    private const uint CmdLaunchAtStartup = 1006;

    private const uint CmdPackHandDrawn = 1010;
    private const uint CmdPackMinimal = 1011;
    private const uint CmdPackSharingan = 1012;
    private const uint CmdUnlockAllPacks = 1015;

    private const uint CmdHotkeyCtrlShiftV = 1020;
    private const uint CmdHotkeyAltSpace = 1021;
    private const uint CmdHotkeyCtrlAltSpace = 1022;
    private const uint CmdHotkeyDisabled = 1023;

    private readonly MainViewModel _viewModel;
    private readonly Action _exitAction;
    private readonly HwndSource _messageWindow;
    private readonly IntPtr _hIcon;
    private readonly int _taskbarCreatedMessage;
    private bool _ignoreNextButtonUp;
    private bool _disposed;

    public TrayIconService(MainViewModel viewModel, Action exitAction)
    {
        _viewModel = viewModel;
        _exitAction = exitAction;

        var parameters = new HwndSourceParameters("VeylitTrayMessageWindow")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _messageWindow = new HwndSource(parameters);
        _messageWindow.AddHook(WndProc);

        _hIcon = CreatePillIcon();
        _taskbarCreatedMessage = NativeMethods.RegisterWindowMessageW("TaskbarCreated");
        AddTrayIcon();

        EnsureDefaultStartupRegistration();
    }

    private void AddTrayIcon()
    {
        var nid = new NativeMethods.NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(),
            hWnd = _messageWindow.Handle,
            uID = TrayIconId,
            uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP,
            uCallbackMessage = CallbackMessageId,
            hIcon = _hIcon,
            szTip = "Veylit"
        };
        NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_ADD, ref nid);
    }

    public void ShowNotification(string title, string message)
    {
        if (_disposed) return;

        var nid = new NativeMethods.NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(),
            hWnd = _messageWindow.Handle,
            uID = TrayIconId,
            uFlags = NativeMethods.NIF_INFO,
            hIcon = _hIcon,
            szInfoTitle = title,
            szInfo = message,
            dwInfoFlags = NativeMethods.NIIF_INFO
        };
        NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_MODIFY, ref nid);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_taskbarCreatedMessage != 0 && msg == _taskbarCreatedMessage)
        {
            AddTrayIcon();
        }
        else if (msg == CallbackMessageId)
        {
            int mouseMsg = lParam.ToInt32() & 0xFFFF;
            if (mouseMsg == NativeMethods.WM_RBUTTONUP || mouseMsg == NativeMethods.WM_CONTEXTMENU)
            {
                ShowContextMenu();
                handled = true;
            }
            else if (mouseMsg == NativeMethods.WM_LBUTTONUP)
            {
                // The button-up that ends a double-click must not re-summon what it just hid.
                if (!_ignoreNextButtonUp) _viewModel.HandleSummonHotkey();
                _ignoreNextButtonUp = false;
                handled = true;
            }
            else if (mouseMsg == NativeMethods.WM_LBUTTONDBLCLK)
            {
                _viewModel.ToggleVisibility();
                _ignoreNextButtonUp = true;
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    private void ShowContextMenu()
    {
        IntPtr hMenu = NativeMethods.CreatePopupMenu();
        IntPtr hPackMenu = NativeMethods.CreatePopupMenu();
        IntPtr hHotkeyMenu = NativeMethods.CreatePopupMenu();
        if (hMenu == IntPtr.Zero || hPackMenu == IntPtr.Zero || hHotkeyMenu == IntPtr.Zero)
        {
            if (hMenu != IntPtr.Zero) NativeMethods.DestroyMenu(hMenu);
            if (hPackMenu != IntPtr.Zero) NativeMethods.DestroyMenu(hPackMenu);
            if (hHotkeyMenu != IntPtr.Zero) NativeMethods.DestroyMenu(hHotkeyMenu);
            return;
        }

        try
        {
            // Eye Pack Submenu
            NativeMethods.AppendMenuW(
                hPackMenu,
                NativeMethods.MF_STRING | (_viewModel.SelectedEyePack == EyePack.HandDrawnInk ? NativeMethods.MF_CHECKED : 0),
                new UIntPtr(CmdPackHandDrawn),
                "Hand-Drawn Ink");

            NativeMethods.AppendMenuW(
                hPackMenu,
                NativeMethods.MF_STRING | (_viewModel.SelectedEyePack == EyePack.MinimalGeometric ? NativeMethods.MF_CHECKED : 0),
                new UIntPtr(CmdPackMinimal),
                "Minimal Geometric");

            uint sharinganFlags = NativeMethods.MF_STRING |
                                  (_viewModel.SelectedEyePack == EyePack.SharinganFocus ? NativeMethods.MF_CHECKED : 0) |
                                  (_viewModel.IsSharinganUnlocked ? 0 : NativeMethods.MF_GRAYED);
            string sharinganLabel = _viewModel.IsSharinganUnlocked
                ? "Sharingan Focus"
                : "Sharingan Focus (Streak 7d)";
            NativeMethods.AppendMenuW(hPackMenu, sharinganFlags, new UIntPtr(CmdPackSharingan), sharinganLabel);

            NativeMethods.AppendMenuW(hPackMenu, NativeMethods.MF_SEPARATOR, UIntPtr.Zero, null);
            NativeMethods.AppendMenuW(
                hPackMenu,
                NativeMethods.MF_STRING | (_viewModel.UnlockAllEyePacks ? NativeMethods.MF_CHECKED : 0),
                new UIntPtr(CmdUnlockAllPacks),
                "Unlock All Packs");

            // Summon Hotkey Submenu
            NativeMethods.AppendMenuW(
                hHotkeyMenu,
                NativeMethods.MF_STRING | (_viewModel.SummonHotkey == SummonHotkeyOption.CtrlShiftV ? NativeMethods.MF_CHECKED : 0),
                new UIntPtr(CmdHotkeyCtrlShiftV),
                "Ctrl+Shift+V");

            NativeMethods.AppendMenuW(
                hHotkeyMenu,
                NativeMethods.MF_STRING | (_viewModel.SummonHotkey == SummonHotkeyOption.AltSpace ? NativeMethods.MF_CHECKED : 0),
                new UIntPtr(CmdHotkeyAltSpace),
                "Alt+Space");

            NativeMethods.AppendMenuW(
                hHotkeyMenu,
                NativeMethods.MF_STRING | (_viewModel.SummonHotkey == SummonHotkeyOption.CtrlAltSpace ? NativeMethods.MF_CHECKED : 0),
                new UIntPtr(CmdHotkeyCtrlAltSpace),
                "Ctrl+Alt+Space");

            NativeMethods.AppendMenuW(hHotkeyMenu, NativeMethods.MF_SEPARATOR, UIntPtr.Zero, null);
            NativeMethods.AppendMenuW(
                hHotkeyMenu,
                NativeMethods.MF_STRING | (_viewModel.SummonHotkey == SummonHotkeyOption.Disabled ? NativeMethods.MF_CHECKED : 0),
                new UIntPtr(CmdHotkeyDisabled),
                "Disabled");

            // Main Tray Menu
            NativeMethods.AppendMenuW(
                hMenu,
                NativeMethods.MF_STRING | (_viewModel.IsIslandVisible ? NativeMethods.MF_CHECKED : 0),
                new UIntPtr(CmdToggleIsland),
                "Toggle Island");

            NativeMethods.AppendMenuW(
                hMenu,
                NativeMethods.MF_STRING | (_viewModel.AutoHideEdgePeek ? NativeMethods.MF_CHECKED : 0),
                new UIntPtr(CmdAutoHideEdgePeek),
                "Auto-Hide (Edge Peek)");

            NativeMethods.AppendMenuW(
                hMenu,
                NativeMethods.MF_STRING,
                new UIntPtr(CmdResetPosition),
                "Reset Position (Center)");

            NativeMethods.AppendMenuW(
                hMenu,
                NativeMethods.MF_STRING | (_viewModel.IsPrivacyMode ? NativeMethods.MF_CHECKED : 0),
                new UIntPtr(CmdTogglePrivacy),
                "Hide from Screen Share (Ctrl+Shift+H)");

            NativeMethods.AppendMenuW(
                hMenu,
                NativeMethods.MF_POPUP,
                new UIntPtr((ulong)hHotkeyMenu.ToInt64()),
                "Summon Hotkey");

            NativeMethods.AppendMenuW(
                hMenu,
                NativeMethods.MF_POPUP,
                new UIntPtr((ulong)hPackMenu.ToInt64()),
                "Eye Pack");

            NativeMethods.AppendMenuW(
                hMenu,
                NativeMethods.MF_STRING | (IsLaunchAtStartupEnabled() ? NativeMethods.MF_CHECKED : 0),
                new UIntPtr(CmdLaunchAtStartup),
                "Launch at Startup");

            NativeMethods.AppendMenuW(hMenu, NativeMethods.MF_SEPARATOR, UIntPtr.Zero, null);
            NativeMethods.AppendMenuW(hMenu, NativeMethods.MF_STRING, new UIntPtr(CmdExit), "Exit");

            NativeMethods.GetCursorPos(out var pt);
            NativeMethods.SetForegroundWindow(_messageWindow.Handle);

            int cmd = NativeMethods.TrackPopupMenuEx(
                hMenu,
                NativeMethods.TPM_RIGHTBUTTON | NativeMethods.TPM_RETURNCMD,
                pt.X,
                pt.Y,
                _messageWindow.Handle,
                IntPtr.Zero);

            switch ((uint)cmd)
            {
                case CmdToggleIsland:
                    _viewModel.ToggleVisibility();
                    break;
                case CmdAutoHideEdgePeek:
                    _viewModel.SetAutoHideEdgePeek(!_viewModel.AutoHideEdgePeek);
                    break;
                case CmdResetPosition:
                    _viewModel.ResetPosition();
                    break;
                case CmdTogglePrivacy:
                    _viewModel.TogglePrivacyMode();
                    break;
                case CmdHotkeyCtrlShiftV:
                    _viewModel.SetSummonHotkey(SummonHotkeyOption.CtrlShiftV);
                    break;
                case CmdHotkeyAltSpace:
                    _viewModel.SetSummonHotkey(SummonHotkeyOption.AltSpace);
                    break;
                case CmdHotkeyCtrlAltSpace:
                    _viewModel.SetSummonHotkey(SummonHotkeyOption.CtrlAltSpace);
                    break;
                case CmdHotkeyDisabled:
                    _viewModel.SetSummonHotkey(SummonHotkeyOption.Disabled);
                    break;
                case CmdPackHandDrawn:
                    _viewModel.SelectEyePack(EyePack.HandDrawnInk);
                    break;
                case CmdPackMinimal:
                    _viewModel.SelectEyePack(EyePack.MinimalGeometric);
                    break;
                case CmdPackSharingan:
                    _viewModel.SelectEyePack(EyePack.SharinganFocus);
                    break;
                case CmdUnlockAllPacks:
                    _viewModel.SetUnlockAllEyePacks(!_viewModel.UnlockAllEyePacks);
                    break;
                case CmdLaunchAtStartup:
                    ToggleLaunchAtStartup();
                    break;
                case CmdExit:
                    _exitAction();
                    break;
            }
        }
        finally
        {
            NativeMethods.DestroyMenu(hMenu);
        }
    }

    private static IntPtr CreatePillIcon()
    {
        const int size = 32;
        byte[] bgra = new byte[size * size * 4];

        const float minX = 2f, maxX = 29f, minY = 9f, maxY = 22f, r = 6.5f;
        const float dotCx = 21.5f, dotCy = 15.5f, dotR = 2.6f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float px = x + 0.5f;
                float py = y + 0.5f;

                float cx = Math.Clamp(px, minX + r, maxX - r);
                float cy = Math.Clamp(py, minY + r, maxY - r);
                float dx = px - cx;
                float dy = py - cy;
                float dist = MathF.Sqrt(dx * dx + dy * dy) - r;

                byte b = 0, g = 0, rd = 0, a = 0;
                if (dist <= 0.6f)
                {
                    float aa = Math.Clamp(0.6f - dist, 0f, 1f);
                    if (dist >= -1.4f)
                    {
                        b = 255; g = 255; rd = 255;
                        a = (byte)(220 * aa);
                    }
                    else
                    {
                        b = 14; g = 12; rd = 11;
                        a = (byte)(245 * aa);
                    }

                    float ddx = px - dotCx;
                    float ddy = py - dotCy;
                    float dotDist = MathF.Sqrt(ddx * ddx + ddy * ddy) - dotR;
                    if (dotDist <= 0.6f)
                    {
                        float da = Math.Clamp(0.6f - dotDist, 0f, 1f);
                        b = (byte)(b * (1 - da) + 255 * da);
                        g = (byte)(g * (1 - da) + 210 * da);
                        rd = (byte)(rd * (1 - da));
                        a = Math.Max(a, (byte)(255 * da));
                    }
                }

                int idx = (y * size + x) * 4;
                bgra[idx + 0] = b;
                bgra[idx + 1] = g;
                bgra[idx + 2] = rd;
                bgra[idx + 3] = a;
            }
        }

        var bmi = new NativeMethods.BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
            biWidth = size,
            biHeight = -size,
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0
        };

        IntPtr hbmColor = NativeMethods.CreateDIBSection(IntPtr.Zero, ref bmi, 0, out IntPtr bits, IntPtr.Zero, 0);
        if (hbmColor != IntPtr.Zero && bits != IntPtr.Zero)
        {
            Marshal.Copy(bgra, 0, bits, bgra.Length);
        }

        byte[] maskBits = new byte[size * size / 8];
        IntPtr hbmMask = NativeMethods.CreateBitmap(size, size, 1, 1, maskBits);

        try
        {
            var iconInfo = new NativeMethods.ICONINFO
            {
                fIcon = true,
                hbmMask = hbmMask,
                hbmColor = hbmColor
            };
            return NativeMethods.CreateIconIndirect(ref iconInfo);
        }
        finally
        {
            if (hbmColor != IntPtr.Zero) NativeMethods.DeleteObject(hbmColor);
            if (hbmMask != IntPtr.Zero) NativeMethods.DeleteObject(hbmMask);
        }
    }

    private static void EnsureDefaultStartupRegistration()
    {
        var data = StorageService.Load();
        if (data.LaunchAtStartup is null)
        {
            SetLaunchAtStartup(true);
            data.LaunchAtStartup = true;
            StorageService.Save(data);
        }
        else if (data.LaunchAtStartup == true && !IsLaunchAtStartupEnabled())
        {
            SetLaunchAtStartup(true);
        }
    }

    private static bool IsLaunchAtStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: false);
            return key?.GetValue("Veylit") is string s && !string.IsNullOrWhiteSpace(s);
        }
        catch
        {
            return false;
        }
    }

    private static void ToggleLaunchAtStartup()
    {
        bool next = !IsLaunchAtStartupEnabled();
        SetLaunchAtStartup(next);

        var data = StorageService.Load();
        data.LaunchAtStartup = next;
        StorageService.Save(data);
    }

    private static void SetLaunchAtStartup(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (key is null) return;

            if (!enabled)
            {
                key.DeleteValue("Veylit", throwOnMissingValue: false);
            }
            else if (Environment.ProcessPath is string exePath && !string.IsNullOrWhiteSpace(exePath))
            {
                key.SetValue("Veylit", $"\"{exePath}\"");
            }
        }
        catch
        {
            // Ignore registry permission issues.
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        var nid = new NativeMethods.NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(),
            hWnd = _messageWindow.Handle,
            uID = TrayIconId
        };
        NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_DELETE, ref nid);

        if (_hIcon != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_hIcon);
        }

        _messageWindow.RemoveHook(WndProc);
        _messageWindow.Dispose();
    }
}
