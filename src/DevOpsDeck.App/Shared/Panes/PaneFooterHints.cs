using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace DevOpsDeck.App.Shared.Panes;

/// <summary>What a detail pane's cursor walks (<c>variables</c>) and what Enter does there (<c>copy</c>), in the footer.</summary>
public sealed record PaneLinkWords(string Rows, string Enter);

/// <summary>
/// What the footer of a page with a list and a detail pane shows, worked out from the window's <see cref="PaneFocus"/> and
/// the page's selection (<see cref="Subject"/>): the chip (the focused pane and what its keys act on), the focused pane's
/// keys, the hide keys and where each gives way. The design system's <c>PaneFooter</c> draws it; every pane page has the
/// same footer. Holds no Avalonia types.
/// </summary>
/// <remarks>
/// When the footer is too narrow for one line, the hints give way in this order (<see cref="PaneFooterGiveWay"/>, the first goes
/// first): a page's extra keys (<c>PaneFooter.Extra</c>), the project keys, the hide keys of the panes shown (Ctrl+Alt+B, then Ctrl+B), Shift+Enter, O, the selection's kind keys, Ctrl+W,
/// Ctrl+Tab, / (filter), Enter, Ctrl+K, the show keys of a hidden pane, j/k, Esc; the chip trims last and never goes.
/// </remarks>
public sealed partial class PaneFooterHints : ObservableObject, IDisposable
{
    private static readonly string[] _derived =
    [
        nameof(ChipPane), nameof(ChipSubject), nameof(ShowsChip), nameof(ShowsListKeys), nameof(ShowsLinkKeys), nameof(ShowsBrowserKey), nameof(LinksText), nameof(EnterText), nameof(ShowsSideKeys), nameof(ShowsCloseKey),
        nameof(ShowsFilterHint), nameof(EscText), nameof(ShowsEsc), nameof(ShowsOpen), nameof(ShowsKindKeys), nameof(ListToggleText),
        nameof(ListToggleGiveWay), nameof(ShowsListToggle), nameof(ShowsSideToggle), nameof(SideToggleText), nameof(SideToggleGiveWay),
        nameof(SideKindKeys), nameof(ShowsSideKindKeys), nameof(ProjectKeys), nameof(ShowsProjectKeys),
    ];

    /// <param name="panes">The window's pane focus.</param>
    public PaneFooterHints(PaneFocus panes)
    {
        Panes = panes ?? throw new ArgumentNullException(nameof(panes));
        Panes.PropertyChanged += OnPanesChanged;
    }

    public PaneFocus Panes { get; }

    /// <summary>The page's selection as the keys name it (<c>!4821</c>), or null when nothing is selected.</summary>
    [ObservableProperty]
    public partial string? Subject { get; set; }

    /// <summary>
    /// What Esc does in the detail pane when the page's detail takes it first (<c>stages</c> while a job's log is open),
    /// else null: back to the list.
    /// </summary>
    [ObservableProperty]
    public partial string? DetailEsc { get; set; }

    /// <summary>What the detail pane's cursor walks and Enter does there, on a page whose rows are not links; null: they are.</summary>
    [ObservableProperty]
    public partial PaneLinkWords? LinkWords { get; set; }

    /// <summary>The page has a filter box that <c>/</c> focuses (the Pull requests, Sprints and Pipelines pages).</summary>
    [ObservableProperty]
    public partial bool HasFilter { get; set; }

    /// <summary>The chip's pane: <c>List</c>, <c>Detail</c>, <c>Side</c>.</summary>
    public string ChipPane => Panes.PaneName;

    /// <summary>What the keys act on: the side pane's tab while it has the focus, else the item in the main area, else the selection.</summary>
    public string? ChipSubject => Panes.IsSideFocused ? Panes.SideSubject : Panes.Main?.Name ?? Subject;

    public bool ShowsChip => ChipSubject is not null;

    /// <summary>The list's keys: j/k move, Enter details.</summary>
    public bool ShowsListKeys => Panes.IsListFocused;

    /// <summary>
    /// The link keys of the detail pane and the side pane: j/k links, Enter beside, Shift+Enter browser. Not on a page
    /// without a list (Settings), whose own controls keep those keys.
    /// </summary>
    public bool ShowsLinkKeys => Panes.IsSideFocused ? Panes.SideHasLinks
        : Panes.Focused == Pane.Detail && (Panes.Main?.HasLinks ?? Panes.HasList);

    /// <summary>What j and k walk: <c>links</c>.</summary>
    public string LinksText => OwnWords?.Rows ?? "links";

    /// <summary>What Enter does: <c>beside</c>.</summary>
    public string EnterText => OwnWords?.Enter ?? "beside";

    /// <summary>Shift+Enter, where the rows are links.</summary>
    public bool ShowsBrowserKey => ShowsLinkKeys && OwnWords is null;

    private PaneLinkWords? OwnWords => Panes.Focused == Pane.Detail && Panes.Main is null ? LinkWords : null;

    /// <summary>The side pane's tab key: Ctrl+Tab next tab.</summary>
    public bool ShowsSideKeys => Panes.IsSideFocused;

