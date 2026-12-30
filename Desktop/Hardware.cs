using Microsoft.Win32;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
namespace Desktop;

static class Hardware
{
    [DllImport("kernel32.dll")] static extern bool GetPhysicallyInstalledSystemMemory(out ulong kb);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string? device, uint i, ref Display display, uint flags);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Display
    {
        public int size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string text;
        public uint flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string key;
    }
    [DllImport("psapi.dll", SetLastError = true)]
    static extern bool QueryWorkingSet(IntPtr process, [Out] UIntPtr[] pages, int size);
    public static double PrivateMiB(IntPtr process)
    {
        var pages = new UIntPtr[131073];
        if (!QueryWorkingSet(process, pages, pages.Length * IntPtr.Size))
            return -1;
        long count = 0;
        for (int i = 1; i <= (int)pages[0]; i++)
        if (((ulong)pages[i] & 0x100) == 0)
            count++;
        return count * Environment.SystemPageSize / 1048576d;
    }
    public static string Report(string root)
    {
        var d = new Display { size = Marshal.SizeOf<Display>() };
        string gpu = "—";
        for (uint i = 0; EnumDisplayDevices(null, i, ref d, 0); i++)
        if ((d.flags & 4) != 0)
        {
            gpu = d.text;
            break;
        }
        string cpu = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "—")?.ToString() ?? "—";
        var ram = GetPhysicallyInstalledSystemMemory(out ulong kb) ? $"{kb / 1048576d:N1} GiB" : "—";
        var space = new DriveInfo(Path.GetPathRoot(root)!).AvailableFreeSpace / 1073741824d;
        return $"OS    Windows {Environment.OSVersion.Version}  •  {RuntimeInformation.OSArchitecture}\nCPU    {cpu.Trim()}  ·  {Environment.ProcessorCount} threads\nGPU    {gpu}\nRAM    {ram}\nDisplay    {GetSystemMetrics(0)} × {GetSystemMetrics(1)} px\nDisk    {space:N1} GiB free";
    }
}
