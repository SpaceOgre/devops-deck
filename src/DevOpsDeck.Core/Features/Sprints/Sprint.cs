using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>A team iteration as the app keeps it (not the DTO: the slice keeps its own shape). Part of the public contract.</summary>
/// <param name="Id">The iteration id.</param>
/// <param name="Name">The iteration name, <c>Sprint 12</c>.</param>
/// <param name="Path">The iteration path, <c>Project\Sprint 12</c>, which work items refer to.</param>
/// <param name="Start">The first day, if set (Azure DevOps sends midnight UTC).</param>
/// <param name="Finish">The last day, if set.</param>
public sealed record Sprint(Guid Id, string Name, string Path, DateTimeOffset? Start, DateTimeOffset? Finish);

/// <summary>
/// What the team profile says of how sprints turn into releases, and the one place that decides whether a sprint has a phase:
/// only with the profile's <c>release</c> section. Azure DevOps knows nothing of it, so without the section there is none
/// (<see cref="None"/>): a sprint is its name and its own dates.
/// </summary>
public sealed record SprintRhythm
{
    private SprintRhythm(int? releasingDays) => ReleasingDays = releasingDays;

    /// <summary>The team has not said: no sprint has a phase, and a sprint that is over is over.</summary>
    public static SprintRhythm None { get; } = new((int?)null);

    /// <summary>How many days after its last day a sprint stays releasing; null when sprints have no phase.</summary>
    public int? ReleasingDays { get; }

    public bool HasPhases => ReleasingDays is not null;

    /// <summary>What a list says when no sprint is shown.</summary>
    public string NoSprintText => HasPhases ? "No sprint of the team is running or releasing today." : "No sprint of the team is running today.";

    /// <summary>The same rhythm for a list that shows no sprint that is over (the backlog, Plan, Move to sprint).</summary>
    public SprintRhythm WithoutReleasing => HasPhases ? WithPhases(0) : None;

    /// <summary>Sprints with phases, releasing for <paramref name="releasingDays"/> days after their last day.</summary>
    public static SprintRhythm WithPhases(int releasingDays) => new(Math.Max(0, releasingDays));

    /// <summary>The profile's: <see cref="None"/> without a <c>release</c> section; <c>releasingDays</c> left out of it is 3.</summary>
    public static SprintRhythm Of(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Release is not { } release ? None
            : WithPhases(release.ReleasingDays is { } days and >= 0 ? days : ConnectionProfile.DefaultReleasingDays);
    }
}

/// <summary>Where a sprint stands today, for a team whose profile has a release rhythm (<see cref="SprintRhythm"/>).</summary>
public enum SprintPhase
{
    /// <summary>Active, and no later sprint has started yet.</summary>
    Development,

    /// <summary>Active, and the next sprint (by start date) has started.</summary>
    Test,

    /// <summary>Ended, within the release window after its last day.</summary>
    Releasing,
}

/// <summary>A sprint that matters today, with its phase when the team has phases. Part of the public contract.</summary>
/// <param name="Sprint">The sprint.</param>
/// <param name="Phase">Its phase today; null when the team's profile says nothing of phases (<see cref="SprintRhythm.None"/>).</param>
/// <param name="Start">Its first day.</param>
/// <param name="Finish">Its last day.</param>
/// <param name="PhaseEnds">The last day of the phase; without one the sprint's own.</param>
/// <param name="DaysLeft">The days left until <paramref name="PhaseEnds"/>, today included (1 on that day).</param>
public sealed record SprintInPhase(Sprint Sprint, SprintPhase? Phase, DateOnly Start, DateOnly Finish, DateOnly PhaseEnds, int DaysLeft)
{
    /// <summary>The phase in words: <c>development</c>, <c>test</c>, <c>releasing</c>; null without one.</summary>
    public string? PhaseName => Phase switch
    {
        SprintPhase.Test => "test",
        SprintPhase.Releasing => "releasing",
        SprintPhase.Development => "development",
        null => null,
    };

    /// <summary><c>3 days left</c>, <c>last day</c>.</summary>
    public string DaysLeftText => DaysLeft <= 1 ? "last day" : $"{DaysLeft} days left";

    /// <summary>Beside the sprint's name: <c>test · 3 days left</c>, without a phase <c>3 days left</c>.</summary>
    public string Beside => PhaseName is { } phase ? $"{phase} · {DaysLeftText}" : DaysLeftText;

    /// <summary>
    /// The header a list shows: <c>Sprint 12 · test · 3 days left</c>, without a phase <c>Sprint 12, 3 days left</c> (as
    /// <see cref="SprintPhaseRules.WithDaysLeft"/> says it).
    /// </summary>
    public string Title => Phase is null ? $"{Sprint.Name}, {DaysLeftText}" : $"{Sprint.Name} · {Beside}";
}
