using System.Text;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Tests.Support;
using Microsoft.Extensions.Time.Testing;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.Phone.Tests.Team;

/// <summary>The Pipelines place: its last tab, the line without a team profile, the calendar over the releases.</summary>
public sealed class PipelinesPlaceTests
{
    private static readonly string?[] _lines = ["v2.7", "v2.8", "v2.9"];

    private static readonly string _profile = File.ReadAllText(Path.Combine(InventedPhone.Fixtures("default"), "team.profile.json"));

    [Test]
    public async Task Without_a_profile_there_is_a_line_until_its_cross()
    {
        using var invented = await StartedAsync();
        var app = invented.App;
        await Assert.That((app.ShowsProfileLine, app.Session!.Team)).IsEqualTo((true, null));

        app.HideProfileLine();
        await Assert.That(app.ShowsProfileLine).IsFalse();
        app = invented.Again();
        await app.StartAsync();
        await Assert.That(app.ShowsProfileLine).IsFalse();
    }

    [Test]
    public async Task A_profile_takes_the_line_away_also_one_without_targets_or_versions()
    {
        using var invented = await StartedAsync();
        var app = invented.App;
        app.Profiles.Choose("less.json", Bytes("{\"organizationUrl\":\"https://fabrikam-sample.visualstudio.com\"}"));
        await Assert.That((app.ShowsProfileLine, app.Session!.Team)).IsEqualTo((false, null));

        app.Profiles.Remove(app.Settings.Connection!.ProjectId);
        await Assert.That(app.ShowsProfileLine).IsTrue();
    }

    [Test]
    public async Task The_place_opens_on_the_tab_used_last()
    {
        using var invented = await StartedAsync();
        var app = invented.App;
        app.Profiles.Choose("good.json", Bytes(_profile));
        await Assert.That(app.Session!.Team!.Tab).IsEqualTo(PipelinesTab.Runs);

        app.ShowPipelinesTab(PipelinesTab.Releases);
        await Assert.That(app.Session.Team.Tab).IsEqualTo(PipelinesTab.Releases);
        app = invented.Again();
        await app.StartAsync();
        await Assert.That(app.Session!.Team!.Tab).IsEqualTo(PipelinesTab.Releases);
        await Assert.That(app.Settings.Shown!.PipelinesTab).IsEqualTo(PipelinesTab.Releases);
    }

    [Test]
    public async Task A_tab_the_profile_no_longer_gives_opens_the_runs()
    {
        using var invented = await StartedAsync();
        var app = invented.App;
        app.Profiles.Choose("good.json", Bytes(_profile));
        app.ShowPipelinesTab(PipelinesTab.Releases);

        app.Profiles.Choose("less.json", Bytes("{\"organizationUrl\":\"https://fabrikam-sample.visualstudio.com\"}"));
        await Assert.That(app.Session!.Team).IsNull();
        app.Profiles.Choose("good.json", Bytes(_profile));
        await Assert.That(app.Session.Team!.Tab).IsEqualTo(PipelinesTab.Releases);
    }

    [Test]
    public async Task The_calendar_is_folded_as_chosen_and_else_only_with_many_environments()
    {
        using var invented = await StartedAsync();
        var app = invented.App;
        await Assert.That((app.IsCalendarFolded(ReleaseCalendar.UnfoldedEnvironments), app.IsCalendarFolded(ReleaseCalendar.UnfoldedEnvironments + 1))).IsEqualTo((false, true));

        app.FoldCalendar(true);
        app = invented.Again();
        await app.StartAsync();
        await Assert.That(app.IsCalendarFolded(3)).IsTrue();
        app.FoldCalendar(false);
        await Assert.That(app.IsCalendarFolded(ReleaseCalendar.UnfoldedEnvironments + 1)).IsFalse();
    }

