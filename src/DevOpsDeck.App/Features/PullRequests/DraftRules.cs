using System.Globalization;
using System.Text.RegularExpressions;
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
                DraftLineState.AsWritten => $"{lines}{side} as of iteration {Number(Anchor.SecondIteration)}",
            };
        }
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>What became of a draft that was sent without a clear answer, read from the threads. Pure functions.</summary>
public static partial class DraftRules
{
    /// <summary>
    /// How far a comment's time may be from when a draft was sent for it to be that one: the two computers' clocks and the
    /// wait for an answer. One further off may still be it, and is said to be alike.
    /// </summary>
    public static readonly TimeSpan ClockSlack = TimeSpan.FromMinutes(3);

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

    /// <summary>The lines of <paramref name="anchor"/> with their text in <paramref name="diff"/>, and whether it is there once.</summary>
    public static DraftLines Lines(DiffThreadAnchor anchor, FileDiff? diff)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        var text = TextOf(diff, anchor);
        var isUnique = !string.IsNullOrWhiteSpace(text) && Find(text, (anchor.Side == DiffSide.Left ? diff!.Old : diff!.New).Lines).Count == 1;
        return new(anchor.FilePath, anchor.Side == DiffSide.Left, anchor.StartLine, anchor.StartOffset, anchor.EndLine, anchor.EndOffset, anchor.ChangeTrackingId, anchor.FirstIteration, anchor.SecondIteration, text, isUnique);
    }

    /// <summary>
    /// Where the lines stand in the version shown. A newer version counts only when its diff is read and has the lines'
    /// text exactly once, and so had the version it was written on: of two alike, the one left may be the other. The line's
    /// number alone is never taken for the same line.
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

        var (found, count) = Find(lines.Text, lines.IsLeft ? diff.Old.Lines : diff.New.Lines);
        return count switch
        {
            0 => new DraftPlace(DraftLineState.Changed, written),
            1 when lines.IsUnique => new DraftPlace(DraftLineState.Known, written with
            {
                StartLine = found,
                EndLine = found + lines.EndLine - lines.StartLine,
                ChangeTrackingId = file.ChangeTrackingId > 0 ? file.ChangeTrackingId : lines.ChangeTrackingId,
                SecondIteration = latestIteration,
            }),
            _ => new DraftPlace(DraftLineState.AsWritten, written),
        };
    }

    // The first line of the first place that has the text, and how many have it (2: more than one).
    private static (int Line, int Count) Find(string text, IReadOnlyList<string> lines)
    {
        var wanted = text.Split('\n');
        var (found, count) = (0, 0);
        for (var at = 0; at + wanted.Length <= lines.Count && count < 2; at++)
        {
            var same = true;
            for (var i = 0; i < wanted.Length && same; i++)
            {
                same = string.Equals(lines[at + i], wanted[i], StringComparison.Ordinal);
            }

            if (same)
            {
                found = count == 0 ? at + 1 : found;
                count++;
            }
        }

        return (found, count);
    }

    /// <summary>What the user should know of the last sendings, on the card and in the publish dialog; null when nothing.</summary>
    public static string? Said(CommentDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        const string SentBefore = "It was sent before without a clear answer; look at the comments before you publish it again.";
        return draft.Sends.Count == 0 ? draft.Refusal : draft.Refusal is { } refusal ? $"{refusal} {SentBefore}" : SentBefore;
    }

    /// <summary>The first words of a draft, to tell it from others.</summary>
    public static string Start(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        const int Most = 30;
        var line = text.Trim().ReplaceLineEndings("\n").Split('\n')[0].TrimEnd();
        if (line.Length <= Most)
        {
            return line.Length == text.Trim().Length ? line : line + "…";
        }

        // Never half of an emoji.
        return line[..(char.IsHighSurrogate(line[Most - 1]) ? Most - 1 : Most)].TrimEnd() + "…";
    }

    /// <summary>The comments with the text <paramref name="sentText"/>, whoever wrote them and wherever they are.</summary>
    public static IReadOnlyList<SentComment> WithText(IReadOnlyList<PullRequestThread> threads, string sentText)
    {
        ArgumentNullException.ThrowIfNull(threads);
        ArgumentNullException.ThrowIfNull(sentText);
        var sent = Plain(sentText);
        return [.. threads.SelectMany(t => t.Comments.Where(c => string.Equals(Plain(c.Content), sent, StringComparison.Ordinal)).Select(c => new SentComment(t.Id, c.Id)))];
    }

    /// <summary>
    /// What <paramref name="threads"/> say of a draft that was sent: <see cref="DraftCheck.Arrived"/> only when one comment
    /// can be nothing else, <see cref="DraftCheck.Alike"/> when there is one that may be it, else
    /// <see cref="DraftCheck.NotThere"/>.
    /// </summary>
    /// <param name="draft">The draft, with every sending that may have arrived: each is looked for.</param>
    /// <param name="threads">The threads read.</param>
    /// <param name="me">The signed-in user.</param>
    /// <param name="drafts">The drafts on the pull request: another one sent without a clear answer may be the comment too.</param>
    /// <param name="now">When they were read.</param>
    public static DraftFinding Judge(CommentDraft draft, IReadOnlyList<PullRequestThread> threads, Guid me, IReadOnlyList<CommentDraft> drafts, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(threads);
        ArgumentNullException.ThrowIfNull(drafts);
        var text = Plain(SentText(draft));
        var found = new List<Candidate>();
        var (sure, isEarlierText) = (false, false);
        foreach (var send in draft.Sends)
        {
            var alike = Candidates(draft, send, threads, me);
            found.AddRange(alike);
            if (alike.Count > 0 && !string.Equals(Plain(send.Text), text, StringComparison.Ordinal))
            {
                // The text was changed since: that the earlier one is there does not make this one superfluous.
                isEarlierText = true;
                continue;
            }

            sure |= alike is [var only] && send.KnowsOthers && IsItsLine(draft, send, only.Thread) == true
                && only.Comment.PublishedAt is { } published && (published - send.At).Duration() <= ClockSlack
                && !drafts.Any(d => d.Id != draft.Id && d.Sends.Any(s => Candidates(d, s, threads, me).Any(c => ReferenceEquals(c.Comment, only.Comment))));
        }

        return found.Count == 0
            ? new DraftFinding(DraftCheck.NotThere, now, [], null)
            : new DraftFinding(sure ? DraftCheck.Arrived : DraftCheck.Alike, now, [.. found.Select(a => a.Id).Distinct()], found.Max(a => a.Comment.PublishedAt))
            {
                IsEarlierText = !sure && isEarlierText,
            };
    }

    private readonly record struct Candidate(PullRequestThread Thread, ThreadComment Comment)
    {
        public SentComment Id => new(Thread.Id, Comment.Id);
    }

    // The user's comments with the text of one sending where it was sent, but for those known to be others.
    private static List<Candidate> Candidates(CommentDraft draft, DraftSend send, IReadOnlyList<PullRequestThread> threads, Guid me)
    {
        var sent = Plain(send.Text);
        var places = send.Kind switch
        {
            CommentDraftKind.Reply => threads.Where(t => t.Id == send.ThreadId).SelectMany(t => t.Comments.Select(c => new Candidate(t, c))),
            CommentDraftKind.Line => threads.Where(t => IsOnFile(t, draft.Lines?.FilePath) && IsItsLine(draft, send, t) != false).SelectMany(t => t.Comments.Take(1).Select(c => new Candidate(t, c))),
            // The kind comes from the drafts file, which may hold a number that names none: the arm for the rest stays.
            _ => threads.Where(t => t.FilePath is null).SelectMany(t => t.Comments.Take(1).Select(c => new Candidate(t, c))),
        };
        return [.. places.Where(p => Guid.TryParse(p.Comment.AuthorId, out var author) && author == me
            && string.Equals(Plain(p.Comment.Content), sent, StringComparison.Ordinal)
            && !send.NotThis.Contains(p.Id))];
    }

    private static bool IsOnFile(PullRequestThread thread, string? path) =>
        string.Equals(thread.FilePath, path, StringComparison.OrdinalIgnoreCase)
        || (thread.Tracking?.OriginalPath is { } original && string.Equals(original, path, StringComparison.OrdinalIgnoreCase));

    // Whether a thread is where a draft on lines was sent; null when Azure DevOps moved it and does not say that it was from there.
    private static bool? IsItsLine(CommentDraft draft, DraftSend send, PullRequestThread thread)
    {
        if (send.Kind != CommentDraftKind.Line)
        {
            return true;
        }

        if (send.OnFile || thread.Anchor is null)
        {
            return send.OnFile && thread.Anchor is null;
        }

        if (thread.Anchor.Side != (draft.Lines!.IsLeft ? DiffSide.Left : DiffSide.Right))
        {
            return false;
        }

        var line = send.Line ?? draft.Lines.StartLine;
        return thread.Tracking is not { } tracking ? thread.Anchor.StartLine == line
            : tracking.OriginalLine == line ? true : null;
    }

    // Azure DevOps may send line ends and a mention's id back written in another way.
    private static string Plain(string text) => MentionId().Replace(text.ReplaceLineEndings("\n").Trim(), m => m.Value.ToUpperInvariant());

    [GeneratedRegex("@<[0-9a-fA-F-]{36}>")]
    private static partial Regex MentionId();
}
