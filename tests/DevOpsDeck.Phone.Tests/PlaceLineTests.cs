using System.Net;
using DevOpsDeck.Phone.Sprints;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests;

/// <summary>The one line under a place's title: its words, and what gives way when it is short.</summary>
public sealed class PlaceLineTests
{
    private readonly WatchedPhone _watched = new();

    [Test]
    [Arguments(300, 130, 90, 130, 90)]
    [Arguments(220, 130, 90, 130, 90)]
    // The time goes whole, never in part.
    [Arguments(219, 130, 90, 130, 0)]
    [Arguments(130, 130, 90, 130, 0)]
    [Arguments(100, 130, 90, 100, 0)]
    // Alone it stays, and is cut.
    [Arguments(200, 0, 90, 0, 90)]
    [Arguments(60, 0, 90, 0, 60)]
    [Arguments(-5, 130, 90, 0, 0)]
    public async Task The_time_gives_way_first(double room, double about, double read, double shownAbout, double shownRead) =>
        await Assert.That(PlaceLine.Share(room, about, read)).IsEqualTo((shownAbout, shownRead));

    [Test]
    public async Task A_sprint_says_where_it_is_and_when_it_was_read()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Sprints;
        await Assert.That(page.Line).IsEqualTo(new PlaceLine(null, "Not read yet"));
        var reading = page.OpenAsync();
        await Assert.That(page.Line).IsEqualTo(new PlaceLine(null, "Reading"));
        await reading;

        var read = $"Updated {Trouble.Clock(page.Shown.ReadAt!.Value, _watched.Time)}";
        await Assert.That(page.Line).IsEqualTo(new PlaceLine("19 days left, to 1 Jan", read));
        await Assert.That(page.Line.ReadAfter).IsEqualTo($" · {read}");

        await Assert.That(page.Line.Spoken).IsEqualTo($"19 days left, to 1 Jan, {read}");

        // One that is not current says so, before it was read as well.
        page.Choose(page.Sprints.Single(s => s.Name == "Sprint 21"));
        await Assert.That(page.Line.About!).StartsWith("Ended ");
        await Assert.That(page.Line.Read).IsEqualTo("Not read yet");
        page.Choose(SprintWords.Coming(page.Sprints, page.Today)[0]);
        await Assert.That(page.Line.About!).StartsWith("Starts ");
    }

    [Test]
    public async Task The_backlog_says_how_much_it_holds_once_it_was_read()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Sprints;
        await page.OpenAsync();
        page.ChooseBacklog();
        await Assert.That(page.Line).IsEqualTo(new PlaceLine("What is in no sprint", "Not read yet"));
        await page.OpenAsync();
        await Assert.That(page.Line.About).IsEqualTo(page.BacklogCount);
        await Assert.That(page.Line.Read).StartsWith("Updated ");
    }

    [Test]
    public async Task The_lists_say_when_they_were_read_and_nothing_more()
    {
        using var phone = _watched.Open();
        var lists = phone.Session.Lists;
        await Assert.That(lists.Line(Place.MyWork)).IsEqualTo(new PlaceLine(null, "Not read yet"));
        var reading = lists.RefreshAsync(Place.MyWork, pulled: false);
        await Assert.That(lists.Line(Place.MyWork)).IsEqualTo(new PlaceLine(null, "Reading"));
        await reading;
        var line = lists.Line(Place.MyWork);
        await Assert.That(line.About).IsNull();
        await Assert.That(line.ReadAfter).IsEqualTo($"Updated {Trouble.Clock(lists.ReadAt(Place.MyWork)!.Value, _watched.Time)}");
    }

    [Test]
    public async Task A_list_that_could_not_be_read_is_not_said_to_be_unread()
    {
        using var phone = _watched.Open(p => p.EndsWith("/wiql", StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.Forbidden) : null);
        var lists = phone.Session.Lists;
        await lists.RefreshAsync(Place.MyWork, pulled: false);
        await Assert.That(lists.TroubleOf(Place.MyWork)).IsNotNull();
        await Assert.That(lists.Line(Place.MyWork).Read).IsEqualTo("Not everything was read");
    }
}
