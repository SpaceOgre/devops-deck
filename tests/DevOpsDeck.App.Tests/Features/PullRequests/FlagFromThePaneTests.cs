using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// Flag and Remove flag from the pull request pane (its buttons, G and Shift+G, <c>--action flag</c>) and the palette, on
/// the default fixtures: Alex Example reviews !4824 (not flagged) and flagged !4826.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class FlagFromThePaneTests
{
    [Test]
    public async Task The_pane_offers_flag_or_remove_flag_and_flag_is_sent_at_once()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: true) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        panel.IsOtherExpanded = true;
        var detail = panel.Detail;

        detail.Selected = Row(panel, 4826);
        await Assert.That(detail.IsFlaggedByMe).IsTrue();
        await Assert.That(detail.FlagAction.CanRun).IsFalse();
        await Assert.That(detail.RemoveFlagAction.CanRun).IsTrue();
        await Assert.That(Row(panel, 4826).FlaggedByMe).IsTrue();

        detail.Selected = Row(panel, 4824);
        await Assert.That(detail.IsFlaggedByMe).IsFalse();
        await Assert.That(detail.FlagAction.CanRun).IsTrue();
        await Assert.That(detail.RemoveFlagAction.CanRun).IsFalse();

        await Assert.That(detail.StartAction("flag")).IsTrue();

        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("Flagged !4824.");
        await Assert.That(test.Services.Actions.PendingUndo).IsNotNull();
        await Assert.That(fixtures.Bodies.Single().Body).IsEqualTo("""{"isFlagged":true}""");
    }

    [Test]
    public async Task After_a_flag_the_pull_request_counts_as_flagged_by_me_until_the_refresh_says_otherwise()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: true) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        panel.IsOtherExpanded = true;
        var detail = panel.Detail;
        var row = Row(panel, 4824);
        detail.Selected = row;
        await detail.AllLoaded;
        var held = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("/reviewers/", StringComparison.Ordinal) ? Task.CompletedTask : held.Task;

        await Assert.That(detail.StartAction("flag")).IsTrue();
        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);

        // The refresh is held: the pull request is flagged by me at once, so a second G sends nothing, Shift+G is next.
        await Assert.That($"{row.FlaggedByMe}|{detail.IsFlaggedByMe}|{detail.FlagAction.CanRun}|{detail.RemoveFlagAction.CanRun}|{detail.Selected?.Id}")
            .IsEqualTo("True|True|False|True|4824");
        detail.StartAction("flag");
        await Assert.That(fixtures.Bodies.Count).IsEqualTo(1);
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("Flagged !4824.");

        // The fixtures still say not flagged: the refresh corrects it.
        held.SetResult();
        await Wait.UntilAsync(() => !row.FlaggedByMe);

        await Assert.That($"{row.FlaggedByMe}|{detail.FlagAction.CanRun}|{detail.Selected?.Id}").IsEqualTo("False|True|4824");
    }

    [Test]
    public async Task The_palette_lists_flag_and_remove_flag_with_their_keys()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: true) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        panel.IsOtherExpanded = true;
        panel.Detail.Selected = Row(panel, 4824);

        var commands = PullRequestsFeature.SubjectCommands(new FeatureContext(test.Services, new RecordingNavigator()), panel.Detail).ToList();

        await Assert.That(commands.Single(c => c.Title == "Pull request: flag").Shortcut).IsEqualTo("G");
        await Assert.That(commands.Single(c => c.Title == "Pull request: remove your flag").Shortcut).IsEqualTo("Shift+G");
    }

    private static PullRequestRowViewModel Row(PullRequestPanel panel, int id) =>
        panel.NeedsMyReview.Concat(panel.CreatedByMe).Concat(panel.Other).First(r => r.Id == id);
}
