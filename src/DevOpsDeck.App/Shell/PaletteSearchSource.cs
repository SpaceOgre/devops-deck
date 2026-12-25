using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shell;

/// <summary>One thing a search found, as its palette row shows it.</summary>
/// <param name="Title">The row's text.</param>
/// <param name="Detail">The quiet text after it (a state, a repository and path, a wiki's name).</param>
/// <param name="IconKey">Its icon.</param>
/// <param name="IconColour">The icon's colour from data, or null.</param>
/// <param name="Opens">The item Enter opens beside; null: Enter opens <paramref name="Web"/> in the browser.</param>
/// <param name="Web">
/// Its page on the organisation's own host, built from the connection and the result's names, never an address taken from
/// the answer. Shift+Enter opens it.
/// </param>
public sealed record SearchHit(string Title, string Detail, string IconKey, HexColour? IconColour, ItemRef? Opens, Uri Web)
{
    /// <summary>For a file: its kind, whose icon and colour show instead of <see cref="IconKey"/>.</summary>
    public FileKind? FileKind { get; init; }
}

/// <summary>One source's answer.</summary>
/// <param name="Hits">What it shows, at most <see cref="PaletteSearch.MaxHits"/>.</param>
/// <param name="Total">Every match Azure DevOps counted.</param>
/// <param name="Received">The matches the answer carried, those without a row (no name) too; fewer than the total gives the "All … in the browser" row.</param>
/// <param name="Note">What to say instead of rows when there are none; null: "No results".</param>
public sealed record SearchAnswer(IReadOnlyList<SearchHit> Hits, int Total, int Received, string? Note = null);

/// <summary>
/// One group of the palette's search (Work items, Code, Wiki pages): a slice registers it with
/// <see cref="ShellBuilder.AddSearchSource"/>; the groups show in the order registered and are read at the same time.
/// </summary>
/// <param name="Heading">The group's heading.</param>
/// <param name="Icon">The icon of a row that names none, a key in <c>Icons.axaml</c>.</param>
/// <param name="Scope">The token scope its read needs, as Azure DevOps names it without "(Read)" (<c>Code</c>).</param>
/// <param name="AllTitle">The row that opens every result in the browser.</param>
/// <param name="Read">Searches the context's project for the text; throws the client's <see cref="AdoApiException"/>.</param>
/// <param name="All">The page of every result on the organisation's own host.</param>
public sealed record PaletteSearchSource(
    string Heading,
    string Icon,
    string Scope,
    string AllTitle,
    Func<FeatureContext, string, CancellationToken, Task<SearchAnswer>> Read,
    Func<Shared.Connection.ActiveConnection, string, Uri> All)
{
    /// <summary>What a failed read says instead of <see cref="PaletteSearch.Failure"/>'s words; null: those.</summary>
    public Func<AdoApiException, string?>? Explain { get; init; }
}
