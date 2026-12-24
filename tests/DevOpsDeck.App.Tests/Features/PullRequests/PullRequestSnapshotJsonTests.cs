using System.Text.Json;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

public class PullRequestSnapshotJsonTests
{
    [Test]
    public async Task The_merge_policy_and_completion_survive_the_snapshot_cache()
    {
        var pr = Snapshot.Sample() with
        {
            Completion = new CompletionSettings(PullRequestMergeStrategy.RebaseMerge, true, false),
            MergePolicy = new MergeStrategyPolicy(false, true, false, true),
        };

        var json = JsonSerializer.Serialize(new PullRequestList([pr]), PullRequestsJsonContext.Default.PullRequestList);
        var read = JsonSerializer.Deserialize(json, PullRequestsJsonContext.Default.PullRequestList)!.Items.Single();

        await Assert.That(read.Completion).IsEqualTo(pr.Completion);
        await Assert.That(read.MergePolicy).IsEqualTo(pr.MergePolicy);
        await Assert.That(SetAutoComplete.Strategy(read with { Completion = null }, PullRequestMergeStrategy.RebaseMerge)!.Strategy).IsEqualTo(PullRequestMergeStrategy.RebaseMerge);
    }

    [Test]
    public async Task A_snapshot_cached_before_the_merge_policy_existed_still_reads()
    {
        var json = JsonSerializer.Serialize(new PullRequestList([Snapshot.Sample()]), PullRequestsJsonContext.Default.PullRequestList);
        var old = json.Replace(",\"MergePolicy\":null", string.Empty, StringComparison.Ordinal);

        var read = JsonSerializer.Deserialize(old, PullRequestsJsonContext.Default.PullRequestList)!.Items.Single();

        await Assert.That(read.MergePolicy).IsNull();
    }
}
