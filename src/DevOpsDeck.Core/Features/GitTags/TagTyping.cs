namespace DevOpsDeck.App.Features.GitTags;

/// <summary>
/// Whether the earlier tags show that a new one like them starts nothing, so that a tag of which it is not known what it
/// deploys is created without typing the production environment's name (docs/agents/tags.md, "When no name is typed"). It
/// loosens a guard on the way to production: everything that is not known keeps the guard.
/// </summary>
public static class TagTyping
{
    /// <summary>For how long after a tag was made its runs are taken to be there still; Azure DevOps cleans old runs away.</summary>
    public static readonly TimeSpan RunsAreThere = TimeSpan.FromDays(14);

    // A server's clock and this one's may differ; a date further ahead is not believed.
    private static readonly TimeSpan _clockSkew = TimeSpan.FromHours(1);

    /// <summary>
    /// Why the earlier tags do not show it, in words that complete "it is not known what it deploys: …", or null when they do:
    /// all judged tags were read, there are <see cref="TagReads.EarlierTags"/> of them or more, none has a run that was not
    /// started by hand, and the newest of those named like the new one (of all of them when none is) was made less than
    /// <see cref="RunsAreThere"/> ago.
    /// </summary>
    /// <param name="runs">What their runs show, or null while they are not read.</param>
    /// <param name="areAllTagsRead">Whether the repository's tags were all read, so that these are the last ones.</param>
    /// <param name="made">When each judged tag was made, those named like the new one first; null for one that is not known.</param>
    /// <param name="alike">How many of them are named like it.</param>
    /// <param name="now">The time now.</param>
    public static string? WhyNotShown(EarlierRuns? runs, bool areAllTagsRead, IReadOnlyList<DateTimeOffset?> made, int alike, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(made);
        return runs switch
        {
            null => "what earlier tags started is not read yet",
            EarlierRuns.Unread => "what earlier tags started could not be read",
            EarlierRuns.Started started => $"{started.Tag} has a run that was not started by hand",
            EarlierRuns.Quiet when !areAllTagsRead => "there are more tags than were read",
            EarlierRuns.Quiet when made.Count < TagReads.EarlierTags => "there are not three earlier tags to go by",
            EarlierRuns.Quiet when made.Any(at => at is null || at > now + _clockSkew) => "when the earlier tags were made is not known",
            // Tags of another kind say nothing of whether the runs of this kind are still there.
            EarlierRuns.Quiet when now - made.Take(alike > 0 ? alike : made.Count).Max(at => at!.Value) >= RunsAreThere =>
                $"the newest {(alike > 0 ? "tag like it" : "earlier tag")} is two weeks old or more, so its runs may be gone",
            EarlierRuns.Quiet => null,
        };
    }
}
