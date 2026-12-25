using System.Text.RegularExpressions;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// Why a run failed, in one line: its first failed job, that job's failed step, and the job's first error issue (the
/// timeline's own text; no log is read for it). A small contract other slices compose (a pull request's failed check).
/// </summary>
/// <param name="Job">The first failed job's name.</param>
/// <param name="Step">Its first failed step's name, or null when no step failed (the job failed before or after them).</param>
/// <param name="Error">The job's first error issue (its first line), or null when the timeline carries none.</param>
public sealed partial record RunFailure(string Job, string? Step, string? Error)
{
    /// <summary>The job and step: <c>E2E tests / Run tests</c>.</summary>
    public string Where => Step is null ? Job : $"{Job} / {Step}";

    /// <summary>The run's first failed job and step (<see cref="PipelineRunRules.FirstFailedJob"/>), or null when no job failed.</summary>
    public static RunFailure? Of(IReadOnlyList<StageSnapshot> stages)
    {
        ArgumentNullException.ThrowIfNull(stages);
        if (PipelineRunRules.FirstFailedJob(stages) is not { } job)
        {
            return null;
        }

        var step = job.Steps.FirstOrDefault(s => s.Result == StageResult.Failed);
        return new RunFailure(Clean(job.Name, MaxName) ?? "Job", Clean(step?.Name, MaxName), Clean(job.Error, MaxError));
    }

    /// <summary>
    /// That a check stopped a stage, in few words: <c>Deploy to Prod rejected</c>, <c>Deploy to Prod: check failed</c>;
    /// without <paramref name="stage"/> (the implicit one is never named) <c>Rejected</c>, <c>Check failed</c>.
    /// </summary>
    public static string StoppedText(string? stage, StageCheckSnapshot check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return check.Outcome switch
        {
            StageCheckOutcome.ApprovalRejected => stage is null ? "Rejected" : $"{stage} rejected",
            StageCheckOutcome.ApprovalTimedOut => stage is null ? "Approval timed out" : $"{stage}: approval timed out",
            StageCheckOutcome.CheckFailed => stage is null ? "Check failed" : $"{stage}: check failed",
        };
    }

    /// <summary>The longest error line shown (and in its tooltip), in characters, with an ellipsis past it.</summary>
    public const int MaxError = 200;

    /// <summary>The longest job or step name shown.</summary>
    public const int MaxName = 100;

    /// <summary>
    /// The build's text made safe to show on one line: it is written by whatever ran in the job, so it may carry terminal
    /// colour codes (ESC sequences), carriage returns, other control characters and bidirectional marks that reorder what
    /// is shown. Takes the first line (split on <c>\r</c> as well as <c>\n</c>) that has text after those are removed,
    /// drops a leading <c>##[error]</c>, folds runs of white space, and stops at <paramref name="max"/> characters with an
    /// ellipsis. Null when nothing is left.
    /// </summary>
    public static string? Clean(string? text, int max)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        foreach (var line in AnsiSequence().Replace(text, string.Empty).Split(['\r', '\n']))
        {
            var kept = new System.Text.StringBuilder(line.Length);
            foreach (var c in line)
            {
                if (c == '\t')
                {
                    kept.Append(' ');
                }
                else if (!char.IsControl(c) && !IsBidiOrInvisible(c))
                {
                    kept.Append(c);
                }
            }

            var shown = Spaces().Replace(kept.ToString(), " ").Trim();
            if (shown.StartsWith("##[error]", StringComparison.OrdinalIgnoreCase))
            {
                shown = shown["##[error]".Length..].Trim();
            }

            if (shown.Length > 0)
            {
                if (shown.Length <= max)
                {
                    return shown;
                }

                // Never cut between the two halves of a character outside the basic plane (an emoji).
                var cut = char.IsHighSurrogate(shown[max - 2]) ? max - 2 : max - 1;
                return string.Concat(shown.AsSpan(0, cut).TrimEnd(), "…");
            }
        }

        return null;
    }

    /// <summary>
    /// A name kept whole (a coverage entry's path): escape sequences, control characters (line breaks included, so it
    /// stays one line) and bidirectional or invisible marks taken out, the ends trimmed, every other character kept as
    /// sent (runs of spaces too). Past <paramref name="max"/> characters its start is cut ("…" and the last ones), so a
    /// path keeps its file name. Null when nothing is left.
    /// </summary>
    public static string? CleanName(string? text, int max)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var kept = new System.Text.StringBuilder(text.Length);
        foreach (var c in AnsiSequence().Replace(text, string.Empty))
        {
            if (!char.IsControl(c) && !IsBidiOrInvisible(c))
            {
                kept.Append(c);
            }
        }

        var name = kept.ToString().Trim();
        if (name.Length == 0)
        {
            return null;
        }

        if (name.Length <= max)
        {
            return name;
        }

        // Never start between the two halves of a character outside the basic plane.
        var start = name.Length - (max - 1);
        if (char.IsLowSurrogate(name[start]))
        {
            start++;
        }

        return string.Concat("…", name.AsSpan(start));
    }

    // Marks that change the order or visibility of the text around them: LRM, RLM, ALM, the embeddings and overrides
    // (U+202A–U+202E), the isolates (U+2066–U+2069), zero-width characters and the byte order mark.
    private static bool IsBidiOrInvisible(char c) =>
        c is '\u200B' or '\u200C' or '\u200D' or '\u200E' or '\u200F' or '\u061C' or '\uFEFF' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');

    // CSI sequences (colours, cursor moves: ESC [ … final byte), OSC sequences (ESC ] … BEL or ESC \), and any other
    // ESC with the character after it.
    [GeneratedRegex(@"\x1B\[[0-?]*[ -/]*[@-~]|\x1B\][^\x07\x1B]*(?:\x07|\x1B\\)?|\x1B.?", RegexOptions.CultureInvariant)]
    private static partial Regex AnsiSequence();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    /// <summary>
    /// Reads one run's timeline (<c>GET {project}/_apis/build/builds/{id}/timeline</c>, one request, nothing else) and
    /// says why it failed; null when no job failed.
    /// </summary>
    public static async Task<RunFailure?> ReadAsync(ActiveConnection connection, int runId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var timeline = await connection.Builds.GetTimelineAsync(connection.Project, runId, cancellationToken);
        return Of(PipelineRunRules.Stages(timeline.Records));
    }
}
