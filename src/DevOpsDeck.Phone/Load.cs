using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.Phone;

/// <summary>What a session does with a <see cref="Load{T}"/>, whatever it reads, when the person comes from another project.</summary>
internal interface ILoad
{
    Trouble? Trouble { get; }

    /// <summary>Azure DevOps said this to another project's read: it is about whatever is asked next, too.</summary>
    void Hold(Trouble trouble);

    /// <summary>What is stored counts as read by this session when it was read after <paramref name="since"/>, and as outdated when it was read before <paramref name="wrote"/>.</summary>
    /// <param name="since">From when on it is new enough.</param>
    /// <param name="wrote">When the app last wrote something to the project; null: not since it started.</param>
    void Settle(DateTimeOffset since, DateTimeOffset? wrote);
}

/// <summary>
/// One thing a screen reads: its value, whether it is being read, and what went wrong. A failure keeps the value from
/// before. A new read stops the one before it. Used from the UI thread; the reading itself is not on it.
/// </summary>
public sealed class Load<T>(ReadSubject subject, TimeProvider time) : ILoad
    where T : class
{
    /// <summary>After this long without an answer the screen says that Azure DevOps is slow.</summary>
    public static readonly TimeSpan SlowAfter = TimeSpan.FromSeconds(10);

    /// <summary>A value this new is not read again when its screen is shown.</summary>
    public static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(2);

    private CancellationTokenSource? _running;
    private DateTimeOffset _failedAt;
    private AdoApiException? _refusal;

    // What it is of was changed: how often, and what to change in the answer to a read that was on its way.
    private int _changes;
    private Func<T, T>? _late;

    /// <summary>Raised whenever a property changed, on the thread that called <see cref="RunAsync"/>.</summary>
    public event Action? Changed;

    public T? Value { get; private set; }

    /// <summary>When <see cref="Value"/> was read.</summary>
    public DateTimeOffset? ReadAt { get; private set; }

    /// <summary>When the read of <see cref="Value"/> was begun, by the clock's own count (<see cref="TimeProvider.GetTimestamp"/>); null for one that this did not read.</summary>
    internal long? Begun { get; private set; }

    /// <summary><see cref="Value"/> is from the phone's storage: it was not read since the app started.</summary>
    public bool IsStored { get; private set; }

    public bool IsReading => _running is not null;

    /// <summary>The read has taken <see cref="SlowAfter"/> and goes on.</summary>
    public bool IsSlow { get; private set; }

    public Trouble? Trouble { get; private set; }

    /// <summary>What it is of was changed after <see cref="Value"/> was read, or while it was: it is read again however new it is.</summary>
    public bool IsOutdated { get; private set; }

    /// <summary>
    /// Whether it is read when its screen is shown, which every tap on a tab and every return to the app does: not while it
    /// is fresh and not <see cref="IsOutdated"/>, and after a failure only when another try can help. Pulling down always reads.
    /// </summary>
    public bool IsDue => Trouble is null
        ? IsOutdated || ReadAt is not { } read || time.GetUtcNow() - read >= FreshFor
        : !Trouble.StopsReading(time) && Trouble.Kind switch
        {
            // The same answer for as long as nobody changes the token or the access: not at every tap.
            TroubleKind.MissingScope or TroubleKind.CannotBeRead => time.GetUtcNow() - _failedAt >= FreshFor,
            TroubleKind.NoNetwork or TroubleKind.TokenRefused or TroubleKind.AskedToWait or TroubleKind.Other => true,
        };

    /// <summary>
    /// <see cref="IsDue"/> for what is stored: it is read again however new it is. A list of My work says some things of a read of
    /// now alone, which a restart within <see cref="FreshFor"/> would leave out, and the app may have changed a state just before it
    /// was stopped.
    /// </summary>
    public bool IsDueOrStored => IsDue || IsStored && Trouble is null;

    /// <summary>Shows a value from before (the phone's storage) until one is read.</summary>
    public void Show(T value, DateTimeOffset readAt)
    {
        if (Value is null)
        {
            Value = value;
            ReadAt = readAt;
            IsStored = true;
            Changed?.Invoke();
        }
    }

    /// <summary>Takes a value that was read before for the same thing, as if it was read now.</summary>
    public void Take(T value, DateTimeOffset readAt)
    {
        if (!ReferenceEquals(value, Value) || Trouble is not null)
        {
            Stop();
            (Value, ReadAt, Begun, Trouble, IsSlow, IsStored, IsOutdated) = (value, readAt, null, null, false, false, false);
            Changed?.Invoke();
        }
    }

    /// <summary>Reads; false when it failed or another read took its place.</summary>
    public async Task<bool> RunAsync(Func<CancellationToken, Task<T>> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        Stop();
        using var running = new CancellationTokenSource();
        _running = running;
        IsSlow = false;
        var changes = _changes;
        var begun = time.GetTimestamp();
        _late = null;
        Changed?.Invoke();
        try
        {
            _ = SayWhenSlowAsync(running);
            var value = await read(running.Token);
            if (ReferenceEquals(_running, running))
            {
                Value = _late?.Invoke(value) ?? value;
                ReadAt = time.GetUtcNow();
                Begun = begun;
                IsStored = false;
                IsOutdated = changes != _changes;
                Trouble = null;
            }
        }
        catch (OperationCanceledException) when (running.IsCancellationRequested)
        {
            return false;
        }
#pragma warning disable CA1031 // Whatever a read throws is a line on the screen, never a crash.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            if (ReferenceEquals(_running, running))
            {
                Trouble = Trouble.Of(ex, subject, time);
                _failedAt = time.GetUtcNow();
                _refusal = ex as AdoApiException;
            }
        }

        if (!ReferenceEquals(_running, running))
        {
            return false;
        }

        _running = null;
        IsSlow = false;
        await running.CancelAsync();
        Changed?.Invoke();
        return Trouble is null;
    }

    /// <summary>
    /// Something else was read with the same token just now. So a 401 here is not a token that is no longer accepted: it
    /// may not read this, which Azure DevOps answers with either 401 or 403.
    /// </summary>
    public void TokenWorks()
    {
        if (!IsReading && Trouble is { Kind: TroubleKind.TokenRefused } && _refusal is { Kind: AdoErrorKind.Unauthorized } refusal)
        {
            Trouble = Trouble.Of(new AdoApiException(AdoErrorKind.Forbidden, refusal.Message, refusal.StatusCode), subject, time);
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Forgets what was read, because now something else is wanted. Being told to wait, or that the token is refused, stays:
    /// that is about whatever is asked next, too.
    /// </summary>
    public void Clear()
    {
        Stop();
        (Value, ReadAt, Begun, IsSlow, IsStored, IsOutdated) = (null, null, null, false, false, false);
        if (Trouble?.StopsReading(time) != true)
        {
            Trouble = null;
        }

        Changed?.Invoke();
    }

    /// <summary>
    /// A part of it is known to be another now: the value shows that at once, and so does the answer to a read that is on its way.
    /// It is not read again for it.
    /// </summary>
    internal void Change(Func<T, T> change)
    {
        if (IsReading)
        {
            var late = _late;
            _late = late is null ? change : v => change(late(v));
        }

        if (Value is { } value && !ReferenceEquals(change(value), value))
        {
            Value = change(value);
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// What it is of was changed in Azure DevOps by this app, or may have been. The answer to a read that is on its way may be from
    /// before that too.
    /// </summary>
    /// <param name="change">What is known to be another now; null when that is not known.</param>
    internal void Outdate(Func<T, T>? change)
    {
        _changes++;
        if (IsReading)
        {
            var late = _late;
            _late = late is null || change is null ? change ?? late : v => change(late(v));
        }

        if (Value is { } value)
        {
            IsOutdated = true;
            Value = change?.Invoke(value) ?? value;
            Changed?.Invoke();
        }
    }

    void ILoad.Hold(Trouble trouble)
    {
        Trouble = trouble;
        _failedAt = time.GetUtcNow();
        Changed?.Invoke();
    }

    void ILoad.Settle(DateTimeOffset since, DateTimeOffset? wrote)
    {
        if (IsStored && ReadAt is { } read)
        {
            IsOutdated |= read <= wrote;
            IsStored = IsOutdated || read < since;
        }
    }

    public void Stop()
    {
        _running?.Cancel();
        _running = null;
    }

    private async Task SayWhenSlowAsync(CancellationTokenSource running)
    {
        try
        {
            await Task.Delay(SlowAfter, time, running.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (ReferenceEquals(_running, running))
        {
            IsSlow = true;
            Changed?.Invoke();
        }
    }
}
