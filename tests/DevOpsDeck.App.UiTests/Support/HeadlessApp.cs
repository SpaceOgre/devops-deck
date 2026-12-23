using Avalonia;
using Avalonia.Headless;

namespace DevOpsDeck.App.UiTests.Support;

/// <summary>
/// The app (its <c>App.axaml</c>: tokens, control themes, MarkView's theme) on Avalonia's headless platform, for the
/// few tests that need a real visual tree. No window reaches the screen. Every call runs on the session's UI thread.
/// Text is measured and drawn by Skia with the bundled Inter font, as in the app, so layout tests see the app's real
/// text widths (the headless drawing stub measures every character alike).
/// </summary>
internal static class HeadlessApp
{
    private static readonly Lazy<HeadlessUnitTestSession> _session = new(() => HeadlessUnitTestSession.StartNew(typeof(HeadlessApp)));

    // Found by HeadlessUnitTestSession.StartNew.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    /// <summary>Runs <paramref name="action"/> on the headless UI thread.</summary>
    public static Task<T> RunAsync<T>(Func<Task<T>> action) => _session.Value.Dispatch(action, CancellationToken.None);
}
