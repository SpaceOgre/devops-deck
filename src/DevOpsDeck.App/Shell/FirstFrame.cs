using Avalonia.Controls;
using Avalonia.Rendering.Composition;

namespace DevOpsDeck.App.Shell;

/// <summary>Tells when an opened window has drawn its next frame, its first when asked as it opens.</summary>
internal static class FirstFrame
{
    /// <summary>
    /// Calls <paramref name="drawn"/>, on any thread, once the render thread has drawn the frame. A window that draws none (it
    /// is minimised) does not call it.
    /// </summary>
    public static void WhenDrawn(Window window, Action drawn) => window.RequestAnimationFrame(_ =>
    {
        // Called as the frame starts, before its layout and render; the batch this frame commits completes Rendered once
        // the render thread has drawn it.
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
