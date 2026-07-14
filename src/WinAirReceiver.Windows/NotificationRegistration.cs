// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WinAirReceiver.Windows;

internal sealed record NativeIntegrationStartupOptions(
    string AppUserModelId,
    bool PortableMode,
    string? PortableReason,
    string? ConfigDirectory,
    string ExePath)
{
    public static NativeIntegrationStartupOptions Create(string? configDirectory, bool explicitPortable)
    {
        var exePath = Environment.ProcessPath
            ?? Process.GetCurrentProcess().MainModule?.FileName
            ?? AppContext.BaseDirectory;
        var portableReason = explicitPortable
            ? "--portable was provided"
            : GetPortableConfigReason(configDirectory, exePath);

        return new NativeIntegrationStartupOptions(
            "WinAirReceiver",
            portableReason is not null,
            portableReason,
            configDirectory,
            exePath);
    }

    private static string? GetPortableConfigReason(string? configDirectory, string exePath)
    {
        if (string.IsNullOrWhiteSpace(configDirectory))
        {
            return null;
        }

        var exeDirectory = Path.GetDirectoryName(Path.GetFullPath(exePath)) ?? AppContext.BaseDirectory;
        var exeDirectoryFull = Path.GetFullPath(exeDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var configDirectoryFull = Path.GetFullPath(configDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(configDirectoryFull, exeDirectoryFull, StringComparison.OrdinalIgnoreCase)
            || configDirectoryFull.StartsWith(exeDirectoryFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? "--config-dir points beside the executable"
            : null;
    }
}

internal sealed record NotificationRegistrationState(
    bool PortableMode,
    bool ProcessAumidSet,
    bool StartMenuShortcutPresent,
    bool NotificationsAvailable,
    string? Info,
    string? Error)
{
    public static NotificationRegistrationState NotAttempted(bool portableMode, string? portableReason)
    {
        return new NotificationRegistrationState(
            portableMode,
            ProcessAumidSet: false,
            StartMenuShortcutPresent: false,
            NotificationsAvailable: false,
            Info: portableMode ? $"Notifications disabled for portable mode: {portableReason}" : "Notification registration has not been attempted.",
            Error: null);
    }
}

internal sealed record ShortcutRegistrationResult(bool Present, string? Path, string? Error);

internal interface IStartMenuShortcutRegistrar
{
    ShortcutRegistrationResult EnsureShortcut(string appUserModelId, string exePath);
}

internal interface IProcessAumidSetter
{
    bool TrySet(string appUserModelId, out string? error);
}

internal sealed class NotificationRegistrationService(
    NativeIntegrationStartupOptions options,
    IStartMenuShortcutRegistrar shortcutRegistrar,
    IProcessAumidSetter? processAumidSetter = null)
{
    private readonly IProcessAumidSetter aumidSetter = processAumidSetter ?? WindowsProcessAumidSetter.Instance;

    public NotificationRegistrationState State { get; private set; } =
        NotificationRegistrationState.NotAttempted(options.PortableMode, options.PortableReason);

    public NotificationRegistrationState TryInitializeAtStartup()
    {
        if (options.PortableMode)
        {
            State = NotificationRegistrationState.NotAttempted(options.PortableMode, options.PortableReason);
            return State;
        }

        return TryRegister();
    }

    public NotificationRegistrationState TryEnableByUser()
    {
        return TryRegister();
    }

    private NotificationRegistrationState TryRegister()
    {
        var aumidSet = aumidSetter.TrySet(options.AppUserModelId, out var aumidError);
        var shortcut = shortcutRegistrar.EnsureShortcut(options.AppUserModelId, options.ExePath);
        var available = aumidSet && shortcut.Present;
        State = new NotificationRegistrationState(
            options.PortableMode,
            aumidSet,
            shortcut.Present,
            available,
            available ? "Notifications are available for this Windows session." : null,
            FirstNonWhiteSpace(aumidError, shortcut.Error));
        return State;
    }

    private static string? FirstNonWhiteSpace(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }
}

internal sealed class WindowsProcessAumidSetter : IProcessAumidSetter
{
    public static WindowsProcessAumidSetter Instance { get; } = new();

    private WindowsProcessAumidSetter()
    {
    }

    public bool TrySet(string appUserModelId, out string? error)
    {
        error = null;
        if (!OperatingSystem.IsWindows())
        {
            error = "Windows notifications require Windows.";
            return false;
        }

        try
        {
            var result = SetCurrentProcessExplicitAppUserModelID(appUserModelId);
            if (result < 0)
            {
                error = Marshal.GetExceptionForHR(result)?.Message ?? $"SetCurrentProcessExplicitAppUserModelID failed with HRESULT 0x{result:X8}.";
                return false;
            }

            return true;
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or SEHException)
        {
            error = ex.Message;
            return false;
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(
        [MarshalAs(UnmanagedType.LPWStr)] string appId);
}

internal sealed class ShellStartMenuShortcutRegistrar : IStartMenuShortcutRegistrar
{
    private const ushort VtLpwstr = 31;

    public ShortcutRegistrationResult EnsureShortcut(string appUserModelId, string exePath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new ShortcutRegistrationResult(false, null, "Windows notifications require Windows.");
        }

        try
        {
            var shortcutPath = GetShortcutPath();
            if (File.Exists(shortcutPath) && ExistingShortcutHasAppUserModelId(shortcutPath, appUserModelId))
            {
                return new ShortcutRegistrationResult(true, shortcutPath, null);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath) ?? string.Empty);
            CreateShortcut(shortcutPath, appUserModelId, exePath);
            return new ShortcutRegistrationResult(File.Exists(shortcutPath), shortcutPath, null);
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or COMException
            or ArgumentException)
        {
            return new ShortcutRegistrationResult(false, null, ex.Message);
        }
    }

    private static string GetShortcutPath()
    {
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        if (string.IsNullOrWhiteSpace(programs))
        {
            programs = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                "Programs");
        }

        return Path.Combine(programs, "WinAirReceiver.lnk");
    }

    private static bool ExistingShortcutHasAppUserModelId(string shortcutPath, string appUserModelId)
    {
        var shellLinkObject = new ShellLink();
        var shellLink = (IShellLinkW)(object)shellLinkObject;
        try
        {
            ((IPersistFile)shellLink).Load(shortcutPath, dwMode: 0);
            var key = PropertyKeys.AppUserModelId;
            ((IPropertyStore)shellLink).GetValue(ref key, out var value);
            try
            {
                return value.VariantType == VtLpwstr
                    && string.Equals(Marshal.PtrToStringUni(value.PointerValue), appUserModelId, StringComparison.Ordinal);
            }
            finally
            {
                PropVariantHandle.Clear(ref value);
            }
        }
        finally
        {
            if (Marshal.IsComObject(shellLinkObject))
            {
                Marshal.ReleaseComObject(shellLinkObject);
            }
        }
    }

    private static void CreateShortcut(string shortcutPath, string appUserModelId, string exePath)
    {
        var shellLinkObject = new ShellLink();
        var shellLink = (IShellLinkW)(object)shellLinkObject;
        try
        {
            shellLink.SetPath(exePath);
            shellLink.SetWorkingDirectory(Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory);
            shellLink.SetIconLocation(exePath, 0);

            using var appId = PropVariantHandle.FromString(appUserModelId);
            var key = PropertyKeys.AppUserModelId;
            var value = appId.Value;
            ((IPropertyStore)shellLink).SetValue(ref key, ref value);
            ((IPropertyStore)shellLink).Commit();
            ((IPersistFile)shellLink).Save(shortcutPath, remember: true);
        }
        finally
        {
            if (Marshal.IsComObject(shellLinkObject))
            {
                Marshal.ReleaseComObject(shellLinkObject);
            }
        }
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private sealed class ShellLink
    {
    }

    [ComImport]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);

        void GetIDList(out IntPtr ppidl);

        void SetIDList(IntPtr pidl);

        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszName, int cchMaxName);

        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);

        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszDir, int cchMaxPath);

        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);

        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszArgs, int cchMaxPath);

        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);

        void GetHotkey(out short pwHotkey);

        void SetHotkey(short wHotkey);

        void GetShowCmd(out int piShowCmd);

        void SetShowCmd(int iShowCmd);

        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszIconPath, int cchIconPath, out int piIcon);

        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);

        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);

        void Resolve(IntPtr hwnd, uint fFlags);

        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [Guid("0000010B-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);

        void IsDirty();

        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);

        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool remember);

        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);

        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }

    [ComImport]
    [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint cProps);

        void GetAt(uint iProp, out PropertyKey pkey);

        void GetValue(ref PropertyKey key, out NativePropVariant propVariant);

        void SetValue(ref PropertyKey key, ref NativePropVariant propVariant);

        void Commit();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey(Guid formatId, uint propertyId)
    {
        public Guid FormatId = formatId;
        public uint PropertyId = propertyId;
    }

    private static class PropertyKeys
    {
        public static PropertyKey AppUserModelId { get; } = new(
            new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),
            5);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePropVariant
    {
        public ushort VariantType;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public IntPtr PointerValue;
        public IntPtr PointerValue2;
    }

    private sealed class PropVariantHandle : IDisposable
    {
        private bool disposed;

        private PropVariantHandle(NativePropVariant value)
        {
            Value = value;
        }

        public NativePropVariant Value { get; private set; }

        public static PropVariantHandle FromString(string value)
        {
            return new PropVariantHandle(new NativePropVariant
            {
                VariantType = VtLpwstr,
                PointerValue = Marshal.StringToCoTaskMemUni(value)
            });
        }

        public static void Clear(ref NativePropVariant value)
        {
            if (value.VariantType != 0)
            {
                _ = PropVariantClear(ref value);
            }
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            var value = Value;
            _ = PropVariantClear(ref value);
            Value = value;
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref NativePropVariant propVariant);
    }
}
