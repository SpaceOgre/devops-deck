using System.Net;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.WorkItems;

public sealed class WorkItemPageTests
{
    private const int Story = 4101;

    /// <summary>A story with pull requests, one of them in another project.</summary>
    private const int WithPullRequests = 4131;

    private readonly WatchedPhone _watched = new();

    [Test]
    [Arguments(4101, 12)]
    [Arguments(4110, 11)]
    [Arguments(WithPullRequests, 14)]
    [Arguments(4112, 9)]
    public async Task It_reads_the_whole_work_item(int id, int requests)
    {
        using var phone = _watched.Open();
        var page = phone.Session.WorkItem(id);
        await page.OpenAsync();

        await Assert.That(page.Read.Trouble).IsNull();
        await Assert.That(page.Family.Trouble).IsNull();
        await Assert.That(page.PullRequests.Trouble).IsNull();
        await Assert.That(page.Discussion.Trouble).IsNull();
        await Assert.That(phone.Unanswered).IsEmpty();
        await Assert.That(page.Shown!.Id).IsEqualTo(id);
        await Assert.That(page.OtherProject).IsNull();

        // As docs/agents/android.md says ("What a screen reads").
        await Assert.That(_watched.Asked.Count).IsEqualTo(requests).Because(string.Join('\n', _watched.Asked));
    }

    /// <summary>The bar over the page names the type as Azure DevOps does, and something true until it is known.</summary>
    [Test]
    public async Task Its_type_is_named_once_it_is_known()
    {
        using var phone = _watched.Open();
        var page = phone.Session.WorkItem(4124);
        await Assert.That(page.TypeName).IsEqualTo("Work item");
        await page.OpenAsync();
        await Assert.That(page.TypeName).IsEqualTo("Bug");
        await Assert.That(page.Shown!.TypeColour).IsNotNull();
        await Assert.That(page.Family.Value!.Parent!.Type).IsEqualTo("Feature");
    }

    [Test]
    public async Task A_story_has_its_tasks_and_its_texts()
    {
        using var phone = _watched.Open();
        var page = phone.Session.WorkItem(Story);
        await page.OpenAsync();
        await Assert.That(page.ChildrenTitle).IsEqualTo("Tasks and bugs");
        await Assert.That(page.Family.Value!.Children).IsNotEmpty();
        await Assert.That(page.Family.Value.Progress!.Total).IsLessThanOrEqualTo(page.Family.Value.Children.Count);
        await Assert.That(page.Read.Value!.Details.Description.Markdown).Contains("**CSV**");
        await Assert.That(page.PullRequests.Value!).IsEmpty();
        await Assert.That(page.Discussion.Value!.Comments).IsNotEmpty();
    }

    [Test]
    public async Task A_pull_request_of_another_project_is_not_asked_for()
    {
        using var phone = _watched.Open();
        var page = phone.Session.WorkItem(WithPullRequests);
        await page.OpenAsync();
        var other = page.PullRequests.Value!.Single(p => p.Browser is not null);
        await Assert.That(other.Browser!.AbsoluteUri).EndsWith($"/pullrequest/{other.Id}");
        await Assert.That(_watched.Asked.Where(a => a.EndsWith($"/{other.Id}", StringComparison.Ordinal))).IsEmpty();
        await Assert.That(page.PullRequests.Value!.Where(p => p.Browser is null).All(p => p.State is not null)).IsTrue();
    }

    /// <summary>The project has a new name since the phone was connected: everything in it is still its own, and looks so.</summary>
    [Test]
    public async Task A_renamed_projects_items_are_its_own()
    {
        using var usual = _watched.Open();
        await usual.Session.Sprints.OpenAsync();
        var before = usual.Session.WorkItem(Story);
        await before.OpenAsync();

        _watched.Clear();
        using var phone = _watched.Open(around: inner => new RenamingNetwork(inner, "Sample Project", "Renamed Project"));
        var sprints = phone.Session.Sprints;
        await sprints.OpenAsync();
        var page = phone.Session.WorkItem(Story);
        await page.OpenAsync();
        await Assert.That(page.Read.Value!.Item.IterationPath!).StartsWith("Renamed Project");
        await Assert.That(page.OtherProject).IsNull();
        await Assert.That(page.Shown).IsEqualTo(before.Shown);
        await Assert.That(page.Family.Value!.Progress).IsEqualTo(before.Family.Value!.Progress);
        await Assert.That(page.Family.Value.Children).IsEquivalentTo(before.Family.Value.Children);
        await Assert.That(sprints.Rows).IsNotEmpty();
        await Assert.That(sprints.Rows.Select(r => (r.Item, r.Progress))).IsEquivalentTo(usual.Session.Sprints.Rows.Select(r => (r.Item, r.Progress)));

        // The new name is asked for once.
        await Assert.That(_watched.Asked.Count(a => a.EndsWith($"/_apis/projects/{phone.Session.Saved.ProjectId}", StringComparison.OrdinalIgnoreCase))).IsEqualTo(1);
    }