    [Test]
    public async Task The_releases_have_the_head_and_calendar_of_the_sprints_shown_by_themselves()
    {
        using var phone = new InventedPhone();
        var page = Use(phone).Releases!;
        await page.OpenAsync();

        var (head, calendar) = (page.Head!, page.Calendar!);
        await Assert.That((head.Version, head.Event)).IsEqualTo(("v2.9.0", "code freeze in 14 days"));
        await Assert.That(head.Then).IsEqualTo("v2.8.0 is on its way to test. Prod expected in 7 days, Mon 21 Dec · w52");
        await Assert.That(calendar.Sprints.Select(s => s.Line)).IsEquivalentTo(_lines, CollectionOrdering.Matching);
        await Assert.That(calendar.Environments.Select(e => e.Environment)).IsEquivalentTo(page.CalendarEnvironments.Select(e => e.Name), CollectionOrdering.Matching);
        await Assert.That(calendar.Environments.Select(e => (e.Environment, e.Runs))).IsEquivalentTo(
            new (string, string?)[] { ("Test", "v2.7.1"), ("Prod", "v2.7.1"), ("Demo", "v2.7.0") }, CollectionOrdering.Matching);

        // Another sprint in the list changes nothing over it, and nothing is asked.
        var requests = phone.Requests.Count;
        page.ShowEarlier();
        page.ShowLater();
        await Assert.That(page.Head).IsEqualTo(head);
        await Assert.That(page.Calendar!.Said).IsEqualTo(calendar.Said);
        await Assert.That(phone.Requests.Count).IsEqualTo(requests);
        await Assert.That(phone.Unanswered).IsEmpty();
    }

    [Test]
    public async Task A_read_that_says_the_same_keeps_the_calendar_that_is_drawn()
    {
        var time = new FakeTimeProvider(new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));
        using var phone = new InventedPhone(time: time);
        var page = Use(phone).Releases!;
        await page.OpenAsync();
        var drawn = page.Calendar!;

        time.Advance(TimeSpan.FromMinutes(5));
        await page.RefreshAsync();
        await Assert.That(page.Calendar).IsSameReferenceAs(drawn);

        // Today's line has moved by an hour.
        time.Advance(TimeSpan.FromHours(1));
        await page.RefreshAsync();
        await Assert.That(page.Calendar).IsNotSameReferenceAs(drawn);
    }

    [Test]
    public async Task Where_the_deployments_cannot_be_read_no_environment_says_a_version()
    {
        using var app = new InventedApp(startsConnected: true);
        app.Invented.Pretends = Pretend.NoPipelineScope;
        await app.App.StartAsync();
        app.App.Session!.Use(App.Shared.Profiles.ConnectionProfile.None);
        app.App.Profiles.Choose("good.json", Bytes(_profile));
        var page = app.App.Session.Team!.Releases!;
        await page.OpenAsync();

        await Assert.That(page.Calendar!.Environments.Select(e => (e.Runs, e.Spans.Count))).IsEquivalentTo([((string?)null, 0), (null, 0), (null, 0)]);
        await Assert.That(page.Calendar.Environments[0].Said).IsEqualTo("Test: what runs there is not known.");
    }

    [Test]
    public async Task A_label_leaves_out_its_second_part_and_the_column_is_capped()
    {
        await Assert.That(CalendarFit.LabelColumn([40, 90], 360)).IsEqualTo(90);
        await Assert.That(CalendarFit.LabelColumn([200], 320)).IsEqualTo(320 * CalendarFit.ColumnShare);
        await Assert.That(CalendarFit.LabelColumn([], 320)).IsEqualTo(0);
        await Assert.That((CalendarFit.ShowsSecond(30, 6, 54, 90), CalendarFit.ShowsSecond(30, 6, 55, 90))).IsEqualTo((true, false));
    }

    [Test]
    public async Task A_tap_says_the_tag_or_the_part_there_and_else_the_row()
    {
        var sprint = new CalendarSprint("v2.8", "Sprint 23",
            [new CalendarPart(CalendarPhase.Development, 0, 14, false, ["Dev"], "development"), new CalendarPart(CalendarPhase.Test, 14, 19, true, ["Test"], "test")],
            14, [new CalendarTag(14.5, "tagged")], "all of it");

        await Assert.That((CalendarFit.Tip(sprint, 2, 0.5), CalendarFit.Tip(sprint, 14.8, 0.5), CalendarFit.Tip(sprint, 17, 0.5), CalendarFit.Tip(sprint, 25, 0.5)))
            .IsEqualTo(("development", "tagged", "test", "all of it"));
    }

    private static TeamPages Use(InventedPhone phone)
    {
        phone.Session.Use(TeamPagesTests.ProfileOf("default"));
        return phone.Session.Team!;
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static async Task<InventedApp> StartedAsync()
    {
        var invented = new InventedApp(startsConnected: true);
        await invented.App.StartAsync();
        return invented;
    }
}
