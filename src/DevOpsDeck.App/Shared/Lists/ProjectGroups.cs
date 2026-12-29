using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.AzureCli;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Lists;

/// <summary>A row after a list cut short that shows more of it: a stop for j/k, with nothing selected.</summary>
public interface IMoreRow : INotifyPropertyChanged
{
    string Text { get; }

    bool IsShown { get; }

    ICommand ShowCommand { get; }

    /// <summary>Whether the keyboard is on it.</summary>
    bool IsStop { get; }

    /// <summary>The keyboard comes to it (true) or leaves it.</summary>
    void SetStop(bool isStop);
}

/// <summary>Which "Show more" row the keyboard came to.</summary>
public sealed class MoreStopEventArgs(IMoreRow row) : EventArgs
{
    public IMoreRow Row { get; } = row;
}

/// <summary>One project's rows in a <see cref="ProjectGroup"/>: its own list and its own selection.</summary>
/// <param name="Project">The project's name.</param>
/// <param name="Rows">The panel's rows, which it updates in place.</param>
/// <param name="Selection">The panel's selection.</param>
/// <param name="Listed">How many of the rows the group counts.</param>
/// <param name="Name">What a screen reader calls the list.</param>
public record ProjectPart(string Project, IList Rows, IRowSelection Selection, Func<int> Listed, string Name)
{
    /// <summary>Whether its rows have an action of their own, shown on the selected and the hovered one.</summary>
    public bool HasRowActions { get; init; }

    /// <summary>The row that shows more of a list cut short; null for a list that is always whole.</summary>
    public IMoreRow? More { get; init; }
}

/// <summary>A line of one project under a page's rows, or of all of them (<paramref name="Project"/> null).</summary>
/// <param name="Project">The project's name, or null.</param>
/// <param name="Text">What it says.</param>
/// <param name="IsError">Whether a read failed.</param>
/// <param name="ActionText">Its button's text, or null.</param>
/// <param name="Command">What the button does.</param>
/// <param name="ActionName">What a screen reader calls the button.</param>
public sealed record ProjectNote(string? Project, string Text, bool IsError = false, string? ActionText = null, ICommand? Command = null, string? ActionName = null)
{
    public bool HasAction => ActionText is not null;
}

/// <summary>
/// One group of rows of a page that shows several projects: a kind's rows, project by project, under one heading with
/// one count; or, without rows, what the projects have to say (<see cref="Notes"/>).
/// </summary>
public sealed partial class ProjectGroup(string key) : ObservableObject
{
    /// <summary>What it is, the same from one refresh to the next.</summary>
    public string Key { get; } = key;

    /// <summary>A title above the first of several groups (<c>My work items</c>), or null.</summary>
    [ObservableProperty]
    public partial string? Heading { get; set; }

    /// <summary>The group's title, or null for one of <see cref="Notes"/> alone.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTitle))]
    public partial string? Title { get; set; }

    /// <summary>The number beside the title, or null while nothing of it was read.</summary>
    [ObservableProperty]
    public partial string? Count { get; set; }

    /// <summary>The project of a group of one, named beside its title (a sprint's); null for a group of several.</summary>
    [ObservableProperty]
    public partial string? Project { get; set; }

    /// <summary>What comes after the project's name (<c>5 days left</c>).</summary>
    [ObservableProperty]
    public partial string? After { get; set; }

    /// <summary>Folds and opens the group; null: it cannot be folded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTitle))]
    public partial ICommand? Fold { get; set; }

    /// <summary>Whether the title stands by itself, not on the button that folds the group.</summary>
    public bool ShowsTitle => Title is not null && Fold is null;

    /// <summary>Whether a group that can be folded is open.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; } = true;

    public ObservableCollection<ProjectPart> Parts { get; } = [];

    public ObservableCollection<ProjectNote> Notes { get; } = [];
}

/// <summary>
/// The groups of a page over several projects, in the order it shows them: built from the projects' own panels, whose rows
/// and selections they are, so a refresh of one project moves nothing of another's. Holds no rows of its own.
/// </summary>
public class ProjectGroups
{
    // The same rows are the same part: its list on the page stays, with the keyboard focus in it.
    private static readonly IEqualityComparer<ProjectPart> _sameRows =
        EqualityComparer<ProjectPart>.Create((a, b) => ReferenceEquals(a?.Rows, b?.Rows), p => p.Rows.GetHashCode());

    public ObservableCollection<ProjectGroup> All { get; } = [];

    /// <summary>Raised when j/k stopped on a "Show more" row, which takes the keyboard.</summary>
    public event EventHandler<MoreStopEventArgs>? StoppedOnMore;

    /// <summary>Whether the keyboard is on a "Show more" row, where nothing is selected on purpose.</summary>
    public bool IsOnMore => All.SelectMany(g => g.Parts).Any(p => p.More is { IsStop: true });

    /// <summary>The selection of the first row shown, or null without rows.</summary>
    public IRowSelection? First => All.SelectMany(g => g.Parts).FirstOrDefault()?.Selection;

    /// <summary>Every stop of j/k in the order shown, with the selection it belongs to: the rows, and the "Show more" row of a list cut short.</summary>
    public List<(IRowSelection Selection, object Row)> Rows()
    {
        List<(IRowSelection Selection, object Row)> stops = [];
        foreach (var part in All.SelectMany(g => g.Parts))
        {
            stops.AddRange(part.Rows.Cast<object>().Select(row => (part.Selection, row)));
            if (part.More is { IsShown: true } more)
            {
                stops.Add((part.Selection, more));
            }
        }

        return stops;
    }

