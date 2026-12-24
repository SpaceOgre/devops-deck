using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Sync;

/// <summary>
/// When a sync source should refresh next: at once on start or on request, then every visible or background
/// interval; while the window is hidden or minimised only when a notification kind needs the source (every
/// <see cref="HiddenInterval"/>, doubled on battery saver), else never; not before a <c>Retry-After</c>; and slower while
/// the rate limit is nearly used up. Pure rules, no timers, so tests drive it with plain times.
/// </summary>
public sealed class SyncSchedule(SyncSourceOptions options)
{
    /// <summary>How often a source a notification kind needs polls while the window cannot be seen.</summary>
    public static readonly TimeSpan HiddenInterval = TimeSpan.FromMinutes(5);

    /// <summary>What <see cref="HiddenInterval"/> is multiplied by while Windows' battery saver is on.</summary>
    public const int BatterySaverFactor = 2;

    /// <summary>
    /// How long after a <c>Retry-After</c> has passed a list beside another project's waits still, so that the project in
    /// front is read first.
    /// </summary>
    public static readonly TimeSpan BesideAfterHold = TimeSpan.FromSeconds(10);

    private readonly SyncSourceOptions _options = options ?? throw new ArgumentNullException(nameof(options));
    private DateTimeOffset? _lastAttempt;
    private DateTimeOffset _notBefore = DateTimeOffset.MinValue;
    private DateTimeOffset _slowUntil = DateTimeOffset.MinValue;
    private DateTimeOffset _lastRateLimitSeen = DateTimeOffset.MinValue;
    private bool _requested = true;
    private TimeSpan _hurry;
    private DateTimeOffset _hurryUntil = DateTimeOffset.MinValue;

    /// <summary>
    /// Until <paramref name="until"/>, a shown page's interval is <paramref name="interval"/> when that is shorter; null
    /// ends it. True when something changed.
    /// </summary>
    public bool Hurry(TimeSpan interval, DateTimeOffset? until)
    {
        var next = until ?? DateTimeOffset.MinValue;
        if (next == _hurryUntil && interval == _hurry)
        {
            return false;
        }

        (_hurry, _hurryUntil) = (interval, next);
        return true;
    }

    /// <summary>Asks for a refresh as soon as the rules allow (start, manual refresh).</summary>
    public void RequestNow() => _requested = true;

    /// <summary>Notes that a refresh started at <paramref name="at"/>.</summary>
    public void RecordAttempt(DateTimeOffset at)
    {
        _lastAttempt = at;
        _requested = false;
    }

    /// <summary>
    /// Reads the latest rate-limit headers: a <c>Retry-After</c> holds every refresh until it has passed; little
    /// remaining slows polling down until the window resets (or 5 minutes when no reset was given).
    /// </summary>
    public void RecordRateLimit(AdoRateLimitStatus? status)
    {
        if (status is null || status.ObservedAt <= _lastRateLimitSeen)
        {
            return;
        }

        _lastRateLimitSeen = status.ObservedAt;
        if (status.RetryAfter is { } retryAfter && retryAfter > TimeSpan.Zero)
        {
            Later(status.ObservedAt + retryAfter);
        }

        if (status is { Limit: > 0, Remaining: { } remaining } && remaining / status.Limit.Value < _options.LowRemainingShare)
        {
            var until = status.Reset is { } reset && reset > status.ObservedAt ? reset : status.ObservedAt + TimeSpan.FromMinutes(5);
            _slowUntil = until > _slowUntil ? until : _slowUntil;
        }
    }

    /// <summary>A refresh failed as rate limited: wait <paramref name="retryAfter"/> (or the default) from <paramref name="now"/>.</summary>
    public void RecordRateLimited(DateTimeOffset now, TimeSpan? retryAfter) =>
        Later(now + (retryAfter is { } wait && wait > TimeSpan.Zero ? wait : _options.DefaultRateLimitWait));

    /// <summary>Whether a <c>Retry-After</c> holds every refresh now.</summary>
    public bool IsHeld(DateTimeOffset now) => now < _notBefore;

    /// <summary>
    /// How long to wait before the next refresh: zero means now, null means paused (the window cannot be seen and no
    /// notification kind needs the source).
    /// </summary>
    /// <param name="now">The time now.</param>
    /// <param name="windowVisible">Whether the window can be seen (not hidden to the tray, not minimised).</param>
    /// <param name="pageVisible">Whether a page showing the source is shown.</param>
    /// <param name="pollsWhileHidden">Whether a notification kind leases the source, so it polls while the window cannot be seen.</param>
    /// <param name="batterySaver">Whether Windows' battery saver is on (doubles the hidden interval).</param>
    /// <param name="beside">
    /// The interval of a shown page that shows the source beside another project's, else null. While the rate limit is nearly
    /// used up such a source waits for its reset, so that what is left goes to the project in front.
    /// </param>
    public TimeSpan? TimeUntilNext(
        DateTimeOffset now, bool windowVisible, bool pageVisible, bool pollsWhileHidden = false, bool batterySaver = false, TimeSpan? beside = null)
    {
        if (!windowVisible && !pollsWhileHidden)
        {
            return null;
        }

        if (!windowVisible || !pageVisible)
        {
            beside = null;
        }

        var notBefore = _notBefore;
        DateTimeOffset due;
        if (_requested || _lastAttempt is null)
        {
            due = now;
        }
        else
        {
            var interval = !windowVisible
                ? HiddenInterval * (batterySaver ? BatterySaverFactor : 1)
                : pageVisible ? beside ?? _options.VisibleInterval : _options.BackgroundInterval;
            if (windowVisible && pageVisible && now < _hurryUntil && _hurry < interval)
            {
                interval = _hurry;
            }

            if (now < _slowUntil)
            {
                interval *= _options.SlowdownFactor;
            }

            due = _lastAttempt.Value + interval;
            if (beside is not null)
            {
                // At most as long as a page not shown would wait: a reset may be said to be far away.
                var longest = _lastAttempt.Value + _options.BackgroundInterval * _options.SlowdownFactor;
                var reset = _slowUntil < longest ? _slowUntil : longest;
                due = reset > due ? reset : due;
                notBefore = _notBefore == DateTimeOffset.MinValue ? _notBefore : _notBefore + BesideAfterHold;
            }
        }

        if (due < notBefore)
        {
            due = notBefore;
        }

        return due > now ? due - now : TimeSpan.Zero;
    }

    private void Later(DateTimeOffset notBefore) => _notBefore = notBefore > _notBefore ? notBefore : _notBefore;
}
