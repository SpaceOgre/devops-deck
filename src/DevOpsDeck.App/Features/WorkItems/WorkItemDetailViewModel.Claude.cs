using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shared.Claude;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// "Send to Claude" on a work item: its description, acceptance criteria and linked pull requests as the pane already
/// holds them (no new request). Nothing is sent to Azure DevOps.
/// </summary>
public sealed partial class WorkItemDetailViewModel
{
    /// <summary>The <c>--action</c> name that opens the dialog (it only shows it).</summary>
    public const string SendToClaudeAction = "send-to-claude";

    public bool HasClaude => Services?.Claude is not null;

    [RelayCommand]
    public void SendToClaude()
    {
        if (Services?.Claude is not { } claude || Selected is not { Snapshot: { } item } row)
        {
            return;
        }

        var id = item.Id.ToString(CultureInfo.InvariantCulture);
        var description = HasDetails ? Read(Description) : ClaudeText.Quoted(item.Description);
        var acceptance = new List<string>();
        var others = new List<string>();
        foreach (var section in TextSections)
        {
            if (section.Title.Equals("Acceptance criteria", StringComparison.OrdinalIgnoreCase))
            {
                acceptance.Add(Read(section.Text));
            }
            else
            {
                others.Add($"{section.Title}:\n{Read(section.Text)}");
            }
        }

        // Null while they (or the item's links) are not read; an item without links has none to read.
        var read = PullRequestsOf(row);
        var linked = read ?? [];
        var parent = row.ParentTitle.Length > 0 ? $"{row.ParentLabel} '{ClaudeText.Inline(row.ParentTitle, 200)}'" : row.ParentLabel;
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["type"] = item.Type,
            ["id"] = id,
            ["title"] = item.Title,
            ["state"] = item.State,
            ["parent"] = item.ParentId is null ? string.Empty : $", parent {parent}",
        };
        var blocks = new Dictionary<string, ClaudeBlock>(StringComparer.Ordinal)
        {
            ["description"] = new ClaudeQuote(
                string.Join("\n\n", new[] { description }.Concat(others).Where(t => t.Length > 0)),
                "the work item's description",
                ClaudeCut.Description)
            {
                LeftOut = HasDetails ? null : "the work item's other texts are not loaded",
            },
            ["acceptance"] = HasDetails
                ? new ClaudeQuote(string.Join("\n\n", acceptance), "the work item's acceptance criteria")
                : new ClaudeNote("the acceptance criteria are not loaded"),
            ["pullRequests"] = read is null && !HasNoPullRequests
                ? new ClaudeNote("the linked pull requests are not loaded")
                : new ClaudeQuote(string.Join('\n', linked.Select(Line)), "the linked pull requests"),
        };

        claude.Open(new ClaudeMaterial(ClaudeKind.Story, $"{item.Type.ToLowerInvariant()} {id}", $"workitem-{id}", values, blocks)
        {
            Folders = Folders(linked),
        });
    }

    private string Read(WorkItemText text) => text.IsPlain
        ? ClaudeText.Quoted(text.PlainText).Trim('\n')
        : ClaudeText.Markdown(
            text.Format == WorkItemTextFormat.Html ? ClaudeText.Unescaped(text.Markdown) : text.Markdown,
            person => Mentions.FindPerson(person)?.Person.Name);

    private static string Line(LinkedPullRequest linked)
    {
        var title = linked.PullRequest?.Title is { } known ? $" {ClaudeText.Inline(known, 200)}" : string.Empty;
        var repository = linked.Repository is { } name ? $", {ClaudeText.Inline(name, 100)}" : string.Empty;
        return $"{linked.Label}{title} ({linked.State}{repository})";
    }

    // The repositories of the linked pull requests, the open ones' first (their branch may be checked out).
    private List<ClaudeFolderCandidate> Folders(IReadOnlyList<LinkedPullRequest> linked) =>
        [.. linked
            .Where(l => l.PullRequest?.Repository is not null)
            .OrderByDescending(l => l.PullRequest!.Status == PullRequestStatus.Active)
            .Select(l =>
            {
                var pr = l.PullRequest!;
                var repository = pr.Repository!;
                var branch = pr.Status == PullRequestStatus.Active && pr.ForkSource is null
                    ? GitRefs.Branch(pr.SourceRefName)
                    : null;
                return new ClaudeFolderCandidate(
                    RepositoryRef.Of(_lists.Connection, repository.Id, repository.Name ?? string.Empty, repository.WebUrl), branch);
            })];
}
