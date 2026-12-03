using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MemoryCleanerApp;

internal enum MemoryCleanOperation
{
    WorkingSets,
    StandbyList,
    FileCache,
    ModifiedPages,
    CombinePages
}

internal sealed record MemorySnapshot(long TotalMB, long AvailableMB)
{
    public long UsedMB => Math.Max(0, TotalMB - AvailableMB);
}

internal sealed record MemoryCleanResult(bool Success, string Detail, long BeforeAvailableMB, long AfterAvailableMB, long BeforeUsedMB, long AfterUsedMB);

internal sealed class MemoryCleanerService
{
    private static readonly HashSet<string> ProcessExclusions = new(StringComparer.OrdinalIgnoreCase)
    {
        "svchost", "dwm", "explorer", "MsMpEng", "OmenCommandCenterBackground", "OmenCap"
    };
    private readonly object _gate = new();

    public MemorySnapshot GetMemoryInfo()
    {
        var status = new NativeMethods.MEMORYSTATUSEX { Length = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
        if (!NativeMethods.GlobalMemoryStatusEx(ref status))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());

        return new MemorySnapshot(ToMB(status.TotalPhysical), ToMB(status.AvailablePhysical));
    }

    public MemoryCleanResult Clean(MemoryCleanOperation operation)
    {
        lock (_gate)
        {
            var before = GetMemoryInfo();
            if (!EnableRequiredPrivileges())
                return Result(false, "Could not enable required Windows privileges. Run as administrator.", before, GetMemoryInfo());

            bool success;
            string detail;
            switch (operation)
            {
                case MemoryCleanOperation.WorkingSets:
                    success = TrimWorkingSets(out detail);
                    break;
                case MemoryCleanOperation.StandbyList:
                    success = SendMemoryListCommand(NativeMethods.MemoryPurgeStandbyList, out detail);
                    break;
                case MemoryCleanOperation.FileCache:
                    success = FlushFileCache(out detail);
                    break;
                case MemoryCleanOperation.ModifiedPages:
                    success = SendMemoryListCommand(NativeMethods.MemoryFlushModifiedList, out detail);
                    break;
                case MemoryCleanOperation.CombinePages:
                    success = CombinePages(out detail);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(operation));
            }

            var after = GetMemoryInfo();
            return Result(success, detail, before, after);
        }
    }

    private static MemoryCleanResult Result(bool success, string detail, MemorySnapshot before, MemorySnapshot after) =>
        new(success, detail, before.AvailableMB, after.AvailableMB, before.UsedMB, after.UsedMB);

    private static bool TrimWorkingSets(out string detail)
    {
        int trimmed = 0, skipped = 0, failed = 0;
        var ownName = Process.GetCurrentProcess().ProcessName;
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (ProcessExclusions.Contains(process.ProcessName) ||
                    string.Equals(process.ProcessName, ownName, StringComparison.OrdinalIgnoreCase))
                {
                    skipped++;
                    continue;
                }

                if (NativeMethods.EmptyWorkingSet(process.Handle)) trimmed++;
                else failed++;
            }
            catch
            {
                failed++;
            }
            finally
            {
                process.Dispose();
            }
        }

        detail = $"Trimmed {trimmed}; skipped {skipped}; inaccessible or failed {failed} processes.";
        return trimmed > 0 && failed < Math.Max(10, trimmed);
    }

    private static bool SendMemoryListCommand(int command, out string detail)
    {
        var status = NativeMethods.NtSetSystemInformation(
            NativeMethods.SystemMemoryListInformation, ref command, sizeof(int));
        detail = status == 0 ? "Windows accepted the memory-list command." : $"Windows returned NTSTATUS 0x{status:X8}.";
        return status == 0;
    }

    private static bool FlushFileCache(out string detail)
    {
        var cacheInfo = new NativeMethods.SYSTEM_FILECACHE_INFORMATION
        {
            MinimumWorkingSet = new IntPtr(-1),
            MaximumWorkingSet = new IntPtr(-1)
        };
        var status = NativeMethods.NtSetSystemInformation(
            NativeMethods.SystemFileCacheInformationEx, ref cacheInfo, Marshal.SizeOf<NativeMethods.SYSTEM_FILECACHE_INFORMATION>());
        detail = status == 0 ? "Windows accepted the file-cache command." : $"Windows returned NTSTATUS 0x{status:X8}.";
        return status == 0;
    }

    private static bool CombinePages(out string detail)
    {
        var info = new NativeMethods.MEMORY_COMBINE_INFORMATION_EX();
        var status = NativeMethods.NtSetSystemInformation(
            NativeMethods.SystemCombinePhysicalMemoryInformation, ref info, Marshal.SizeOf<NativeMethods.MEMORY_COMBINE_INFORMATION_EX>());
        detail = status == 0 ? $"Windows combined {info.PagesCombined.ToUInt64():N0} pages." : $"Windows returned NTSTATUS 0x{status:X8}.";
        return status == 0;
    }

    private static bool EnableRequiredPrivileges() =>
        EnablePrivilege("SeProfileSingleProcessPrivilege") && EnablePrivilege("SeIncreaseQuotaPrivilege");

    private static bool EnablePrivilege(string privilegeName)
    {
        IntPtr token = IntPtr.Zero;
        try
        {
            if (!NativeMethods.OpenProcessToken(Process.GetCurrentProcess().Handle,
                    NativeMethods.TokenAdjustPrivileges | NativeMethods.TokenQuery, out token) ||
                !NativeMethods.LookupPrivilegeValue(null, privilegeName, out var luid))
                return false;

            var privileges = new NativeMethods.TOKEN_PRIVILEGES
            {
                PrivilegeCount = 1,
                Luid = luid,
                Attributes = NativeMethods.SePrivilegeEnabled
            };
            Marshal.SetLastPInvokeError(0);
            return NativeMethods.AdjustTokenPrivileges(token, false, ref privileges, 0, IntPtr.Zero, IntPtr.Zero)
                && Marshal.GetLastWin32Error() == 0;
        }
        finally
        {
            if (token != IntPtr.Zero) NativeMethods.CloseHandle(token);
        }
    }

    private static long ToMB(ulong bytes) => (long)(bytes / 1_048_576UL);

    private static class NativeMethods
    {
        internal const int SystemFileCacheInformationEx = 81;
        internal const int SystemMemoryListInformation = 80;
        internal const int SystemCombinePhysicalMemoryInformation = 130;
        internal const int MemoryFlushModifiedList = 3;
        internal const int MemoryPurgeStandbyList = 4;
        internal const uint TokenAdjustPrivileges = 0x0020;
        internal const uint TokenQuery = 0x0008;
        internal const uint SePrivilegeEnabled = 0x00000002;

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

        [DllImport("ntdll.dll")]
        internal static extern int NtSetSystemInformation(int informationClass, ref int information, int length);

        [DllImport("ntdll.dll")]
        internal static extern int NtSetSystemInformation(int informationClass, ref SYSTEM_FILECACHE_INFORMATION information, int length);

        [DllImport("ntdll.dll")]
        internal static extern int NtSetSystemInformation(int informationClass, ref MEMORY_COMBINE_INFORMATION_EX information, int length);

        [DllImport("psapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EmptyWorkingSet(IntPtr process);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool LookupPrivilegeValue(string? systemName, string name, out LUID luid);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TOKEN_PRIVILEGES state,
            uint bufferLength, IntPtr previousState, IntPtr returnLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(IntPtr handle);

        [StructLayout(LayoutKind.Sequential)]
        internal struct MEMORYSTATUSEX
        {
            internal uint Length;
            internal uint MemoryLoad;
            internal ulong TotalPhysical;
            internal ulong AvailablePhysical;
            internal ulong TotalPageFile;
            internal ulong AvailablePageFile;
            internal ulong TotalVirtual;
            internal ulong AvailableVirtual;
            internal ulong AvailableExtendedVirtual;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SYSTEM_FILECACHE_INFORMATION
        {
            internal IntPtr CurrentSize;
            internal IntPtr PeakSize;
            internal uint PageFaultCount;
            internal IntPtr MinimumWorkingSet;
            internal IntPtr MaximumWorkingSet;
            internal IntPtr CurrentSizeIncludingTransitionInPages;
            internal IntPtr PeakSizeIncludingTransitionInPages;
            internal uint TransitionRePurposeCount;
            internal uint Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MEMORY_COMBINE_INFORMATION_EX
        {
            internal IntPtr Handle;
            internal UIntPtr PagesCombined;
            internal uint Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct LUID { internal uint LowPart; internal int HighPart; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct TOKEN_PRIVILEGES { internal uint PrivilegeCount; internal LUID Luid; internal uint Attributes; }
    }
}
