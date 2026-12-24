using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Notifications;

namespace DevOpsDeck.App.Tests.Shared.Notifications;

/// <summary>A toast's click arguments: only the kind and the item, read back as untrusted text.</summary>
public class NotificationActivationTests
{
    private static NotificationToast Toast(NotificationKind kind, ItemRef? item) =>
        new(kind, "key", "Title with secrets", "Body with secrets", item, null, "https://dev.azure.com/sample-org/", 1, DateTimeOffset.MaxValue);

    [Test]
    public async Task A_summary_carries_its_project()
    {
        var project = Guid.Parse("5a3c1e00-0000-4000-8000-000000000101");
        await Assert.That(NotificationActivation.TryParse($"kind=review-requested&project={project:N}", out var summary)).IsTrue();
        await Assert.That(summary).IsEqualTo(new NotificationActivation(NotificationKind.ReviewRequested, null, project));
        await Assert.That(NotificationActivation.TryParse($"kind=review-requested&item=pullrequest:1&project={project:N}", out var item)).IsTrue();
        await Assert.That((item!.Project, item.Item!.Value.Project)).IsEqualTo(((Guid?)null, (Guid?)project));
    }

    [Test]
    public async Task Every_kind_round_trips_with_its_item_and_nothing_else()
    {
        (NotificationKind, ItemRef)[] samples =
        [
            (NotificationKind.ReviewRequested, new ItemRef("pullrequest", "4821")),
            (NotificationKind.MyPullRequestActivity, new ItemRef("pullrequest", "4809")),
            (NotificationKind.MyRunFailed, new ItemRef("pipelinerun", "9117")),
            (NotificationKind.ApprovalWaiting, new ItemRef("approval", "5a3c1e00-0000-4000-8000-00000000a131")),
            (NotificationKind.WorkItemAssigned, new ItemRef("workitem", "4150")),
        ];
        foreach (var (kind, item) in samples)
        {
            var arguments = NotificationActivation.Format(Toast(kind, item));

            await Assert.That(arguments).IsEqualTo($"kind={NotificationKinds.Name(kind)}&item={item}");
            await Assert.That(arguments).DoesNotContain("secrets");
            await Assert.That(arguments).DoesNotContain("sample-org");
            await Assert.That(NotificationActivation.TryParse(arguments, out var activation)).IsTrue();
            await Assert.That(activation).IsEqualTo(new NotificationActivation(kind, item));
        }
    }

    [Test]
    public async Task A_toast_names_its_project_and_one_of_a_version_before_that_names_none()
    {
        var project = Guid.Parse("5a3c1e00-0000-4000-8000-000000000101");
        var item = new ItemRef("pullrequest", "4821");

        var arguments = NotificationActivation.Format(Toast(NotificationKind.ReviewRequested, item) with { Project = project });
        await Assert.That(arguments).IsEqualTo("kind=review-requested&item=pullrequest:4821&project=5a3c1e00000040008000000000000101");
        await Assert.That(NotificationActivation.TryParse(arguments, out var activation)).IsTrue();
        await Assert.That(activation!.Item).IsEqualTo(item with { Project = project });

        await Assert.That(NotificationActivation.TryParse("kind=review-requested&item=pullrequest:4821", out var before)).IsTrue();
        await Assert.That(before!.Item).IsEqualTo(item);
    }

    [Test]
    [Arguments("project=5a3c1e00000040008000000000000101")]
    [Arguments("kind=test&project=5a3c1e00000040008000000000000101")]
    [Arguments("kind=review-requested&item=pullrequest:4821&project=")]
    [Arguments("kind=review-requested&item=pullrequest:4821&project=Sample")]
    [Arguments("kind=review-requested&item=pullrequest:4821&project=5a3c1e00-0000-4000-8000-000000000101")]
    [Arguments("kind=review-requested&item=pullrequest:4821&project=5a3c1e00000040008000000000000101&project=5a3c1e00000040008000000000000101")]
    [Arguments("kind=review-requested&item=pullrequest:4821@5a3c1e00000040008000000000000101")]
    public async Task A_project_written_in_another_way_opens_nothing(string arguments) =>
        await Assert.That(NotificationActivation.TryParse(arguments, out _)).IsFalse();

