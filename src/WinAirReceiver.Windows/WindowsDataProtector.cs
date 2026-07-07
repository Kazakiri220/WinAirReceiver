// SPDX-License-Identifier: GPL-3.0-or-later

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace WinAirReceiver.Windows;

internal static class WindowsDataProtector
{
    private const int CryptProtectUiForbidden = 0x1;

    public static string ProtectString(string value)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("DPAPI protection requires Windows.");
        }

        var bytes = Encoding.UTF8.GetBytes(value);
        var protectedBytes = Protect(bytes);
        return Convert.ToBase64String(protectedBytes);
    }

    public static bool TryUnprotectString(string protectedValue, out string value)
    {
        value = string.Empty;
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(protectedValue))
        {
            return false;
        }

        try
        {
            var protectedBytes = Convert.FromBase64String(protectedValue);
            var bytes = Unprotect(protectedBytes);
            value = Encoding.UTF8.GetString(bytes);
            return true;
        }
        catch (Exception ex) when (ex is FormatException or Win32Exception or ArgumentException)
        {
            value = string.Empty;
            return false;
        }
    }

    private static byte[] Protect(byte[] data)
    {
        var input = CreateBlob(data);
        try
        {
            if (!CryptProtectData(
                    ref input,
                    null,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    out var output))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            try
            {
                return CopyBlob(output);
            }
            finally
            {
                FreeLocal(output.pbData);
            }
        }
        finally
        {
            FreeHGlobal(input.pbData);
        }
    }

    private static byte[] Unprotect(byte[] data)
    {
        var input = CreateBlob(data);
        try
        {
            if (!CryptUnprotectData(
                    ref input,
                    out var description,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    out var output))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            try
            {
                return CopyBlob(output);
            }
            finally
            {
                FreeLocal(description);
                FreeLocal(output.pbData);
            }
        }
        finally
        {
            FreeHGlobal(input.pbData);
        }
    }

    private static DataBlob CreateBlob(byte[] data)
    {
        var blob = new DataBlob
        {
            cbData = data.Length,
            pbData = Marshal.AllocHGlobal(data.Length)
        };
        Marshal.Copy(data, 0, blob.pbData, data.Length);
        return blob;
    }

    private static byte[] CopyBlob(DataBlob blob)
    {
        if (blob.cbData == 0 || blob.pbData == IntPtr.Zero)
        {
            return [];
        }

        var data = new byte[blob.cbData];
        Marshal.Copy(blob.pbData, data, 0, data.Length);
        return data;
    }

    private static void FreeHGlobal(IntPtr value)
    {
        if (value != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(value);
        }
    }

    private static void FreeLocal(IntPtr value)
    {
        if (value != IntPtr.Zero)
        {
            LocalFree(value);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;

        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        out IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
