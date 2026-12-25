using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>Where a new page can go.</summary>
/// <param name="Path">The page it goes under, or the root.</param>
/// <param name="Name">How the list shows it.</param>
public sealed record WikiParent(string Path, string Name)
{
    /// <summary>What the closed list says.</summary>
    public override string ToString() => Name;
}

/// <summary>What a new page starts with.</summary>
/// <param name="Name">How the list shows it.</param>
/// <param name="Text">The text.</param>
public sealed record WikiStart(string Name, string Text);

/// <summary>The title and the place of a new page. It sends nothing: the page is made when it is saved.</summary>
public sealed partial class WikiNewPageForm : ActionForm
{
    private readonly WikiPlace _place;
    private readonly Func<string, IEnumerable<string>> _titlesUnder;

    /// <param name="place">The wiki.</param>
    /// <param name="under">Where it goes when nothing else is chosen.</param>
    /// <param name="starts">What it can start with, the first one chosen.</param>
    /// <param name="titlesUnder">The titles known under a path, those of pages not saved yet among them.</param>
    public WikiNewPageForm(WikiPlace place, WikiParent under, IReadOnlyList<WikiStart> starts, Func<string, IEnumerable<string>> titlesUnder)
    {
        ArgumentNullException.ThrowIfNull(under);
        ArgumentNullException.ThrowIfNull(starts);
        _place = place ?? throw new ArgumentNullException(nameof(place));
        _titlesUnder = titlesUnder ?? throw new ArgumentNullException(nameof(titlesUnder));
        Parents = new SearchPickerItems<WikiParent>(p => p.Name);
        Parents.All.Add(under);
        Under = under;
        Starts = starts;
        Start = starts[0];
    }

    public override IReadOnlyList<WriteRequest> Requests => [];

    public override string Subject => _place.Name;

    /// <summary>The pages it can go under.</summary>
    public SearchPickerItems<WikiParent> Parents { get; }

    public IReadOnlyList<WikiStart> Starts { get; }

    /// <summary>Whether there is something to choose from.</summary>
    public bool HasStarts => Starts.Count > 1;

    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    public partial WikiParent? Under { get; set; }

    [ObservableProperty]
    public partial WikiStart? Start { get; set; }

    /// <summary>The path the page gets.</summary>
    public string Path => WikiPageNames.PathOf(Under?.Path ?? WikiClient.Root, Title.Trim());

    public override string? Problem => Under is null ? "Choose where the page goes."
        : WikiPageNames.Problem(_place.Wiki, Title.Trim(), Under.Path, _titlesUnder(Under.Path));

    /// <summary>The wiki's pages came: the place chosen stays.</summary>
    internal void Show(IReadOnlyList<WikiParent> parents)
    {
        var chosen = Under;
        foreach (var parent in parents.Where(p => Parents.All.All(a => a.Path != p.Path)).ToList())
        {
            Parents.All.Add(parent);
        }

        Under = chosen;
        ChoicesChanged();
    }

    /// <summary><c>--action fill:The title</c>.</summary>
    public override bool Fill(string name)
    {
        Title = name;
        return true;
    }

    partial void OnTitleChanged(string value) => ChoicesChanged();

    partial void OnUnderChanged(WikiParent? value) => ChoicesChanged();

    protected override Task SendCoreAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
