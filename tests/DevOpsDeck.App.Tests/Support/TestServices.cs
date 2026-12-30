using DevOpsDeck.App.Shared.AzureCli;
using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>App services over a temp folder, in-memory secrets and snapshots, and a routed HTTP handler.</summary>
internal sealed class TestServices : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly HttpClient _http;
    private readonly HttpClient _anonymous = ImageHttp.CreateOfflineClient();

    public TestServices(RouteHandler? handler = null)
        : this(handler ?? new RouteHandler(), null)
    {
    }

    private TestServices(RouteHandler routes, HttpMessageHandler? transport, INotificationMemory? memory = null, Func<ISnapshotStore, ISnapshotStore>? store = null, string? files = null, IAzureCli? cli = null)
    {
        Handler = routes;
        _http = new HttpClient(transport ?? routes, disposeHandler: transport is null) { Timeout = Timeout.InfiniteTimeSpan };
        var paths = new AppPaths(_folder.Path);
        Theme = new FakeThemeController();
        Secrets = new InMemorySecretStore();
        if (files is { Length: > 0 })
        {
            foreach (var file in Directory.EnumerateFiles(files, "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(_folder.Path, Path.GetRelativePath(files, file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
        }

        Snapshots = files is null ? SqliteSnapshotStore.InMemory() : SqliteSnapshotStore.Open(paths.SnapshotDatabase);
        Time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));
        var settings = new SettingsStore(paths.SettingsFile);
        Log = new FileAppLog(paths.LogDirectory);
        Sync = new SyncEngine(store?.Invoke(Snapshots) ?? Snapshots, Time, new AppVisibility()) { Log = Log };
        var connection = new ConnectionService(
            settings,
            Secrets,
            Sync,
            _http,
            new AdoHttpOptions { Delay = (_, _) => Task.CompletedTask, OnFailure = ex => Log.Warning("ado", LogText.Failure(ex)) },
            Log,
            cli);
        Avatars = new AvatarSource(() => connection.Primary, Snapshots, Time, decode: _ => null, log: Log);
        Services = new AppServices
        {
            Paths = paths,
            Settings = settings,
            Theme = Theme,
            Secrets = Secrets,
            Connection = connection,
            Avatars = Avatars,
            Sync = Sync,
            Dialogs = Dialogs,
            // Invented files and an editor that only records: no test reads the machine's clones or starts a program.
            Checkouts = new LocalCheckouts(new CheckoutService(settings, Files, Time, Log), Editor, Dialogs),
            Time = Time,
            Launcher = Launcher,
            Clipboard = Clipboard,
            AnonymousHttp = _anonymous,
            Folders = Folders,
            Log = Log,
            Notifier = Notifier,
            NotificationRegistrar = Registrar,
            NotificationMemory = memory ?? Snapshots,
            ViewedFiles = Snapshots,
            InventedAzureCli = cli as DevOpsDeck.App.Shell.Fixtures.FixtureAzureCli,
        };
    }

    public AppServices Services { get; }

    /// <summary>Services whose Azure DevOps requests go to <paramref name="transport"/> (a fixture handler), not to routes.</summary>
    /// <param name="transport">What answers.</param>
    /// <param name="cli">Fixture mode's Azure CLI, when it takes part.</param>
    public static TestServices Over(HttpMessageHandler transport, DevOpsDeck.App.Shell.Fixtures.FixtureAzureCli? cli = null) => new(new RouteHandler(), transport, cli: cli);

    /// <summary>
    /// <see cref="Over"/> with the database on disk as the app has it, over a copy of the data folder <paramref name="files"/>
    /// (empty: a new one). The secret store is not a file: seed the token.
    /// </summary>
    public static TestServices OnFiles(HttpMessageHandler transport, string files = "") => new(new RouteHandler(), transport, files: files);

    /// <summary>Services whose notification memory is <paramref name="memory"/> (a store reopened, as after a restart).</summary>
    public static TestServices WithMemory(INotificationMemory memory) => new(new RouteHandler(), null, memory);

    /// <summary>Services whose sync engine and connection keep their data in what <paramref name="store"/> makes of the store.</summary>
    public static TestServices WithStore(RouteHandler handler, Func<ISnapshotStore, ISnapshotStore> store) => new(handler, null, null, store);

    /// <summary>Services with an invented Azure CLI; the others have none.</summary>
    public static TestServices WithCli(HttpMessageHandler transport, IAzureCli cli) => new(new RouteHandler(), transport, cli: cli);

    public RouteHandler Handler { get; }

    public FakeThemeController Theme { get; }

    public InMemorySecretStore Secrets { get; }

    public SqliteSnapshotStore Snapshots { get; }

    public FakeTimeProvider Time { get; }

    public SyncEngine Sync { get; }

    /// <summary>The avatar source; decodes nothing (pictures are not drawn in these tests).</summary>
    public AvatarSource Avatars { get; }

    public NullFileDialogs Dialogs { get; } = new();

    /// <summary>The local folders these services see; fill it (or take the fixtures' with <c>AddFixtureClones</c>).</summary>
    public MemoryCheckoutFiles Files { get; } = new();

    public ConsoleEditorLauncher Editor { get; } = new();

    public RecordingUrlLauncher Launcher { get; } = new();

    public RecordingClipboard Clipboard { get; } = new();

    public RecordingFolderLauncher Folders { get; } = new();

    /// <summary>The notifier, which keeps what it is given.</summary>
    public RecordingNotifier Notifier { get; } = new();

    /// <summary>The notification registrar: records, never touches the registry.</summary>
    public FakeRegistrar Registrar { get; } = new();

    /// <summary>The log, written to <c>logs</c> in the temp folder as the app writes its own.</summary>
    public FileAppLog Log { get; }

    /// <summary>Everything logged so far (closes the log, so later lines are dropped).</summary>
    public string ReadLog()
    {
        Log.Dispose();
        return File.Exists(Log.FilePath) ? File.ReadAllText(Log.FilePath) : string.Empty;
    }

    public string DataDirectory => _folder.Path;

    public void Dispose()
    {
        _http.Dispose();
        _anonymous.Dispose();
        Avatars.Dispose();
        Snapshots.Dispose();
        Log.Dispose();
        _folder.Dispose();
    }
}
