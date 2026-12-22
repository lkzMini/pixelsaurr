using System.Globalization;
using System.Runtime.InteropServices;

namespace Pixelsaurr.Imaging;

/// <summary>How much memory can be taken without making the computer swap.</summary>
internal static partial class SystemMemory
{
    /// <summary>In bytes; more than there can be when the system does not say.</summary>
    public static long Available()
    {
        if (OperatingSystem.IsWindows())
        {
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            return GlobalMemoryStatusEx(ref status) ? (long)Math.Min(status.AvailablePhysical, status.AvailableCommit) : long.MaxValue;
        }

        const string Available = "MemAvailable:";
        const string Info = "/proc/meminfo";
        var line = File.Exists(Info) ? File.ReadLines(Info).FirstOrDefault(l => l.StartsWith(Available, StringComparison.Ordinal)) : null;
        return line is null ? long.MaxValue : FromMeminfo(line[Available.Length..]);
    }

    /// <summary>"  8123456 kB".</summary>
    internal static long FromMeminfo(string value) =>
        long.TryParse(value.Replace("kB", string.Empty, StringComparison.Ordinal), NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var kilobytes)
            ? kilobytes * 1024
            : long.MaxValue;

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint Load;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalCommit;
        public ulong AvailableCommit;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }
}
