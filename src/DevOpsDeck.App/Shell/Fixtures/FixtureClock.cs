namespace DevOpsDeck.App.Shell.Fixtures;

/// <summary>
/// Fixture mode's clock: starts at the manifest's <c>now</c> and runs on at the real pace, so timers (polling, the
/// toast) behave as usual while every date the app shows is worked out from a fixed day. The local time zone stays
/// the machine's.
/// </summary>
public sealed class FixtureClock : TimeProvider
{
    private readonly TimeProvider _inner;
    private readonly TimeSpan _offset;

    public FixtureClock(DateTimeOffset start, TimeProvider inner)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _offset = start - inner.GetUtcNow();
    }

    public override TimeZoneInfo LocalTimeZone => _inner.LocalTimeZone;

    public override long TimestampFrequency => _inner.TimestampFrequency;

    public override DateTimeOffset GetUtcNow() => _inner.GetUtcNow() + _offset;

    public override long GetTimestamp() => _inner.GetTimestamp();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        _inner.CreateTimer(callback, state, dueTime, period);
}
