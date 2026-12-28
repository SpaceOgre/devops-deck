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

    /// <summary>Its state as one colour: that of the cell that needs attention most.</summary>
    [ObservableProperty]
    public partial StatusKind Status { get; private set; }

    /// <summary>The phase whose colour marks the row's edge: a version on its way (<see cref="ReleaseRowMarks.Edge"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEdge), nameof(IsDevelopmentEdge), nameof(IsTestEdge), nameof(IsReleaseEdge), nameof(IsRunningEdge))]
    public partial CalendarPhase? Edge { get; private set; }

    public bool HasEdge => Edge is not null;

    public bool IsDevelopmentEdge => Edge == CalendarPhase.Development;

    public bool IsTestEdge => Edge == CalendarPhase.Test;

    public bool IsReleaseEdge => Edge == CalendarPhase.Release;

    public bool IsRunningEdge => Edge == CalendarPhase.Running;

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

    /// <summary>Takes the entry's state; without a <paramref name="context"/> the row has no edge and no tone for "now".</summary>
    public void Update(ReleaseEntry entry, string sprintName, VersioningSettings versioning, ReleaseRowContext? context = null)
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
        Edge = context?.Edge;
        Metadata = context?.Metadata
            ?? (entry.Tag is { } tag
                ? (tag.Day is { } day ? $"tagged {ReleaseGroups.Day(day)}" : "tagged") + ReleaseWords.RunNewsText(entry.RunNews)
                : ReleaseWords.NextText(entry.Next!));
        KeyedListDiffer.Apply(
            Cells,
            entry.Cells,
            cell => cell.Environment,
            cell => cell.Environment,
            cell => new ReleaseCellViewModel(cell, Name, context?.Headers.FirstOrDefault(h => h.Name == cell.Environment), context?.NowUnknown.Contains(cell.Environment) == true),
            (vm, cell) => vm.Update(cell, Name, context?.Headers.FirstOrDefault(h => h.Name == cell.Environment), context?.NowUnknown.Contains(cell.Environment) == true));
        Status = ReleaseWords.StatusOf(entry.Cells);
        ToolTip = entry.Tag is null
            ? entry.Next!.Range is { } range
                ? $"{Name}: not tagged yet. What {entry.Next.Branch} has since {range.From.Name}."
                : entry.Next.ExpectedOn is not null ? $"{Name}: not tagged yet, {Metadata}."
                : $"{Name}: not tagged yet{(entry.Next.After is { } after ? $", next after {after}" : string.Empty)}."
            : (entry.Cells.Count == 0
                ? $"{Name}, {Metadata}"
                : $"{Name}, {Metadata}. " + string.Join("; ", entry.Cells.Select(c => $"{c.Environment}: {c.Sentence}")))
                + (entry.RunNews switch
                {
                    RunNews.Never => ". No deploy run went out from it: the runs read reach back to its tag.",
                    RunNews.NotYet => ". No deploy run yet: it was tagged less than a day ago.",
                    RunNews.OutsideRunsRead => ". No deploy run of it among the runs read; an older one, or one that could not be read, may be of it.",
                    RunNews.Ran => string.Empty,
                });
    }

    partial void OnNextChanged(NextVersion? value) => OnPropertyChanged(nameof(IsNext));

    partial void OnNameChanged(string value) => OnPropertyChanged(nameof(Ref));

    /// <summary>The row's position text for tests and the footer: <c>v2.8.0 (Sprint 23)</c>.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Name} ({SprintName})");
}

/// <summary>A version's state on one environment, as its cell shows it: a status dot with its glyph, or a dash when nothing ran.</summary>
public sealed partial class ReleaseCellViewModel : ObservableObject
{
    public ReleaseCellViewModel(EnvironmentLine line, string version, EnvironmentHeader? header = null, bool isNowUnknown = false)
    {
        ArgumentNullException.ThrowIfNull(line);
        Line = line;
        Update(line, version, header, isNowUnknown);
    }

    /// <summary>What became of the version there: the pane's fact, too.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State), nameof(Status), nameof(Ran), nameof(Text), nameof(IsSkipped), nameof(ShowsDash), nameof(IsNow), nameof(ShowsDot))]
    public partial EnvironmentLine Line { get; private set; }

    /// <summary>The environment's name.</summary>
    public string Environment => Line.Environment;

    public ReleaseCellState State => Line.State;

    [ObservableProperty]
    public partial string ToolTip { get; private set; } = string.Empty;

    /// <summary>Whether anything deployed the version there (a dot; else a dash, or "skipped").</summary>
    public bool Ran => State is not (ReleaseCellState.NotRun or ReleaseCellState.Skipped or ReleaseCellState.NotInRunsRead);

    /// <summary>Whether the environment runs this version now: the cell says "now" in the environment's colour.</summary>
    public bool IsNow => State == ReleaseCellState.Succeeded && Line.RunsNow && !IsNowUnknown;

    /// <summary>Whether what runs there is not known: a stage run again has not succeeded (<see cref="EnvironmentHistory"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNow), nameof(ShowsDot))]
    public partial bool IsNowUnknown { get; private set; }

    /// <summary>Whether the state is a status dot (not "now").</summary>
    public bool ShowsDot => Ran && !IsNow;

    /// <summary>The environment's tone, which "now" is filled with (neutral for a colour of the profile's own).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOrange), nameof(IsGreen), nameof(IsTeal), nameof(IsSlate))]
    public partial BadgeTone Tone { get; private set; }

    public bool IsOrange => Tone == BadgeTone.Orange;

    public bool IsGreen => Tone == BadgeTone.Green;

    public bool IsTeal => Tone == BadgeTone.Teal;

    public bool IsSlate => Tone == BadgeTone.Slate;

    /// <summary>Whether the environment went past it to a higher patch of its line (the cell says "skipped").</summary>
    public bool IsSkipped => State == ReleaseCellState.Skipped;

    /// <summary>Whether the cell is a dash: nothing deployed it there and nothing skipped it, or nothing among the runs read.</summary>
    public bool ShowsDash => State is ReleaseCellState.NotRun or ReleaseCellState.NotInRunsRead;

    /// <summary>The state as a status colour: superseded, rejected, cancelled and not run are neutral.</summary>
    public StatusKind Status => Line.Status;

    /// <summary>The state in words.</summary>
    public string Text => Line.Word;

    public void Update(EnvironmentLine line, string version, EnvironmentHeader? header = null, bool isNowUnknown = false)
    {
        ArgumentNullException.ThrowIfNull(line);
        IsNowUnknown = isNowUnknown;
        Line = line;
        Tone = header?.Tone ?? BadgeTone.Neutral;
        ToolTip = $"{Environment}: {version} {line.Sentence}{(IsNow ? ", runs now" : string.Empty)}";
    }
}
