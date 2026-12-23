using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// With <c>--screenshot &lt;file.png&gt;</c> the app lays the window's content out at 1440 x 900 (scale 1; <c>--width</c>
/// sets another width),
/// renders it to the PNG once it has laid out, and exits. With <c>--full-height</c> the height is the content's
/// own. The content is rendered off the window, so the result does not depend on the screen size.
/// </summary>
internal static class Screenshot
{
    public const int Width = 1440;
    public const int Height = 900;

    /// <summary>How long a screenshot waits for the page to load its data before it renders anyway.</summary>
    public static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(15);

    /// <summary>How long a screenshot waits for the images of Markdown views before it renders anyway.</summary>
    public static readonly TimeSpan ImagesTimeout = TimeSpan.FromSeconds(10);

    /// <summary>How long a screenshot waits for the code blocks of Markdown views to be coloured.</summary>
    public static readonly TimeSpan CodeColoursTimeout = TimeSpan.FromSeconds(15);

    // Code blocks are tokenised off the UI thread and their views render again once they are: wait for that first, as
    // rendering again starts the image loads again (from MarkView's cache). True when a job was waited for.
    private static async Task<bool> WhenCodeColouredAsync(Control host)
    {
        host.UpdateLayout();
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        if (CodeColours.Pending == 0)
        {
            return false;
        }

        try
        {
            await CodeColours.WhenIdleAsync().WaitAsync(CodeColoursTimeout);
        }
        catch (TimeoutException)
        {
            Console.Error.WriteLine("Screenshot: code blocks were still being coloured; rendering them as they are.");
        }

        // The views render again in the jobs' continuations, on the UI thread.
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        return true;
    }

    // Markdown images start loading once laid out near the visible area and arrive asynchronously (and are decoded
    // after that): lay out, wait until no load is in flight, then give the decoded images a moment to be set. After views
    // rendered again for code colours, their images (or failed images' placeholders) come back from MarkView's cache in a
    // moment too, possibly before any load is counted, so that moment is always given then.
    private static async Task WhenImagesLoadedAsync(Control host)
    {
        var renderedAgain = await WhenCodeColouredAsync(host);
        host.UpdateLayout();
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        if (MarkdownImageLoads.Pending == 0 && !renderedAgain)
        {
            return;
        }

        try
        {
            await MarkdownImageLoads.WhenIdleAsync().WaitAsync(ImagesTimeout);
        }
        catch (TimeoutException)
        {
            Console.Error.WriteLine("Screenshot: images were still loading; rendering them as they are.");
        }

        await Task.Delay(TimeSpan.FromMilliseconds(200));
        host.UpdateLayout();
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
    }

    /// <summary>How long a screenshot waits for profile pictures in flight before it renders anyway.</summary>
    public static readonly TimeSpan PicturesTimeout = TimeSpan.FromSeconds(10);

    // Avatars ask for their picture once laid out on screen; wait until no picture load is in flight, then give the
    // decoded pictures a pass of the dispatcher to be set.
    private static async Task WhenPicturesLoadedAsync(Control host, Func<Task>? whenPicturesLoaded)
    {
        if (whenPicturesLoaded is null)
        {
            return;
        }

        host.UpdateLayout();
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        try
        {
            await whenPicturesLoaded().WaitAsync(PicturesTimeout);
        }
        catch (TimeoutException)
        {
            Console.Error.WriteLine("Screenshot: profile pictures were still loading; rendering them as they are.");
        }

        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        host.UpdateLayout();
    }

    // A popup open in the window's overlay (a person's card, a picker's list) is not under the host: each is drawn over
    // the image at its place in the window.
    private static void DrawOverlays(Window window, Visual host, RenderTargetBitmap bitmap)
    {
        foreach (var popup in window.GetVisualDescendants().OfType<OverlayPopupHost>()
                     .Where(p => p.IsVisible && p.Bounds.Width > 0 && p.Bounds.Height > 0).ToList())
        {
            if (popup.TranslatePoint(default, host) is not { } at)
            {
                continue;
            }

            var size = new PixelSize((int)Math.Ceiling(popup.Bounds.Width), (int)Math.Ceiling(popup.Bounds.Height));
            using var image = new RenderTargetBitmap(size, new Vector(96, 96));
            image.Render(popup);
            using var context = bitmap.CreateDrawingContext(false);
            context.DrawImage(image, new Rect(at, popup.Bounds.Size));
        }
    }

    /// <param name="window">The window to render.</param>
    /// <param name="arguments">The app's arguments (<c>--screenshot</c>, <c>--full-height</c>).</param>
    /// <param name="shutdown">Ends the app with an exit code.</param>
    /// <param name="whenReady">Completes once the page has loaded its data.</param>
    /// <param name="whenPicturesLoaded">Completes once no profile picture load is in flight.</param>
    public static void Attach(Window window, AppArguments arguments, Action<int> shutdown, Func<Task>? whenReady = null, Func<Task>? whenPicturesLoaded = null)
    {
        if (arguments.ScreenshotPath is not { } path)
        {
            return;
        }

        Shared.Design.Controls.MarkdownView.BuildsEverything = true;
        Shared.Design.Controls.DiffView.DrawsEverything = true;
        var content = window.Content as Control ?? new Panel();
        window.Content = null;
        var width = arguments.Width ?? Width;
        var host = new Border
        {
            Width = width,
            Height = arguments.ScreenshotFullHeight ? double.NaN : Height,
            Child = content,
        };
        host.Bind(Border.BackgroundProperty, host.GetResourceObservable("Surface.App"));

        // A Canvas lets the host take its own size whatever the window's size is.
        window.Content = new Canvas { Children = { host } };
        window.Width = width;
        window.Height = Height;

        window.Opened += async (_, _) =>
        {
            if (whenReady is not null)
            {
                // Pages load from the cache and then from Azure DevOps (or the fixtures); wait for that first.
                try
                {
                    await whenReady().WaitAsync(ReadyTimeout);
                }
                catch (TimeoutException)
                {
                    Console.Error.WriteLine("Screenshot: the page did not finish loading; rendering it as it is.");
                }
            }

            await WhenImagesLoadedAsync(host);
            await WhenPicturesLoadedAsync(host, whenPicturesLoaded);
            Dispatcher.UIThread.Post(
                () =>
                {
                    try
                    {
                        host.UpdateLayout();
                        var size = new PixelSize((int)Math.Ceiling(host.Bounds.Width), (int)Math.Ceiling(host.Bounds.Height));
                        using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
                        bitmap.Render(host);
                        DrawOverlays(window, host, bitmap);
                        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
                        if (directory is not null)
                        {
                            Directory.CreateDirectory(directory);
                        }

                        bitmap.Save(path, PngBitmapEncoderOptions.Default);
                        shutdown(0);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                    {
                        Console.Error.WriteLine($"Screenshot failed: {ex.Message}");
                        shutdown(1);
                    }
                },
                DispatcherPriority.Background);
        };
    }
}
