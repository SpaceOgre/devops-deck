using Avalonia.Controls;
using Avalonia.Rendering.Composition;

namespace DevOpsDeck.App.Shell;

/// <summary>When a window's first frame is on the screen: the render thread has drawn the frame that followed <c>Opened</c>.</summary>
internal static class FirstFrame
{
    /// <summary>Calls <paramref name="drawn"/> once, on the render thread. To be called as the window opens.</summary>
    public static void Tell(Window window, Action drawn) => window.RequestAnimationFrame(_ =>
    {
        // Called as the first frame starts, before its layout and render; the batch this frame commits completes Rendered
        // once the render thread has drawn it.
        if (ElementComposition.GetElementVisual(window)?.Compositor is { } compositor)
        {
            compositor.RequestCompositionBatchCommitAsync().Rendered.ContinueWith(
                _ => drawn(),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
        else
        {
            drawn();
        }
    });
}
