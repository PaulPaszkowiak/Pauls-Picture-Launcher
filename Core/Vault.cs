using System.Runtime.InteropServices;
using System.Security.Cryptography;
namespace Picture;

public static class Vault
{
    [StructLayout(LayoutKind.Sequential)]
    struct Blob
    {
        public int Length; public IntPtr Ptr;
    }
    [DllImport("crypt32.dll", SetLastError = true)] static extern bool CryptProtectData(ref Blob input, IntPtr desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("crypt32.dll", SetLastError = true)] static extern bool CryptUnprotectData(ref Blob input, IntPtr desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
    static byte[] Transform(byte[] bytes, bool encrypt)
    {
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        var input = new Blob { Length = bytes.Length, Ptr = pin.AddrOfPinnedObject() };
        Blob result = default;
        try
        {
            if (!(encrypt ? CryptProtectData(ref input, 0, 0, 0, 0, 1, out result) : CryptUnprotectData(ref input, 0, 0, 0, 0, 1, out result)))
                throw new CryptographicException();
            byte[] copy = new byte[result.Length];
            Marshal.Copy(result.Ptr, copy, 0, copy.Length);
            return copy;
        }
        finally { pin.Free(); if (result.Ptr != 0) LocalFree(result.Ptr); }
    }
    public static void Write(string file, byte[] bytes) => File.WriteAllBytes(file, Transform(bytes, true));
    public static byte[] Read(string file) => Transform(File.ReadAllBytes(file), false);
}