    /// <summary>Ctrl+W close tab: in the side pane (not on the page's selection, which stays) and in the item in the main area.</summary>
    public bool ShowsCloseKey => (Panes.IsSideFocused && !Panes.IsPageBeside) || Panes.IsMainFocused;

    /// <summary><c>/</c> filter, in the list of a page with a filter box.</summary>
    public bool ShowsFilterHint => HasFilter && Panes.IsListFocused;

    /// <summary>
    /// What Esc does: what the page's detail says it does first (<see cref="DetailEsc"/>), else back to the list from the
    /// detail pane (none while the list is hidden); back from the side pane and from the item in the main area.
    /// </summary>
    public string? EscText => Panes.Focused switch
    {
        Pane.Detail => Panes.Main is { } main
            ? main.Esc ?? (Panes.IsExpanded ? null : "back")
            : DetailEsc ?? (!Panes.IsListHidden && !Panes.IsExpanded && Panes.HasList ? "list" : null),
        Pane.Side => Panes.SideEsc ?? "back",
        Pane.List => null,
    };

    public bool ShowsEsc => EscText is not null;

    /// <summary>O opens the subject in the browser (not a page without a list: Settings has no page to open).</summary>
    public bool ShowsOpen => ChipSubject is not null && (Panes.IsSideFocused
        ? Panes.IsPageBeside ? Panes.HasList : Panes.SideHasBrowserPage
        : Panes.Main?.HasBrowserPage ?? Panes.HasList);

    /// <summary>The selection's kind keys (the page's own hints), while the list or the detail pane has the focus.</summary>
    public bool ShowsKindKeys => !Panes.IsSideFocused && !Panes.IsItemInMain && Subject is not null;

    /// <summary>Ctrl+B, on a page with a list.</summary>
    public bool ShowsListToggle => Panes.HasList && !Panes.IsExpanded && !Panes.IsItemInMain;

    /// <summary>
    /// The shown tab's own keys while the side pane has the focus (a run's <c>R</c>, <c>F steps / log</c>), or those of the
    /// item in the main area while it has.
    /// </summary>
    public IReadOnlyList<FooterKey> SideKindKeys => Panes.IsSideFocused ? Panes.SideKeys : Panes.Main?.Keys ?? [];

    public bool ShowsSideKindKeys => SideKindKeys.Count > 0;

    /// <summary>The keys that choose the page's project, or null.</summary>
    public ProjectKeys? ProjectKeys => Panes.ProjectKeys;

    /// <summary>Alt+2 to Alt+5 project: where they work, so not over an item in the main area or a full-page diff.</summary>
    public bool ShowsProjectKeys => ProjectKeys is not null && !Panes.IsItemInMain && !Panes.IsExpanded;

    /// <summary>Ctrl+B: <c>hide list</c> or <c>show list</c>.</summary>
    public string ListToggleText => Panes.ListToggleText;

    /// <summary>Hiding goes first; the way back to a hidden list stays nearly to the end.</summary>
    public int ListToggleGiveWay => Panes.IsListHidden ? PaneFooterGiveWay.ShowList : PaneFooterGiveWay.HideList;

    /// <summary>Ctrl+Alt+B, while the side pane has a tab (shown or hidden).</summary>
    public bool ShowsSideToggle => Panes.SideSubject is not null && !Panes.IsExpanded;

    /// <summary>Ctrl+Alt+B: <c>hide side</c> or <c>show side</c>.</summary>
    public string SideToggleText => Panes.SideToggleText;

    public int SideToggleGiveWay => Panes.IsSideHidden ? PaneFooterGiveWay.ShowSide : PaneFooterGiveWay.HideSide;

    public void Dispose() => Panes.PropertyChanged -= OnPanesChanged;

    partial void OnSubjectChanged(string? value) => RaiseDerived();

    partial void OnLinkWordsChanged(PaneLinkWords? value) => RaiseDerived();

    partial void OnHasFilterChanged(bool value) => RaiseDerived();

    partial void OnDetailEscChanged(string? value) => RaiseDerived();

    private void OnPanesChanged(object? sender, PropertyChangedEventArgs e) => RaiseDerived();

    private void RaiseDerived()
    {
        foreach (var name in _derived)
        {
            OnPropertyChanged(name);
        }
    }
}

/// <summary>The order in which the footer's hints give way (1 first; see the remarks).</summary>
public static class PaneFooterGiveWay
{
    public const int Extra = 1;
    public const int Projects = 1;
    public const int HideSide = 2;
    public const int HideList = 3;
    public const int Browser = 4;
    public const int Open = 5;
    public const int KindKeys = 6;
    public const int CloseTab = 7;
    public const int NextTab = 8;
    public const int Filter = 9;
    public const int Enter = 10;
    public const int Palette = 11;
    public const int ShowSide = 12;
    public const int ShowList = 13;
    public const int Move = 14;
    public const int Esc = 15;
    /// <summary>"Azure DevOps is slowing you down": goes after every key, trims, and stays.</summary>
    public const int Slowdown = 16;

    public const int Chip = 20;
}
