using Avalonia.Controls;
using Avalonia.Threading;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// How a new version shows that it works: its window has opened, for which the libraries are loaded and the first page is laid
/// out, and the UI thread has come to what waits behind that; then it runs for <see cref="Ticks"/> seconds more. Not a drawn
/// frame: a locked or closed session draws none. The UI thread counts, so one that hangs does not get there, and a second in
/// which the computer sleeps is not counted.
/// </summary>
internal static class UpdateProof
{
    /// <summary>For how many ticks of a second it has to run with its window: many a fault shows only once the lists are read.</summary>
    public const int Ticks = 30;

    /// <param name="window">The app's window.</param>
    /// <param name="opened">Said at once, on the UI thread.</param>
    /// <param name="works">Said after the ticks, off the UI thread.</param>
    /// <param name="tick">A tick's length; a second when not given.</param>
    public static void Attach(Window window, Action opened, Action works, TimeSpan? tick = null)
    {
        window.Opened += OnOpened;

        void OnOpened(object? sender, EventArgs e)
        {
            // Once: a window that comes back from the tray opens again.
            window.Opened -= OnOpened;
            Dispatcher.UIThread.Post(Begin, DispatcherPriority.Background);
        }

        void Begin()
        {
            opened();
            var left = Ticks;
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = tick ?? TimeSpan.FromSeconds(1) };
            timer.Tick += (_, _) =>
            {
                if (--left == 0)
                {
                    timer.Stop();
                    _ = Task.Run(works);
                }
            };
            timer.Start();
        }
    }
}
