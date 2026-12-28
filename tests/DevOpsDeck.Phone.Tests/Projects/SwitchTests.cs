using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.Phone.Tests.Projects;

/// <summary>Going from one of the phone's projects to another, which has the same numbers: nothing of one is shown, kept or read for the other.</summary>
public sealed class SwitchTests
{
    private const int PullRequest = 4821;
    private const int Item = 4101;
    private const int Run = 9120;

    [Test]
    public async Task The_same_numbers_are_other_things_in_the_other_project()
    {
        using var both = await TwoProjects.OpenAsync();
        await ReadAsync(both, isTwin: false);
        await both.ToAsync(TwoProjects.Twin);
        await ReadAsync(both, isTwin: true);
        await both.ToAsync(TwoProjects.Sample);
        await ReadAsync(both, isTwin: false);
    }

    [Test]
    public async Task It_goes_to_the_same_place_and_closes_what_was_open()
    {
        using var both = await TwoProjects.OpenAsync();
        both.App.Navigation.Go(Place.PullRequests);
        both.App.Navigation.Push(new PullRequestScreen(PullRequest));
        both.App.Navigation.Push(new ProjectSheet());
        await both.ToAsync(TwoProjects.Twin);
        await Assert.That(both.App.Navigation.Stack).IsEquivalentTo(new Screen[] { new PlaceScreen(Place.PullRequests) });
        await Assert.That((both.App.Connecting, both.App.Front)).IsEqualTo((null, PhoneFront.Screens));

        // The next start is in it.
        var next = both.Phone.Again();
        await next.StartAsync();
        await Assert.That(next.Session!.Saved.Project).IsEqualTo(TwoProjects.Twins);
        await Assert.That(next.Projects.All.Select(p => (p.Letters, p.Name, p.IsShown))).IsEquivalentTo([("SP", "Sample Project", false), ("TP", TwoProjects.Twins, true)]);
    }

    /// <summary>What was kept shows before anything is read, each project's own, also after a start.</summary>
    [Test]
    public async Task What_the_phone_kept_shows_at_once()
    {
        var wire = new Wire();
        using var both = await TwoProjects.OpenAsync(wire);
        await both.Session.RefreshAsync(Place.PullRequests, pulled: false);
        await both.ToAsync(TwoProjects.Twin);
        await Assert.That(both.Session.Lists.Created.Value).IsNull();
        await both.Session.RefreshAsync(Place.PullRequests, pulled: false);
        await Assert.That(TitlesOf(both)).IsNotEmpty().And.All(t => t.StartsWith("Twin ", StringComparison.Ordinal));
        _ = both.Phone.Again();
        await both.App.StartAsync();
        await both.App.Lists.InUse;
        wire.Clear();
        await both.ToAsync(TwoProjects.Sample);
        await Assert.That(TitlesOf(both)).IsNotEmpty().And.All(t => !t.StartsWith("Twin ", StringComparison.Ordinal));
        await Assert.That(wire.Read).IsEmpty();
    }

    /// <summary>An answer that comes after the switch lands in no list and no file of the other project.</summary>
    [Test]
    public async Task A_late_answer_does_not_land_in_the_other_project()
    {
        var answer = new TaskCompletionSource();
        var isHeld = false;
        using var phone = new InventedApp(startsConnected: true, network: inner => new WaitingNetwork(inner, _ => isHeld ? answer.Task : Task.CompletedTask));
        await phone.App.StartAsync();
        var other = phone.Invented.Connection with { Project = "Platform", ProjectId = Guid.NewGuid() };
        await phone.App.SaveAsync(other, InventedAzureDevOps.Token);
        await phone.App.Projects.SwitchAsync(phone.Invented.Connection.ProjectId);
        isHeld = true;
        var reading = phone.App.Session!.RefreshAsync(Place.PullRequests, pulled: false);
        isHeld = false;
        await Assert.That(await phone.App.Projects.SwitchAsync(other.ProjectId)).IsTrue();
        answer.SetResult();
        await reading;
        await phone.App.Lists.InUse;
        await Assert.That((phone.App.Session!.Lists.Created.Value, phone.App.Session.Lists.ToReview.Value)).IsEqualTo((null, null));
        await Assert.That(WatchedPhone.TextIn(Path.Combine(phone.Folder, "lists", $"{other.ProjectId:N}"))).IsEmpty();
    }

    /// <summary>Back and forth costs nothing within a minute; later it is read as at a start, and pulling down always reads.</summary>
    [Test]
    public async Task What_was_read_just_now_is_not_read_again()
    {
        var wire = new Wire();
        var time = new FakeTimeProvider(new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero));
        using var both = await TwoProjects.OpenAsync(wire, time);
        wire.Clear();
        await both.Session.RefreshAsync(Place.MyWork, pulled: false);
        var first = wire.Read.Count;
        await both.ToAsync(TwoProjects.Twin);
        time.Advance(TimeSpan.FromSeconds(30));
        await both.ToAsync(TwoProjects.Sample);
        wire.Clear();
        await both.Session.RefreshAsync(Place.MyWork, pulled: false);
        await Assert.That(wire.Read).IsEmpty();

