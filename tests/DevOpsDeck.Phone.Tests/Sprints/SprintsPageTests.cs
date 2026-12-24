using System.Net;
using System.Text;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.Phone.Sprints;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Sprints;

public sealed class SprintsPageTests
{
    private readonly WatchedPhone _watched = new();

    [Test]
    public async Task It_opens_on_the_current_sprint_that_began_last()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Sprints;
        await page.OpenAsync();

        await Assert.That(page.Shown.Trouble).IsNull();
        await Assert.That(phone.Unanswered).IsEmpty();
        await Assert.That(page.Title).IsEqualTo("Sprint 24");
        await Assert.That(SprintWords.Line(page.Sprint!, page.Today)).IsEqualTo("19 days left, to 1 Jan");
        await Assert.That(page.Rows).IsNotEmpty();

        // As docs/agents/android.md says ("What a screen reads").
        await Assert.That(_watched.Asked.Count).IsEqualTo(17).Because(string.Join('\n', _watched.Asked));
    }

    /// <summary>What it shows is what the desktop shows of the same answers: the same rows in the same order.</summary>
    [Test]
    public async Task Its_rows_are_the_desktops()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Sprints;
        await page.OpenAsync();
        var list = page.Shown.Value!.List;
        var sections = WorkItemRules.Group(list, SprintPhaseRules.Relevant(list.Sprints, page.Today, SprintRhythm.None));
        await Assert.That(sections.Count).IsGreaterThan(1);
        foreach (var section in sections)
        {
            page.Choose(section.Sprint.Sprint);
            var shown = page.Rows.Select(r => (r.Item.Id, r.Kind));
            var desktop = section.Entries.Select(e => (e.Item.Id, e.Kind));
            await Assert.That(shown.SequenceEqual(desktop)).IsTrue();
        }
    }

    [Test]
    public async Task Another_current_sprint_needs_no_request_and_an_earlier_one_does()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Sprints;
        await page.OpenAsync();
        _watched.Clear();

        page.Choose(Named(page, "Sprint 23"));
        await page.OpenAsync();
        await Assert.That(_watched.Asked).IsEmpty();
        await Assert.That(page.Title).IsEqualTo("Sprint 23");

        page.Choose(Named(page, "Sprint 21"));
        await Assert.That(page.Rows).IsEmpty();
        await page.OpenAsync();
        await Assert.That(page.Shown.Trouble).IsNull();
        await Assert.That(page.Shown.Value).IsNotNull();
        await Assert.That(_watched.Asked).IsNotEmpty();
        await Assert.That(_watched.Asked.Where(a => a.EndsWith("/iterations", StringComparison.Ordinal))).IsEmpty();
        await Assert.That(_watched.Asked.Count).IsEqualTo(5).Because(string.Join('\n', _watched.Asked));
    }

    [Test]
    public async Task The_backlog_is_read_when_it_is_chosen()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Sprints;
        await page.OpenAsync();
        await Assert.That(page.BacklogCount).IsNull();
        _watched.Clear();

        page.ChooseBacklog();
        await page.OpenAsync();
        await Assert.That(page.Shown.Trouble).IsNull();
        await Assert.That(page.Title).IsEqualTo("Backlog");
        await Assert.That(page.Sprint).IsNull();
        await Assert.That(page.Rows).IsNotEmpty();
        await Assert.That(page.BacklogCount!).Contains("stories");
        await Assert.That(_watched.Asked.Count).IsEqualTo(9).Because(string.Join('\n', _watched.Asked));
    }

    /// <summary>What is done under a story is the same number in a sprint and on the story's own page, wherever its tasks are.</summary>
    [Test]
    [Arguments("Sprint 22")]
    [Arguments("Sprint 23")]
    [Arguments("Sprint 24")]
    [Arguments(null)]
    public async Task A_story_counts_as_on_its_own_page(string? sprint)
    {
        using var phone = _watched.Open();
        var page = phone.Session.Sprints;
        await page.OpenAsync();
        if (sprint is null)
        {
            page.ChooseBacklog();
        }
        else
        {
            page.Choose(Named(page, sprint));
        }

        await page.OpenAsync();
        var stories = page.Rows.Where(r => r.Kind == WorkItemRowKind.Story).ToList();
        await Assert.That(stories).IsNotEmpty();
        foreach (var story in stories)
        {
            var own = phone.Session.WorkItem(story.Item.Id);
            await own.OpenAsync();
            await Assert.That(story.Progress).IsEqualTo(own.Family.Value!.Progress?.Text).Because($"story {story.Item.Id}");
        }
    }

    /// <summary>Only one of a story's tasks is in the sprint: the others count, and are no rows.</summary>
    [Test]
    public async Task Tasks_in_other_sprints_count()
    {
        var queries = 0;
        using var phone = _watched.Open(p => p.EndsWith("/wiql", StringComparison.Ordinal) && ++queries == 1
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"workItems":[{"id":4120},{"id":4121}]}""", Encoding.UTF8, "application/json") }
            : null);
        var page = phone.Session.Sprints;
        await page.OpenAsync();
        await Assert.That(page.Rows.Select(r => r.Item.Id)).IsEquivalentTo([4120, 4121]);
        await Assert.That(page.Rows[0].Progress).IsEqualTo("1/3 done");

        // Kept with it, for a start without a network.
        await Assert.That(WatchedPhone.TextIn(phone.Folder)).Contains("Elsewhere");
    }

    /// <summary>What is under the stories cannot be read: the sprint is there, and says no numbers.</summary>
    [Test]
    public async Task Without_all_that_is_under_a_story_nothing_is_counted()
    {
        var queries = 0;
        using var phone = _watched.Open(p => p.EndsWith("/wiql", StringComparison.Ordinal) && ++queries == 2 ? new HttpResponseMessage(HttpStatusCode.InternalServerError) : null);
        var page = phone.Session.Sprints;
        await page.OpenAsync();
        await Assert.That(queries).IsGreaterThanOrEqualTo(2);
        await Assert.That(page.Trouble).IsNull();
        await Assert.That(page.Rows).IsNotEmpty();
        await Assert.That(page.Rows.Where(r => r.Progress is not null)).IsEmpty();
    }

    /// <summary>A team's own type is a story because the team's backlog says so, not because of its name.</summary>
    [Test]
    public async Task A_story_type_of_the_teams_own_is_a_story()
    {
        await Assert.That(WorkItemRules.IsStory("Customer Wish")).IsFalse();
        using var usual = _watched.Open();
        await usual.Session.Sprints.OpenAsync();
        using var phone = _watched.Open(around: inner => new RenamingNetwork(inner, "User Story", "Customer Wish"));
        var page = phone.Session.Sprints;
        await page.OpenAsync();
        await Assert.That(page.Rows.Where(r => r.Kind == WorkItemRowKind.Story).Select(r => r.Item.Type).Distinct()).IsEquivalentTo(["Customer Wish"]);
        await Assert.That(page.Rows.Select(r => (r.Item.Id, r.Kind, r.Progress)).SequenceEqual(usual.Session.Sprints.Rows.Select(r => (r.Item.Id, r.Kind, r.Progress)))).IsTrue();
        await Assert.That(phone.Session.WorkItem(page.Rows.First(r => r.Kind == WorkItemRowKind.Story).Item.Id).ChildrenTitle).IsEqualTo("Tasks and bugs");
    }

    /// <summary>The backlog read the team's sprints too: the way back to them is there.</summary>
    [Test]
    public async Task After_a_first_read_that_failed_the_backlog_brings_the_sprints()
    {
        var fails = true;
        using var phone = _watched.Open(_ => fails ? throw new HttpRequestException("no route") : null);
        var page = phone.Session.Sprints;
        await page.OpenAsync();
        await Assert.That(page.Sprints).IsEmpty();
        page.ChooseBacklog();
        fails = false;
        await page.RefreshAsync();
        await Assert.That(page.Shown.Trouble).IsNull();
        await Assert.That(page.IsBacklog).IsTrue();
        page.Choose(Named(page, "Sprint 24"));
        await page.OpenAsync();
        await Assert.That(page.Title).IsEqualTo("Sprint 24");
        await Assert.That(page.Rows).IsNotEmpty();
    }

    /// <summary>On the first day of a sprint, what was read before it says nothing about it: not that it is empty.</summary>
    [Test]
    public async Task What_was_read_before_a_sprint_began_is_not_shown_for_it()
    {
        var fails = false;
        using var phone = _watched.Open(_ => fails ? throw new HttpRequestException("no route") : null);
        var page = phone.Session.Sprints;
        await page.OpenAsync();
        await Assert.That(page.Rows).IsNotEmpty();
        _watched.Time.Advance(TimeSpan.FromDays(14));
        fails = true;
        await page.OpenAsync();
        await Assert.That(page.Title).IsEqualTo("Sprint 25");
        await Assert.That(page.Shown.Value).IsNull();
        await Assert.That(page.Trouble!.Kind).IsEqualTo(TroubleKind.NoNetwork);

        using var network = new StubNetwork(_ => throw new HttpRequestException("no route"));
        using var later = Phone.Connection.PhoneSession.Open(phone.Session.Saved, "fixture-token", network, phone.Store, _watched.Time);
        await later.Sprints.ShowStoredAsync();
        await Assert.That(later.Sprints.Title).IsEqualTo("Sprint 25");
        await Assert.That(later.Sprints.Shown.Value).IsNull();
    }

    [Test]
    public async Task Mine_shows_mine_with_their_stories()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Sprints;
        await page.OpenAsync();
        page.Choose(Named(page, "Sprint 23"));
        var all = page.Rows.Count;
        page.Show(SprintsScope.Mine);
        await Assert.That(page.Rows.Count).IsLessThan(all);
        await Assert.That(page.Rows).IsNotEmpty();
        var mine = page.Shown.Value!.List.Items.Where(i => i.IsMine).Select(i => i.Id).ToHashSet();
        await Assert.That(page.Rows.Where(r => !r.IsContext).All(r => mine.Contains(r.Item.Id))).IsTrue();
        await Assert.That(page.Rows.Where(r => r.IsContext).All(r => r.Kind == WorkItemRowKind.Story)).IsTrue();
    }

    [Test]
    public async Task A_filter_offers_what_is_there_and_does_not_follow_to_another_sprint()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Sprints;
        await page.OpenAsync();
        var type = page.Choices.Types[0];
        page.Show(SprintFilter.None with { Type = type });
        await Assert.That(page.Rows).IsNotEmpty();
        await Assert.That(page.Rows.Where(r => !r.IsContext).All(r => r.Item.Type == type)).IsTrue();
        page.Choose(Named(page, "Sprint 23"));
        await Assert.That(page.Filter.IsEmpty).IsTrue();
    }

    [Test]
    public async Task What_is_kept_on_the_phone_has_no_description_and_no_address_of_a_person()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Sprints;
        await page.OpenAsync();
        var described = page.Shown.Value!.List.Items.First(i => i.Description.Length > 20);
        page.ChooseBacklog();
        await page.OpenAsync();
        var current = page.Sprints;
        var kept = WatchedPhone.TextIn(phone.Folder);

        await Assert.That(current).IsNotEmpty();
        await Assert.That(kept).Contains(described.Title);
        await Assert.That(kept).DoesNotContain(described.Description[..20]);
        await Assert.That(kept).DoesNotContain("@example.test");
        await Assert.That(kept).DoesNotContain(page.Rows[0].Item.Title);
    }

    [Test]
    public async Task What_was_kept_is_shown_before_anything_is_read()
    {
        using var phone = _watched.Open();
        await phone.Session.Sprints.OpenAsync();
        var rows = phone.Session.Sprints.Rows.Select(r => r.Item).ToList();

        using var network = new StubNetwork(_ => throw new HttpRequestException("no route"));
        using var later = Phone.Connection.PhoneSession.Open(phone.Session.Saved, "fixture-token", network, phone.Store, _watched.Time);
        await later.Sprints.ShowStoredAsync();
        await Assert.That(network.Sent).IsEqualTo(0);
        await Assert.That(later.Sprints.Title).IsEqualTo("Sprint 24");
        await Assert.That(later.Sprints.Rows.Select(r => r.Item).SequenceEqual(rows)).IsTrue();

        _watched.Time.Advance(TimeSpan.FromHours(1));
        await later.Sprints.OpenAsync();
        await Assert.That(later.Sprints.Shown.Trouble!.Kind).IsEqualTo(TroubleKind.NoNetwork);
        await Assert.That(later.Sprints.Rows).IsNotEmpty();
    }

    [Test]
    public async Task Fresh_it_is_not_read_again_and_old_it_is()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Sprints;
        await page.OpenAsync();
        _watched.Clear();
        await page.OpenAsync();
        await Assert.That(_watched.Asked).IsEmpty();
        _watched.Time.Advance(Load<SprintItems>.FreshFor);
        await page.OpenAsync();
        await Assert.That(_watched.Asked).IsNotEmpty();
    }

    /// <summary>Told to wait, or refused, on one sprint: choosing another does not ask either. Pulling down does.</summary>
    [Test]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.TooManyRequests)]
    public async Task After_a_refusal_no_other_sprint_is_asked_for(HttpStatusCode status)
    {
        var refuses = false;
        using var phone = _watched.Open(_ => !refuses ? null : status == HttpStatusCode.TooManyRequests ? WatchedPhone.Wait() : new HttpResponseMessage(status));
        var page = phone.Session.Sprints;
        await page.OpenAsync();
        refuses = true;
        await page.RefreshAsync();
        await Assert.That(page.Shown.Trouble).IsNotNull();
        await Assert.That(page.Rows).IsNotEmpty();

        _watched.Clear();
        page.ChooseBacklog();
        await page.OpenAsync();
        await Assert.That(page.Trouble).IsNotNull();
        page.Choose(Named(page, "Sprint 21"));
        await page.OpenAsync();
        await Assert.That(_watched.Asked).IsEmpty();
        await page.RefreshAsync();
        await Assert.That(_watched.Asked).IsNotEmpty();
    }

    /// <summary>My work was read with this token and says that work items are not: the same here, and not a refused token.</summary>
    [Test]
    public async Task Without_the_scope_it_says_the_same_as_mine()
    {
        using var phone = _watched.Open(p => p.Contains("/_apis/wit/", StringComparison.OrdinalIgnoreCase) || p.Contains("/_apis/work/", StringComparison.OrdinalIgnoreCase)
            ? new HttpResponseMessage(HttpStatusCode.Unauthorized)
            : null);
        await phone.Session.Lists.RefreshAsync(Place.MyWork, pulled: false);
        await Assert.That(phone.Session.Lists.WorkItems.Trouble!.Kind).IsEqualTo(TroubleKind.MissingScope);
        await phone.Session.Sprints.OpenAsync();
        await Assert.That(phone.Session.Sprints.Trouble!.Kind).IsEqualTo(TroubleKind.MissingScope);
    }

    [Test]
    public async Task Disconnected_while_it_is_read_nothing_more_is_asked_or_kept()
    {
        var answers = new TaskCompletionSource();
        using var phone = _watched.OpenWaiting(answers.Task);
        var reading = phone.Session.Sprints.OpenAsync();
        phone.Session.Sprints.Stop();
        var before = _watched.Asked.Count;
        answers.SetResult();
        await reading;
        await phone.Session.Sprints.OpenAsync();
        await Assert.That(_watched.Asked.Count).IsEqualTo(before);
        await Assert.That(phone.Session.Sprints.Shown.Value).IsNull();
        await Assert.That(WatchedPhone.TextIn(phone.Folder)).DoesNotContain("Sprint 24");
    }

    [Test]
    public async Task A_team_without_sprints_still_has_a_backlog()
    {
        using var phone = _watched.Open(p => p.EndsWith("/iterations", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"count\":0,\"value\":[]}", Encoding.UTF8, "application/json") }
            : null);
        var page = phone.Session.Sprints;
        await page.OpenAsync();
        await Assert.That(page.Shown.Trouble).IsNull();
        await Assert.That(page.Sprint).IsNull();
        await Assert.That(page.Rows).IsEmpty();
        page.ChooseBacklog();
        await page.OpenAsync();
        await Assert.That(page.Shown.Trouble).IsNull();
    }

    private static Sprint Named(SprintsPage page, string name) => page.Sprints.First(s => s.Name == name);
}
