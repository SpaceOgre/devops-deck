using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// One result of the palette's text mode, above the commands: an item the text names (a pasted link of the connected
/// organisation and project, or an id typed as <c>#123</c>, <c>!123</c>, <c>123</c> or <c>run 123</c>), which Enter opens
/// beside, or an address the app does not open (another organisation, another project, a commit, any other page), which
/// Enter opens in the browser. An item's title and state arrive once it is read (<see cref="PaletteItems"/>), after a
/// pause in typing; "Not found" and "No access" show quietly in <see cref="Note"/>. Holds no Avalonia types.
/// </summary>
public sealed partial class PaletteItemResult : ObservableObject
{
    private PaletteItemResult(string iconKey, string label, string note)
    {
        IconKey = iconKey;
        Label = label;
        Note = note;
    }

    /// <summary>
    /// The item to open beside, of the project it was found in once it is read; null for a result that only opens the browser.
    /// </summary>
    public ItemRef? Ref { get; private set; }

    /// <summary>The project the item is in once it is read, while the app works with several; else null.</summary>
    [ObservableProperty]
    public partial string? Project { get; private set; }

    /// <summary>The kind that shows <see cref="Ref"/> (its peek, its part action); null for a browser result.</summary>
    public ItemKindDefinition? Kind { get; private init; }

    /// <summary>The item's id as a number; 0 for a browser result.</summary>
    public int Id { get; private init; }

    /// <summary>The pasted address this result came from, or null for a typed id.</summary>
    public ItemAddress? Address { get; private init; }

    /// <summary>Whether Enter opens it beside (an item); false: Enter opens the browser.</summary>
    public bool IsItem => Ref is not null;

    /// <summary>The kind's (later the type's) icon.</summary>
    [ObservableProperty]
    public partial string IconKey { get; private set; }

    /// <summary>The icon's colour from data (a work item's type), or null.</summary>
    [ObservableProperty]
    public partial HexColour? IconColour { get; private set; }

    /// <summary>What it is, as people write it: <c>#4150</c> until read, then <c>Task 4150</c>; <c>!4760</c>; <c>Run 9132</c>.</summary>
    [ObservableProperty]
    public partial string Label { get; private set; }

    /// <summary>Its title once read; empty before.</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>Its state once read (<c>Active</c>), or null.</summary>
    [ObservableProperty]
    public partial string? State { get; private set; }

    /// <summary>The state's status colour.</summary>
    [ObservableProperty]
    public partial StatusKind Status { get; private set; }

    /// <summary>
    /// The quiet text after the title: what Enter does before it is read (<c>Work item · Enter opens beside</c>), what went
    /// wrong (<c>Not found</c>, <c>No access</c>), or why it opens in the browser; empty once read (the key hints say it).
    /// </summary>
    [ObservableProperty]
    public partial string Note { get; private set; }

    /// <summary>Whether its read is waiting for the pause in typing or answering.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>Whether it was read and could not be: not found, no access or another failure (Enter does nothing then).</summary>
    [ObservableProperty]
    public partial bool IsUnavailable { get; private set; }

    /// <summary>The page the browser gesture opens: the pasted address, else the item's page once read; null before.</summary>
    [ObservableProperty]
    public partial Uri? BrowserUri { get; private set; }

    /// <summary>The note as the row shows it after the title: two spaces first when there is a title.</summary>
    public string NoteAfterTitle => Note.Length == 0 ? string.Empty : Title.Length > 0 ? "  " + Note : Note;

    /// <summary>Whether the row shows Shift+Enter: an item whose page is known (a pasted address, or once read). Not where the row names the project: the title needs the room, and the tooltip has it.</summary>
    public bool ShowsBrowserHint => OpensInBrowser && Project is null;

    private bool OpensInBrowser => IsItem && BrowserUri is not null && !IsUnavailable;

    /// <summary>Whether <see cref="State"/> has a value (the view shows its badge).</summary>
    public bool HasState => State is { Length: > 0 };

