using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>
/// How a piece of work grows with its input, measured in the same run so the machine's load cancels out: the work is run
/// on a small and a large input (<see cref="Factor"/> times the small one), and the large one's allocated bytes and time
/// are compared with the small one's. On Windows the time is the processor's work for this thread alone, so waiting for a
/// processor or for another test's garbage collection does not count; elsewhere it is the clock's. Linear work allocates and takes about <see cref="Factor"/> times as much; quadratic
/// work <see cref="Factor"/> squared (16 times). A test asserts the ratios stay under the quadratic one, where a
/// wall-clock limit failed whenever other builds ran beside the tests.
/// Where the small input takes well under a millisecond the test is <c>[NotInParallel]</c>: beside others, its thread
/// sometimes pays for a collection of their garbage, and that is many times its own work.
/// </summary>
public static class Growth
{
    /// <summary>The large input is this many times the small one.</summary>
    public const int Factor = 4;

    /// <summary>
    /// The highest allocation ratio accepted. Allocated bytes do not depend on the machine's load (the log parser and the
    /// HTML translation measure 4.00 to 4.04), so the limit stays close to linear.
    /// </summary>
    public const double AllocatedLimit = Factor * 1.5;

    /// <summary>
    /// The highest time ratio accepted: well over <see cref="Factor"/> (measured 3 to 4.5 on an idle machine; a native AOT
    /// publish beside the tests pushed the best-of-five ratio of the HTML translation to 10.3), under <see cref="Factor"/>
    /// squared (quadratic work, which load only makes slower still).
    /// </summary>
    public const double TimeLimit = Factor * 3.0;

    /// <summary>
    /// For work that shows its growth in time, not in bytes: quadratic work <see cref="Factor"/> times as large was
    /// measured at 12 to 13 times the time, right at <see cref="TimeLimit"/> (what is linear in it pulls it down). Over this many times it stands clear of any load: linear is 16 times, quadratic 256.
    /// </summary>
    public const int WideFactor = Factor * Factor;

    /// <summary><see cref="AllocatedLimit"/> for <see cref="WideFactor"/>.</summary>
    public const double WideAllocatedLimit = WideFactor * 1.5;

    /// <summary><see cref="TimeLimit"/> for <see cref="WideFactor"/>: as far from linear as from quadratic.</summary>
    public const double WideTimeLimit = WideFactor * 4.0;

    /// <summary>
    /// Runs <paramref name="work"/> on the small and the large input, once each to warm up, then <paramref name="rounds"/>
    /// times as a pair (small, then large, each after a garbage collection, so one run does not pay for the garbage
    /// of the run before), and returns the large one's ratio to the small one's: allocated bytes (exact, this thread's,
    /// the fewest of each size), and time as the least of each size (load only adds to a time, so the least is the one
    /// least disturbed). The large input is <paramref name="factor"/> times
    /// the small one.
    /// </summary>
    public static (double Allocated, double Time) Ratios(Action<int> work, int small, int rounds = 5, int factor = Factor)
    {
        ArgumentNullException.ThrowIfNull(work);
        var large = small * factor;
        work(small);
        work(large);
        GC.Collect();
        GC.WaitForPendingFinalizers();

        long smallBytes = long.MaxValue, largeBytes = long.MaxValue;
        long smallTime = long.MaxValue, largeTime = long.MaxValue;
        for (var i = 0; i < rounds; i++)
        {
            var (bytes, time) = Measure(work, small);
            smallBytes = Math.Min(smallBytes, bytes);
            smallTime = Math.Min(smallTime, time);
            (bytes, time) = Measure(work, large);
            largeBytes = Math.Min(largeBytes, bytes);
            largeTime = Math.Min(largeTime, time);
        }

        return ((double)largeBytes / Math.Max(1, smallBytes), (double)largeTime / Math.Max(1, smallTime));
    }

    private static (long Bytes, long Time) Measure(Action<int> work, int size)
    {
        GC.Collect(1); // only what is new: a full one goes through all that the tests before left, each time
        var before = GC.GetAllocatedBytesForCurrentThread();
        var started = ThreadTime();
        work(size);
        var time = ThreadTime() - started;
        return (GC.GetAllocatedBytesForCurrentThread() - before, time);
    }

    // In processor cycles or clock ticks: only ratios are taken. The work runs on the calling thread from start to end.
    private static long ThreadTime() =>
        OperatingSystem.IsWindows() && QueryThreadCycleTime(GetCurrentThread(), out var cycles) ? (long)cycles : Stopwatch.GetTimestamp();

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetCurrentThread();

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryThreadCycleTime(nint thread, out ulong cycles);
}
