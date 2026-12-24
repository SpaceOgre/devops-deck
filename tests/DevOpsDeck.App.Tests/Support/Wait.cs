using System.Diagnostics;
using System.Runtime.CompilerServices;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>
/// Waiting for something that gives no signal of its own. Where there is one, wait for that instead
/// (<c>SyncEngine.WhenSettledAsync</c>, a page's <c>WhenLoadedAsync</c>, <c>shell.WhenIdleAsync</c>, a task the view model
/// keeps).
/// </summary>
internal static class Wait
{
    /// <summary>Far more than any wait takes on a busy machine; a wait that is over early costs nothing.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Looks every 10 ms until <paramref name="condition"/> holds, running <paramref name="eachRound"/> in between, and fails
    /// the test after <see cref="Limit"/>: a wait never gives up silently and never goes on for ever.
    /// </summary>
    /// <param name="condition">What is waited for.</param>
    /// <param name="what">What the failure says it waited for; the condition's own text when left out.</param>
    /// <param name="eachRound">What runs between two looks (the window tests: queued work and a layout).</param>
    /// <param name="limit">Another limit, for a test of this class.</param>
    public static async Task UntilAsync(
        Func<bool> condition, [CallerArgumentExpression(nameof(condition))] string what = "", Action? eachRound = null, TimeSpan? limit = null)
    {
        ArgumentNullException.ThrowIfNull(condition);
        var waited = Stopwatch.StartNew();
        while (!condition())
        {
            if (waited.Elapsed > (limit ?? Limit))
            {
                throw new TimeoutException($"Waited {(limit ?? Limit).TotalSeconds:0.#} s for: {what}");
            }

            await Task.Delay(10);
            eachRound?.Invoke();
        }
    }

    /// <summary>
    /// Waits for a signal, and fails the test after <see cref="Limit"/> saying what it waited for: a loop that never waits
    /// on its timer would hold the whole run otherwise.
    /// </summary>
    /// <param name="signal">What completes.</param>
    /// <param name="what">What the failure says it waited for; the signal's own text when left out.</param>
    /// <param name="limit">Another limit, for a test of this class.</param>
    public static async Task<T> ForAsync<T>(Task<T> signal, [CallerArgumentExpression(nameof(signal))] string what = "", TimeSpan? limit = null)
    {
        ArgumentNullException.ThrowIfNull(signal);
        try
        {
            return await signal.WaitAsync(limit ?? Limit);
        }
        catch (TimeoutException) when (!signal.IsCompleted)
        {
            throw new TimeoutException($"Waited {(limit ?? Limit).TotalSeconds:0.#} s for: {what}");
        }
    }

    /// <summary>
    /// Runs <paramref name="round"/> until <paramref name="settled"/> holds after one (what a round waited for may have started
    /// more), and fails the test after <see cref="Limit"/>, also when a round itself never ends.
    /// </summary>
    public static async Task RoundsAsync(
        Func<Task> round, Func<bool> settled, [CallerArgumentExpression(nameof(settled))] string what = "")
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(settled);
        var waited = Stopwatch.StartNew();
        do
        {
            if (waited.Elapsed > Limit)
            {
                throw new TimeoutException($"Waited {Limit.TotalSeconds:0.#} s for: {what}");
            }

            await round().WaitAsync(Limit);
        }
        while (!settled());
    }

    /// <summary>
    /// Moves the cursor down until <paramref name="wanted"/> holds for the row it is on, and fails when no row does: at the
    /// last row <c>Move</c> stays there and still says it moved, so a loop on its answer never ends.
    /// </summary>
    public static void MoveTo(this LinkCursor cursor, Func<object?, bool> wanted)
    {
        ArgumentNullException.ThrowIfNull(cursor);
        ArgumentNullException.ThrowIfNull(wanted);
        for (var i = 0; i <= cursor.Items.Count; i++)
        {
            if (wanted(cursor.Current?.Value))
            {
                return;
            }

            if (!cursor.Move(1))
            {
                break;
            }
        }

        throw new InvalidOperationException($"The cursor reached no such row; it is on {cursor.Current?.Value}.");
    }
}
