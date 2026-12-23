using System.Text.RegularExpressions;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using static DevOpsDeck.App.Tests.Features.PullRequests.Dto;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

public class MergeQueueStatusTests
{
    [Test]
    [Arguments("Merged")]
    [Arguments("Car 0: inspecting")]
    [Arguments("Wagon 2: inspecting")]
    [Arguments("Car two: inspecting")]
    [Arguments("car 1: inspection under way")]
    [Arguments("on the platform, missing: Comment requirements")]
    public async Task A_text_no_entry_fits_is_kept_as_posted(string description)
    {
        var queue = SampleMergeQueue.Read(description);

        await Assert.That(queue).IsEqualTo(new MergeQueuePlace(null, description, false, IsAsWritten: true) { Sentence = description });
        await Assert.That(queue.Kind).IsEqualTo(MergeQueueStatusKind.InQueue);
    }

    [Test]
    public async Task The_latest_status_of_the_queue_context_counts()
    {
        var statuses = new[]
        {
            Status(1, "release-train", "position", GitStatusState.Pending, "Car 3: waiting"),
            Status(7, "release-train", "position", GitStatusState.Pending, "Car 1: merging"),
            Status(9, "release-train", "other", GitStatusState.Pending, "Car 5: waiting"),
            Status(3, "Release-Train", "Position", GitStatusState.Pending, "Car 2: waiting"),
        };

        await Assert.That(MergeQueueStatus.Find(statuses, SampleMergeQueue.Settings)).IsEqualTo(new MergeQueuePlace(1, "merging", false) { Sentence = "Car 1: merging" });
    }

    [Test]
    public async Task No_queue_configured_gives_nothing_and_no_matching_status_says_the_queue_has_posted_none()
    {
        var statuses = new[] { Status(1, "release-train", "position", GitStatusState.Pending, "Car 1: merging") };

        await Assert.That(MergeQueueStatus.Find(statuses, null)).IsNull();
        await Assert.That(MergeQueueStatus.Find(statuses, SampleMergeQueue.Settings with { StatusContext = "" })).IsNull();
        await Assert.That(MergeQueueStatus.Find(statuses, SampleMergeQueue.Settings with { StatusContext = "queue/other" })!.Kind).IsEqualTo(MergeQueueStatusKind.NoStatus);
        await Assert.That(MergeQueueStatus.Find([Status(1, "release-train", "other", GitStatusState.Pending, "Merged")], SampleMergeQueue.Settings))
            .IsSameReferenceAs(MergeQueueStatus.NoStatus);
    }

    [Test]
    public async Task Any_other_description_is_kept_as_written()
    {
        var statuses = new[] { Status(4, "release-train", "position", GitStatusState.Pending, "  Paused until the release freeze ends  ") };

        await Assert.That(MergeQueueStatus.Find(statuses, SampleMergeQueue.Settings))
            .IsEqualTo(new MergeQueuePlace(null, "Paused until the release freeze ends", false, IsAsWritten: true) { Sentence = "Paused until the release freeze ends" });
    }

    [Test]
    [Arguments(GitStatusState.Pending, "pending")]
    [Arguments(GitStatusState.Succeeded, "succeeded")]
    [Arguments(GitStatusState.Failed, "failed")]
    [Arguments(GitStatusState.Error, "error")]
    public async Task An_empty_description_shows_the_state(GitStatusState state, string expected)
    {
        var queue = MergeQueueStatus.Find([Status(1, "release-train", "position", state, " ")], SampleMergeQueue.Settings);

        await Assert.That(queue?.Activity).IsEqualTo(expected);
        await Assert.That(queue?.IsAsWritten).IsTrue();
    }

    [Test]
    [Arguments(GitStatusState.NotSet)]
    [Arguments(GitStatusState.NotApplicable)]
    public async Task A_status_not_set_or_not_applicable_counts_as_none(GitStatusState state)
    {
        await Assert.That(MergeQueueStatus.Find([Status(1, "release-train", "position", state, "Taken off")], SampleMergeQueue.Settings)!.Kind)
            .IsEqualTo(MergeQueueStatusKind.NoStatus);
        await Assert.That(MergeQueueStatus.Find([Status(1, "release-train", "position", state)], SampleMergeQueue.Settings)!.Kind).IsEqualTo(MergeQueueStatusKind.NoStatus);
    }

