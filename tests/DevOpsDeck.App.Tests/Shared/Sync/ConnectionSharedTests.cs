using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.App.Tests.Shared.Sync;

public class ConnectionSharedTests
{
    [Test]
    public async Task Pages_of_one_connection_share_one_instance_and_its_sources_start_once_created()
    {
        using var http = new HttpClient();
        var shared = new ConnectionShared<Lists>();
        var connection = Connection(http);
        var created = 0;

        using var first = shared.Acquire(connection, () => { created++; return new Lists(); });
        using var second = shared.Acquire(connection, () => { created++; return new Lists(); });

        await Assert.That(created).IsEqualTo(1);
        await Assert.That(second.Value).IsSameReferenceAs(first.Value);
        await Assert.That(first.Value.Source.Started).IsTrue();
    }

    [Test]
    public async Task Another_connection_gets_its_own()
    {
        using var http = new HttpClient();
        var shared = new ConnectionShared<Lists>();

        using var first = shared.Acquire(Connection(http), () => new Lists());
        using var second = shared.Acquire(Connection(http), () => new Lists());

        await Assert.That(second.Value).IsNotSameReferenceAs(first.Value);
    }

    [Test]
    public async Task The_sources_poll_fast_while_any_page_holding_a_lease_is_shown()
    {
        using var http = new HttpClient();
        var shared = new ConnectionShared<Lists>();
        var connection = Connection(http);
        using var first = shared.Acquire(connection, () => new Lists());
        using var second = shared.Acquire(connection, () => new Lists());
        var source = first.Value.Source;

        first.IsPageVisible = true;
        second.IsPageVisible = false;
        await Assert.That(source.IsPageVisible).IsTrue();

        first.IsPageVisible = false;
        await Assert.That(source.IsPageVisible).IsFalse();

        second.IsPageVisible = true;
        second.Dispose();
        await Assert.That(source.IsPageVisible).IsFalse();
        await Assert.That(source.Disposed).IsFalse();
    }

    [Test]
    public async Task A_source_is_beside_only_while_every_page_shown_shows_it_so()
    {
        using var http = new HttpClient();
        var shared = new ConnectionShared<Lists>();
        var connection = Connection(http);
        using var home = shared.Acquire(connection, () => new Lists());
        using var page = shared.Acquire(connection, () => new Lists());
        var source = home.Value.Source;

        home.IsBeside = true;
        await Assert.That(source.IsBeside).IsFalse();
        home.IsPageVisible = true;
        await Assert.That(source.IsBeside).IsTrue();

        page.IsPageVisible = true;
        await Assert.That(source.IsBeside).IsFalse();
        page.IsPageVisible = false;
        await Assert.That(source.IsBeside).IsTrue();
    }

    [Test]
    public async Task The_last_lease_stops_the_sources_and_the_next_one_starts_afresh()
    {
        using var http = new HttpClient();
        var shared = new ConnectionShared<Lists>();
        var connection = Connection(http);
        var first = shared.Acquire(connection, () => new Lists());
        var old = first.Value;

        first.Dispose();
        first.Dispose();
        using var next = shared.Acquire(connection, () => new Lists());

        await Assert.That(old.Source.Disposed).IsTrue();
        await Assert.That(next.Value).IsNotSameReferenceAs(old);
        await Assert.That(next.Value.Source.Started).IsTrue();
    }

    private static ActiveConnection Connection(HttpClient http) =>
        new(new AdoHttp(http, AdoOrganization.Parse("https://dev.azure.com/sample-org"), new PatCredential("token")), "Sample", Guid.NewGuid(), "Team", Guid.NewGuid());

    private sealed class Lists : ISharedSources
    {
        public FakeSource Source { get; } = new();

        public IReadOnlyList<ISyncSource> Sources => [Source];
    }

    private sealed class FakeSource : ISyncSource
    {
        public bool Started { get; private set; }

        public bool Disposed { get; private set; }

        public bool IsPageVisible { get; set; }

        public bool PollsWhileHidden { get; set; }

        public bool IsBeside { get; set; }

        public void Start() => Started = true;

        public void Dispose() => Disposed = true;
    }
}
