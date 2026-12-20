using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace DockPassword.Engine
{
    /// <summary>Cifra e decifra l'archivio. Lancia <see cref="CryptographicException"/> se non riesce.</summary>
    public interface IProtector
    {
        byte[] Protect(byte[] plain);
        byte[] Unprotect(byte[] data);
    }

    /// <summary>
    /// Cifratura di Windows (DPAPI) legata all'utente: nessuna password da ricordare, ma l'archivio si apre solo
    /// con lo stesso utente di Windows sullo stesso computer.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public sealed class WindowsProtector : IProtector
    {
        private const int UiForbidden = 1;

        public byte[] Protect(byte[] plain) => Run(plain, encrypt: true);

        public byte[] Unprotect(byte[] data) => Run(data, encrypt: false);

        private static byte[] Run(byte[] input, bool encrypt)
        {
            var handle = GCHandle.Alloc(input, GCHandleType.Pinned);
            var output = default(Blob);
            try
            {
                var source = new Blob { Size = input.Length, Data = handle.AddrOfPinnedObject() };
                bool ok = encrypt
                    ? CryptProtectData(ref source, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output)
                    : CryptUnprotectData(ref source, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output);
                if (!ok) throw new CryptographicException(Marshal.GetLastWin32Error());
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                // Non lasciare il testo in chiaro nella memoria restituita a Windows.
                Marshal.Copy(new byte[output.Size], 0, output.Data, output.Size);
                return result;
            }
            finally
            {
                handle.Free();
                if (output.Data != IntPtr.Zero) LocalFree(output.Data);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Blob
        {
            public int Size;
            public IntPtr Data;
        }

        [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptProtectData(ref Blob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

        [DllImport("crypt32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);
    }
}
