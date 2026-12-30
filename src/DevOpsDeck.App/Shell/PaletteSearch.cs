using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The palette's search of Azure DevOps: whether it can be offered, and one run of it (<see cref="Start"/>). The text is
/// sent only when a run starts, which only Enter on the search row does; it is never logged. With several projects each is
/// searched by itself, at its own address, and every row says its project. Holds no Avalonia types.
/// </summary>
public sealed class PaletteSearch(FeatureRegistry registry, FeatureContext context)
{
    /// <summary>The most results each group reads and shows.</summary>
    public const int MaxHits = 10;

    /// <summary>The fewest results of a project a group shows, however many projects share its <see cref="MaxHits"/> rows.</summary>
    public const int MinHitsOfProject = 3;

    /// <summary>The most characters of a text that are searched for.</summary>
    public const int MaxTextLength = SearchText.MaxLength;

    // The most of a cut text the row shows.
    private const int ShownLength = 60;

    /// <summary>The level's name.</summary>
    public const string Name = "Search Azure DevOps";

    private readonly FeatureRegistry _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    private readonly FeatureContext _context = context ?? throw new ArgumentNullException(nameof(context));

    /// <summary>Whether there is something to search: a connection and a group to show.</summary>
    public bool IsAvailable => _context.Services.Connection.Primary is not null && _registry.SearchSources.Count > 0;

    /// <summary>The row that starts a search for <paramref name="text"/>.</summary>
    public static string RowTitle(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var shown = IsCut(text) ? SearchText.Cut(Searched(text), ShownLength) + "…" : Searched(text);
        return $"Search Azure DevOps for \"{shown}\"";
    }

    /// <summary>What is sent for <paramref name="text"/> (<see cref="SearchText.Searched"/>).</summary>
    public static string Searched(string text) => SearchText.Searched(text);

    /// <summary>Whether only the start of <paramref name="text"/> is searched for.</summary>
    public static bool IsCut(string text) => SearchText.IsCut(text);

    /// <summary>The most results a group shows of each of <paramref name="projects"/> projects.</summary>
    public static int HitsOf(int projects) => Math.Max(MinHitsOfProject, MaxHits / Math.Max(projects, 1));

    /// <summary>Starts every group's read, one for each project, at the same time and calls <paramref name="changed"/> as each one answers.</summary>
    public PaletteSearchRun Start(string text, Action changed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentNullException.ThrowIfNull(changed);
        var projects = _context.Services.Connection.Projects;
        if (projects.Count == 0)
        {
            throw new InvalidOperationException("Not connected to Azure DevOps.");
        }

        // The project shown first: it is the one that is being worked in.
        var shown = _context.Services.Shown.Connection;
        List<ActiveConnection> ordered = [.. projects.OrderBy(p => ReferenceEquals(p, shown) ? 0 : 1)];
        var groups = _registry.SearchSources
            .SelectMany(s => ordered.Select(p => new PaletteSearchGroup(s, s.All(p, text), _context.Of(p), projects.Count > 1 ? p.Project : null, HitsOf(projects.Count))))
            .ToList();
        return new PaletteSearchRun(text, groups, changed);
    }

    /// <summary>What a failed read says on its group's line.</summary>
    public static string Failure(PaletteSearchSource source, Exception error)
    {
        ArgumentNullException.ThrowIfNull(source);
        return error switch
        {
            AdoApiException api when source.Explain?.Invoke(api) is { } explained => explained,
            AdoApiException { Kind: AdoErrorKind.SignInRequired or AdoErrorKind.Unauthorized, SignIn: AdoSignIn.AzureCli } cli => "Could not search: " + cli.Message,
            AdoApiException { Kind: AdoErrorKind.Forbidden, SignIn: AdoSignIn.AzureCli } => "No access: you may not search here.",
            AdoApiException { Kind: AdoErrorKind.Unauthorized or AdoErrorKind.Forbidden or AdoErrorKind.SignInRequired } =>
                $"No access: the token needs the {source.Scope} (Read) scope, or it has expired.",
            AdoApiException api => "Could not search: " + api.Message,
            // Any exception can arrive here, so this switch keeps its arm for the rest.
            _ => "Could not search.",
        };
    }
}