    /// <summary>Another project's states are not known here: no colours of this project's, and no count.</summary>
    [Test]
    public async Task An_item_of_another_project_has_none_of_this_projects_colours()
    {
        const int Parent = 4135;
        using var usual = _watched.Open();
        await usual.Session.Sprints.OpenAsync();
        await Assert.That(usual.Session.Sprints.Rows.Single(r => r.Item.Id == Parent).Progress).IsNotNull();

        // The fixtures' own project names go first: of two in one item the last would count.
        using var phone = _watched.Open(around: inner => new RenamingNetwork(
            new RenamingNetwork(inner, "\"System.TeamProject\": \"Sample Project\"", "\"Test.NoProject\": \"\""),
            $"\"System.Id\": {Parent},", $"\"System.Id\": {Parent}, \"System.TeamProject\": \"Platform\","));
        await phone.Session.Sprints.OpenAsync();
        var row = phone.Session.Sprints.Rows.Single(r => r.Item.Id == Parent);
        await Assert.That(row.Item.StateColour).IsNull();
        await Assert.That(row.Item.TypeColour).IsNull();
        await Assert.That(row.Progress).IsNull();

        var page = phone.Session.WorkItem(Parent);
        await page.OpenAsync();
        await Assert.That(page.OtherProject).IsEqualTo("Platform");
        await Assert.That(page.Shown!.StateColour).IsNull();
        var child = phone.Session.WorkItem(4138);
        await child.OpenAsync();
        await Assert.That(child.OtherProject).IsNull();
        await Assert.That(child.Family.Value!.Parent!.StateColour).IsNull();
    }

    /// <summary>What its texts mention is shown by name, also what only a comment mentions.</summary>
    [Test]
    public async Task Mentions_have_names()
    {
        using var phone = _watched.Open();
        var page = phone.Session.WorkItem(Story);
        await page.OpenAsync();
        await Assert.That(page.Mentions.Find(MentionKind.WorkItem, 4102)).IsNotNull();
        var people = page.Discussion.Value!.Comments.Select(c => c.Text.Markdown)
            .Append(page.Read.Value!.Details.Description.Markdown)
            .SelectMany(MarkdownMentions.FindPeople)
            .Distinct()
            .ToList();
        await Assert.That(people).IsNotEmpty();
        await Assert.That(people.Where(p => page.Mentions.FindPerson(p) is null)).IsEmpty();
    }

    [Test]
    public async Task What_a_list_holds_is_shown_before_it_is_read()
    {
        using var phone = _watched.Open();
        await phone.Session.Sprints.OpenAsync();
        var row = phone.Session.Sprints.Rows[0].Item;
        await Assert.That(phone.Session.WorkItem(row.Id).Shown).IsEqualTo(row);
    }

    [Test]
    public async Task Fresh_it_sends_nothing_and_pulled_down_it_does()
    {
        using var phone = _watched.Open();
        var page = phone.Session.WorkItem(Story);
        await page.OpenAsync();
        _watched.Clear();
        await page.OpenAsync();
        await Assert.That(_watched.Asked).IsEmpty();
        await page.RefreshAsync();
        await Assert.That(_watched.Asked).IsNotEmpty();
    }

    /// <summary>A text names a work item that is gone: it is not asked for at every return to the page.</summary>
    [Test]
    public async Task A_mention_that_cannot_be_read_waits_as_the_rest()
    {
        using var phone = _watched.Open(around: inner => new RenamingNetwork(inner, "#4103", "#9999"));
        var page = phone.Session.WorkItem(Story);
        await page.OpenAsync();
        await Assert.That(page.Discussion.Value!.Comments.Any(c => c.Text.Markdown.Contains("#9999", StringComparison.Ordinal))).IsTrue();
        await Assert.That(page.Mentions.Find(MentionKind.WorkItem, 9999)).IsNull();
        _watched.Clear();
        await page.OpenAsync();
        await Assert.That(_watched.Asked).IsEmpty();
    }

