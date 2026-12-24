using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// One row of the Releases page: a tagged version with one cell per environment, or the next version, not tagged yet.
/// Updated in place on a refresh (<see cref="Update"/>), so the selection stays. No Avalonia types.
/// </summary>
public sealed partial class ReleaseRowViewModel(string key) : FetchedRow, IPaneSubject
{
    /// <summary>The kind a version's <see cref="Ref"/> names; no page opens it beside.</summary>
    public const string ItemKind = "version";

    /// <summary>The row's key: the tag's name, or <c>next:2.8.1</c>.</summary>
    public string Key { get; } = key;

    /// <summary>The tag, or null for the next version.</summary>
    [ObservableProperty]
    public partial VersionTag? Tag { get; private set; }

    /// <summary>The next version, or null for a tag.</summary>
    [ObservableProperty]
    public partial NextVersion? Next { get; private set; }

    /// <summary>The version it is (or will be).</summary>
    [ObservableProperty]
    public partial VersionNumber Version { get; private set; }

    /// <summary>The tag's name, or the next version's as it will be tagged (<c>v2.8.1</c>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubjectName), nameof(ShortLabel))]
    public partial string Name { get; private set; } = string.Empty;

    /// <summary>The sprint the row is listed under (<c>Sprint 23</c>).</summary>
    [ObservableProperty]
    public partial string SprintName { get; private set; } = string.Empty;

    /// <summary>The line after the name: <c>tagged Mon 14 Dec</c>, <c>next · release/2.8, not tagged yet</c>.</summary>
    [ObservableProperty]
    public partial string Metadata { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ToolTip { get; private set; } = string.Empty;

    /// <summary>For a hotfix on an older line, that line; else null.</summary>
    [ObservableProperty]
    public partial VersionLine? OlderLine { get; private set; }

    /// <summary>What the runs read say of the tag's deploy runs (<see cref="LineReleases.NewsOf"/>).</summary>
    [ObservableProperty]
    public partial RunNews RunNews { get; private set; }

    /// <summary>Its state as one colour: the worst of its cells (failed, then running, waiting, succeeded).</summary>
    [ObservableProperty]
    public partial StatusKind Status { get; private set; }

    /// <summary>One cell per environment, in promotion order; none for the next version, or without deploy targets.</summary>
    public ObservableCollection<ReleaseCellViewModel> Cells { get; } = [];

    /// <summary>Whether it is the next version, not tagged yet.</summary>
    public bool IsNext => Next is not null;

    public ItemRef Ref => new(ItemKind, Name);

    public string SubjectName => Name;

    public string ShortLabel => Name;

    string? IPaneSubject.Title => IsNext ? Next!.Range is null ? "not tagged yet" : $"not tagged yet, on {Next.Branch}" : Metadata;

    public string IconKey => KindIcons.Release;

    public HexColour? IconColour => null;

    public void Update(ReleaseEntry entry, string sprintName, VersioningSettings versioning)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(versioning);
        Tag = entry.Tag;
        Next = entry.Next;
        Version = entry.Tag?.Version ?? entry.Next!.Version;
        Name = entry.Tag?.Name ?? VersionNames.TagName(versioning.Tag, entry.Next!.Version);
        SprintName = sprintName;
        OlderLine = entry.OlderLine;
        RunNews = entry.RunNews;
        Metadata = entry.Tag is { } tag
            ? (tag.Day is { } day ? $"tagged {ReleaseGroups.Day(day)}" : "tagged") + RunNewsText(entry.RunNews)
            : NextText(entry.Next!);
        KeyedListDiffer.Apply(
            Cells,
            entry.Cells,
            cell => cell.Environment,
            cell => cell.Environment,
            cell => new ReleaseCellViewModel(cell.Environment, cell.State, Name),
            (vm, cell) => vm.Update(cell.State, Name));
        Status = StatusOf(entry.Cells);
        ToolTip = entry.Tag is null
            ? entry.Next!.Range is { } range
                ? $"{Name}: not tagged yet. What {entry.Next.Branch} has since {range.From.Name}."
                : entry.Next.ExpectedOn is not null ? $"{Name}: not tagged yet, {Metadata}."
                : $"{Name}: not tagged yet{(entry.Next.After is { } after ? $", next after {after}" : string.Empty)}."
            : (entry.Cells.Count == 0
                ? $"{Name}, {Metadata}"
                : $"{Name}, {Metadata}. " + string.Join(", ", entry.Cells.Select(c => $"{c.Environment}: {ReleaseCellViewModel.TextOf(c.State)}")))
                + (entry.RunNews switch
                {
                    RunNews.Never => ". No deploy run went out from it: the runs read reach back to its tag.",
                    RunNews.NotYet => ". No deploy run yet: it was tagged less than a day ago.",
                    RunNews.OutsideRunsRead => ". No deploy run of it among the runs read, which do not reach back to its tag.",
                    _ => string.Empty,
                });
    }

