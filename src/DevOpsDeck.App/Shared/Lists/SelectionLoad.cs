using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Lists;

/// <summary>
/// Data loaded on demand for the selected row of a list (a pull request's details or comments, a run's timeline): one
/// load at a time, started when a row is selected, cancelled when the selection changes, and reported as
/// <see cref="IsLoading"/> and <see cref="Error"/> for the pane's loading and error lines. What a load gives is applied
/// by the caller (<c>apply</c>), which keeps it, usually on the row until the list's next refresh: a list refresh never
/// loads it. A failure leaves what was shown before; the error is safe to show (<see cref="AdoApiException.Message"/>).
/// Each start is stamped (<see cref="Mark"/>, <see cref="StartedSince"/>), so F5 reads each thing once: a load started
/// since F5 was pressed already reads for it, whichever path (the pane's own refresh, a list's) started it.
/// </summary>
public sealed partial class SelectionLoad : ObservableObject, IDisposable
{
    // Every start of every load, in order: a start's stamp is greater than any mark taken before it.
    private static long _starts;

    private CancellationTokenSource? _load;
    private long _startedAt;

    /// <summary>A load is running.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>Why the last load failed (<c>Could not load the comments: …</c>), or null.</summary>
    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>What kind of failure <see cref="Error"/> tells of, or null.</summary>
    public AdoErrorKind? FailureKind { get; private set; }

    /// <summary>The load started last; completes when it has ended in any way (tests and screenshots wait for it).</summary>
    public Task Loaded { get; private set; } = Task.CompletedTask;

    /// <summary>The last load failed (its error line is shown): F5 tries it again.</summary>
    public bool Failed => Error is not null;

    /// <summary>
    /// A mark of now, taken when F5 is pressed: every load started after it reports <see cref="StartedSince"/> true for it.
    /// </summary>
    public static long Mark() => Interlocked.Read(ref _starts);

    /// <summary>Whether this load was started after <paramref name="mark"/> (<see cref="Mark"/>): it reads for that F5.</summary>
    public bool StartedSince(long mark) => _startedAt > mark;

    /// <summary>
    /// Stops any load and starts <paramref name="load"/>. Once it answers (and nothing stopped it), <see cref="IsLoading"/>
    /// turns false and <paramref name="apply"/> gets the value, on the caller's thread.
    /// </summary>
    /// <param name="load">Reads the data.</param>
    /// <param name="apply">Shows (and keeps) it.</param>
    /// <param name="failure">The error line's start: <c>Could not load the comments</c>.</param>
    public void Start<T>(Func<CancellationToken, Task<T>> load, Action<T> apply, string failure) => Start(load, apply, failure, null);

    /// <summary>
    /// As <see cref="Start{T}(Func{CancellationToken, Task{T}}, Action{T}, string)"/>, and <paramref name="ended"/> is told
    /// once how it ended: applied, failed (its error line set) or stopped (another load or <see cref="Stop"/> came first).
    /// </summary>
    public void Start<T>(Func<CancellationToken, Task<T>> load, Action<T> apply, string failure, Action<SelectionLoadEnd>? ended) =>
        Begin(load, apply, failure, ended, quiet: false);

    /// <summary>
    /// A read of what is already shown (a poll): no loading line, and an earlier error stays until this one succeeds, so
    /// a failure that repeats does not blink.
    /// </summary>
    public void StartQuiet<T>(Func<CancellationToken, Task<T>> load, Action<T> apply, string failure) =>
        Begin(load, apply, failure, null, quiet: true);

    private void Begin<T>(Func<CancellationToken, Task<T>> load, Action<T> apply, string failure, Action<SelectionLoadEnd>? ended, bool quiet)
    {
        ArgumentNullException.ThrowIfNull(load);
        ArgumentNullException.ThrowIfNull(apply);
        ArgumentNullException.ThrowIfNull(failure);
        var (error, kind) = quiet ? (Error, FailureKind) : (null, null);
        Stop();
        (FailureKind, Error) = (kind, error);
        _load = new CancellationTokenSource();
        _startedAt = Interlocked.Increment(ref _starts);
        Loaded = RunAsync(load, apply, failure, ended, quiet, _load.Token);
    }

    /// <summary>Stops the load in progress (the selection moved on) and clears the loading and error lines.</summary>
    public void Stop()
    {
        _load?.Cancel();
        _load?.Dispose();
        _load = null;
        IsLoading = false;
        FailureKind = null;
        Error = null;
    }

    public void Dispose() => Stop();

    private async Task RunAsync<T>(Func<CancellationToken, Task<T>> load, Action<T> apply, string failure, Action<SelectionLoadEnd>? ended, bool quiet, CancellationToken cancellationToken)
    {
        if (!quiet)
        {
            IsLoading = true;
            FailureKind = null;
            Error = null;
        }
        var end = SelectionLoadEnd.Stopped;
        try
        {
            var value = await load(cancellationToken);
            if (!cancellationToken.IsCancellationRequested)
            {
                IsLoading = false;
                end = SelectionLoadEnd.Failed;
                FailureKind = null;
                Error = null;
                apply(value);
                end = SelectionLoadEnd.Applied;
            }
        }
        catch (AdoApiException ex) when (!cancellationToken.IsCancellationRequested)
        {
            FailureKind = ex.Kind;
            Error = $"{failure}: {ex.Message}";
            end = SelectionLoadEnd.Failed;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Another row was selected; this one loads again when it is selected again.
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                IsLoading = false;
            }

            ended?.Invoke(end);
        }
    }
}

/// <summary>How a <see cref="SelectionLoad"/> ended.</summary>
public enum SelectionLoadEnd
{
    /// <summary>Its value was applied.</summary>
    Applied,

    /// <summary>It failed: its error line says why.</summary>
    Failed,

    /// <summary>Another load, or a stop, came first: nothing was applied.</summary>
    Stopped,
}