    [Test]
    public async Task A_summary_carries_the_kind_only_and_the_test_its_own_word()
    {
        await Assert.That(NotificationActivation.TryParse(NotificationActivation.Format(Toast(NotificationKind.MyRunFailed, null)), out var summary)).IsTrue();
        await Assert.That(summary).IsEqualTo(new NotificationActivation(NotificationKind.MyRunFailed, null));

        var test = Toast(NotificationKind.ReviewRequested, new ItemRef("pullrequest", "1")) with { IsTest = true };
        await Assert.That(NotificationActivation.Format(test)).IsEqualTo("kind=test");
        await Assert.That(NotificationActivation.TryParse("kind=test", out var parsed)).IsTrue();
        await Assert.That(parsed!.IsTest).IsTrue();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("kind")]
    [Arguments("=review-requested")]
    [Arguments("item=pullrequest:4821")]
    [Arguments("kind=review-requested&")]
    [Arguments("kind=review-requested&item")]
    [Arguments("kind=review-requested;item=pullrequest:4821")]
    [Arguments("kind=review-requested&item=pullrequest")]
    [Arguments("kind=review-requested&item=:4821")]
    [Arguments("kind=review-requested&item=pullrequest:")]
    [Arguments("kind=review-requested&item= pullrequest:4821")]
    [Arguments("kind=review-requested&item=PullRequest:4821")]
    [Arguments("kind=review-requested&item=pullrequest:48 21")]
    [Arguments("kind=review-requested&item=pullrequest:4821/../x")]
    [Arguments("kind=review-requested&item=pullrequest:%34")]
    [Arguments("kind=review-requested&item=pullrequest:4821:1")]
    [Arguments("kind=review-requested&item=https://example.com/x")]
    public async Task Malformed_arguments_open_nothing(string? arguments)
    {
        await Assert.That(NotificationActivation.TryParse(arguments, out var activation)).IsFalse();
        await Assert.That(activation).IsNull();
    }

    [Test]
    [Arguments("kind=review")]
    [Arguments("kind=Review-Requested")]
    [Arguments("kind=summary")]
    [Arguments("kind=")]
    [Arguments("kind=test&item=pullrequest:4821")]
    public async Task An_unknown_kind_opens_nothing(string arguments)
    {
        await Assert.That(NotificationActivation.TryParse(arguments, out _)).IsFalse();
    }

    [Test]
    [Arguments("kind=review-requested&item=pullrequest:4821&action=approve")]
    [Arguments("kind=review-requested&kind=my-run-failed")]
    [Arguments("kind=review-requested&item=pullrequest:1&item=pullrequest:2")]
    [Arguments("kind=review-requested&url=https://example.com")]
    [Arguments("action=open&kind=review-requested")]
    public async Task Extra_or_repeated_fields_open_nothing(string arguments)
    {
        await Assert.That(NotificationActivation.TryParse(arguments, out _)).IsFalse();
    }

    [Test]
    public async Task An_oversized_string_is_refused_unread()
    {
        var item = "kind=review-requested&item=pullrequest:" + new string('1', NotificationActivation.MaxLength);
        await Assert.That(NotificationActivation.TryParse(item, out _)).IsFalse();
        await Assert.That(NotificationActivation.TryParse(new string('a', 1_000_000), out _)).IsFalse();

        // At the limit an item id of more than 64 characters is still refused.
        await Assert.That(NotificationActivation.TryParse("kind=review-requested&item=pullrequest:" + new string('1', 65), out _)).IsFalse();
        await Assert.That(NotificationActivation.TryParse("kind=review-requested&item=pullrequest:" + new string('1', 64), out _)).IsTrue();
    }
}
