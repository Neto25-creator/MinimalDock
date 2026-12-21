using System.Runtime.InteropServices;

namespace MinimalDock.Services;

public sealed class AudioService : IDisposable
{
    private IEndpointVolumeApi? _endpointVolume;

    public AudioService()
    {
        InitializeEndpoint();
    }

    public int GetVolumePercent()
    {
        EnsureEndpoint();
        if (_endpointVolume is null)
            return 0;

        try
        {
            _endpointVolume.GetMasterVolumeLevelScalar(out float level);
            return (int)Math.Round(Math.Clamp(level, 0f, 1f) * 100f);
        }
        catch
        {
            ResetEndpoint();
            return 0;
        }
    }

    public void SetVolumePercent(int percent)
    {
        EnsureEndpoint();
        if (_endpointVolume is null)
            return;

        try
        {
            float scalar = Math.Clamp(percent, 0, 100) / 100f;
            var ctx = Guid.Empty;
            _endpointVolume.SetMasterVolumeLevelScalar(scalar, ref ctx);
            if (percent > 0)
                _endpointVolume.SetMute(false, ref ctx);
        }
        catch
        {
            ResetEndpoint();
        }
    }

    public bool IsMuted()
    {
        EnsureEndpoint();
        if (_endpointVolume is null)
            return false;

        try
        {
            _endpointVolume.GetMute(out bool muted);
            return muted;
        }
        catch
        {
            ResetEndpoint();
            return false;
        }
    }

    public bool ToggleMute()
    {
        EnsureEndpoint();
        if (_endpointVolume is null)
            return false;

        try
        {
            _endpointVolume.GetMute(out bool current);
            bool next = !current;
            var ctx = Guid.Empty;
            _endpointVolume.SetMute(next, ref ctx);
            return next;
        }
        catch
        {
            ResetEndpoint();
            return false;
        }
    }

    private void EnsureEndpoint()
    {
        if (_endpointVolume is null)
            InitializeEndpoint();
    }

    private void InitializeEndpoint()
    {
        try
        {
            var enumeratorType = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"));
            if (enumeratorType is null)
                return;

            var enumerator = (IDeviceEnumeratorApi?)Activator.CreateInstance(enumeratorType);
            if (enumerator is null)
                return;

            try
            {
                // 0 = eRender, 1 = eMultimedia
                int hr = enumerator.GetDefaultAudioEndpoint(0, 1, out var device);
                if (hr != 0 || device is null)
                    return;

                try
                {
                    var volIid = typeof(IEndpointVolumeApi).GUID;
                    // 23 = CLSCTX_ALL
                    hr = device.Activate(ref volIid, 23, IntPtr.Zero, out var volObj);
                    if (hr == 0 && volObj is IEndpointVolumeApi vol)
                        _endpointVolume = vol;
                }
                finally
                {
                    Marshal.ReleaseComObject(device);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(enumerator);
            }
        }
        catch
        {
            _endpointVolume = null;
        }
    }

    private void ResetEndpoint()
    {
        if (_endpointVolume is not null)
        {
            try { Marshal.ReleaseComObject(_endpointVolume); } catch { }
            _endpointVolume = null;
        }
    }

    public void Dispose()
    {
        ResetEndpoint();
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceEnumeratorApi
    {
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMediaDeviceApi device);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMediaDeviceApi
    {
        int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object interfacePtr);
    }

    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEndpointVolumeApi
    {
        int RegisterCallback(IntPtr notify);
        int UnregisterCallback(IntPtr notify);
        int GetChannelCount(out uint count);
        int SetMasterVolumeLevel(float levelDb, ref Guid context);
        int SetMasterVolumeLevelScalar(float level, ref Guid context);
        int GetMasterVolumeLevel(out float levelDb);
        int GetMasterVolumeLevelScalar(out float level);
        int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid context);
        int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        int GetChannelVolumeLevel(uint channel, out float levelDb);
        int GetChannelVolumeLevelScalar(uint channel, out float level);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool isMuted, ref Guid context);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool isMuted);
    }
}
