using System.Runtime;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;

namespace CrossForge.App.Helpers;

/// <summary>
/// Releases idle managed heaps, SQLite pools, and OS working-set pages when hidden to System Tray.
/// </summary>
public static class MemoryTrimmer
{
    public static void TrimForBackgroundTray()
    {
        try
        {
            SqliteConnection.ClearAllPools();

            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);

            EmptyWorkingSet(GetCurrentProcess());
        }
        catch
        {
            // Best-effort memory trim; never throw in background transition
        }
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(nint hProcess);
}
