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
    /// all that were looked at were read, there are <see cref="TagReads.EarlierTags"/> of them, none has a run, and the newest
    /// was made less than <see cref="RunsAreThere"/> ago.
    /// </summary>
    /// <param name="starts">What they started, or null while it is not read.</param>
    /// <param name="areAllTagsRead">Whether the repository's tags were all read, so that these are the last ones.</param>
    /// <param name="made">When each tag that was looked at was made, null for one that is not known.</param>
    /// <param name="now">The time now.</param>
    public static string? WhyNotShown(TagStarts? starts, bool areAllTagsRead, IReadOnlyList<DateTimeOffset?> made, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(made);
        return starts switch
        {
            null => "what earlier tags started is not read yet",
            TagStarts.Unread => "what earlier tags started could not be read",
            TagStarts.Looked { SawRun: true } => "an earlier tag like it has a run",
            TagStarts.Looked when !areAllTagsRead => "there are more tags than were read",
            TagStarts.Looked when made.Count < TagReads.EarlierTags => "there are not three earlier tags to go by",
            TagStarts.Looked when made.Any(at => at is null || at > now + _clockSkew) => "when the earlier tags were made is not known",
            TagStarts.Looked when now - made.Max(at => at!.Value) >= RunsAreThere => "the newest earlier tag is two weeks old or more, so its runs may be gone",
            TagStarts.Looked => null,
        };
    }
}
