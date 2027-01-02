using System.Text.RegularExpressions;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// Every write that can start or approve a run is a way to production, and has its row with its guards in
/// docs/agents/ways-to-deploy.md ("Every way to production"). These tests read the sources and that table: a new
/// caller of such a write, a new write of the clients that have them, or a new action with their scopes fails here until
/// its row, and so its guards, are written.
/// </summary>
public partial class WaysToProductionTests
{
    private const string Heading = "## Every way to production";

    // Where the app sends a write that starts, reruns, approves or cancels a run, and the actions that do it.
    private static readonly Dictionary<string, string[]> _senders = new(StringComparer.Ordinal)
    {
        ["Features/Deployments/QueuedRunForm.cs"] = ["deploy", "redeploy"],
        ["Features/Deployments/RollBackTarget.cs"] = ["roll-back"],
        ["Features/GitTags/CreateGitTag.cs"] = ["create-git-tag", "create-git-tag-message"],
        ["Features/Pipelines/RerunFailedJobs.cs"] = ["rerun-failed"],
        ["Features/Pipelines/RerunStage.cs"] = ["rerun-stage-failed", "rerun-stage"],
        ["Features/Pipelines/RunPipelineForm.cs"] = ["run-new", "pipeline-run-new"],
        ["Features/Pipelines/AnswerApproval.cs"] = ["approve-deployment", "reject-deployment"],
        ["Features/Pipelines/CancelPipelineRun.cs"] = ["cancel-run"],
        ["Features/PullRequests/RequeueCheck.cs"] = ["Re-queue a check"],
        ["Writing/SendStep.cs"] = ["AnswerApprovalAsync", "StartRunAsync", "RollBackAsync", "CreateTagAsync"],

        // Sends nothing: the phone's list of writes names the call.
        ["Requests/PhoneWrites.cs"] = ["RollBackAsync"],
    };

    [Test]
    public async Task Every_place_that_starts_or_answers_a_run_is_known_and_in_the_table()
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var project in new[] { "DevOpsDeck.App", "DevOpsDeck.Core", "DevOpsDeck.Phone", "DevOpsDeck.PhoneUi", "DevOpsDeck.Android", "DevOpsDeck.iOS" })
        {
            var root = Path.Combine(RepositoryRoot(), "src", project);
            foreach (var file in Sources(root).Where(f => SendsRun().IsMatch(File.ReadAllText(f))))
            {
                found.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
            }
        }

        await Assert.That(found).IsEquivalentTo(_senders.Keys.Order(StringComparer.Ordinal));
        var table = Table();
        foreach (var action in _senders.Values.SelectMany(a => a))
        {
            await Assert.That(table).Contains($"`{action}`");
        }
    }

    [Test]
    public async Task Every_action_with_the_build_or_approval_scope_is_in_the_table()
    {
        var table = Table();
        var actions = WriteScopes.Names
            .Where(n => WriteScopes.For(n)!.Scope == TokenScopes.Build || WriteScopes.For(n)!.Scope == TokenScopes.PipelineResources)
            .ToList();

        await Assert.That(actions.Count).IsGreaterThan(5);
        foreach (var action in actions)
        {
            await Assert.That(table).Contains($"`{action}`");
        }
    }

    [Test]
    public async Task The_clients_have_no_other_write_that_reaches_a_run()
    {
        var clients = Path.Combine(RepositoryRoot(), "src", "DevOpsDeck.AzureDevOps", "Clients");
        var writes = Sources(clients)
            .SelectMany(file => Write().Matches(File.ReadAllText(file)).Select(m => (File: Path.GetFileNameWithoutExtension(file), Call: m.Groups[1].Value)))
            .ToList();

        // Cancel, a stage's retry, the approvals, the real run and its dry run. Those that start something are sent once.
        await Assert.That(writes.Where(w => w.File is "BuildClient" or "PipelinesClient" or "ApprovalsClient").Select(w => $"{w.File}.{w.Call}")).IsEquivalentTo(
            ["ApprovalsClient.PatchOnceAsync", "BuildClient.PatchAsync", "BuildClient.PatchOnceAsync", "PipelinesClient.PostOnceAsync", "PipelinesClient.PostAsync"]);
        await Assert.That(writes.Select(w => w.File).Distinct().Order(StringComparer.Ordinal)).IsEquivalentTo(
            ["ApprovalsClient", "BuildClient", "GitClient", "GitClient.Attachments", "GitClient.Edits", "GitClient.Tags", "GitClient.Versions", "PipelinesClient", "SearchClient", "VariableGroupsClient", "WikiClient", "WorkClient", "WorkItemsClient"]);

        // And no write is sent past the clients.
        var app = Path.Combine(RepositoryRoot(), "src", "DevOpsDeck.App");
        await Assert.That(Sources(app).Where(f => DirectWrite().IsMatch(File.ReadAllText(f)))).IsEmpty();
    }

    private static string Table()
    {
        var guide = File.ReadAllText(Path.Combine(RepositoryRoot(), "docs", "agents", "ways-to-deploy.md"));
        var start = guide.IndexOf(Heading, StringComparison.Ordinal);
        if (start < 0)
        {
            throw new InvalidOperationException($"\"{Heading}\" was not found in docs/agents/ways-to-deploy.md.");
        }

        return string.Join('\n', guide[start..].Split('\n').SkipWhile(l => !l.StartsWith('|')).TakeWhile(l => l.StartsWith('|')));
    }

    private static IEnumerable<string> Sources(string root) => Directory
        .EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
        .Where(f => !Path.GetRelativePath(root, f).Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj"));

    private static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "DevOpsDeck.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("The repository root was not found above the test's folder.");
    }

    [GeneratedRegex(@"(?:\b|_)(Pipelines\s*\.\s*RunAsync|RetryStageAsync|Builds\s*\.\s*CancelAsync|[Aa]pprovals\s*\.\s*UpdateAsync|RequeuePolicyEvaluationAsync|Git\s*\.\s*Create(?:Annotated)?TagAsync)\b")]
    private static partial Regex SendsRun();

    [GeneratedRegex(@"_http\s*\.\s*((?:Post|Patch|Put|Delete)\w*)")]
    private static partial Regex Write();

    [GeneratedRegex(@"\bHttp\s*\.\s*(?:Post|Patch|Put|Delete)\w*\s*\(")]
    private static partial Regex DirectWrite();
}
