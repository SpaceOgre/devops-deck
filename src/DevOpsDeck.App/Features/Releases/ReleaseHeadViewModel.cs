using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// The head over the list: the words on what comes next (<see cref="ReleaseHead"/>) and the calendar
/// (<see cref="ReleaseCalendar"/>) with its rows' labels. It folds to the words' first line, and that is kept in settings;
/// until the user has folded or unfolded it, it is folded with more than <see cref="UnfoldedEnvironments"/>
/// environments, where the calendar would take most of the list's height. No Avalonia types.
/// </summary>
public sealed partial class ReleaseHeadViewModel(SettingsStore settings, IReadOnlyList<EnvironmentHeader> environments) : ObservableObject
{
    /// <summary>The most environments the calendar is unfolded with by itself.</summary>
    public const int UnfoldedEnvironments = ReleaseCalendar.UnfoldedEnvironments;

    /// <summary>The words, or null when the page shows no sprint.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHead), nameof(ShowsThen))]
    public partial ReleaseHead? Words { get; private set; }

    /// <summary>The calendar, or null when the page shows no sprint.</summary>
    [ObservableProperty]
    public partial ReleaseCalendar? Calendar { get; private set; }

    /// <summary>The environments' labels, each with what runs there.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<CalendarEnvironmentLabel> Labels { get; private set; } = [];

    /// <summary>The environments, for the calendar's tones.</summary>
    public IReadOnlyList<EnvironmentHeader> Environments { get; } = environments;

    public bool HasHead => Words is not null;

    public bool HasEnvironments => Environments.Count > 0;

    public bool IsFolded => settings.Current.Releases?.HeadFolded ?? Environments.Count > UnfoldedEnvironments;

    public bool ShowsCalendar => !IsFolded;

    public bool ShowsThen => !IsFolded && Words?.Then is not null;

    /// <summary>What the fold button does, as its tooltip and name.</summary>
    public string FoldText => IsFolded ? "Show the calendar" : "Hide the calendar";

    public void Update(ReleaseHead? words, ReleaseCalendar? calendar)
    {
        Words = words;
        if (calendar is null || Calendar is null || !Calendar.StandsFor(calendar))
        {
            Calendar = calendar;
            Labels = [.. Environments.Select((e, i) => CalendarEnvironmentLabel.Of(e, calendar is not null && i < calendar.Environments.Count ? calendar.Environments[i] : null))];
        }
    }

    /// <summary>Folds or unfolds, and keeps the choice.</summary>
    [RelayCommand]
    public void ToggleFold()
    {
        var folded = !IsFolded;
        settings.Update(s => s with { Releases = new ReleasesPageSettings(folded) });
        OnPropertyChanged(nameof(IsFolded));
        OnPropertyChanged(nameof(ShowsCalendar));
        OnPropertyChanged(nameof(ShowsThen));
        OnPropertyChanged(nameof(FoldText));
    }
}

/// <summary>An environment's label beside its calendar row.</summary>
/// <param name="Header">Its name and tone.</param>
/// <param name="Runs">
/// The version or branch alone; where the apps have none in common, or it is not known, the phone's words for that
/// (<see cref="CalendarTables.Words"/>). Null only without a calendar.
/// </param>
/// <param name="Said">What a screen reader hears of it: the version with its parts note.</param>
/// <param name="IsName">Whether <paramref name="Runs"/> is a version or branch, not words.</param>
public sealed record CalendarEnvironmentLabel(EnvironmentHeader Header, string? Runs, string? Said, bool IsName)
{
    internal static CalendarEnvironmentLabel Of(EnvironmentHeader header, CalendarEnvironment? environment)
    {
        if (environment is null)
        {
            return new(header, null, null, false);
        }

        var (version, note) = CalendarTables.Words(environment.Running);
        return new(header, version ?? note, version is null || note is null ? version ?? note : $"{version}, {note}", version is not null);
    }
}
