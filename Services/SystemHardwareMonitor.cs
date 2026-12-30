using System.Management;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Veylit.Services;

/// <summary>
/// Event-driven hardware monitor for Windows Core Audio (render volume + capture mic mute)
/// and WMI laptop brightness events. Runs with zero background polling.
/// </summary>
public sealed class SystemHardwareMonitor : IDisposable
{
    private const uint CLSCTX_ALL = 0x17;

    private static readonly Guid CLSID_MMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IID_IAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");
    private static readonly Guid VeylitEventContext = new("91F6C6D1-0B34-4D1F-9B83-3F3E0A8B7A12");

    private readonly Dispatcher _dispatcher;
    private IMMDeviceEnumerator? _enumerator;
    private IAudioEndpointVolume? _renderVolume;
    private IAudioEndpointVolume? _captureVolume;
    private VolumeCallback? _renderCallback;
    private ManagementEventWatcher? _brightnessWatcher;

    private float _lastVolume = -1f;
    private bool _lastMuted;
    private bool _disposed;

    public event Action<int, bool>? VolumeChanged;
    public event Action<int>? BrightnessChanged;

    public SystemHardwareMonitor(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        InitializeCoreAudio();
        InitializeBrightnessWatcher();
    }

    private void InitializeCoreAudio()
    {
        try
        {
            Type? enumeratorType = Type.GetTypeFromCLSID(CLSID_MMDeviceEnumerator);
            if (enumeratorType is null) return;

            _enumerator = Activator.CreateInstance(enumeratorType) as IMMDeviceEnumerator;
            if (_enumerator is null) return;

            // Default playback (render) endpoint for volume HUD & mouse-wheel control
            if (_enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out IMMDevice? renderDevice) == 0 &&
                renderDevice is not null)
            {
                Guid iid = IID_IAudioEndpointVolume;
                if (renderDevice.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object? obj) == 0 &&
                    obj is IAudioEndpointVolume vol)
                {
                    _renderVolume = vol;
                    _renderVolume.GetMasterVolumeLevelScalar(out _lastVolume);
                    _renderVolume.GetMute(out _lastMuted);

                    _renderCallback = new VolumeCallback(OnCoreAudioNotify);
                    _renderVolume.RegisterControlChangeNotify(_renderCallback);
                }
                Marshal.ReleaseComObject(renderDevice);
            }