/// <summary>
/// One group of a run, or one project's part of it: its rows once read, else what it says instead. A work item opens beside,
/// the rest in the browser.
/// </summary>
public sealed class PaletteSearchGroup
{
    private readonly FeatureContext _context;
    private readonly Uri _all;
    private readonly int _maxHits;

    internal PaletteSearchGroup(PaletteSearchSource source, Uri all, FeatureContext context, string? project, int maxHits)
    {
        Source = source;
        Project = project;
        _all = all;
        _context = context;
        _maxHits = maxHits;
        Group = new PaletteGroup(PaletteGroupKind.Search, source.Heading, source.Icon);
    }

    public PaletteSearchSource Source { get; }

    public PaletteGroup Group { get; }

    /// <summary>The project it is of, while the app works with several; else null.</summary>
    public string? Project { get; }

    /// <summary>The rows; empty while reading, after a failure and when nothing was found.</summary>
    public IReadOnlyList<PaletteCommand> Commands { get; private set; } = [];

    /// <summary>The line shown instead of rows: reading, the failure, or nothing found; null when there are rows.</summary>
    public string? Note { get; private set; } = "Searching…";

    /// <summary>Whether it has not answered yet.</summary>
    public bool IsReading { get; private set; } = true;

    internal Task<SearchAnswer> ReadAsync(string text, CancellationToken cancellationToken) => Source.Read(_context, text, cancellationToken);

    internal void Show(SearchAnswer answer)
    {
        IsReading = false;
        var commands = answer.Hits.Take(_maxHits).Select(Command).ToList();
        var shown = commands.Count;
        // By what was received, not what has a row: a result without a name is skipped.
        if (answer.Total > Math.Min(answer.Received, _maxHits) || (shown == 0 && answer.Total > 0))
        {
            void All() => Browse(_all);
            commands.Add(new PaletteCommand(Source.AllTitle, All) { Detail = Project, Group = Group, IconKey = "Icon.External", RunInBrowser = All });
        }

        Commands = commands;
        Note = shown > 0 ? null
            : answer.Total > 0 ? $"Found {answer.Total}, but none can be shown here."
            : answer.Note ?? "No results";
    }

    internal void Fail(Exception error)
    {
        IsReading = false;
        Note = PaletteSearch.Failure(Source, error);
    }

    private PaletteCommand Command(SearchHit hit)
    {
        void InBrowser() => Browse(hit.Web);
        Action run = hit.Opens is { } item ? () => _context.Navigator.OpenBeside(item) : InBrowser;
        return new PaletteCommand(hit.Title, run)
        {
            Detail = Project is null ? hit.Detail : string.IsNullOrEmpty(hit.Detail) ? Project : $"{Project} · {hit.Detail}",
            IconKey = hit.IconKey,
            IconColour = hit.IconColour,
            FileKind = hit.FileKind,
            Group = Group,
            RunInBrowser = InBrowser,
        };
    }

    private void Browse(Uri uri) => _ = _context.Services.Launcher.OpenAsync(uri);
}

/// <summary>One search: its groups, read at the same time, until <see cref="Dispose"/> stops them.</summary>
public sealed class PaletteSearchRun : IDisposable
{
    private readonly CancellationTokenSource _reading = new();
    private bool _disposed;

    internal PaletteSearchRun(string text, IReadOnlyList<PaletteSearchGroup> groups, Action changed)
    {
        Text = text;
        Groups = groups;
        var token = _reading.Token;
        Loaded = Task.WhenAll(groups.Select(g => ReadAsync(g, changed, token)));
    }

    /// <summary>What was searched for.</summary>
    public string Text { get; }

    /// <summary>The groups in the order shown: a source's of every project one after the other.</summary>
    public IReadOnlyList<PaletteSearchGroup> Groups { get; }

    /// <summary>Completes once every group has answered or the run stopped.</summary>
    public Task Loaded { get; }

    private async Task ReadAsync(PaletteSearchGroup group, Action changed, CancellationToken cancellationToken)
    {
        try
        {
            var answer = await group.ReadAsync(Text, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            group.Show(answer);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
#pragma warning disable CA1031 // Any failure is shown on its group's line: the other groups go on.
        catch (Exception error)
#pragma warning restore CA1031
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            group.Fail(error);
        }

        changed();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _reading.Cancel();
        _reading.Dispose();
    }
}
