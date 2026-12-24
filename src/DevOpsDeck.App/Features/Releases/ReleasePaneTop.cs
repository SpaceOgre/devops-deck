using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// What a version's pane shows above its contents (<see cref="ReleaseDetailViewModel.Top"/>): when it was tagged, what needs
/// attention first, and More. The actions and their checks are the pane's.
/// </summary>
public sealed class ReleasePaneTop : ObservableObject
{
    private readonly ReleaseDetailViewModel _pane;
    private readonly IReleaseDetailHost _host;

    internal ReleasePaneTop(ReleaseDetailViewModel pane, IReleaseDetailHost host)
    {
        (_pane, _host) = (pane, host);
        pane.ContentsLoad.PropertyChanged += (_, _) => RefreshRead();
    }

    /// <summary><c>Tagged Mon 14 Dec 08:05 UTC</c>; null for a next version.</summary>
    public string? Tagged => _pane.Selected?.Tag is not { } tag ? null
        : tag.Date is { } date ? $"Tagged {ReleaseWords.TimeOf(date)}" : "Tagged (date not read)";

    /// <summary>What kind of tag it is, for the tagged line's tooltip.</summary>
    public string? TagKind => _pane.Selected?.Tag is not { } tag ? null : tag.IsAnnotated ? "An annotated tag" : "A lightweight tag";

    /// <summary>The first eight characters of the tagged commit; null for a next version.</summary>
    public string? Commit => _pane.Selected?.Tag?.CommitId is { } id ? id[..Math.Min(8, id.Length)] : null;

    /// <summary>The last read of the versions, the deployments or the contents failed: the time in the header stands out.</summary>
    public bool IsReadOld => _pane.HasSelection && (_host.IsReadFailed || _pane.ContentsLoad.Failed);

    /// <summary>What needs attention first, or null.</summary>
    public PaneAttention? Attention => _pane.Selected is { } row ? ReleaseAttention.Of(row.Next, row.RunNews, _pane.EnvironmentLines, _host.RunsReadSince) : null;

    /// <summary>The run the box tells of first, as its button; null when it tells of no failure.</summary>
    public CursorItem? FailedRun => ReleaseAttention.Failures(_pane.EnvironmentLines) is [var first, ..] ? first.Link : null;

    /// <summary>The row's only content.</summary>
    public IReadOnlyList<MenuEntry> More => _pane.Selected is null ? [] :
    [
        MenuEntry.For(_pane.CopyIdAction),
        MenuEntry.For(_pane.CopyLinkAction),
        MenuEntry.For(_pane.OpenAction),
    ];

    /// <summary>A list or the contents were read again, or could not be.</summary>
    /// <summary>Whether the version can be tagged here: the pane's one main button.</summary>
    public bool OffersTag => _pane.TagAction.CanRun;

    public string TagText => $"Tag {_pane.Selected?.Name}…";

    internal void RefreshRead() => OnPropertyChanged(nameof(IsReadOld));

    /// <summary>Another version, or what is known of it changed.</summary>
    internal void Refresh() => OnPropertyChanged(string.Empty);
}
