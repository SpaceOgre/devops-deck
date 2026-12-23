using System.Text.Json;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Tests.Features.PullRequests;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Features;

/// <summary>
/// The people every slice gives its avatars: ids and subject descriptors carried from the payloads into the snapshots
/// (and cached JSON written before they were kept still reading), groups marked, and names alone where no id came.
/// </summary>
public class AvatarPeopleTests
{
    private const string Noor = "5a3c1e00-0000-4000-8000-000000000011";
    private const string NoorDescriptor = "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDEx";

    [Test]
    public async Task A_pull_request_carries_its_authors_and_reviewers_ids_and_descriptors()
    {
        using var fixtures = new DefaultFixtures();

        var list = await LoadPullRequests.ReviewingAsync(fixtures.Connection, CancellationToken.None);
        var pr = list.Items.Single(p => p.Id == 4830);

        await Assert.That(pr.AuthorId).IsEqualTo(Noor);
        await Assert.That(pr.AuthorDescriptor).IsEqualTo(NoorDescriptor);
        await Assert.That(PullRequestPresenter.Author(pr)).IsEqualTo(new PersonKey(Noor, "Noor Sample", Descriptor: NoorDescriptor));
        await Assert.That(pr.Reviewers.All(r => r.Id is not null && r.Descriptor is not null)).IsTrue();
        var rows = PullRequestPresenter.Reviewers(pr);
        await Assert.That(rows.Select(r => r.Person!.Id)).IsEquivalentTo(pr.Reviewers.Select(r => r.Id));
        await Assert.That(rows.Select(r => r.Person!.Descriptor)).IsEquivalentTo(pr.Reviewers.Select(r => r.Descriptor));
    }

    [Test]
    public async Task A_work_item_and_a_run_carry_their_peoples_descriptors()
    {
        var noor = new IdentityRef(Noor, "Noor Sample", null, null, NoorDescriptor);
        using var assigned = JsonDocument.Parse(JsonSerializer.Serialize(noor, DevOpsDeck.AzureDevOps.Json.AdoJsonContext.Default.IdentityRef));

        var item = DevOpsDeck.App.Features.WorkItems.LoadWorkItems.Map(
            new WorkItem(1, 1, new Dictionary<string, JsonElement> { ["System.AssignedTo"] = assigned.RootElement.Clone() }, null),
            Guid.Empty);
        var run = LoadPipelineRuns.Map(new Build(9, "20261214.1", BuildStatus.Completed, BuildResult.Succeeded, null, null, null, "refs/heads/main", null, BuildReason.Manual, noor, null, null, null));

        await Assert.That(item.AssignedToDescriptor).IsEqualTo(NoorDescriptor);
        await Assert.That(run.RequestedForDescriptor).IsEqualTo(NoorDescriptor);
        var row = new PipelineRunRowViewModel(run.Id);
        row.Update(run, DateTimeOffset.UnixEpoch);
        await Assert.That(row.RequestedForPerson).IsEqualTo(new PersonKey(Noor, "Noor Sample", Descriptor: NoorDescriptor));
    }

    [Test]
    public async Task A_reviewing_group_shows_its_icon_and_asks_for_no_picture()
    {
        var pr = Snapshot.Sample() with { Reviewers = [new ReviewerSnapshot("Reviewers", 0, false, true, false, "5a3c1e00-0000-4000-8000-000000000901")] };

        var person = PullRequestPresenter.Reviewers(pr).Single().Person!;

        await Assert.That(person.IsGroup).IsTrue();
        await Assert.That(person.HasPicture).IsFalse();
    }

    [Test]
    public async Task The_row_shows_the_authors_avatar_except_on_mine()
    {
        var row = new PullRequestRowViewModel(42);
        var theirs = Snapshot.Sample() with { AuthorId = Noor };
        row.Update(theirs, theirs.CreatedAt!.Value);

        await Assert.That(row.ShowsAuthor).IsTrue();
        await Assert.That(row.AuthorPerson).IsEqualTo(new PersonKey(Noor, theirs.Author));
        await Assert.That(row.AuthorPerson!.HasPicture).IsFalse();

        var mine = Snapshot.Sample(mine: true);
        row.Update(mine, mine.CreatedAt!.Value);
        await Assert.That(row.ShowsAuthor).IsFalse();
    }

    [Test]
    public async Task A_snapshot_cached_before_the_ids_were_kept_still_reads()
    {
        var pr = Snapshot.Sample() with { Reviewers = [new ReviewerSnapshot("Noor Sample", 10, true, false, false)] };
        var json = JsonSerializer.Serialize(new PullRequestList([pr]), PullRequestsJsonContext.Default.PullRequestList);
        var old = json
            .Replace(",\"AuthorId\":null", string.Empty, StringComparison.Ordinal)
            .Replace(",\"AutoCompleteSetById\":null", string.Empty, StringComparison.Ordinal)
            .Replace(",\"AuthorDescriptor\":null", string.Empty, StringComparison.Ordinal)
            .Replace(",\"AutoCompleteSetByDescriptor\":null", string.Empty, StringComparison.Ordinal)
            .Replace(",\"Descriptor\":null", string.Empty, StringComparison.Ordinal)
            .Replace(",\"Id\":null", string.Empty, StringComparison.Ordinal);

        var read = JsonSerializer.Deserialize(old, PullRequestsJsonContext.Default.PullRequestList)!.Items.Single();

        await Assert.That(old).DoesNotContain("AuthorId");
        await Assert.That(old).DoesNotContain("Descriptor");
        await Assert.That(read.AuthorDescriptor).IsNull();
        await Assert.That(read.AuthorId).IsNull();
        await Assert.That(read.Reviewers.Single().Id).IsNull();
        await Assert.That(PullRequestPresenter.Author(read).HasPicture).IsFalse();
    }

    [Test]
    public async Task A_comment_carries_its_authors_id()
    {
        var thread = new GitPullRequestCommentThread(
            7,
            CommentThreadStatus.Active,
            false,
            [new GitPullRequestComment(1, CommentType.Text, false, new IdentityRef(Noor, "Noor Sample", null, null, NoorDescriptor)) { Content = "Looks good." }],
            null,
            null);

        var comment = PullRequestRules.Threads([thread]).Single().Comments.Single();
        var row = new ThreadCommentRow(comment, DateTimeOffset.UnixEpoch, new CommentRendering(null, new CommunityToolkit.Mvvm.Input.RelayCommand(() => { })));

        await Assert.That(comment.AuthorId).IsEqualTo(Noor);
        await Assert.That(comment.AuthorDescriptor).IsEqualTo(NoorDescriptor);
        await Assert.That(row.AuthorPerson).IsEqualTo(new PersonKey(Noor, "Noor Sample", Descriptor: NoorDescriptor));
    }

    [Test]
    public async Task An_approver_who_answered_for_a_group_shows_as_themself()
    {
        var group = new ApproverSnapshot("[Sample Project]\\Release approvers", "5a3c1e00-0000-4000-8000-000000000301", true, ApproverStatus.Approved, null, null, "Noor Sample", Noor, "vssgp.UmVsZWFzZQ", NoorDescriptor);
        var waiting = new ApproverSnapshot("[Sample Project]\\Release approvers", "5a3c1e00-0000-4000-8000-000000000301", true, ApproverStatus.Pending, null, null);

        await Assert.That(PipelineRunRules.ApproverPerson(group)).IsEqualTo(new PersonKey(Noor, "Noor Sample", Descriptor: NoorDescriptor));
        await Assert.That(PipelineRunRules.ApproverPerson(waiting).IsGroup).IsTrue();
    }
}