    [Test]
    public async Task A_refused_token_is_not_tried_again_by_itself()
    {
        using var phone = _watched.Open(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var page = phone.Session.WorkItem(Story);
        await page.OpenAsync();
        await Assert.That(page.Read.Trouble!.Kind).IsEqualTo(TroubleKind.TokenRefused);
        _watched.Clear();
        await page.OpenAsync();
        await Assert.That(_watched.Asked).IsEmpty();
    }

    [Test]
    [Arguments("/comments")]
    [Arguments("/pullrequests/")]
    public async Task Asked_to_wait_in_one_part_the_others_wait(string part)
    {
        using var phone = _watched.Open(p => p.Contains(part, StringComparison.OrdinalIgnoreCase) ? WatchedPhone.Wait() : null);
        var page = phone.Session.WorkItem(WithPullRequests);
        await page.OpenAsync();
        await Assert.That(page.Stops!.Kind).IsEqualTo(TroubleKind.AskedToWait);
        _watched.Clear();
        _watched.Time.Advance(TimeSpan.FromMinutes(5));
        await page.OpenAsync();
        await Assert.That(_watched.Asked).IsEmpty();
        _watched.Time.Advance(TimeSpan.FromMinutes(6));
        await page.OpenAsync();
        await Assert.That(_watched.Asked).IsNotEmpty();
    }

    /// <summary>A token that reads work items and no code: the work item is there, and its pull requests name the scope.</summary>
    [Test]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.Forbidden)]
    public async Task Without_the_scope_for_code_only_the_pull_requests_are_missing(HttpStatusCode status)
    {
        using var phone = _watched.Open(p => p.Contains("/_apis/git/", StringComparison.OrdinalIgnoreCase) ? new HttpResponseMessage(status) : null);
        var page = phone.Session.WorkItem(WithPullRequests);
        await page.OpenAsync();
        await Assert.That(page.PullRequests.Trouble!.Kind).IsEqualTo(TroubleKind.MissingScope);
        await Assert.That(page.PullRequests.Trouble.Text).Contains("Code: Read");
        await Assert.That(page.Stops).IsNull();
        await Assert.That(page.Read.Value).IsNotNull();
        await Assert.That(page.Discussion.Trouble).IsNull();
        _watched.Clear();
        await page.OpenAsync();
        await Assert.That(_watched.Asked).IsEmpty();
    }

    [Test]
    public async Task A_pull_request_that_is_gone_is_a_row_that_says_so()
    {
        using var phone = _watched.Open(p => p.Contains("/_apis/git/", StringComparison.OrdinalIgnoreCase) ? new HttpResponseMessage(HttpStatusCode.NotFound) : null);
        var page = phone.Session.WorkItem(WithPullRequests);
        await page.OpenAsync();
        await Assert.That(page.PullRequests.Trouble).IsNull();
        await Assert.That(page.PullRequests.Value!.Select(p => p.Title)).Contains("Could not be read");
    }

    [Test]
    public async Task One_that_does_not_exist_cannot_be_read()
    {
        using var phone = _watched.Open();
        var page = phone.Session.WorkItem(999999);
        await page.OpenAsync();
        await Assert.That(page.Read.Trouble!.Kind).IsEqualTo(TroubleKind.CannotBeRead);
        await Assert.That(page.Shown).IsNull();
    }

    [Test]
    public async Task A_page_that_was_closed_reads_no_more()
    {
        var answers = new TaskCompletionSource();
        using var phone = _watched.OpenWaiting(answers.Task);
        var page = phone.Session.WorkItem(Story);
        var reading = page.OpenAsync();
        phone.Session.Keep([new PlaceScreen(Place.MyWork)]);
        var before = _watched.Asked.Count;
        answers.SetResult();
        await reading;
        await page.OpenAsync();
        await Assert.That(before).IsGreaterThan(0);
        await Assert.That(_watched.Asked.Count).IsEqualTo(before);
        await Assert.That(page.Read.Value).IsNull();
        await Assert.That(ReferenceEquals(phone.Session.WorkItem(Story), page)).IsFalse();
    }

    [Test]
    public async Task Nothing_of_its_texts_is_kept_on_the_phone()
    {
        using var phone = _watched.Open();
        var page = phone.Session.WorkItem(Story);
        await page.OpenAsync();
        await Assert.That(page.Read.Value!.Details.Description.Markdown).Contains("ledger");
        await Assert.That(WatchedPhone.TextIn(phone.Folder)).DoesNotContain("ledger");
    }
}
