using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DevOpsDeck.App.Shared.Panes;

/// <summary>
/// The row of projects of every page but My work, one per window (<see cref="PaneFocus.Projects"/>): a choice for each
/// project, before them "All" on a page that can show them together, and which is shown. The window fills it for the page
/// shown and shows what is chosen. Alt+1 is "All" also where a page has none, so a project has the same key on every page.
/// Empty with one project. Holds no Avalonia types.
/// </summary>
public sealed class ProjectSwitch
{
    /// <summary>The number of the first project: 1 is all of them.</summary>
    public const int FirstProject = 2;

    /// <summary>The name of the choice of all projects.</summary>
    public const string All = "All";

    /// <summary>"All" where the page has it, then a choice for each project, in order; empty with one.</summary>
    public ObservableCollection<ProjectChoice> Choices { get; } = [];

    /// <summary>How many numbers have a key here: the projects and "All"; 0 with one project.</summary>
    public int Count { get; private set; }

    /// <summary>Whether the page shown has "All".</summary>
    public bool HasAll => Count > 0 && Count == Choices.Count;

    /// <summary>Shows a choice by its number (1 for all of them), without the focus ring when no key made it. Set by the window.</summary>
    public Action<int, bool>? Chosen { get; set; }

    /// <summary>Makes the choices those of <paramref name="names"/> and marks the one shown.</summary>
    /// <param name="names">The projects, in order.</param>
    /// <param name="shown">The number of the one shown, 1 for all of them.</param>
    /// <param name="hasAll">Whether the page can show all of them.</param>
    public void Show(IReadOnlyList<string> names, int shown, bool hasAll)
    {
        ArgumentNullException.ThrowIfNull(names);
        IReadOnlyList<string> wanted = names.Count < 2 ? [] : hasAll ? [All, .. names] : names;
        var first = hasAll ? 1 : FirstProject;
        var had = HasAll;
        Count = names.Count < 2 ? 0 : names.Count + 1;
        if (had != HasAll || !wanted.SequenceEqual(Choices.Select(c => c.Name)))
        {
            Choices.Clear();
            foreach (var (i, name) in wanted.Index())
            {
                var number = i + first;
                Choices.Add(new ProjectChoice(name, number, new RelayCommand(() => Chosen?.Invoke(number, true))));
            }
        }

        foreach (var (i, choice) in Choices.Index())
        {
            choice.IsSelected = i + first == shown;
        }
    }

    /// <summary>The number of the choice an <c>--action</c> names: <c>all</c>, a project's place from 1, or its id; 0 for none.</summary>
    /// <param name="which">What it names.</param>
    /// <param name="projects">The projects' ids, in order.</param>
    public static int NumberOf(string which, IReadOnlyList<Guid> projects)
    {
        ArgumentNullException.ThrowIfNull(which);
        ArgumentNullException.ThrowIfNull(projects);
        return string.Equals(which, "all", StringComparison.OrdinalIgnoreCase) ? 1
            : Guid.TryParse(which, out var id) ? projects.TakeWhile(p => p != id).Count() is var at && at < projects.Count ? at + FirstProject : 0
            : int.TryParse(which, NumberStyles.None, CultureInfo.InvariantCulture, out var place) && place > 0 ? place + 1 : 0;
    }

    /// <summary>Makes choice <paramref name="number"/>, as its key does; false when there is none.</summary>
    public bool Choose(int number)
    {
        if (number < 1 || number > Count)
        {
            return false;
        }

        Chosen?.Invoke(number, false);
        return true;
    }
}

/// <summary>The keys that choose in a page's row of projects, by their numbers: <c>Alt+2 to Alt+5</c>, from Alt+1 where the page has "All".</summary>
public sealed record ProjectKeys(int From, int To)
{
    public string First => $"Alt+{From}";

    public string Last => $"Alt+{To}";
}

/// <summary>One choice of a page's row of projects: all of them, or one.</summary>
/// <param name="name">What it shows: <c>All</c> or the project.</param>
/// <param name="number">Its number from 1, as its key.</param>
/// <param name="choose">Shows it.</param>
public partial class ProjectChoice(string name, int number, ICommand choose) : ObservableObject
{
    public string Name { get; } = name;

    /// <summary>The key that chooses it, as the tooltip names it.</summary>
    public string Shortcut { get; } = $"Alt+{number}";

    public ICommand Command { get; } = choose;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>A number beside the name (what needs me, on My work), or empty.</summary>
    [ObservableProperty]
    public partial string Count { get; protected set; } = string.Empty;

    /// <summary>Whether the number may say too little; the tooltip says why.</summary>
    [ObservableProperty]
    public partial bool IsIncomplete { get; protected set; }

    [ObservableProperty]
    public partial string ToolTip { get; protected set; } = $"{name}. Alt+{number} shows {(number == 1 ? "all your projects" : "this project")}.";
}