            // Default microphone (capture) endpoint for Privacy/Vanish mute toggle
            if (_enumerator.GetDefaultAudioEndpoint(EDataFlow.eCapture, ERole.eCommunications, out IMMDevice? captureDevice) == 0 &&
                captureDevice is not null)
            {
                Guid iid = IID_IAudioEndpointVolume;
                if (captureDevice.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object? obj) == 0 &&
                    obj is IAudioEndpointVolume micVol)
                {
                    _captureVolume = micVol;
                }
                Marshal.ReleaseComObject(captureDevice);
            }
        }
        catch
        {
            // Gracefully ignore when no audio device or Core Audio service is unavailable.
        }
    }

    private IAudioEndpointVolume? ActivateDefaultEndpoint(EDataFlow flow, ERole role)
    {
        if (_enumerator is null) return null;
        try
        {
            if (_enumerator.GetDefaultAudioEndpoint(flow, role, out IMMDevice? device) != 0 || device is null)
            {
                return null;
            }

            Guid iid = IID_IAudioEndpointVolume;
            int hr = device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object? obj);
            Marshal.ReleaseComObject(device);
            return hr == 0 ? obj as IAudioEndpointVolume : null;
        }
        catch
        {
            return null;
        }
    }

    // The default device changes when headphones or a headset are plugged in.
    private void RefreshCaptureEndpoint()
    {
        if (_disposed) return;
        if (ActivateDefaultEndpoint(EDataFlow.eCapture, ERole.eCommunications) is { } latest)
        {
            _captureVolume = latest;
        }
    }

    private void RefreshRenderEndpoint()
    {
        if (_disposed || ActivateDefaultEndpoint(EDataFlow.eRender, ERole.eMultimedia) is not { } latest) return;
        try
        {
            if (_renderCallback is not null) _renderVolume?.UnregisterControlChangeNotify(_renderCallback);
            _renderVolume = latest;
            _renderCallback ??= new VolumeCallback(OnCoreAudioNotify);
            latest.RegisterControlChangeNotify(_renderCallback);
        }
        catch
        {
            // Keep working with whatever endpoint is currently held.
        }
    }

    private void InitializeBrightnessWatcher()
    {
        try
        {
            var scope = new ManagementScope(@"\\.\root\wmi");
            var query = new WqlEventQuery("SELECT * FROM WmiMonitorBrightnessEvent");
            _brightnessWatcher = new ManagementEventWatcher(scope, query);
            _brightnessWatcher.EventArrived += OnBrightnessEventArrived;
            _brightnessWatcher.Start();
        }
        catch
        {
            // Unsupported on external monitors / desktops without ACPI backlight WMI; fail silently.
            _brightnessWatcher?.Dispose();
            _brightnessWatcher = null;
        }
    }

    private void OnCoreAudioNotify(float scalarLevel, bool muted)
    {
        int percent = (int)Math.Round(Math.Clamp(scalarLevel, 0f, 1f) * 100f);
        if (Math.Abs(scalarLevel - _lastVolume) < 0.004f && muted == _lastMuted)
        {
            return;
        }

        _lastVolume = scalarLevel;
        _lastMuted = muted;

        _dispatcher.BeginInvoke(() => VolumeChanged?.Invoke(percent, muted));
    }

    private void OnBrightnessEventArrived(object sender, EventArrivedEventArgs e)
    {
        try
        {
            object? val = e.NewEvent?.Properties["Brightness"]?.Value;
            if (val is null) return;
            int percent = Math.Clamp(Convert.ToInt32(val), 0, 100);
            _dispatcher.BeginInvoke(() => BrightnessChanged?.Invoke(percent));
        }
        catch
        {
            // Ignore malformed WMI payloads.
        }
    }

    /// <summary>
    /// Adjusts master output volume by delta (-1.0 .. +1.0) and returns the new percentage + mute state.
    /// </summary>
    public (int Percent, bool Muted)? AdjustVolume(float delta)
    {
        RefreshRenderEndpoint();
        if (_renderVolume is null) return null;

        try
        {
            _renderVolume.GetMasterVolumeLevelScalar(out float current);
            _renderVolume.GetMute(out bool muted);

            float next = Math.Clamp(current + delta, 0f, 1f);
            Guid ctx = VeylitEventContext;
            _renderVolume.SetMasterVolumeLevelScalar(next, ref ctx);

            if (delta > 0 && muted)
            {
                _renderVolume.SetMute(false, ref ctx);
                muted = false;
            }

            _lastVolume = next;
            _lastMuted = muted;
            int pct = (int)Math.Round(next * 100f);
            return (pct, muted);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Sets the default Windows microphone mute state via Core Audio capture endpoint.
    /// </summary>
    public bool SetMicrophoneMute(bool mute)
    {
        RefreshCaptureEndpoint();
        if (_captureVolume is null) return false;
        try
        {
            Guid ctx = VeylitEventContext;
            return _captureVolume.SetMute(mute, ref ctx) == 0;
        }
        catch
        {
            return false;
        }
    }

    public bool GetMicrophoneMute()
    {
        RefreshCaptureEndpoint();
        if (_captureVolume is null) return false;
        try
        {
            _captureVolume.GetMute(out bool muted);
            return muted;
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

        if (_brightnessWatcher is not null)
        {
            try
            {
                _brightnessWatcher.EventArrived -= OnBrightnessEventArrived;
                _brightnessWatcher.Stop();
            }
            catch { }
            _brightnessWatcher.Dispose();
            _brightnessWatcher = null;
        }

        if (_renderVolume is not null)
        {
            try
            {
                if (_renderCallback is not null)
                {
                    _renderVolume.UnregisterControlChangeNotify(_renderCallback);
                }
                Marshal.ReleaseComObject(_renderVolume);
            }
            catch { }
            _renderVolume = null;
        }

        if (_captureVolume is not null)
        {
            try { Marshal.ReleaseComObject(_captureVolume); } catch { }
            _captureVolume = null;
        }

        if (_enumerator is not null)
        {
            try { Marshal.ReleaseComObject(_enumerator); } catch { }
            _enumerator = null;
        }
    }

    #region Core Audio COM Interop

    private enum EDataFlow
    {
        eRender = 0,
        eCapture = 1,
        eAll = 2
    }

    private enum ERole
    {
        eConsole = 0,
        eMultimedia = 1,
        eCommunications = 2
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AUDIO_VOLUME_NOTIFICATION_DATA
    {
        public Guid guidEventContext;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bMuted;
        public float fMasterVolume;
        public uint nChannels;
        public float afChannelVolumes;
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(EDataFlow dataFlow, uint dwStateMask, out IntPtr ppDevices);
        [PreserveSig]
        int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice? ppEndpoint);
        [PreserveSig]
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice? ppDevice);
        [PreserveSig]
        int RegisterEndpointNotificationCallback(IntPtr pClient);
        [PreserveSig]
        int UnregisterEndpointNotificationCallback(IntPtr pClient);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object? ppInterface);
        [PreserveSig]
        int OpenPropertyStore(uint stgmAccess, out IntPtr ppProperties);
        [PreserveSig]
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        [PreserveSig]
        int GetState(out uint pdwState);
    }

    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig]
        int RegisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);
        [PreserveSig]
        int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);
        [PreserveSig]
        int GetChannelCount(out uint pnChannelCount);
        [PreserveSig]
        int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig]
        int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        [PreserveSig]
        int GetMasterVolumeLevel(out float pfLevelDB);
        [PreserveSig]
        int GetMasterVolumeLevelScalar(out float pfLevel);
        [PreserveSig]
        int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig]
        int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        [PreserveSig]
        int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        [PreserveSig]
        int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        [PreserveSig]
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        [PreserveSig]
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        [PreserveSig]
        int GetVolumeStepInfo(out uint pnStep, out uint pnStepCount);
        [PreserveSig]
        int VolumeStepUp(ref Guid pguidEventContext);
        [PreserveSig]
        int VolumeStepDown(ref Guid pguidEventContext);
        [PreserveSig]
        int QueryHardwareSupport(out uint pdwHardwareSupportMask);
        [PreserveSig]
        int GetVolumeRange(out float pflVolumeMindB, out float pflVolumeMaxdB, out float pflVolumeIncrementdB);
    }

    [ComImport]
    [Guid("657804FA-D6AD-4496-8A60-352752AF4F89")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolumeCallback
    {
        [PreserveSig]
        int OnNotify(IntPtr pNotifyData);
    }

    [ComVisible(true)]
    private sealed class VolumeCallback(Action<float, bool> onNotify) : IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr pNotifyData)
        {
            if (pNotifyData != IntPtr.Zero)
            {
                var data = Marshal.PtrToStructure<AUDIO_VOLUME_NOTIFICATION_DATA>(pNotifyData);
                onNotify(data.fMasterVolume, data.bMuted);
            }
            return 0;
        }
    }

    #endregion
}
