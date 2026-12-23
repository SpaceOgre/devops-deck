using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Access;

/// <summary>What is kept of a refusal: for whom, what the user shows anyway, and when home's line was closed.</summary>
public class AccessSettingsTests
{
    private static readonly DateTimeOffset _at = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task It_is_kept_in_the_file_and_says_nothing_of_another_project_or_person()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var settings = test.Services.Settings;
        settings.Update(s => s with { Access = AccessSettings.Of(s).WithRefused([AccessArea.Runs], _at).WithShownAnyway("page/pipelines", true) });

        var read = new SettingsStore(test.Services.Paths.SettingsFile).Current;
        await Assert.That(AccessSettings.Of(read).RefusedAt(AccessArea.Runs)).IsEqualTo(_at);
        await Assert.That(AccessSettings.Of(read).IsShownAnyway("page/pipelines")).IsTrue();

        var connection = read.Connection!;
        await Assert.That(AccessSettings.Of(read with { Connection = connection with { ProjectId = Guid.NewGuid() } }).Areas).IsEmpty();
        await Assert.That(AccessSettings.Of(read with { Connection = null }).Areas).IsEmpty();
        var mine = read with { Access = read.Access! with { UserId = DefaultFixtures.Me } };
        await Assert.That(AccessSettings.Of(mine with { Connection = connection with { UserId = DefaultFixtures.Me } }).Areas).Count().IsEqualTo(1);
        await Assert.That(AccessSettings.Of(mine with { Connection = connection with { UserId = Guid.NewGuid() } }).Areas).IsEmpty();
    }

    [Test]
    public async Task The_closed_line_opens_when_the_set_changes_and_not_when_the_same_is_refused_again()
    {
        var none = new AccessSettings("https://dev.azure.com/fabrikam-sample", Guid.NewGuid(), null);
        var closed = none.WithRefused([AccessArea.PullRequests], _at).WithLineClosedFor([AccessArea.PullRequests]);

        await Assert.That(closed.WithRefused([AccessArea.PullRequests], _at.AddDays(1)).IsLineClosedFor([AccessArea.PullRequests])).IsTrue();
        var more = closed.WithRefused([AccessArea.Runs], _at);
        await Assert.That(more.IsLineClosedFor([AccessArea.PullRequests, AccessArea.Runs])).IsFalse();

        // Open again and refused once more: that is a change too.
        await Assert.That(closed.WithOpen([AccessArea.PullRequests]).WithRefused([AccessArea.PullRequests], _at).IsLineClosedFor([AccessArea.PullRequests])).IsFalse();
    }
}
