// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace WinAirReceiver.Audio;

[SupportedOSPlatform("windows")]
public static class WasapiAudioDeviceEnumerator
{
    private const uint DeviceStateActive = 0x00000001;
    private const int StgmRead = 0x00000000;
    private const ushort VtLpwstr = 31;

    private static readonly PropertyKey DeviceFriendlyNameKey = new(
        new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
        14);

    public static IReadOnlyList<WasapiAudioDeviceInfo> GetActiveRenderDevices()
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDeviceCollection? collection = null;
        IMMDevice? defaultDevice = null;
        var devices = new List<WasapiAudioDeviceInfo>();

        try
        {
            enumerator = (IMMDeviceEnumerator)(object)new MMDeviceEnumerator();
            var defaultDeviceId = TryGetDefaultRenderDeviceId(enumerator, out defaultDevice);

            try
            {
                Check(enumerator.EnumAudioEndpoints(EDataFlow.Render, DeviceStateActive, out collection), "IMMDeviceEnumerator.EnumAudioEndpoints");
            }
            catch (Exception ex) when (ex is InvalidCastException or COMException or InvalidOperationException)
            {
                if (defaultDevice is null || string.IsNullOrWhiteSpace(defaultDeviceId))
                {
                    throw new InvalidOperationException("Could not enumerate WASAPI render devices.", ex);
                }

                return
                [
                    new WasapiAudioDeviceInfo(
                        defaultDeviceId,
                        GetDeviceFriendlyName(defaultDevice) ?? "Default audio output device",
                        IsDefault: true)
                ];
            }

            Check(collection.GetCount(out var count), "IMMDeviceCollection.GetCount");

            for (uint i = 0; i < count; i++)
            {
                IMMDevice? device = null;
                try
                {
                    Check(collection.Item(i, out device), "IMMDeviceCollection.Item");
                    var id = GetDeviceId(device);
                    var name = GetDeviceFriendlyName(device) ?? "Audio output device";
                    devices.Add(new WasapiAudioDeviceInfo(
                        id,
                        name,
                        string.Equals(id, defaultDeviceId, StringComparison.Ordinal)));
                }
                finally
                {
                    ReleaseComObject(device);
                }
            }

            return devices
                .OrderByDescending(static d => d.IsDefault)
                .ThenBy(static d => d.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
        }
        finally
        {
            ReleaseComObject(defaultDevice);
            ReleaseComObject(collection);
            ReleaseComObject(enumerator);
        }
    }

    public static string? GetDefaultRenderDeviceId()
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;

        try
        {
            enumerator = (IMMDeviceEnumerator)(object)new MMDeviceEnumerator();
            return TryGetDefaultRenderDeviceId(enumerator, out device);
        }
        finally
        {
            ReleaseComObject(device);
            ReleaseComObject(enumerator);
        }
    }

    public static string? TryGetDeviceFriendlyName(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return null;
        }

        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;

        try
        {
            enumerator = (IMMDeviceEnumerator)(object)new MMDeviceEnumerator();
            if (enumerator.GetDevice(deviceId, out device) < 0 || device is null)
            {
                return null;
            }

            return GetDeviceFriendlyName(device);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or InvalidCastException)
        {
            return null;
        }
        finally
        {
            ReleaseComObject(device);
            ReleaseComObject(enumerator);
        }
    }

    private static string? TryGetDefaultRenderDeviceId(IMMDeviceEnumerator enumerator, out IMMDevice? device)
    {
        device = null;
        var hr = enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out var defaultDevice);
        if (hr < 0)
        {
            return null;
        }

        device = defaultDevice;
        return GetDeviceId(defaultDevice);
    }

    private static string GetDeviceId(IMMDevice device)
    {
        Check(device.GetId(out var id), "IMMDevice.GetId");
        return id;
    }

    private static string? GetDeviceFriendlyName(IMMDevice device)
    {
        IPropertyStore? propertyStore = null;
        var value = new PropVariant();

        try
        {
            Check(device.OpenPropertyStore(StgmRead, out propertyStore), "IMMDevice.OpenPropertyStore");
            var key = DeviceFriendlyNameKey;
            Check(propertyStore.GetValue(ref key, out value), "IPropertyStore.GetValue(PKEY_Device_FriendlyName)");
            return value.VariantType == VtLpwstr && value.Pointer != IntPtr.Zero
                ? Marshal.PtrToStringUni(value.Pointer)
                : null;
        }
        finally
        {
            _ = PropVariantClear(ref value);
            ReleaseComObject(propertyStore);
        }
    }

    private static void Check(int hr, string operation)
    {
        if (hr < 0)
        {
            throw new InvalidOperationException(FormatHResult(hr, operation), Marshal.GetExceptionForHR(hr));
        }
    }

    private static string FormatHResult(int hr, string operation)
    {
        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{operation} failed with HRESULT 0x{unchecked((uint)hr):X8}.");
    }

    private static void ReleaseComObject(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            _ = Marshal.FinalReleaseComObject(comObject);
        }
    }

    [DllImport("Ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant propVariant);

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private sealed class MMDeviceEnumerator
    {
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(EDataFlow dataFlow, uint stateMask, out IMMDeviceCollection devices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice endpoint);

        [PreserveSig]
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);

        [PreserveSig]
        int RegisterEndpointNotificationCallback(IntPtr client);

        [PreserveSig]
        int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport]
    [Guid("0BD7A1BE-7A1A-44DB-8397-C0A4D8B0AFB4")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig]
        int GetCount(out uint count);

        [PreserveSig]
        int Item(uint index, out IMMDevice device);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, ClsCtx clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);

        [PreserveSig]
        int OpenPropertyStore(int accessMode, out IPropertyStore properties);

        [PreserveSig]
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);

        [PreserveSig]
        int GetState(out uint state);
    }

    [ComImport]
    [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig]
        int GetCount(out uint propertyCount);

        [PreserveSig]
        int GetAt(uint propertyIndex, out PropertyKey key);

        [PreserveSig]
        int GetValue(ref PropertyKey key, out PropVariant value);

        [PreserveSig]
        int SetValue(ref PropertyKey key, ref PropVariant value);

        [PreserveSig]
        int Commit();
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PropertyKey
    {
        public PropertyKey(Guid formatId, uint propertyId)
        {
            FormatId = formatId;
            PropertyId = propertyId;
        }

        public readonly Guid FormatId;
        public readonly uint PropertyId;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct PropVariant
    {
        [FieldOffset(0)]
        public ushort VariantType;

        [FieldOffset(8)]
        public IntPtr Pointer;
    }

    private enum EDataFlow
    {
        Render = 0,
        Capture = 1,
        All = 2
    }

    private enum ERole
    {
        Console = 0,
        Multimedia = 1,
        Communications = 2
    }

    [Flags]
    private enum ClsCtx
    {
        InprocServer = 0x1,
        InprocHandler = 0x2,
        LocalServer = 0x4,
        RemoteServer = 0x10,
        All = InprocServer | InprocHandler | LocalServer | RemoteServer
    }
}
