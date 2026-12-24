using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>A page in the tree, or among those found. Updated in place, so the selection stays.</summary>
public sealed partial class WikiRowViewModel : FetchedRow, IPaneSubject
{
    /// <summary>The kind a page's <see cref="Ref"/> names.</summary>
    public const string ItemKind = "wikipage";

    private readonly Action<WikiRowViewModel> _toggle;

    public WikiRowViewModel(WikiPlace place, WikiPageRef page, Action<WikiRowViewModel> toggle)
    {
        Place = place ?? throw new ArgumentNullException(nameof(place));
        Page = page ?? throw new ArgumentNullException(nameof(page));
        _toggle = toggle ?? throw new ArgumentNullException(nameof(toggle));
    }

    /// <summary>The wiki it is in.</summary>
    public WikiPlace Place { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSubPages), nameof(CanToggle))]
    public partial WikiPageRef Page { get; private set; }

    /// <summary>How far in it stands.</summary>
    [ObservableProperty]
    public partial int Depth { get; private set; }

    /// <summary>Whether the pages below it are shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleToolTip))]
    public partial bool IsOpen { get; private set; }

    /// <summary>Among the pages found: the pages above it (<c>How we work / On call</c>); null in the tree.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggle))]
    public partial string? Where { get; private set; }

    /// <summary>Reads the pages below it, when it is opened.</summary>
    public SelectionLoad Below { get; } = new();

    public bool HasSubPages => Page.HasSubPages;

    /// <summary>Whether its chevron shows.</summary>
    public bool CanToggle => HasSubPages && Where is null;

    public string ToggleToolTip => IsOpen ? "Hide the pages below it" : "Show the pages below it";

    /// <summary>Its path, with every title in full.</summary>
    public string ToolTip => string.Join(" / ", [.. Page.Above, Page.Title]);

    public ItemRef Ref => new(ItemKind, $"{Place.Id}{Page.Path}");

    public string SubjectName => Page.Title;

    public string ShortLabel => Page.Title;

    public string? Title => Page.Title;

    public string IconKey => KindIcons.Wiki;

    public HexColour? IconColour => null;

    public StatusKind Status => StatusKind.Neutral;

    /// <summary>Opens or closes it: the chevron.</summary>
    public void Toggle() => _toggle(this);

    /// <summary>As a row of the tree.</summary>
    internal void Show(WikiTreeRow row) => (Page, Depth, IsOpen, Where) = (row.Page, row.Depth, row.IsOpen, null);

    /// <summary>As one of the pages found.</summary>
    internal void ShowFound(WikiPageRef page) =>
        (Page, Depth, IsOpen, Where) = (page, 0, false, string.Join(" / ", page.Above));
}
