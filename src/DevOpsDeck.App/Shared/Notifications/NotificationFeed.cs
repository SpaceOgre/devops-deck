using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Shared.Notifications;

/// <summary>
/// How a slice tells the notification service about one kind (registered with <c>ShellBuilder.AddNotificationKind</c>):
/// <see cref="Subscribe"/> takes a lease on the slice's list for a connection and reports each fresh value with the
/// slice's rule. The service subscribes only while the kind is on, so a kind that is off costs no request.
/// </summary>
/// <param name="Kind">The kind.</param>
/// <param name="SummaryPage">The page a summary of this kind opens (the slice's own page key, or home).</param>
/// <param name="Subscribe">Takes the lease and starts reporting; disposing the feed releases the lease.</param>
public sealed record NotificationFeed(NotificationKind Kind, string SummaryPage, Func<ActiveConnection, SyncEngine, SettingsStore, INotificationFeed> Subscribe)
{
    /// <summary>
    /// The pages that also show the kind's data, best first: where a summary's click goes when <see cref="SummaryPage"/>
    /// is turned off (Settings › Pages).
    /// </summary>
    public IReadOnlyList<string> OtherPages { get; init; } = [];

    /// <summary>The part of Azure DevOps the kind is found in: while that is refused the kind is quiet.</summary>
    public AccessArea? Area { get; init; }

    /// <summary>The home block that shows the kind's data: home counts for a summary only while the block is on.</summary>
    public string? HomeBlock { get; init; }

    /// <summary>
    /// A feed over one sync source of a shared list: each value the source fetches (never the cached one shown at start,
    /// never a failed refresh) is reported with <paramref name="rule"/>. The lease asks this source to keep polling
    /// while the window is hidden or minimised (<see cref="IPollingLease.PollSourceWhileHidden"/>), so a kind that is on is
    /// checked while the app runs in the tray.
    /// </summary>
    public static INotificationFeed FromSource<TValue>(IPollingLease lease, SyncSource<TValue> source, Func<TValue, NotificationContext, NotificationResult> rule)
        where TValue : class => new SourceFeed<TValue>(lease, source, rule);

    private sealed class SourceFeed<TValue> : INotificationFeed
        where TValue : class
    {
        private readonly IDisposable _lease;
        private readonly SyncSource<TValue> _source;
        private readonly Func<TValue, NotificationContext, NotificationResult> _rule;
        private bool _disposed;

        public SourceFeed(IPollingLease lease, SyncSource<TValue> source, Func<TValue, NotificationContext, NotificationResult> rule)
        {
            lease.PollSourceWhileHidden(source);
            _lease = lease;
            _source = source;
            _rule = rule;
            source.Refreshed += OnRefreshed;
        }

        public event EventHandler<NotificationCheck>? Checked;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _source.Refreshed -= OnRefreshed;
            _lease.Dispose();
        }

        private void OnRefreshed(object? sender, TValue value) =>
            Checked?.Invoke(this, new NotificationCheck(context => _rule(value, context)));
    }
}

/// <summary>A kind's subscription to its list: raises <see cref="Checked"/> on each fresh value; disposing it releases the lease.</summary>
public interface INotificationFeed : IDisposable
{
    event EventHandler<NotificationCheck>? Checked;
}

/// <summary>One fresh value, ready to be evaluated against what was already notified.</summary>
/// <param name="Evaluate">The slice's rule over that value.</param>
public sealed record NotificationCheck(Func<NotificationContext, NotificationResult> Evaluate);
