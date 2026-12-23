using Avalonia;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>A connection over routes, a store and a source whose pictures are a stand-in image.</summary>
internal sealed class AvatarSourceSetup : IDisposable
{
    public const string Token = "avatar-test-token-0123456789";

    private readonly HttpClient _http;

    public AvatarSourceSetup()
    {
        _http = new HttpClient(Routes) { Timeout = Timeout.InfiniteTimeSpan };
        Connection = new ActiveConnection(
            new AdoHttp(_http, AdoOrganization.Parse("https://dev.azure.com/sample-org"), new PatCredential(Token), new AdoHttpOptions { Delay = (_, _) => Task.CompletedTask, MaxRateLimitRetries = 0, TimeProvider = Time }),
            "Sample Project",
            SampleConnection.ProjectId,
            "Sample Project Team",
            SampleConnection.TeamId,
            null,
            null);
        Source = NewSource();
    }

    public RouteHandler Routes { get; } = new();

    public ActiveConnection Connection { get; }

    public SqliteSnapshotStore Store { get; } = SqliteSnapshotStore.InMemory();

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));

    public MemoryLog Log { get; } = new();

    public AvatarSource Source { get; }

    public static IImage? Decode(byte[] bytes) => new StandIn();

    /// <summary>A new source on the same store (as on the app's next start): an empty memory.</summary>
    public AvatarSource NewSource() => new(() => Connection, Store, Time, Decode, Log);

    public void Dispose()
    {
        Source.Dispose();
        Store.Dispose();
        _http.Dispose();
    }

    private sealed class StandIn : IImage
    {
        public Size Size => new(1, 1);

        public void Draw(DrawingContext context, Rect sourceRect, Rect destRect)
        {
        }
    }
}
