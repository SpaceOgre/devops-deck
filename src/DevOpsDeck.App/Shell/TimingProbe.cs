using System.Diagnostics;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Threading;
using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Shell;

/// <summary>A page whose refresh the timing probe can wait for: the lists refreshed and what the selection loads again.</summary>
public interface IMeasuredRefresh
{
    /// <summary>Refreshes the page (as F5 does) and completes once the refresh and the selection's reloads are applied.</summary>
    Task RefreshAndWaitAsync();
}

/// <summary>
/// Measures the detail pane for performance checks. With <c>--timing-probe &lt;file&gt;</c> (and usually
/// <c>--fixtures fixtures/stress --view pullrequests --action ...</c>) the app opens at 1440 x 900, waits for the page to
/// load, then runs each <c>--action</c> in turn and appends to <c>&lt;file&gt;</c> the milliseconds from starting it to
/// the page being loaded and laid out (<c>select-pull-request:5102: 812 ms</c>), when code blocks were still being
/// coloured the milliseconds to their views being coloured and laid out (<c>code coloured at 1104 ms</c>), and the longest
/// pause of the UI thread over both (see below). Then, on a page that is an
/// <see cref="IMeasuredRefresh"/>, it refreshes <see cref="Refreshes"/> times and appends each refresh's duration and the
/// longest pause of the UI thread meanwhile (the longest gap between two turns of a low-priority heartbeat on the
/// dispatcher: what a click or a key would have waited). Then it exits. Without the argument it does nothing. The step
/// <see cref="MemoryAction"/> measures memory instead of starting an action.
/// </summary>
internal static class TimingProbe
{
    public const string Argument = "--timing-probe";

    /// <summary>How many refreshes are measured.</summary>
    public const int Refreshes = 5;

    private static readonly TimeSpan _loadTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Runs the probe once the window has opened, instead of the usual <c>--action</c> run; then shuts down.</summary>
    public static void Attach(Window window, MainWindowViewModel viewModel, string output, string? actions, bool fixtureMode, Action shutdown)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(viewModel);
        window.Width = Screenshot.Width;
        window.Height = Screenshot.Height;
        window.Opened += async (_, _) =>
        {
            var lines = new List<string>();
            try
            {
                await viewModel.WhenIdleAsync().WaitAsync(_loadTimeout);
                await LaidOutAsync(window);
                foreach (var name in (actions ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (string.Equals(name, MemoryAction, StringComparison.OrdinalIgnoreCase))
                    {
                        lines.Add(Memory());
                        continue;
                    }

                    var monitor = PauseMonitor.Start();
                    var watch = Stopwatch.StartNew();
                    // The same refusals as the usual --action run.
                    var started = AppArguments.RefusedAction(name, fixtureMode) is null && viewModel.StartAction(name);
                    await viewModel.WhenIdleAsync().WaitAsync(_loadTimeout);
                    await LaidOutAsync(window);
                    var elapsed = watch.Elapsed;

                    // Code blocks are coloured after the page is idle: off the UI thread, then their views render again.
                    var colours = string.Empty;
                    if (CodeColours.Pending > 0)
                    {
                        await CodeColours.WhenIdleAsync().WaitAsync(_loadTimeout);
                        await LaidOutAsync(window);
                        colours = $", code coloured at {Ms(watch.Elapsed)} ms";
                    }

                    await Task.Delay(TimeSpan.FromMilliseconds(300));
                    var longest = await monitor.StopAsync();
                    lines.Add($"{name}: {Ms(elapsed)} ms{(started ? string.Empty : " (not started)")}{colours}, longest UI pause {Ms(longest)} ms");
                }

                if (viewModel.CurrentPage is IMeasuredRefresh page)
                {
                    for (var i = 1; i <= Refreshes; i++)
                    {
                        var monitor = PauseMonitor.Start();
                        var watch = Stopwatch.StartNew();
                        await page.RefreshAndWaitAsync().WaitAsync(_loadTimeout);
                        await LaidOutAsync(window);
                        var elapsed = watch.Elapsed;
                        await Task.Delay(TimeSpan.FromMilliseconds(300));
                        var longest = await monitor.StopAsync();
                        lines.Add($"refresh {i.ToString(CultureInfo.InvariantCulture)}: {Ms(elapsed)} ms, longest UI pause {Ms(longest)} ms");
                    }
                }
            }
            catch (TimeoutException)
            {
                lines.Add("timed out waiting for the page");
            }

            File.AppendAllLines(output, lines);
            shutdown();
        };
    }

    /// <summary>
    /// A step that measures instead of acting: the managed heap after a full, compacting collection and the process's
    /// private bytes (<c>memory: heap 41.2 MB, private 182.0 MB</c>), so a run can compare before and after opening files.
    /// </summary>
    public const string MemoryAction = "memory";

    private static string Memory()
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        var heap = GC.GetTotalMemory(forceFullCollection: false);
        using var process = Process.GetCurrentProcess();
        return $"memory: heap {Mb(heap)} MB, private {Mb(process.PrivateMemorySize64)} MB";
    }

    private static string Mb(long bytes) => (bytes / (1024.0 * 1024)).ToString("F1", CultureInfo.InvariantCulture);

    internal static string? ReadOutputPath(IReadOnlyList<string>? args) => StartupProbe.ReadValue(args, Argument);

    private static string Ms(TimeSpan time) => time.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture);

    // Lays the window out now (the cost of creating and measuring the controls is part of what is timed), then lets the
    // dispatcher finish what layout posted.
    private static async Task LaidOutAsync(Window window)
    {
        window.UpdateLayout();
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        window.UpdateLayout();
    }

    private sealed class PauseMonitor
    {
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private bool _running = true;
        private TimeSpan _longest;
        private Task _loop = Task.CompletedTask;

        public static PauseMonitor Start()
        {
            var monitor = new PauseMonitor();
            monitor._loop = monitor.RunAsync();
            return monitor;
        }

        public async Task<TimeSpan> StopAsync()
        {
            _running = false;
            await _loop;
            return _longest;
        }

        private async Task RunAsync()
        {
            var last = _watch.Elapsed;
            while (_running)
            {
                // Background: below input, layout and rendering, so every pause they cause shows; above idle work.
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var now = _watch.Elapsed;
                if (now - last > _longest)
                {
                    _longest = now - last;
                }

                last = now;
            }
        }
    }
}