    /// <summary>
    /// The row's word on its runs: <c> · no deploy run</c> only when the runs read reach back to its tag, <c> · no deploy
    /// run yet</c> for a tag younger than <see cref="LineReleases.NotYetFor"/>, and nothing otherwise (its runs may be older
    /// than those read).
    /// </summary>
    public static string RunNewsText(RunNews news) => news switch
    {
        RunNews.Never => " · no deploy run",
        RunNews.NotYet => " · no deploy run yet",
        _ => string.Empty,
    };

    /// <summary>
    /// A next row's line: <c>next · release/2.8 since v2.8.0, not tagged yet</c>, <c>next · main since v2.8.0 · expected Mon 28
    /// Dec · w53</c>, or without a range <c>next · expected Mon 11 Jan · w2, after v2.9.0</c>.
    /// </summary>
    public static string NextText(NextVersion next)
    {
        ArgumentNullException.ThrowIfNull(next);
        var expected = next.ExpectedOn is { } day ? $"expected {ReleaseGroups.DayWithWeek(day)}" : null;
        if (next.Range is { } range)
        {
            return expected is null
                ? $"next · {next.Branch} since {range.From.Name}, not tagged yet"
                : $"next · {next.Branch} since {range.From.Name} · {expected}";
        }

        return $"next · {expected ?? "not tagged yet"}" + (next.After is { } after ? $", after {after}" : string.Empty);
    }

    partial void OnNextChanged(NextVersion? value) => OnPropertyChanged(nameof(IsNext));

    partial void OnNameChanged(string value) => OnPropertyChanged(nameof(Ref));

    /// <summary>The worst state of <paramref name="cells"/> as a status colour.</summary>
    public static StatusKind StatusOf(IReadOnlyCollection<ReleaseCell> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var states = cells.Select(c => c.State).ToList();
        return states.Contains(ReleaseCellState.Failed) ? StatusKind.Failed
            : states.Any(s => s is ReleaseCellState.Running or ReleaseCellState.Queued) ? StatusKind.Running
            : states.Contains(ReleaseCellState.Waiting) ? StatusKind.Waiting
            : states.Contains(ReleaseCellState.Succeeded) ? StatusKind.Succeeded
            : StatusKind.Neutral;
    }

    /// <summary>The row's position text for tests and the footer: <c>v2.8.0 (Sprint 23)</c>.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Name} ({SprintName})");
}

/// <summary>A version's state on one environment, as its cell shows it: a status dot with its glyph, or a dash when nothing ran.</summary>
public sealed partial class ReleaseCellViewModel : ObservableObject
{
    public ReleaseCellViewModel(string environment, ReleaseCellState state, string version)
    {
        Environment = environment;
        Update(state, version);
    }

    /// <summary>The environment's name.</summary>
    public string Environment { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(Ran), nameof(Text), nameof(IsSkipped), nameof(ShowsDash))]
    public partial ReleaseCellState State { get; private set; }

    [ObservableProperty]
    public partial string ToolTip { get; private set; } = string.Empty;

    /// <summary>Whether anything deployed the version there (a dot; else a dash, or "skipped").</summary>
    public bool Ran => State is not (ReleaseCellState.NotRun or ReleaseCellState.Skipped or ReleaseCellState.NotInRunsRead);

    /// <summary>Whether the environment went past it to a higher patch of its line (the cell says "skipped").</summary>
    public bool IsSkipped => State == ReleaseCellState.Skipped;

    /// <summary>Whether the cell is a dash: nothing deployed it there and nothing skipped it, or nothing among the runs read.</summary>
    public bool ShowsDash => State is ReleaseCellState.NotRun or ReleaseCellState.NotInRunsRead;

    /// <summary>The state as a status colour: superseded, cancelled and not run are neutral.</summary>
    public StatusKind Status => StatusOf(State);

    /// <summary>A state as a status colour.</summary>
    public static StatusKind StatusOf(ReleaseCellState state) => state switch
    {
        ReleaseCellState.Succeeded => StatusKind.Succeeded,
        ReleaseCellState.Failed => StatusKind.Failed,
        ReleaseCellState.Running or ReleaseCellState.Queued => StatusKind.Running,
        ReleaseCellState.Waiting => StatusKind.Waiting,
        _ => StatusKind.Neutral,
    };

    /// <summary>The state in words.</summary>
    public string Text => TextOf(State);

    public void Update(ReleaseCellState state, string version)
    {
        State = state;
        ToolTip = $"{Environment}: {version} {TextOf(state)}";
    }

    /// <summary><c>deployed</c>, <c>waiting for approval</c>, …</summary>
    public static string TextOf(ReleaseCellState state) => state switch
    {
        ReleaseCellState.Succeeded => "deployed",
        ReleaseCellState.Failed => "failed",
        ReleaseCellState.Canceled => "cancelled",
        ReleaseCellState.Running => "deploying",
        ReleaseCellState.Queued => "queued",
        ReleaseCellState.MayCome => "queued, and may go there",
        ReleaseCellState.Waiting => "waiting for approval",
        ReleaseCellState.Superseded => "superseded: a higher version is already deployed",
        ReleaseCellState.Skipped => "skipped (hotfix): the environment went from a lower patch of its line straight to a higher one",
        ReleaseCellState.NotInRunsRead => "not in the runs read (they do not reach back to its tag)",
        _ => "not deployed",
    };
}
