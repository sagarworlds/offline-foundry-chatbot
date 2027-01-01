using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace FoundryChatBot.Services;

/// <summary>
/// Encrypts and decrypts user-scoped secrets (such as REST API keys) using Windows DPAPI.
/// </summary>
public static class DpapiSecretProtector
{
    private const string Prefix = "dpapi:";
    private const int CryptProtectUiForbidden = 0x1;

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("FoundryChatBot.RestApiKey.v1");

    public static string Protect(string? plainText)
    {
        if (string.IsNullOrEmpty(plainText))
            return string.Empty;

        byte[] inputBytes = Encoding.UTF8.GetBytes(plainText);
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows DPAPI protection is only supported on Windows.");
        }

        byte[] protectedBytes = CryptProtect(inputBytes);
        return Prefix + Convert.ToBase64String(protectedBytes);
    }

    public static string Unprotect(string? protectedText)
    {
        if (string.IsNullOrWhiteSpace(protectedText))
            return string.Empty;

        if (!protectedText.StartsWith(Prefix, StringComparison.Ordinal))
        {
            // Legacy/plain fallback if manually provided before saving
            return protectedText;
        }

        if (!OperatingSystem.IsWindows())
            return string.Empty;

        try
        {
            byte[] cipherBytes = Convert.FromBase64String(protectedText[Prefix.Length..]);
            byte[] plainBytes = CryptUnprotect(cipherBytes);
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return string.Empty;
        }
    }

    private static byte[] CryptProtect(byte[] data)
    {
        var inputBlob = new DataBlob();
        var entropyBlob = new DataBlob();
        var outputBlob = new DataBlob();

        try
        {
            inputBlob = CreateBlob(data);
            entropyBlob = CreateBlob(Entropy);

            if (!CryptProtectData(ref inputBlob, "FoundryChatBot", ref entropyBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, ref outputBlob))
            {
                throw new CryptographicException(Marshal.GetLastWin32Error());
            }

            byte[] result = new byte[outputBlob.cbData];
            if (outputBlob.cbData > 0)
            {
                Marshal.Copy(outputBlob.pbData, result, 0, outputBlob.cbData);
            }
            return result;
        }
        finally
        {
            FreeBlob(ref inputBlob);
            FreeBlob(ref entropyBlob);
            if (outputBlob.pbData != IntPtr.Zero)
            {
                LocalFree(outputBlob.pbData);
            }
        }
    }

    private static byte[] CryptUnprotect(byte[] cipherData)
    {
        var inputBlob = new DataBlob();
        var entropyBlob = new DataBlob();
        var outputBlob = new DataBlob();

        try
        {
            inputBlob = CreateBlob(cipherData);
            entropyBlob = CreateBlob(Entropy);

            if (!CryptUnprotectData(ref inputBlob, IntPtr.Zero, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, ref outputBlob))
            {
                throw new CryptographicException(Marshal.GetLastWin32Error());
            }

            byte[] result = new byte[outputBlob.cbData];
            if (outputBlob.cbData > 0)
            {
                Marshal.Copy(outputBlob.pbData, result, 0, outputBlob.cbData);
            }
            return result;
        }
        finally
        {
            FreeBlob(ref inputBlob);
            FreeBlob(ref entropyBlob);
            if (outputBlob.pbData != IntPtr.Zero)
            {
                LocalFree(outputBlob.pbData);
            }
        }
    }

    private static DataBlob CreateBlob(byte[] bytes)
    {
        if (bytes.Length == 0)
            return default;

        IntPtr ptr = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        return new DataBlob { cbData = bytes.Length, pbData = ptr };
    }

    private static void FreeBlob(ref DataBlob blob)
    {
        if (blob.pbData != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(blob.pbData);
            blob.pbData = IntPtr.Zero;
            blob.cbData = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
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
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        ref DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        ref DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
