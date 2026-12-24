using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.MyWork;

/// <summary>One choice of home's row of projects: all of them, or one, with how much needs me there.</summary>
/// <param name="name">What it shows: <c>All</c> or the project.</param>
/// <param name="number">Its place from 1, as its key.</param>
/// <param name="choose">Shows it.</param>
public sealed partial class HomeProjectChoice(string name, int number, ICommand choose) : ObservableObject
{
    public string Name { get; } = name;

    /// <summary>The key that chooses it, as the tooltip names it.</summary>
    public string Shortcut { get; } = $"Alt+{number}";

    public ICommand Command { get; } = choose;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>How much needs me: nothing for 0, and <c>…</c> while a list was never read and the others have nothing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCount))]
    public partial string Count { get; private set; } = string.Empty;

    public bool HasCount => Count.Length > 0;

    /// <summary>Whether something could not be read or is refused, so the number may say too little; the tooltip says what.</summary>
    [ObservableProperty]
    public partial bool IsIncomplete { get; private set; }

    /// <summary>What the number counts, what is missing in it, and its key.</summary>
    [ObservableProperty]
    public partial string ToolTip { get; private set; } = string.Empty;

    /// <summary>Shows what <paramref name="projects"/> need from me.</summary>
    public void Update(IReadOnlyList<HomeProject> projects)
    {
        ArgumentNullException.ThrowIfNull(projects);
        var needs = projects.Select(p => p.Needs).ToList();
        var (approvals, reviews, failed) = (needs.Sum(n => n.Approvals), needs.Sum(n => n.Reviews), needs.Sum(n => n.FailedRuns));
        var total = approvals + reviews + failed;
        List<string> kinds =
        [
            .. approvals > 0 ? [WordText.Count(approvals, "approval")] : Array.Empty<string>(),
            .. reviews > 0 ? [WordText.Count(reviews, "review")] : Array.Empty<string>(),
            .. failed > 0 ? [WordText.Count(failed, "failed run")] : Array.Empty<string>(),
        ];
        List<string> unread = [.. projects.Where(p => p.IsUnread).Select(p => p.Name)];
        Count = total > 0 ? total.ToString(CultureInfo.InvariantCulture) : unread.Count > 0 ? "…" : string.Empty;
        List<string> missing =
        [
            .. projects.Where(p => p.NotRead.Count > 0).Select(p => $"{WordText.Capital(WordText.Join(p.NotRead))} of {p.Name} could not be read."),
            .. projects.Where(p => p.NoAccess.Count > 0).Select(p => $"You have no access to the {WordText.Join(p.NoAccess)} of {p.Name}."),
        ];
        IsIncomplete = missing.Count > 0;
        List<string> said = [Name + "."];
        if (kinds.Count > 0)
        {
            said.Add($"Needs you: {WordText.Join(kinds)}.");
        }
        else if (unread.Count == 0 && !IsIncomplete)
        {
            said.Add("No approval, review or failed run needs you.");
        }

        if (unread.Count > 0)
        {
            said.Add(kinds.Count > 0 || IsIncomplete ? $"Not all is read yet of {WordText.Join(unread)}." : "Not read yet.");
        }

        ToolTip = $"{string.Join(' ', said.Concat(missing))} {Shortcut} shows {(number == 1 ? "all your projects" : "only this project")}.";
    }
}
