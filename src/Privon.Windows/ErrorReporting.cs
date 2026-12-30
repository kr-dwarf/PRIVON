using System.Runtime.InteropServices;

namespace Privon.Windows;

/// <summary>
/// 0.6.0 (docs/lifetime.md §8) -- asks Windows Error Reporting to leave the heap out of what it collects when this process fails, so that text PRIVON
/// holds in memory is not carried into a report. It does not govern dumps the user configured (LocalDumps), other tools' dumps or the hibernation file.
/// </summary>
public static class ErrorReporting
{
    internal const uint NoHeap = 0x1;   // WER_FAULT_REPORTING_FLAG_NOHEAP

    /// <summary>True when Windows accepted it. Never throws: a failure changes nothing else PRIVON does.</summary>
    public static bool ExcludeHeapFromReports()
    {
        try
        {
            if (WerGetFlags(GetCurrentProcess(), out uint flags) != 0) flags = 0;
            return WerSetFlags(flags | NoHeap) == 0;
        }
        catch
        {
            return false;
        }
    }

    internal static uint CurrentFlags() => WerGetFlags(GetCurrentProcess(), out uint flags) == 0 ? flags : 0;

    [DllImport("kernel32.dll")]
    private static extern int WerSetFlags(uint flags);

    [DllImport("kernel32.dll")]
    private static extern int WerGetFlags(nint process, out uint flags);

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();
}