    [Test]
    [Arguments(GitStatusState.Failed, true)]
    [Arguments(GitStatusState.Error, true)]
    [Arguments(GitStatusState.Pending, false)]
    [Arguments(GitStatusState.Succeeded, false)]
    public async Task A_failed_or_error_status_is_failed_whatever_its_form(GitStatusState state, bool failed)
    {
        await Assert.That(MergeQueueStatus.Find([Status(1, "release-train", "position", state, "The inspection broke")], SampleMergeQueue.Settings)?.IsFailed).IsEqualTo(failed);
        await Assert.That(MergeQueueStatus.Find([Status(1, "release-train", "position", state, "Car 2: inspecting")], SampleMergeQueue.Settings)?.IsFailed).IsEqualTo(failed);
    }

    [Test]
    public async Task Since_run_and_iteration_come_from_the_latest_status()
    {
        var first = new DateTimeOffset(2026, 12, 14, 8, 30, 0, TimeSpan.Zero);
        var latest = first.AddMinutes(35);
        var statuses = new[]
        {
            Status(2, "release-train", "position", GitStatusState.Pending, "On the platform, missing: Comment requirements") with { CreationDate = first },
            Status(5, "ci", "build", GitStatusState.Succeeded) with { CreationDate = first.AddHours(-2) },
            Status(8, "release-train", "position", GitStatusState.Pending, "Car 1: inspection under way") with
            {
                CreationDate = latest,
                TargetUrl = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9212",
                IterationId = 3,
            },
        };

        var queue = MergeQueueStatus.Find(statuses, SampleMergeQueue.Settings)!;

        await Assert.That(queue.Place).IsEqualTo(1);
        await Assert.That(queue.Since).IsEqualTo(latest);
        await Assert.That(queue.RunUrl).IsEqualTo("https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9212");
        await Assert.That(queue.IterationId).IsEqualTo(3);
        await Assert.That(queue.Joined).IsNull();
    }

    [Test]
    [Arguments("Car 1: inspection under way", 1, "inspection under way", false, false)]
    [Arguments("Car 2 express: inspection under way", 2, "inspection under way", true, false)]
    [Arguments("Car 3: cleared on main 3f9c2ab, follows !4840", 3, "cleared on main 3f9c2ab, follows !4840", false, false)]
    [Arguments("Car 4: inspection booked on release/2026.12 b80e5d1", 4, "inspection booked on release/2026.12 b80e5d1", false, false)]
    [Arguments("Car 11: next departure, once main is clear", 11, "next departure, once main is clear", false, true)]
    [Arguments("Car 21 express: next departure, once develop is clear", 21, "next departure, once develop is clear", true, true)]
    public async Task A_placed_text_gives_its_place_activity_and_priority(string description, int place, string activity, bool priority, bool waits)
    {
        await Assert.That(SampleMergeQueue.Read(description)).IsEqualTo(
            new MergeQueuePlace(place, activity, priority) { Sentence = description, IsWaitingItsTurn = waits });
    }

    // The profile's part "suffix": an ordinal whose suffix is not its number's is no place.
    [Test]
    [Arguments("Boarding 1st: doors open", 1)]
    [Arguments("Boarding 22nd: doors open", 22)]
    [Arguments("Boarding 11th: doors open", 11)]
    [Arguments("Boarding 1th: doors open", null)]
    [Arguments("Boarding 2st: doors open", null)]
    [Arguments("Boarding 11st: doors open", null)]
    [Arguments("Boarding 0th: doors open", null)]
    public async Task An_ordinals_suffix_must_be_its_numbers(string description, int? place)
    {
        var settings = SampleMergeQueue.Settings with { Statuses = [new("placed", @"^Boarding (?<place>\d{1,4})(?<suffix>st|nd|rd|th): (?<activity>.+)$")] };

        var queue = SampleMergeQueue.Read(description, settings: settings);

        await Assert.That(queue.Place).IsEqualTo(place);
        await Assert.That(queue.IsAsWritten).IsEqualTo(place is null);
    }

    [Test]
    public async Task A_succeeded_placed_status_says_so()
    {
        var queue = SampleMergeQueue.Read("Car 1: cleared on main 3f9c2ab, departing", GitStatusState.Succeeded);

        await Assert.That(queue.IsSucceeded).IsTrue();
        await Assert.That(queue.Place).IsEqualTo(1);
    }

    [Test]
    [Arguments("missing: Minimum number of reviewers, Comment requirements")]
    [Arguments("missing: the latest main")]
    public async Task A_waiting_text_has_no_place(string activity)
    {
        var text = $"On the platform, {activity}";

        await Assert.That(SampleMergeQueue.Read(text)).IsEqualTo(new MergeQueuePlace(null, activity, false) { Sentence = text });
    }

