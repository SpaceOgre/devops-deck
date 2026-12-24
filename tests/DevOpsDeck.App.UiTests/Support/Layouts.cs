using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;

namespace DevOpsDeck.App.UiTests.Support;

/// <summary>Letting a window lay out and its queued work run. Call on the headless UI thread.</summary>
internal static class Layouts
{
    /// <summary>
    /// Runs the queued work, then lays out, <paramref name="rounds"/> times: a layout may queue work (a size changed) that
    /// asks for another. Nothing that waits for a task goes on in between; <see cref="SettleAsync"/> lets it.
    /// </summary>
    public static void Settle(Layoutable view, int rounds = 3)
    {
        for (var i = 0; i < rounds; i++)
        {
            Dispatcher.UIThread.RunJobs();
            view.UpdateLayout();
        }
    }

    /// <summary>
    /// Lays out, then runs the queued work and what waits for it, three times: a resize lays out, the window places the
    /// side pane from the new widths (which lays out again), the views settle.
    /// </summary>
    public static async Task SettleAsync(Layoutable view)
    {
        for (var i = 0; i < 3; i++)
        {
            view.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            await Task.Yield();
        }
    }

    /// <summary>Runs the queued work, a render tick (which lays out every window) and what that queued.</summary>
    public static void SettleWithRenderTick()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    /// Until the window as it is now is drawn, which is what a hit test reads. One render tick is not always enough: it draws
    /// the frame before when that one was still on its way.
    /// </summary>
    public static async Task DrawnAsync(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        var drawn = ElementComposition.GetElementVisual(window)!.Compositor.RequestCompositionBatchCommitAsync().Rendered;
        await DevOpsDeck.App.Tests.Support.Wait.UntilAsync(() => drawn.IsCompleted, "the window's frame", SettleWithRenderTick);
    }

    /// <summary>Gives the window a width and lays it out once, for a sweep over a pane without a side pane or a list.</summary>
    public static void ToWidth(Window window, double width)
    {
        window.Width = width;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    /// <summary><see cref="Wait.UntilAsync"/> while the queued work runs and <paramref name="view"/> lays out.</summary>
    public static Task UntilAsync(Layoutable view, Func<bool> condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string what = "") =>
        DevOpsDeck.App.Tests.Support.Wait.UntilAsync(condition, what, () => Settle(view));
}