    /// <summary>The row's accessible name and tooltip.</summary>
    public string ToolTip => string.Join(
        " · ",
        new[] { Label, Title, Project ?? string.Empty, State ?? string.Empty, Note, OpensInBrowser && Project is not null ? "Shift+Enter browser" : string.Empty }.Where(t => t.Length > 0));

    /// <summary>An item of <paramref name="kind"/> to open beside; <paramref name="address"/> when it came from a pasted link.</summary>
    internal static PaletteItemResult ForItem(ItemKindDefinition kind, int id, string label, string iconKey, ItemAddress? address, Guid? project = null) =>
        new(iconKey, label, $"{WordText.Capital(kind.Title)} · Enter opens beside")
        {
            Ref = new ItemRef(kind.Kind, id.ToString(System.Globalization.CultureInfo.InvariantCulture)) { Project = project },
            Kind = kind,
            Id = id,
            Address = address,
            BrowserUri = address?.Uri,
            IsLoading = kind.Peek is not null,
        };

    /// <summary>A wiki page of a pasted link: its title is in the address, or only its number, so nothing is read for the row.</summary>
    internal static PaletteItemResult ForWikiPage(ItemKindDefinition kind, WikiLink page, ItemAddress address, Guid? project) =>
        new(KindIcons.Wiki, WordText.Capital(kind.Title), "Enter opens beside")
        {
            Ref = new ItemRef(kind.Kind, page.ItemId) { Project = project },
            Kind = kind,
            Address = address,
            BrowserUri = address.Uri,
            Title = page.Title,
        };

    /// <summary>An address the app does not open: Enter opens <paramref name="uri"/> in the browser.</summary>
    internal static PaletteItemResult ForBrowser(Uri uri, string label, string note, ItemAddress? address = null) =>
        new("Icon.External", label, note) { BrowserUri = uri, Address = address };

    /// <summary>Shows what the item's read gave: from now on it is an item of the project it was found in.</summary>
    internal void Show(PaletteFound found)
    {
        ArgumentNullException.ThrowIfNull(found);
        var peek = found.Peek;
        Ref = Ref!.Value with { Project = found.Of.ItemProject };
        Project = found.Project;
        IconKey = peek.IconKey;
        IconColour = peek.IconColour;
        Label = peek.Label;
        Title = peek.Title;
        State = peek.State;
        Status = peek.Status;
        // The key hints say what Enter and Shift+Enter do once it is read.
        Note = string.Empty;
        BrowserUri ??= peek.WebUrl;
        IsLoading = false;
        IsUnavailable = false;
    }

    /// <summary>Enter was pressed before it was read: it opens once its project is known.</summary>
    internal void ShowWaiting() => Note = "Opens once it is read";

    /// <summary>Shows why the item could not be read (<c>Not found</c>, <c>No access</c>), quietly.</summary>
    internal void ShowUnavailable(string note)
    {
        Note = note;
        IsLoading = false;
        IsUnavailable = true;
    }

    partial void OnProjectChanged(string? value)
    {
        OnPropertyChanged(nameof(ToolTip));
        OnPropertyChanged(nameof(ShowsBrowserHint));
    }

    partial void OnStateChanged(string? value) => OnPropertyChanged(nameof(HasState));

    partial void OnLabelChanged(string value) => OnPropertyChanged(nameof(ToolTip));

    partial void OnTitleChanged(string value)
    {
        OnPropertyChanged(nameof(ToolTip));
        OnPropertyChanged(nameof(NoteAfterTitle));
    }

    partial void OnNoteChanged(string value)
    {
        OnPropertyChanged(nameof(ToolTip));
        OnPropertyChanged(nameof(NoteAfterTitle));
    }

    partial void OnBrowserUriChanged(Uri? value)
    {
        OnPropertyChanged(nameof(ToolTip));
        OnPropertyChanged(nameof(ShowsBrowserHint));
    }

    partial void OnIsUnavailableChanged(bool value)
    {
        OnPropertyChanged(nameof(ToolTip));
        OnPropertyChanged(nameof(ShowsBrowserHint));
    }
}
