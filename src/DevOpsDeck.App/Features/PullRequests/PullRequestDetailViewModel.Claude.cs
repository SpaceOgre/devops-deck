using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Claude;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// "Send to Claude" on the pull request, a comment thread and lines of a diff: the prompt is made of what the pane
/// already holds (no new request). Nothing is sent to Azure DevOps.
/// </summary>
public sealed partial class PullRequestDetailViewModel
{
    /// <summary>"Send to Claude"; null: the pane does not offer it.</summary>
    public ClaudeHandoff? Claude
    {
        get;
        init
        {
            field = value;
            FileDiff.HasClaude = value is not null;
            CommitDiff.FileDiff.HasClaude = value is not null;
        }
    }

    public bool HasClaude => Claude is not null;

    /// <summary>The pull request: its description, unresolved threads and failed checks.</summary>
    [RelayCommand]
    public void SendToClaude()
    {
        if (Claude is null || Selected is not { Snapshot: { } pr } row)
        {
            return;
        }

        var blocks = new Dictionary<string, ClaudeBlock>(StringComparer.Ordinal)
        {
            ["description"] = new ClaudeQuote(Readable(row.Description), $"the pull request's description, by {pr.Author}", ClaudeCut.Description)
            {
                // The lists give only the start of a long one.
                LeftOut = row.FullDescription is null && pr.MayBeTruncated ? "the rest of the description is not loaded" : null,
            },
            ["threads"] = row.Threads is { } threads
                ? new ClaudeThreads([.. threads.Where(t => t.IsUnresolved).Select(t => ForClaude(t, t.Location ?? string.Empty))])
                : new ClaudeNote("the comment threads are not loaded"),
            ["failedChecks"] = pr.DetailsLoaded
                ? new ClaudeQuote(
                    string.Join('\n', Checks.Entries.Where(e => e.Row.IsFailed).Select(e => $"{e.Row.Name}: {e.FailureText ?? e.Row.Metadata}")),
                    "the failed checks")
                : new ClaudeNote("the checks are not loaded"),
        };
        Claude.Open(Material(ClaudeKind.PullRequest, $"pull request !{pr.Id.ToString(CultureInfo.InvariantCulture)}", $"pullrequest-{pr.Id}", [], blocks));
    }

    /// <summary>One comment thread.</summary>
    [RelayCommand]
    public void SendThreadToClaude(ThreadRow? thread)
    {
        if (Claude is null || Selected is not { Snapshot: { } pr } || thread is null)
        {
            return;
        }

        var shown = thread.Thread;
        var line = shown.Line?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["file"] = shown.FilePath?.TrimStart('/') ?? string.Empty,
            ["line"] = line,
            ["where"] = shown.FilePath is { } path
                ? $" on {path.TrimStart('/')}{(line.Length > 0 ? ", line " + line : string.Empty)}"
                : string.Empty,
        };
        var blocks = new Dictionary<string, ClaudeBlock>(StringComparer.Ordinal) { ["thread"] = new ClaudeThreads([ForClaude(shown, string.Empty)]) };
        var id = pr.Id.ToString(CultureInfo.InvariantCulture);
        Claude.Open(Material(ClaudeKind.Comment, $"a comment on !{id}", $"comment-{id}-{shown.Id}", values, blocks));
    }

    /// <summary>The lines selected in the diff shown, or the cursor's line.</summary>
    private void SendSelectionToClaude(ChangedFile file, FileDiffViewModel diff, string? commit)
    {
        if (Claude is null || Selected is not { Snapshot: { } pr } || diff.SelectionForClaude() is not { } selection)
        {
            return;
        }

        var id = pr.Id.ToString(CultureInfo.InvariantCulture);
        var path = file.Path.TrimStart('/');
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["file"] = path,
            ["from"] = selection.From.ToString(CultureInfo.InvariantCulture),
            ["to"] = selection.To.ToString(CultureInfo.InvariantCulture),
            ["version"] = commit is null ? selection.Version : $"{selection.Version} (commit {commit})",
        };
        var blocks = new Dictionary<string, ClaudeBlock>(StringComparer.Ordinal)
        {
            ["selection"] = new ClaudeQuote(selection.Text, $"lines of {path}"),
        };
        Claude.Open(Material(ClaudeKind.Selection, $"lines of {file.Name} in !{id}", $"selection-{id}", values, blocks));
    }

    private ClaudeMaterial Material(
        ClaudeKind kind, string subject, string name, Dictionary<string, string> values, Dictionary<string, ClaudeBlock> blocks)
    {
        var pr = Selected!.Snapshot!;
        values["id"] = pr.Id.ToString(CultureInfo.InvariantCulture);
        values["title"] = Selected.Title;
        values["repository"] = pr.Repository;
        values["source"] = pr.SourceBranch;
        values["target"] = pr.TargetBranch;
        return new ClaudeMaterial(kind, subject, name, values, blocks)
        {
            Folders = Repository() is { } repository
                ? [new ClaudeFolderCandidate(repository, pr.IsFromFork ? null : pr.SourceBranch)]
                : [],
        };
    }

    private ClaudeThread ForClaude(PullRequestThread thread, string where) =>
        new(where.TrimStart('/'), [.. thread.Comments.Select(c => new ClaudeComment(c.Author, Readable(c.Content)))]);

    // Mentions read as the pane shows them: @Name.
    private string Readable(string? markdown) => ClaudeText.Markdown(markdown, id => Mentions.FindPerson(id)?.Person.Name);

    // send-to-claude, send-thread-to-claude and send-selection-to-claude; null for another name. They only open the dialog.
    private bool? StartClaudeAction(string name)
    {
        if (name.Equals(PullRequestActions.SendToClaude, StringComparison.OrdinalIgnoreCase))
        {
            SendToClaude();
        }
        else if (name.Equals(PullRequestActions.SendThreadToClaude, StringComparison.OrdinalIgnoreCase))
        {
            SendThreadToClaude(Comments.SelectedThread ?? Comments.UnresolvedThreads.FirstOrDefault());
        }
        else if (name.Equals(PullRequestActions.SendSelectionToClaude, StringComparison.OrdinalIgnoreCase))
        {
            if (IsDiffOpen && FileDiff.File is { } file)
            {
                SendSelectionToClaude(file, FileDiff, null);
            }
            else if (IsCommitsTab && CommitDiff.FileDiff.File is { } committed)
            {
                SendSelectionToClaude(committed, CommitDiff.FileDiff, CommitDiff.ShortId);
            }
        }
        else
        {
            return null;
        }

        return Claude?.IsOpen == true;
    }
}
