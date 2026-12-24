using System.Globalization;
using Avalonia.Controls;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// Measures cold start for performance checks. With <c>--startup-probe &lt;file&gt;</c> the app appends the milliseconds
/// from process start until the main window's first frame is drawn (the render thread has drawn the frame that followed
/// <c>Window.Opened</c>), then exits once the UI thread is idle. Without the argument it does nothing. With
/// <c>--startup-stages</c> too, the stages are written as well (<see cref="StartupStages"/>).
/// </summary>
/// <remarks>
/// Up to 2026-12-17 the probe wrote the time at which the UI thread first reached background priority after
/// <c>Opened</c> (now the <see cref="StartupStages.Idle"/> stage). That instant races with the first page's data: with
/// fixtures it came either just after the first frame or after home's lists were laid out, 150 to 250 ms later, so its
/// spread was wide and it grew as home gained lists.
/// </remarks>
internal static class StartupProbe
{
    public const string Argument = "--startup-probe";

    public static void Attach(Window window, IReadOnlyList<string>? args, Action shutdown)
    {
        var output = ReadOutputPath(args);
        if (output is null)
        {
            return;
        }

        window.Opened += async (_, _) =>
        {
            StartupStages.Mark(StartupStages.Opened);
            var drawn = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
            window.RequestAnimationFrame(_ =>
            {
                // Called as the first frame starts, before its layout and render; the batch this frame commits completes
                // Rendered once the render thread has drawn it.
                if (ElementComposition.GetElementVisual(window)?.Compositor is { } compositor)
                {
                    compositor.RequestCompositionBatchCommitAsync().Rendered.ContinueWith(
                        _ => drawn.TrySetResult(StartupStages.SinceProcessStart()),
                        CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                }
                else
                {
                    drawn.TrySetResult(StartupStages.SinceProcessStart());
                }
            });
            await Dispatcher.UIThread.InvokeAsync(() => StartupStages.Mark(StartupStages.Idle), DispatcherPriority.Background);
            var firstFrame = await drawn.Task;
            StartupStages.Mark(StartupStages.FirstFrame, firstFrame);
            File.AppendAllText(output, firstFrame.ToString("F0", CultureInfo.InvariantCulture) + Environment.NewLine);
            StartupStages.Write();
            shutdown();
        };
    }

    internal static string? ReadOutputPath(IReadOnlyList<string>? args) => ReadValue(args, Argument);

    /// <summary>The value after <paramref name="argument"/> on the command line, or null.</summary>
    internal static string? ReadValue(IReadOnlyList<string>? args, string argument)
    {
        if (args is null)
        {
            return null;
        }

        for (var i = 0; i < args.Count - 1; i++)
        {
            if (string.Equals(args[i], argument, StringComparison.Ordinal))
            {
                return args[i + 1];
            }
        }

        return null;
    }
}
