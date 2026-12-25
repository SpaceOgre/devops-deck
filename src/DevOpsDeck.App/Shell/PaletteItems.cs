using System.Globalization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The palette's text mode: what the text in its box names (<see cref="Recognise"/>, from the text alone, no request),
/// each item's read for its row (<see cref="PeekAsync"/>, the kind's <see cref="ItemKindDefinition.Peek"/>), and what
/// Enter and Shift+Enter do (<see cref="Open"/>). The text is never logged and never sent anywhere: only an id parsed from
/// it goes out, in the kind's normal read on the organisation's own host. Holds no Avalonia types.
/// </summary>
public sealed class PaletteItems
{
    /// <summary>How long typing must pause before the results are read: one read per pause, never one per keystroke.</summary>
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);

    private readonly FeatureRegistry _registry;
    private readonly FeatureContext _context;

    public PaletteItems(FeatureRegistry registry, FeatureContext context)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <summary>
    /// The results for <paramref name="text"/>, in order: a pasted address (one result: its item, or the browser with the
    /// reason), <c>#123</c> a work item, <c>!123</c> a pull request, <c>123</c> both (work item first), <c>run 123</c> a
    /// pipeline run (its build id). Empty for any other text (then the palette only filters commands).
    /// </summary>
    public IReadOnlyList<PaletteItemResult> Recognise(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return [];
        }

        var connection = _context.Services.Connection.Primary;
        if (LooksLikeAddress(trimmed, out var uri))
        {
            if (connection is null)
            {
                return [PaletteItemResult.ForBrowser(uri, uri.Host, "Not connected to Azure DevOps: Enter opens it in the browser")];
            }

            return ItemAddresses.Parse(connection, uri) is var (address, of)
                ? [ForAddress(address, of)]
                : [];
        }

        if (connection is null)
        {
            return [];
        }

        var results = new List<PaletteItemResult>();
        void Add(ItemAddressKind kind, int id)
        {
            if (_registry.FindItemKind(kind) is { } definition)
            {
                results.Add(PaletteItemResult.ForItem(definition, id, Written(kind, id), IconOf(kind), null, _context.Services.Shown.Connection?.ItemProject));
            }
        }

        if (trimmed.StartsWith('#') && ItemAddresses.IdOf(trimmed[1..]) is { } workItem)
        {
            Add(ItemAddressKind.WorkItem, workItem);
        }
        else if (trimmed.StartsWith('!') && ItemAddresses.IdOf(trimmed[1..]) is { } pullRequest)
        {
            Add(ItemAddressKind.PullRequest, pullRequest);
        }
        else if (ItemAddresses.IdOf(trimmed) is { } both)
        {
            Add(ItemAddressKind.WorkItem, both);
            Add(ItemAddressKind.PullRequest, both);
        }
        else if (RunId(trimmed) is { } run)
        {
            Add(ItemAddressKind.PipelineRun, run);
        }

        return results;
    }

    /// <summary>
    /// <paramref name="text"/> as something to search for, at the palette's first level: null when it is blank, or names an
    /// item or an address (those have their results). Nothing is sent by asking.
    /// </summary>
    public string? SearchTextOf(string? text) =>
        text?.Trim() is { Length: > 0 } trimmed && !IsAddress(trimmed) && Recognise(trimmed).Count == 0 ? trimmed : null;

    /// <summary>Whether the text is a pasted address, which is never searched for.</summary>
    public static bool IsAddress(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return LooksLikeAddress(text.Trim(), out _);
    }

    /// <summary>
    /// Reads what <paramref name="result"/>'s row shows; throws the client's <see cref="AdoApiException"/> when it cannot. A typed
    /// number is looked for in the project shown, then in the others; an item that turns out to be another project's is read
    /// again there, so what it opens with is its own connection.
    /// </summary>
    public async Task<PaletteFound> PeekAsync(PaletteItemResult result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Kind?.Peek is not { } peek)
        {
            throw new InvalidOperationException("This result has nothing to read.");
        }

        var connections = _context.Services.Connection;
        var first = connections.Of(result.Ref!.Value) ?? throw new AdoApiException(AdoErrorKind.Unexpected, "Not connected to its project.");
        var several = connections.Projects.Count > 1;
        AdoApiException? missing = null;
        foreach (var project in result.Address is null ? connections.Projects.Where(p => !ReferenceEquals(p, first)).Prepend(first) : [first])
        {
            try
            {
                var (read, of) = (await ReadIn(project), project);
                if (read.OtherProject is { } other && project.Beside(other) is { } own && !ReferenceEquals(own, project))
                {
                    (read, of) = (await ReadIn(own), own);
                }

                return new PaletteFound(read, of, several ? read.OtherProject ?? of.Project : null);
            }
            catch (AdoApiException error) when (error.Kind is AdoErrorKind.NotFound or AdoErrorKind.OtherProject or AdoErrorKind.Forbidden)
            {
                missing ??= error;
            }
        }

        throw missing!;

        Task<ItemPeek> ReadIn(ActiveConnection project) =>
            peek(
                _context.For(result.Ref!.Value with { Project = project.ItemProject }) ?? throw new AdoApiException(AdoErrorKind.Unexpected, "Not connected to its project."),
                result.Id,
                cancellationToken);
    }

    /// <summary>
    /// Whether Enter waits for the read of <paramref name="result"/>: a typed number may be another project's than the one
    /// shown, which only its read tells.
    /// </summary>
    public bool WaitsForRead(PaletteItemResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result is { IsItem: true, IsLoading: true, Address: null } && _context.Services.Connection.Projects.Count > 1;
    }

    /// <summary>What a failed read shows, quietly: <c>Not found</c>, <c>No access</c>, else <c>Could not load: …</c>.</summary>
    public static string Unavailable(Exception error) => error switch
    {
        AdoApiException { Kind: AdoErrorKind.NotFound } => "Not found",
        AdoApiException { Kind: AdoErrorKind.Unauthorized or AdoErrorKind.Forbidden or AdoErrorKind.SignInRequired } => "No access",
        AdoApiException api => "Could not load: " + api.Message,
        // Any exception can arrive here, so this switch keeps its arm for the rest.
        _ => "Could not load",
    };

    /// <summary>
    /// Enter: an item opens beside (<see cref="INavigator.OpenBeside"/>, as a link in a pane does), then the part its
    /// address names once the tab has read it (a pull request's file); a browser result opens its address in the browser.
    /// <paramref name="inBrowser"/> (Shift+Enter, Ctrl+click): the pasted address, or the item's page once read, in the
    /// browser. False when nothing could be done (an item that was read and is not there; no page known yet).
    /// </summary>
    public bool Open(PaletteItemResult result, bool inBrowser)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (inBrowser || !result.IsItem)
        {
            if (result.BrowserUri is not { } uri)
            {
                return false;
            }

            _ = _context.Services.Actions.Pages.OpenAsync(uri, _context.Services.Launcher.OpenAsync);
            return true;
        }

        if (result.IsUnavailable || OpenBeside(result) is not { } tab)
        {
            return false;
        }

        if (result.Address is { } address && result.Kind?.PartAction?.Invoke(address) is { } action)
        {
            _ = ShowPartAsync(tab, action);
        }

        return true;
    }

    // A pasted address is also where the item opens in the browser, should this person not see it here.
    private IItemTab? OpenBeside(PaletteItemResult result) => result.Address is { } pasted
        ? _context.Navigator.OpenBeside(result.Ref!.Value, () => _context.Services.Launcher.OpenAsync(pasted.Uri))
        : _context.Navigator.OpenBeside(result.Ref!.Value);

    // The part of the item the address names, once the tab has read the item (its content has it selected then).
    private static async Task ShowPartAsync(IItemTab tab, string action)
    {
        await tab.Loaded;
        if (tab.ErrorText is null)
        {
            tab.StartAction(action);
        }
    }

    private PaletteItemResult ForAddress(ItemAddress address, ActiveConnection of)
    {
        if (address.Scope == ItemAddressScope.OtherOrganisation)
        {
            return PaletteItemResult.ForBrowser(address.Uri, address.Uri.Host, "Not this connection's organisation: Enter opens it in the browser", address);
        }

        if (address is { IsOpenableItem: true, Wiki: { } page } && _registry.FindItemKind(address.Kind) is { } pages)
        {
            return PaletteItemResult.ForWikiPage(pages, page, address, of.ItemProject);
        }

        var label = address.Kind == ItemAddressKind.WikiPage ? "Wiki page" : address.Number is { } number ? Written(address.Kind, number) : "Azure DevOps page";
        if (address.IsOpenableItem && _registry.FindItemKind(address.Kind) is { } kind)
        {
            return PaletteItemResult.ForItem(kind, address.Number!.Value, label, IconOf(address.Kind), address, of.ItemProject);
        }

        PaletteItemResult NotAnItem() => PaletteItemResult.ForBrowser(address.Uri, label, "Not an item the app opens: Enter opens it in the browser", address);
        return address.Kind switch
        {
            ItemAddressKind.WorkItem or ItemAddressKind.PullRequest or ItemAddressKind.PipelineRun or ItemAddressKind.WikiPage =>
                address.Scope != ItemAddressScope.OtherProject
                    ? NotAnItem()
                    : PaletteItemResult.ForBrowser(
                        address.Uri,
                        label,
                        address.Project is { } other
                            ? $"In project {other}, {(of.Session.Projects.Count > 1 ? "not one of yours here" : $"not {of.Project}")}: Enter opens it in the browser"
                            : "No project in the address: Enter opens it in the browser",
                        address),
            ItemAddressKind.Commit => PaletteItemResult.ForBrowser(address.Uri, "Commit " + address.Id![..Math.Min(8, address.Id!.Length)], "A commit has no place in the app: Enter opens it in the browser", address),
            ItemAddressKind.Pipeline => PaletteItemResult.ForBrowser(address.Uri, label, "A pipeline opens in the browser: Enter", address),
            ItemAddressKind.Page => NotAnItem(),
        };
    }

    // "https://…" or "http://…", or a pasted host without its scheme ("dev.azure.com/…", "org.visualstudio.com/…").
    private static bool LooksLikeAddress(string text, out Uri uri)
    {
        uri = null!;
        if (text.Any(char.IsWhiteSpace))
        {
            return false;
        }

        var candidate = text;
        if (!candidate.Contains("://", StringComparison.Ordinal))
        {
            var slash = candidate.IndexOf('/', StringComparison.Ordinal);
            var host = slash < 0 ? candidate : candidate[..slash];
            if (!host.Equals("dev.azure.com", StringComparison.OrdinalIgnoreCase)
                && !host.EndsWith(".visualstudio.com", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            candidate = "https://" + candidate;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp))
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    // "run 9132", "run #9132", "run:9132" (any case): a pipeline run by its build id.
    private static int? RunId(string text)
    {
        if (!text.StartsWith("run", StringComparison.OrdinalIgnoreCase) || text.Length <= 3)
        {
            return null;
        }

        return ItemAddresses.IdOf(text[3..].TrimStart(' ', ':').TrimStart('#'));
    }

    private static string Written(ItemAddressKind kind, int id) => kind switch
    {
        ItemAddressKind.WorkItem => "#" + id.ToString(CultureInfo.InvariantCulture),
        ItemAddressKind.PullRequest => "!" + id.ToString(CultureInfo.InvariantCulture),
        ItemAddressKind.PipelineRun => "Run " + id.ToString(CultureInfo.InvariantCulture),
        ItemAddressKind.Commit or ItemAddressKind.Pipeline or ItemAddressKind.WikiPage or ItemAddressKind.Page => id.ToString(CultureInfo.InvariantCulture),
    };

    private static string IconOf(ItemAddressKind kind) => kind switch
    {
        ItemAddressKind.WorkItem => KindIcons.WorkItem,
        ItemAddressKind.PullRequest => KindIcons.PullRequest,
        ItemAddressKind.PipelineRun => KindIcons.PipelineRun,
        ItemAddressKind.Commit or ItemAddressKind.Pipeline or ItemAddressKind.WikiPage or ItemAddressKind.Page => "Icon.External",
    };
}

/// <summary>What the read of a result found.</summary>
/// <param name="Peek">The item.</param>
/// <param name="Of">The project it opens with.</param>
/// <param name="Project">The project it is in, for the row, while the app works with several; else null.</param>
public sealed record PaletteFound(ItemPeek Peek, ActiveConnection Of, string? Project);