        await both.ToAsync(TwoProjects.Twin);
        time.Advance(TimeSpan.FromSeconds(31));
        await both.ToAsync(TwoProjects.Sample);
        wire.Clear();
        await both.Session.RefreshAsync(Place.MyWork, pulled: false);
        await Assert.That(wire.Read.Count).IsBetween(1, first);

        await both.ToAsync(TwoProjects.Twin);
        await both.ToAsync(TwoProjects.Sample);
        wire.Clear();
        await both.Session.RefreshAsync(Place.MyWork, pulled: true);
        await Assert.That(wire.Read.Count).IsBetween(1, first);
    }

    /// <summary>After a write what was read before it is old, however new it is.</summary>
    [Test]
    public async Task After_a_write_it_is_read_again()
    {
        var wire = new Wire();
        using var both = await TwoProjects.OpenAsync(wire);
        await both.Session.RefreshAsync(Place.MyWork, pulled: false);
        await both.Session.Send.CommentOnWorkItemAsync(Item, "An invented comment");
        await both.ToAsync(TwoProjects.Twin);
        await both.ToAsync(TwoProjects.Sample);
        wire.Clear();
        await both.Session.RefreshAsync(Place.MyWork, pulled: false);
        await Assert.That(wire.Read).IsNotEmpty();
    }

    /// <summary>To wait is asked of the token, whatever project it reads.</summary>
    [Test]
    public async Task Being_told_to_wait_holds_in_the_other_project_too()
    {
        var wire = new Wire();
        using var both = await TwoProjects.OpenAsync(wire);
        both.Phone.Invented.Pretends = Pretend.AskedToWait;
        await both.Session.RefreshAsync(Place.PullRequests, pulled: false);
        await both.ToAsync(TwoProjects.Twin);
        wire.Clear();
        await both.Session.RefreshAsync(Place.PullRequests, pulled: false);
        await Assert.That(wire.Read).IsEmpty();
        await Assert.That(both.Session.Lists.TroubleOf(Place.PullRequests)!.Kind).IsEqualTo(TroubleKind.AskedToWait);
    }

    [Test]
    public async Task Locked_nobody_goes_anywhere()
    {
        using var both = await TwoProjects.OpenAsync();
        both.App.Set(s => s with { AskFingerprint = true });
        both.App.OpenedAnew();
        await Assert.That(both.App.IsLocked).IsTrue();
        await Assert.That(await both.App.Projects.SwitchAsync(TwoProjects.Twin)).IsFalse();
        await Assert.That(both.Session.Saved.ProjectId).IsEqualTo(TwoProjects.Sample);
        await both.App.UnlockAsync();
        await both.ToAsync(TwoProjects.Twin);
    }

    /// <summary>The token cannot be read just then: the project that is shown stays, and the sheet says why.</summary>
    [Test]
    public async Task Without_a_token_the_project_stays()
    {
        using var both = await TwoProjects.OpenAsync();
        both.Phone.Secrets.Delete("token " + (InventedApp.Address + "/").ToUpperInvariant());
        await Assert.That(await both.App.Projects.SwitchAsync(TwoProjects.Twin)).IsFalse();
        await Assert.That(both.App.Projects.Problem).Contains("no token");
        await Assert.That((both.Session.Saved.ProjectId, both.App.Settings.ShownProject)).IsEqualTo((TwoProjects.Sample, TwoProjects.Sample));
    }

    /// <summary>What Android kept of the screens is of one project: in another one the same number is something else.</summary>
    [Test]
    public async Task Saved_screens_are_of_their_project()
    {
        using var both = await TwoProjects.OpenAsync();
        both.App.Navigation.Go(Place.Sprints);
        both.App.Navigation.Push(new WorkItemScreen(Item));
        var saved = both.App.SaveScreens();
        await both.ToAsync(TwoProjects.Twin);
        var next = both.Phone.Again();
        next.RestoreScreens(saved);
        await Assert.That(next.Navigation.Stack).IsEquivalentTo(new Screen[] { new PlaceScreen(Place.Sprints) });
        await next.StartAsync();
        await both.ToAsync(TwoProjects.Sample);
        next = both.Phone.Again();
        next.RestoreScreens(saved);
        await Assert.That(next.Navigation.Stack).IsEquivalentTo(new Screen[] { new PlaceScreen(Place.Sprints), new WorkItemScreen(Item) });
    }

    private static IReadOnlyList<string> TitlesOf(TwoProjects both) => [.. both.Session.Lists.Created.Value!.Select(p => p.Title)];

    private static async Task ReadAsync(TwoProjects both, bool isTwin)
    {
        var (pr, item, run) = (both.Session.PullRequest(PullRequest), both.Session.WorkItem(Item), both.Session.Run(Run));
        await pr.OpenAsync();
        await item.OpenAsync();
        await run.OpenAsync();
        await Assert.That(pr.Shown!.Title.StartsWith("Twin ", StringComparison.Ordinal)).IsEqualTo(isTwin);
        await Assert.That(item.Read.Value!.Item.Title.StartsWith("Twin ", StringComparison.Ordinal)).IsEqualTo(isTwin);
        await Assert.That(run.Run.Value!.RunName.StartsWith("Twin ", StringComparison.Ordinal)).IsEqualTo(isTwin);
    }
}
