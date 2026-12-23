using System.Collections.Concurrent;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>
/// Runs a test as the app runs: all that comes back from an await runs on one thread, so two loads never meet halfway. For a
/// test of what one load does while another is on its way; without it they run side by side on the thread pool.
/// </summary>
internal static class OneThread
{
    public static Task RunAsync(Func<Task> test)
    {
        var done = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            using var posted = new BlockingCollection<(SendOrPostCallback Callback, object? State)>();
            SynchronizationContext.SetSynchronizationContext(new QueuedContext(posted));
            var run = test();
            run.ContinueWith(_ => posted.CompleteAdding(), TaskScheduler.Default);
            foreach (var (callback, state) in posted.GetConsumingEnumerable())
            {
                callback(state);
            }

            if (run.Exception is { } failure)
            {
                done.SetException(failure.InnerExceptions);
            }
            else
            {
                done.SetResult();
            }
        })
        { IsBackground = true };
        thread.Start();
        return done.Task;
    }

    private sealed class QueuedContext(BlockingCollection<(SendOrPostCallback, object?)> posted) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
            // A post after the test ended has nothing left to run on.
            try
            {
                posted.Add((d, state));
            }
            catch (InvalidOperationException)
            {
            }
        }
    }
}
