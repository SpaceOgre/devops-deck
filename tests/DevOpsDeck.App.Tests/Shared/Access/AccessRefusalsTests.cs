using System.Net;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Shared.Access;

/// <summary>When something is left out for lack of access: the main read refused twice in a row, and nothing else.</summary>
public class AccessRefusalsTests
{
    private const string Main = "Sample Project/_apis/git/pullrequests";

    private static AdoApiException Failure(AdoErrorKind kind, string path = Main) => new(kind, "Refused by the test.", requestPath: path);

    [Test]
    public async Task The_second_refusal_in_a_row_counts_once()
    {
        var rule = new AccessRefusals();

        await Assert.That(rule.Ended("mine", AccessArea.PullRequests, Failure(AdoErrorKind.Forbidden))).IsFalse();
        await Assert.That(rule.Ended("mine", AccessArea.PullRequests, Failure(AdoErrorKind.Forbidden))).IsTrue();
        await Assert.That(rule.Ended("mine", AccessArea.PullRequests, Failure(AdoErrorKind.Forbidden))).IsFalse();
    }

    [Test]
    [Arguments(AdoErrorKind.SignInRequired)]
    [Arguments(AdoErrorKind.Unauthorized)]
    [Arguments(AdoErrorKind.NotFound)]
    [Arguments(AdoErrorKind.RateLimited)]
    [Arguments(AdoErrorKind.Server)]
    [Arguments(AdoErrorKind.Network)]
    [Arguments(AdoErrorKind.OtherProject)]
    [Arguments(AdoErrorKind.Unexpected)]
    public async Task No_other_failure_counts_and_one_between_two_refusals_starts_again(AdoErrorKind kind)
    {
        var rule = new AccessRefusals();

        await Assert.That(rule.Ended("mine", AccessArea.PullRequests, Failure(kind))).IsFalse();
        await Assert.That(rule.Ended("mine", AccessArea.PullRequests, Failure(kind))).IsFalse();
        await Assert.That(rule.Ended("mine", AccessArea.PullRequests, Failure(AdoErrorKind.Forbidden))).IsFalse();
        await Assert.That(rule.Ended("mine", AccessArea.PullRequests, Failure(kind))).IsFalse();
        await Assert.That(rule.Ended("mine", AccessArea.PullRequests, Failure(AdoErrorKind.Forbidden))).IsFalse();
        await Assert.That(rule.Ended("mine", AccessArea.PullRequests, Failure(AdoErrorKind.Forbidden))).IsTrue();
    }

    [Test]
    public async Task A_read_that_succeeds_starts_again()
    {
        var rule = new AccessRefusals();

        _ = rule.Ended("mine", AccessArea.PullRequests, Failure(AdoErrorKind.Forbidden));
        await Assert.That(rule.Ended("mine", AccessArea.PullRequests, null)).IsFalse();
        await Assert.That(rule.Ended("mine", AccessArea.PullRequests, Failure(AdoErrorKind.Forbidden))).IsFalse();
    }

    [Test]
    public async Task Two_lists_refused_once_each_are_not_one_refused_twice_and_another_connection_starts_again()
    {
        var rule = new AccessRefusals();

        await Assert.That(rule.Ended("mine", AccessArea.PullRequests, Failure(AdoErrorKind.Forbidden))).IsFalse();
        await Assert.That(rule.Ended("all", AccessArea.PullRequests, Failure(AdoErrorKind.Forbidden))).IsFalse();
        rule.Clear();
        await Assert.That(rule.Ended("mine", AccessArea.PullRequests, Failure(AdoErrorKind.Forbidden))).IsFalse();
    }

    [Test]
    public async Task An_area_forgotten_counts_again_from_the_start_and_the_others_go_on()
    {
        var rule = new AccessRefusals();
        for (var i = 0; i < 4; i++)
        {
            _ = rule.Ended("mine", AccessArea.PullRequests, Failure(AdoErrorKind.Forbidden));
        }

        _ = rule.Ended("runs", AccessArea.Runs, Failure(AdoErrorKind.Forbidden, "Sample Project/_apis/build/builds"));
        rule.Forget(AccessArea.PullRequests);

        await Assert.That(rule.Ended("mine", AccessArea.PullRequests, Failure(AdoErrorKind.Forbidden))).IsFalse();
        await Assert.That(rule.Ended("mine", AccessArea.PullRequests, Failure(AdoErrorKind.Forbidden))).IsTrue();
        await Assert.That(rule.Ended("runs", AccessArea.Runs, Failure(AdoErrorKind.Forbidden, "Sample Project/_apis/build/builds"))).IsTrue();
    }

    [Test]
    [Arguments("Sample Project/_apis/git/repositories/orders-api/pullRequests/4821")]
    [Arguments("Sample Project/_apis/git/repositories/orders-api/pullRequests/4821/threads")]
    [Arguments("Sample Project/_apis/build/builds")]
    public async Task A_refusal_of_one_item_or_repository_or_another_area_does_not_count(string path)
    {
        var rule = new AccessRefusals();

        await Assert.That(rule.Ended("mine", AccessArea.PullRequests, Failure(AdoErrorKind.Forbidden, path))).IsFalse();
        await Assert.That(rule.Ended("mine", AccessArea.PullRequests, Failure(AdoErrorKind.Forbidden, path))).IsFalse();
    }

    [Test]
    public async Task Each_areas_own_main_read_is_the_one_the_client_sends()
    {
        List<string> sent = [];
        using var fixtures = new Support.DefaultFixtures();
        fixtures.Capture.Status = (_, uri) =>
        {
            sent.Add(uri);
            return HttpStatusCode.Forbidden;
        };

        foreach (var area in AccessArea.All)
        {
            sent.Clear();
            var failure = await Assert.That(() => AccessProbe.ReadAsync(fixtures.Connection, area, fixtures.Time)).Throws<AdoApiException>();

            await Assert.That(area.IsRefusedBy(failure)).IsTrue().Because(area.Key);
            await Assert.That(sent).Count().IsEqualTo(1).Because(area.Key);
        }
    }

    [Test]
    public async Task Every_area_is_asked_for_with_one_request_that_the_fixtures_answer()
    {
        using var fixtures = new Support.DefaultFixtures();
        foreach (var area in AccessArea.All)
        {
            var before = fixtures.Requests.Count;
            await AccessProbe.ReadAsync(fixtures.Connection, area, fixtures.Time);
            await Assert.That(fixtures.Requests.Count - before).IsEqualTo(1).Because(area.Key);
        }

        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }
}
