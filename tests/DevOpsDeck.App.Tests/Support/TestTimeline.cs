using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>Invented timeline records for the stage rules' tests.</summary>
internal static class TestTimeline
{
    /// <summary>When the records finished: 14 December 2026, 09:12 UTC.</summary>
    public static readonly DateTimeOffset FinishedAt = new(2026, 12, 14, 9, 12, 0, TimeSpan.Zero);

    /// <summary>A record; its identifier is its name with underscores for spaces unless given.</summary>
    public static TimelineRecord Record(
        Guid id,
        Guid? parent,
        string type,
        string name,
        TaskResult result = TaskResult.Failed,
        TimelineRecordState state = TimelineRecordState.Completed,
        string? identifier = null,
        int order = 1) =>
        new(id, parent, type, name, identifier ?? name.Replace(' ', '_'), order, state, result, null, FinishedAt, 1, null);
}