    [Test]
    public async Task Removed_and_left_are_what_the_profile_says_they_are()
    {
        const string RemovedText = "Taken off the train: the reason is in its thread";
        var removed = SampleMergeQueue.Read(RemovedText, GitStatusState.Error);
        await Assert.That(removed.Kind).IsEqualTo(MergeQueueStatusKind.Removed);
        await Assert.That(removed.IsFailed).IsTrue();
        await Assert.That(removed.Activity).IsEqualTo(RemovedText);

        var left = SampleMergeQueue.Read("No ticket. Turn on auto-complete to board");
        await Assert.That(left.Kind).IsEqualTo(MergeQueueStatusKind.NotInQueue);
        await Assert.That(left.IsAsWritten).IsTrue();

        // An entry with a state alone fits a status without a text too; one with a text does not.
        await Assert.That(SampleMergeQueue.Read(null, GitStatusState.Failed).Kind).IsEqualTo(MergeQueueStatusKind.Removed);
    }

    [Test]
    public async Task The_first_entry_that_fits_counts()
    {
        var removedFirst = SampleMergeQueue.Read("Car 2: inspection failed", GitStatusState.Failed);
        await Assert.That(removedFirst.Kind).IsEqualTo(MergeQueueStatusKind.Removed);
        await Assert.That(removedFirst.Place).IsNull();

        var placedFirst = SampleMergeQueue.Settings with { Statuses = [.. SampleMergeQueue.Settings.Statuses!.Reverse()] };
        var placed = SampleMergeQueue.Read("Car 2: inspection failed", GitStatusState.Failed, placedFirst);
        await Assert.That(placed.Kind).IsEqualTo(MergeQueueStatusKind.InQueue);
        await Assert.That(placed.Place).IsEqualTo(2);
        await Assert.That(placed.IsFailed).IsTrue();
    }

    [Test]
    public async Task Without_entries_every_text_shows_as_posted_and_a_failure_is_not_called_a_removal()
    {
        var bare = new MergeQueueSettings(SampleMergeQueue.Context, null);

        var queue = SampleMergeQueue.Read("Car 2: inspection under way", GitStatusState.Failed, bare);

        await Assert.That(queue).IsEqualTo(new MergeQueuePlace(null, "Car 2: inspection under way", false, IsAsWritten: true, IsFailed: true) { Sentence = "Car 2: inspection under way", IsJoiningUnsaid = true });
        await Assert.That(queue.Kind).IsEqualTo(MergeQueueStatusKind.InQueue);
    }

    // Entries the validation refuses, should they get here: left out, the others still read.
    [Test]
    public async Task An_entry_that_cannot_be_used_is_left_out()
    {
        var settings = SampleMergeQueue.Settings with
        {
            Statuses = [new("arrived", "^Car"), new("placed", "^Car (?<place>"), new("left"), new("placed", "^Car"), .. SampleMergeQueue.Settings.Statuses!],
        };

        await Assert.That(SampleMergeQueue.Read("Car 2: inspection under way", settings: settings).Place).IsEqualTo(2);
    }

    // A pattern that takes exponential time in a backtracking engine.
    [Test]
    public async Task An_expression_that_would_backtrack_for_ever_answers()
    {
        var settings = SampleMergeQueue.Settings with { Statuses = [new("waiting", "^(a+)+$")] };

        await Assert.That(SampleMergeQueue.Read(new string('a', 4000) + "!", settings: settings).IsAsWritten).IsTrue();

        var expression = MergeQueueExpression.Read("^(a+)+$", out _)!;
        await Assert.That(expression.Options.HasFlag(RegexOptions.NonBacktracking)).IsTrue();
        await Assert.That(expression.MatchTimeout).IsNotEqualTo(Regex.InfiniteMatchTimeout);
    }

    [Test]
    public async Task The_priority_label_is_matched_without_case_and_needs_a_label()
    {
        await Assert.That(MergeQueueStatus.HasLabel(["Backend", " Express "], "express")).IsTrue();
        await Assert.That(MergeQueueStatus.HasLabel(["Backend"], "express")).IsFalse();
        await Assert.That(MergeQueueStatus.HasLabel(["express"], " ")).IsFalse();
        await Assert.That(MergeQueueStatus.HasLabel(null, "express")).IsFalse();
    }

    [Test]
    [Arguments(1, "1st")]
    [Arguments(2, "2nd")]
    [Arguments(3, "3rd")]
    [Arguments(4, "4th")]
    [Arguments(11, "11th")]
    [Arguments(12, "12th")]
    [Arguments(13, "13th")]
    [Arguments(21, "21st")]
    [Arguments(102, "102nd")]
    public async Task Ordinals(int place, string expected)
    {
        await Assert.That(MergeQueueStatus.Ordinal(place)).IsEqualTo(expected);
    }
}
