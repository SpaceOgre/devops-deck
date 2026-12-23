using DevOpsDeck.App.Shared.Access;

namespace DevOpsDeck.App.Shared.Sync;

/// <summary>How a sync source is stored and how often it polls.</summary>
/// <param name="Key">The source key in the snapshot store, unique per connection (<c>work/iterations/{project}/{team}</c>).</param>
/// <param name="VisibleInterval">How often to refresh while its page is shown (30 to 60 s).</param>
/// <param name="BackgroundInterval">How often to refresh while its page is not shown (3 to 5 min).</param>
public sealed record SyncSourceOptions(string Key, TimeSpan VisibleInterval, TimeSpan BackgroundInterval)
{
    /// <summary>
    /// The part of Azure DevOps the list shows, when a refusal of it leaves the list's page or block out
    /// (<see cref="SyncEngine.ReadEnded"/>); null: its failures are only shown.
    /// </summary>
    public AccessArea? Area { get; init; }

    /// <summary>
    /// The list asks for chosen pipelines only, so a refusal may be of one of them: it says something of the whole
    /// <see cref="Area"/> only after a read without that choice was refused too.
    /// </summary>
    public bool ReadsPartOfArea { get; init; }

    /// <summary>How much slower to poll while Azure DevOps reports that little of the rate limit is left.</summary>
    public int SlowdownFactor { get; init; } = 4;

    /// <summary>The share of the rate limit below which the source slows down (0.1 = 10 % left).</summary>
    public double LowRemainingShare { get; init; } = 0.1;

    /// <summary>The wait after a rate-limited failure that gave no <c>Retry-After</c>.</summary>
    public TimeSpan DefaultRateLimitWait { get; init; } = TimeSpan.FromMinutes(1);
}
