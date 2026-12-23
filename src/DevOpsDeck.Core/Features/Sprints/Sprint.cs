namespace DevOpsDeck.App.Features.Sprints;

/// <summary>A team iteration as the app keeps it (not the DTO: the slice keeps its own shape). Part of the public contract.</summary>
/// <param name="Id">The iteration id.</param>
/// <param name="Name">The iteration name, <c>Sprint 12</c>.</param>
/// <param name="Path">The iteration path, <c>Project\Sprint 12</c>, which work items refer to.</param>
/// <param name="Start">The first day, if set (Azure DevOps sends midnight UTC).</param>
/// <param name="Finish">The last day, if set.</param>
public sealed record Sprint(Guid Id, string Name, string Path, DateTimeOffset? Start, DateTimeOffset? Finish);

/// <summary>Where a sprint stands today.</summary>
public enum SprintPhase
{
    /// <summary>Active, and no later sprint has started yet.</summary>
    Development,

    /// <summary>Active, and the next sprint (by start date) has started.</summary>
    Test,

    /// <summary>Ended, within the release window after its last day.</summary>
    Releasing,
}

/// <summary>A sprint that matters today, with its phase. Part of the public contract.</summary>
/// <param name="Sprint">The sprint.</param>
/// <param name="Phase">Its phase today.</param>
/// <param name="Start">Its first day.</param>
/// <param name="Finish">Its last day.</param>
/// <param name="PhaseEnds">The last day of the phase.</param>
/// <param name="DaysLeft">The days left in the phase, today included (1 on its last day).</param>
public sealed record SprintInPhase(Sprint Sprint, SprintPhase Phase, DateOnly Start, DateOnly Finish, DateOnly PhaseEnds, int DaysLeft)
{
    /// <summary>The phase in words: <c>development</c>, <c>test</c>, <c>releasing</c>.</summary>
    public string PhaseName => Phase switch
    {
        SprintPhase.Test => "test",
        SprintPhase.Releasing => "releasing",
        _ => "development",
    };

    /// <summary><c>3 days left</c>, <c>last day</c>.</summary>
    public string DaysLeftText => DaysLeft <= 1 ? "last day" : $"{DaysLeft} days left";

    /// <summary>The header a list shows: <c>Sprint 12 · test · 3 days left</c>.</summary>
    public string Title => $"{Sprint.Name} · {PhaseName} · {DaysLeftText}";
}
