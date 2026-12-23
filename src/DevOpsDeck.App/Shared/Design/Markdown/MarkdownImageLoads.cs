namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>
/// The image loads of every <see cref="Controls.MarkdownView"/> still in flight, so <c>--screenshot</c> can wait for
/// them (images load asynchronously, as they come near the visible area) instead of rendering empty space.
/// </summary>
public static class MarkdownImageLoads
{
    private static readonly PendingWork _pending = new();

    /// <summary>How many image loads have started and not finished.</summary>
    public static int Pending => _pending.Count;

    /// <summary>Completes once no image load is in flight (at once when none is).</summary>
    public static Task WhenIdleAsync() => _pending.WhenIdleAsync();

    /// <summary>Counts <paramref name="load"/> as in flight until it ends, however it ends.</summary>
    public static Task<T> TrackAsync<T>(Func<Task<T>> load) => _pending.TrackAsync(load);
}
