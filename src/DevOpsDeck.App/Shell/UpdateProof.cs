using Avalonia.Controls;
using Avalonia.Threading;
using DevOpsDeck.App.Shared.Updates;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// How a new version shows that it works: its window has opened, for which the libraries are loaded and the first page is laid
/// out, and the UI thread has come to what waits behind that; then it runs for a while (<see cref="AppStart.WorksAfter"/>). Not a
/// drawn frame: a locked or closed session draws none. The UI thread counts, so one that hangs does not get there, and only
/// the time counts in which the computer is awake.
/// </summary>
internal static class UpdateProof
{
    private static readonly TimeSpan _tick = TimeSpan.FromSeconds(1);

    /// <param name="window">The app's window.</param>
    /// <param name="after">How long it has to run.</param>
    /// <param name="opened">Said at once, on the UI thread.</param>
    /// <param name="works">Said after that time, off the UI thread.</param>
    public static void Attach(Window window, TimeSpan after, Action opened, Action works)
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
            var awake = new AwakeTime(Environment.TickCount64);
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = after < _tick ? after : _tick };
            timer.Tick += (_, _) =>
            {
                if (awake.Look(Environment.TickCount64) >= after)
                {
                    timer.Stop();
                    _ = Task.Run(works);
                }
            };
            timer.Start();
        }
    }
}