    /// <summary>
    /// Moves the selection by <paramref name="delta"/> stops (<see cref="Rows"/>) as the page shows them, across kinds and
    /// projects. The page clears the other selections. Returns the row, or null without rows.
    /// </summary>
    public object? Move(int delta)
    {
        var stops = Rows();
        if (stops.Count == 0)
        {
            return null;
        }

        var at = stops.FindIndex(s => s.Row is IMoreRow { IsStop: true });
        at = at >= 0 ? at : stops.FindIndex(s => ReferenceEquals(s.Selection.SelectedItem, s.Row));
        var next = at < 0 ? (delta >= 0 ? 0 : stops.Count - 1) : Math.Clamp(at + delta, 0, stops.Count - 1);
        if (at >= 0 && at != next)
        {
            (stops[at].Row as IMoreRow)?.SetStop(false);
        }

        if (stops[next].Row is IMoreRow to)
        {
            stops[at < 0 ? next : at].Selection.Clear();
            to.SetStop(true);
            StoppedOnMore?.Invoke(this, new MoreStopEventArgs(to));
        }
        else
        {
            stops[next].Selection.SelectRow(stops[next].Row);
        }

        return stops[next].Row;
    }

    /// <summary>Brings the groups in line with <paramref name="groups"/>, which gets each of them by its key: the one there is, or a new one.</summary>
    public void Show(Func<Func<string, ProjectGroup>, IEnumerable<ProjectGroup>> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        var known = All.ToDictionary(g => g.Key);
        KeyedListDiffer.Apply(All, [.. groups(key => known.GetValueOrDefault(key) ?? new ProjectGroup(key))], g => g.Key);
    }

    /// <summary>Fills <paramref name="group"/> with the parts that have rows, their count, and <paramref name="empty"/> when none has.</summary>
    /// <param name="group">The group.</param>
    /// <param name="title">Its title.</param>
    /// <param name="parts">The projects' rows.</param>
    /// <param name="unread">Whether a project's list was never read, so that 0 would say too much.</param>
    /// <param name="empty">What it says without rows; null: nothing.</param>
    public static ProjectGroup Fill(ProjectGroup group, string title, IEnumerable<ProjectPart> parts, bool unread, string? empty = null)
    {
        ArgumentNullException.ThrowIfNull(group);
        List<ProjectPart> all = [.. parts];
        List<ProjectPart> filled = [.. all.Where(p => p.Rows.Count > 0)];
        KeyedListDiffer.Apply(group.Parts, group.IsOpen ? filled : [], p => (object)p.Rows, _sameRows);
        var count = all.Sum(p => p.Listed());
        group.Title = title;
        group.Count = unread && count == 0 ? null : count.ToString(CultureInfo.InvariantCulture);
        SetNotes(group, filled.Count == 0 && empty is not null ? [new ProjectNote(null, empty)] : []);
        return group;
    }

    /// <summary><paramref name="group"/> with <paramref name="notes"/>, or null when there are none.</summary>
    public static ProjectGroup? Say(ProjectGroup group, IEnumerable<ProjectNote> notes)
    {
        ArgumentNullException.ThrowIfNull(group);
        var isTokenTold = false;
        List<ProjectNote> said = [.. TokenOnce(notes, ref isTokenTold)];
        SetNotes(group, said);
        return said.Count == 0 ? null : group;
    }

    /// <summary>
    /// What a list says when it has nothing to show for a reason: it failed, is being read, or waits for its turn among the
    /// projects beside the first (which would else look as if there were nothing).
    /// </summary>
    public static IEnumerable<ProjectNote> State(string what, string project, string? error, bool? unread, bool? reading) =>
        error is not null ? [new ProjectNote(project, error, IsError: true)]
        : unread != true ? []
        : reading == true ? [new ProjectNote(project, $"{what}: reading…")]
        : [new ProjectNote(project, $"{what}: not read yet, waiting for their turn")];

    /// <summary><paramref name="notes"/> with a sign-in that is not accepted told once and of no project: all of them have the one.</summary>
    public static IReadOnlyList<ProjectNote> TokenOnce(IEnumerable<ProjectNote> notes, ref bool isTold)
    {
        ArgumentNullException.ThrowIfNull(notes);
        List<ProjectNote> once = [];
        foreach (var note in notes)
        {
            if (!note.IsError || !IsAboutSignIn(note.Text))
            {
                once.Add(note);
            }
            else if (!isTold)
            {
                isTold = true;
                once.Add(note with { Project = null });
            }
        }

        return once;
    }

    private static bool IsAboutSignIn(string text) =>
        text.StartsWith(AdoApiException.TokenNotAccepted, StringComparison.Ordinal)
        || text.StartsWith(AdoApiException.CliSignInNotAccepted, StringComparison.Ordinal)
        || AzureCliProblem.IsIn(text);

    /// <summary>What it says of a project whose list Azure DevOps refuses; <paramref name="what"/> as <c>the pull requests</c>.</summary>
    public static ProjectNote Refused(string project, string what) => new(project, $"Azure DevOps refused to show {what}. Settings › Pages says more.");

    // A note that says the same stays, so its button keeps the keyboard focus.
    private static void SetNotes(ProjectGroup group, IReadOnlyList<ProjectNote> notes)
    {
        if (!group.Notes.SequenceEqual(notes))
        {
            group.Notes.Clear();
            foreach (var note in notes)
            {
                group.Notes.Add(note);
            }
        }
    }
}
