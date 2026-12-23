using System.Globalization;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shared.Mentions;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>What is known of the lines a draft is on.</summary>
public enum DraftLineState
{
    /// <summary>They stand at <see cref="DraftPlace.Anchor"/> in the version shown.</summary>
    Known,

    /// <summary>Known only in the version they were written on: a newer one is not read, or has the same text more than once.</summary>
    AsWritten,

    /// <summary>The newer version read no longer has their text.</summary>
    Changed,
}

/// <summary>Where a draft on lines is now, and the anchor it is sent with.</summary>
public sealed record DraftPlace(DraftLineState State, DiffThreadAnchor Anchor)
{
    /// <summary><c>line 42</c>, <c>lines 40–42</c>, with <c>as of iteration 3</c> when only that is known.</summary>
    public string Lines
    {
        get
        {
            var lines = Anchor.StartLine == Anchor.EndLine ? $"line {Number(Anchor.StartLine)}" : $"lines {Number(Anchor.StartLine)}–{Number(Anchor.EndLine)}";
            var side = Anchor.Side == DiffSide.Left ? " of the original" : string.Empty;
            return State switch
            {
                DraftLineState.Known => lines + side,
                DraftLineState.Changed => $"{lines}{side} in an earlier version",
                _ => $"{lines}{side} as of iteration {Number(Anchor.SecondIteration)}",
            };
        }
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>What became of a draft that was sent without a clear answer, read from the threads. Pure functions.</summary>
public static class DraftRules
{
    /// <summary>How far the two computers' clocks may differ when a comment's time is compared with when a draft was sent.</summary>
    public static readonly TimeSpan ClockSlack = TimeSpan.FromMinutes(10);

    /// <summary><c>3 drafts</c>.</summary>
    public static string Count(int drafts) => drafts == 1 ? "1 draft" : $"{drafts.ToString(CultureInfo.InvariantCulture)} drafts";

    /// <summary>The draft's text as it is sent: a chosen person as Azure DevOps's own mention.</summary>
    public static string SentText(CommentDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var text = new MentionDraft();
        text.Update(draft.Text);
        foreach (var mention in draft.Mentions)
        {
            text.Mark(mention.Start, mention.Id, mention.Name);
        }

        return text.Encode();
    }

    /// <summary>The anchored lines whole, or null when the diff does not have them.</summary>
    public static string? TextOf(FileDiff? diff, DiffThreadAnchor anchor)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        var lines = anchor.Side == DiffSide.Left ? diff?.Old.Lines : diff?.New.Lines;
        return lines is null || anchor.StartLine < 1 || anchor.EndLine > lines.Count
            ? null
            : string.Join('\n', lines.Skip(anchor.StartLine - 1).Take(anchor.EndLine - anchor.StartLine + 1));
    }

    public static DraftLines Lines(DiffThreadAnchor anchor, string? text)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        return new(anchor.FilePath, anchor.Side == DiffSide.Left, anchor.StartLine, anchor.StartOffset, anchor.EndLine, anchor.EndOffset, anchor.ChangeTrackingId, anchor.FirstIteration, anchor.SecondIteration, text);
    }

    /// <summary>
    /// Where the lines stand in the version shown. A newer version counts only when its diff is read and has the lines'
    /// text exactly once; the line's number alone is never taken for the same line.
    /// </summary>
    /// <param name="lines">The draft's lines.</param>
    /// <param name="latestIteration">The iteration the files shown are of; 0 while unknown.</param>
    /// <param name="file">The file among those shown, or null.</param>
    /// <param name="diff">Its diff when it is read, or null.</param>
    public static DraftPlace Place(DraftLines lines, int latestIteration, ChangedFile? file, FileDiff? diff)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var written = new DiffThreadAnchor(
            lines.FilePath, lines.IsLeft ? DiffSide.Left : DiffSide.Right, lines.StartLine, lines.StartOffset, lines.EndLine, lines.EndOffset,
            lines.ChangeTrackingId, lines.FirstIteration, lines.SecondIteration);
        if (latestIteration > 0 && latestIteration == lines.SecondIteration)
        {
            return new DraftPlace(DraftLineState.Known, written);
        }

        // The left side of "Since my last review" is another version than the original a left line is of.
        if (latestIteration < lines.SecondIteration || file is null || diff is null || file.Path != lines.FilePath || string.IsNullOrWhiteSpace(lines.Text) || (lines.IsLeft && file.Since is not null))
        {
            return new DraftPlace(DraftLineState.AsWritten, written);
        }

        var wanted = lines.Text.Split('\n');
        var now = lines.IsLeft ? diff.Old.Lines : diff.New.Lines;
        var found = 0;
        var count = 0;
        for (var at = 0; at + wanted.Length <= now.Count && count < 2; at++)
        {
            var same = true;
            for (var i = 0; i < wanted.Length && same; i++)
            {
                same = string.Equals(now[at + i], wanted[i], StringComparison.Ordinal);
            }

            if (same)
            {
                found = at + 1;
                count++;
            }
        }

        return count switch
        {
            0 => new DraftPlace(DraftLineState.Changed, written),
            1 => new DraftPlace(DraftLineState.Known, written with
            {
                StartLine = found,
                EndLine = found + wanted.Length - 1,
                ChangeTrackingId = file.ChangeTrackingId > 0 ? file.ChangeTrackingId : lines.ChangeTrackingId,
                SecondIteration = latestIteration,
            }),
            _ => new DraftPlace(DraftLineState.AsWritten, written),
        };
    }

    /// <summary>
    /// Whether what was sent is among <paramref name="threads"/>: a comment by the same person with the same text at the
    /// same place, not older than the sending.
    /// </summary>
    public static bool Arrived(CommentDraft draft, IReadOnlyList<PullRequestThread> threads, Guid me)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(threads);
        var sent = Plain(draft.SentText ?? SentText(draft));
        var candidates = draft.Kind switch
        {
            CommentDraftKind.Reply => threads.Where(t => t.Id == draft.ThreadId).SelectMany(t => t.Comments),
            CommentDraftKind.Line => threads.Where(t => string.Equals(t.FilePath, draft.Lines?.FilePath, StringComparison.OrdinalIgnoreCase) && IsWhereSent(draft, t)).SelectMany(t => t.Comments.Take(1)),
            _ => threads.Where(t => t.FilePath is null).SelectMany(t => t.Comments.Take(1)),
        };
        return candidates.Any(c => Guid.TryParse(c.AuthorId, out var author) && author == me
            && string.Equals(Plain(c.Content), sent, StringComparison.OrdinalIgnoreCase)
            && (c.PublishedAt is not { } published || draft.SentAt is not { } at || published >= at - ClockSlack));
    }

    // Two drafts may say the same on two lines of a file: only the one on this line is this one.
    private static bool IsWhereSent(CommentDraft draft, PullRequestThread thread) => draft.SentOnFile
        ? thread.Anchor is null
        : (draft.SentLine ?? draft.Lines?.StartLine) is not { } line || thread.Anchor?.StartLine == line || thread.Tracking?.OriginalLine == line;

    // Azure DevOps may send line ends and a mention's id back written in another way.
    private static string Plain(string text) => text.ReplaceLineEndings("\n").Trim();
}
