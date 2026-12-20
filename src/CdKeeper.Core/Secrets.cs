using System.Runtime.InteropServices;
using System.Text;

namespace Strongthium.CdKeeper;

/// <summary>
/// Keeps a secret (the music-id server's API key) with Windows' data protection: only this Windows account on this PC
/// can read it back, so the settings file can be copied or seen without giving the key away.
/// </summary>
internal static partial class Secrets
{
    /// <summary>What a secret is mixed with, so that another program protecting data for the same account can't be
    /// handed this one to read.</summary>
    private static readonly byte[] Entropy = "Strongthium CD Keeper"u8.ToArray();

    public static string Protect(string secret)
    {
        var plain = Encoding.UTF8.GetBytes(secret);
        return Convert.ToBase64String(Call(plain, protect: true));
    }

    /// <summary>The secret again; null when it can't be read (another account's, or another PC's).</summary>
    public static string? Unprotect(string protectedText)
    {
        try
        {
            return Encoding.UTF8.GetString(Call(Convert.FromBase64String(protectedText), protect: false));
        }
        catch (Exception exception) when (exception is FormatException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static unsafe byte[] Call(byte[] data, bool protect)
    {
        fixed (byte* input = data)
        fixed (byte* entropy = Entropy)
        {
            var source = new Blob { Length = data.Length, Data = input };
            var mix = new Blob { Length = Entropy.Length, Data = entropy };
            Blob result = default;
            // No prompt: this runs without a person to answer one.
            const int UiForbidden = 0x1;
            var ok = protect
                ? CryptProtectData(ref source, null, ref mix, 0, 0, UiForbidden, out result)
                : CryptUnprotectData(ref source, 0, ref mix, 0, 0, UiForbidden, out result);
            if (!ok) throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
            try
            {
                return new ReadOnlySpan<byte>(result.Data, result.Length).ToArray();
            }
            finally
            {
                LocalFree((nint)result.Data);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct Blob
    {
        public int Length;
        public byte* Data;
    }

    [LibraryImport("crypt32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(ref Blob data, string? description, ref Blob entropy, nint reserved, nint prompt, int flags, out Blob result);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(ref Blob data, nint description, ref Blob entropy, nint reserved, nint prompt, int flags, out Blob result);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint memory);
}
