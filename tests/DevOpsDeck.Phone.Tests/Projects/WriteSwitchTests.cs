using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Links;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.Phone.Tests.Projects;

/// <summary>What is written, begun or on its way when the person goes to another project: it is of the project it was opened in, and never lost silently.</summary>
public sealed class WriteSwitchTests
{
    private const int Item = 4101;
    private const string InSample = "/Sample%20Project/";
    private const string InTwin = "/Twin%20Project/";

    private static readonly CommentScreen _onItem = new(CommentOn.WorkItem, Item);
    private static readonly Guid _approval = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a130");
    private static readonly byte[] _profile = File.ReadAllBytes(Path.Combine(InventedPhone.Fixtures("default"), "team.profile.json"));

    /// <summary>Every kind of write, and what is said of one that was let go.</summary>
    public static IEnumerable<Func<(string Kind, string Now, string Later)>> Kinds() =>
    [
        () => ("comment", "The comment on 4101 is being sent.", "The comment on 4101 may have been sent. Look in the discussion before you send it again."),
        () => ("edit", "Your change of a comment on 4101 is being saved.", "It is not known whether your change of a comment on 4101 was saved. The text is kept."),
        () => ("state", "4101 is being changed to Active.", "4101 may have been changed to Active: the app did not hear from Azure DevOps."),
        () => ("approval", "Your answer to Deploy to Prod of web Deploy release-20261214.2 is being sent.", "Your answer to Deploy to Prod of web Deploy release-20261214.2 may have been sent: the app did not hear from Azure DevOps. Look at it before you answer again."),
        () => ("vote", "Your vote on !4830 is being sent.", "Your vote on !4830 may have been sent: the app did not hear from Azure DevOps."),
        () => ("auto-complete", "Auto-complete on !4821 is being cancelled.", "Auto-complete on !4821 may have been cancelled: the app did not hear from Azure DevOps."),
        () => ("deployment", "The deployment of orders-api v2.7.1 to Prod is being started.", "It is not known whether the run was started (orders-api v2.7.1 to Prod): the app did not hear from Azure DevOps. Look at the pipeline's runs."),
        () => ("tag", "The tag v2.8.1 is being created.", "It is not known whether the tag v2.8.1 was created: the app did not hear from Azure DevOps. Look at Releases before you try again."),
        () => ("publish", "!4802 is being published.", "!4802 may have been published: the app did not hear from Azure DevOps."),
    ];

    /// <summary>The person waits for it; after a minute and a half they can go, and it is told with its project, once, also when Android stopped the app before.</summary>
    [Test]
    [MethodDataSource(nameof(Kinds))]
    public async Task One_that_does_not_end_is_let_go_and_told(string kind, string now, string later)
    {
        foreach (var isStopped in new[] { false, true })
        {
            var until = new TaskCompletionSource();
            var wire = new Wire { Until = until.Task };
            var time = Clock();
            using var both = await TwoProjects.OpenAsync(wire, time);
            var sending = await BeginAsync(both, kind);
            await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));

            await Assert.That(await both.App.Projects.SwitchAsync(TwoProjects.Twin)).IsFalse();
            await Assert.That(both.App.Projects.Problem).IsEqualTo($"{now} You can go to another project when that is done.");
            await Assert.That(both.Session.Saved.ProjectId).IsEqualTo(TwoProjects.Sample);
            time.Advance(TimeSpan.FromSeconds(89));
            await Assert.That(await both.App.Projects.SwitchAsync(TwoProjects.Twin)).IsFalse();
            time.Advance(TimeSpan.FromSeconds(1));
            await both.ToAsync(TwoProjects.Twin);
            await sending;
            if (isStopped)
            {
                await both.Phone.Again().StartAsync();
            }

            await Assert.That(both.Session.Saved.ProjectId).IsEqualTo(TwoProjects.Twin);
            await Assert.That(both.App.TakeWords()).IsEqualTo($"Sample Project: {later}");
            await Assert.That(both.App.TakeWords()).IsNull();
            await both.Phone.Again().StartAsync();
            await Assert.That(both.App.TakeWords()).IsNull();
            await Assert.That(wire.Written).HasSingleItem().Because(kind);

            // The same number is something else here, and nothing is known to be wrong with it.
            await Assert.That(both.Session.PullRequestWrites.All(w => w.OnItsWay is null && w.TakeUnsaid() is null)).IsTrue();
            await Assert.That((both.Session.States.TakeUnsaid(), both.Session.Answers.TakeUnsaid(), both.Session.OnItsWay)).IsEqualTo((null, null, null));
            await Assert.That((both.Session.Starts.TakeUnsaid(), both.Session.Starts.IsUnsure(53))).IsEqualTo((null, false));
            await Assert.That((both.Session.Tags.TakeUnsaid(), both.Session.Tags.MayTurnUp)).IsEqualTo((null, null));
        }
    }

    /// <summary>A tap that waits for its turn behind one that is let go is not sent, and takes nothing of what is told of that one.</summary>
    [Test]
    public async Task A_tap_that_waits_its_turn_is_not_sent_from_the_project_left()
    {
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task };
        var time = Clock();
        using var both = await TwoProjects.OpenAsync(wire, time);
        both.App.Navigation.Push(new WorkItemScreen(Item) { Tab = WorkItemTab.Discussion });
        var page = both.Session.WorkItem(Item);
        await page.OpenAsync();
        var reactions = both.Session.Reactions;
        var first = reactions.TapAsync(page, 201, ReactionKind.Heart);
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        var queued = reactions.TapAsync(page, 201, ReactionKind.Hooray);
        await Assert.That(await both.App.Projects.SwitchAsync(TwoProjects.Twin)).IsFalse();
        time.Advance(TimeSpan.FromSeconds(90));
        await both.ToAsync(TwoProjects.Twin);
        await first;
        await queued;
        await Assert.That(wire.Written).HasSingleItem();
        var said = new List<string>();
        while (both.App.TakeWords() is { } words)
        {
            said.Add(words);
        }

        await Assert.That(said).IsEquivalentTo(
        [
            "Sample Project: It is not known whether your heart on work item 4101 was sent.",
            "Sample Project: Your party was not sent on work item 4101. It was not sent: the app has gone on to another project or token.",
        ]);
    }

    /// <summary>Also when the person goes to a project that they add.</summary>
    [Test]
    public async Task One_that_is_let_go_by_adding_a_project_is_told()
    {
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task };
        using var both = await TwoProjects.OpenAsync(wire, Clock());
        var sending = await BeginAsync(both, "comment");
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        await both.App.SaveAsync(both.Phone.Invented.Connection with { Project = "Platform", ProjectId = Guid.NewGuid() }, Fixtures.InventedAzureDevOps.Token);
        await sending;
        await Assert.That(both.App.TakeWords()).IsEqualTo("Sample Project: The comment on 4101 may have been sent. Look in the discussion before you send it again.");
        await Assert.That((both.App.TakeWords(), both.App.Settings.LetGo.Count)).IsEqualTo((null, 0));
    }

    /// <summary>One that ends in time is told as always, and then the person can go.</summary>
    [Test]
    public async Task One_that_ends_holds_nobody()
    {
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task };
        using var both = await TwoProjects.OpenAsync(wire, Clock());
        var sending = await BeginAsync(both, "comment");
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That(await both.App.Projects.SwitchAsync(TwoProjects.Twin)).IsFalse();
        until.SetResult();
        await sending;
        await both.ToAsync(TwoProjects.Twin);

        // Not read before the person went: with the name of its project.
        await Assert.That(both.App.TakeWords()).IsEqualTo("Sample Project: Commented on 4101.");
        await Assert.That(both.App.Settings.LetGo).IsEmpty();
    }

    /// <summary>The minute and a half are of one write: the next one that says the same begins its own, whichever way the person goes.</summary>
    [Test]
    [MatrixDataSource]
    public async Task A_new_write_is_waited_for_anew(
        [Matrix("comment", "edit", "state", "approval", "vote", "auto-complete", "publish", "like")] string kind, [Matrix("switch", "link", "add", "remove")] string way)
    {
        // The first is not taken, so that the same can be sent once more.
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task, Answer = _ => Wire.Answered(404) };
        var time = Clock();
        using var both = await TwoProjects.OpenAsync(wire, time);
        var first = await BeginAsync(both, kind);
        var said = both.Session.OnItsWay!.Now;
        await Assert.That(await both.App.Projects.SwitchAsync(TwoProjects.Twin)).IsFalse();
        until.SetResult();
        await first;
        time.Advance(TimeSpan.FromSeconds(100));

        var again = new TaskCompletionSource();
        wire.Until = again.Task;
        both.App.Navigation.Go(Place.MyWork);
        var second = await BeginAsync(both, kind);
        await Assert.That(both.Session.OnItsWay?.Now).IsEqualTo(said);
        switch (way)
        {
            case "switch":
                await Assert.That(await both.App.Projects.SwitchAsync(TwoProjects.Twin)).IsFalse();
                break;
            case "link":
                both.App.Links.Receive(LinkTo(TwoProjects.Twins), isShared: false);
                await Assert.That(both.App.Links.TakeWords()).IsEqualTo($"{said} The link opens when that is done.");
                break;
            case "add":
                both.App.Projects.Add();
                var flow = both.App.Connecting!;
                await ProjectSettingsTests.CheckedAsync(flow);
                await flow.ChooseAsync(flow.Offered.Single(p => p.Name == "Platform"));
                flow.ChooseTeam(new Choice(Guid.NewGuid(), "Platform Team"));
                await flow.FinishAsync();
                await Assert.That(flow.Trouble?.Text).IsEqualTo($"{said} You can go to another project when that is done.");
                break;
            case "remove":
                await Assert.That(await both.App.Projects.RemoveAsync(TwoProjects.Sample)).IsFalse();
                break;
        }

        await Assert.That((both.Session.Saved.ProjectId, both.Session.OnItsWay?.Now, both.App.Settings.LetGo.Count)).IsEqualTo((TwoProjects.Sample, said, 0));
        again.SetResult();
        await second;
    }

    /// <summary>A begun text waits in its project, and the same number of the other one has none.</summary>
    [Test]
    public async Task A_begun_comment_stays_with_its_project()
    {
        var wire = new Wire();
        using var both = await TwoProjects.OpenAsync(wire);
        await WriteAsync(both, "of the first");
        await both.ToAsync(TwoProjects.Twin);
        await Assert.That(both.Session.Comment(_onItem).Text).IsEmpty();
        await WriteAsync(both, "of the twin");
        await both.ToAsync(TwoProjects.Sample);
        await Assert.That(both.Session.Comment(_onItem).Text).IsEqualTo("of the first");
        await SendAsync();
        await both.ToAsync(TwoProjects.Twin);
        await SendAsync();
        await Assert.That(wire.Written.Count).IsEqualTo(2);
        await Assert.That(wire.Written[0]).Contains(InSample).And.Contains("of the first");
        await Assert.That(wire.Written[1]).Contains(InTwin).And.Contains("of the twin");

        async Task SendAsync()
        {
            await both.Session.Comment(_onItem).OpenAsync();
            await both.Session.Comment(_onItem).SendAsync();
        }
    }

    /// <summary>A page of the project before, that something still holds, sends nothing any more: not to its own project, and not to the other.</summary>
    [Test]
    public async Task What_is_held_from_before_sends_nothing()
    {
        var wire = new Wire();
        using var both = await TwoProjects.OpenAsync(wire);
        var page = await WriteAsync(both, "held");
        var send = both.Session.Send;
        await both.ToAsync(TwoProjects.Twin);
        await page.SendAsync();
        _ = await send.CommentOnWorkItemAsync(Item, "held");
        await Assert.That(wire.Written).IsEmpty();
        await both.ToAsync(TwoProjects.Sample);
        await Assert.That(both.Session.Comment(_onItem).Text).IsEqualTo("held");
    }

    /// <summary>Turned on in one project it is not turned on in another.</summary>
    [Test]
    public async Task Changing_pull_requests_is_turned_on_for_each_project()
    {
        using var both = await TwoProjects.OpenAsync();
        both.App.Set(s => s.WithShown(p => p with { ChangePullRequests = true }));
        await Assert.That(both.Session.Votes.IsOn).IsTrue();
        await both.ToAsync(TwoProjects.Twin);
        await Assert.That((both.Session.Votes.IsOn, both.Session.Send.MayChangePullRequests())).IsEqualTo((false, false));
        await both.ToAsync(TwoProjects.Sample);
        await Assert.That(both.Session.Votes.IsOn).IsTrue();
    }

    /// <summary>What is known of the token is of one project: what it may in one says nothing about another.</summary>
    [Test]
    public async Task What_is_known_of_the_token_is_of_each_project()
    {
        using var both = await TwoProjects.OpenAsync();
        await both.App.CheckTokenAsync();
        await both.Session.Send.CommentOnWorkItemAsync(Item, "An invented comment");
        var known = both.App.Settings.Find(TwoProjects.Sample)!.AboutToken!;
        await Assert.That((known.Check is not null, known.Writes.Count)).IsEqualTo((true, 1));
        await both.ToAsync(TwoProjects.Twin);
        await Assert.That(both.App.Settings.Shown!.AboutToken).IsNull();
        await Assert.That(both.App.Checking.Under).IsEqualTo("Not checked yet");
    }

    /// <summary>A link to the other project waits as the person does, says so once, and opens then.</summary>
    [Test]
    public async Task A_link_waits_until_what_is_sent_has_ended()
    {
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task };
        using var both = await TwoProjects.OpenAsync(wire, Clock());
        var sending = await BeginAsync(both, "comment");
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        both.App.Links.Receive(LinkTo(TwoProjects.Twins), isShared: false);
        await Assert.That(both.App.Links.TakeWords()).IsEqualTo("The comment on 4101 is being sent. The link opens when that is done.");
        both.App.RaiseChanged();
        await Assert.That(both.App.Links.TakeWords()).IsNull();
        await Assert.That(both.Session.Saved.ProjectId).IsEqualTo(TwoProjects.Sample);
        until.SetResult();
        await sending;
        await UntilAsync(both, () => both.Session.Saved.ProjectId == TwoProjects.Twin);
        await Assert.That(both.App.Navigation.Top).IsEqualTo(new WorkItemScreen(4102));
    }

    /// <summary>And when it does not end the link opens all the same, after as long as the person would wait.</summary>
    [Test]
    public async Task A_link_does_not_wait_for_ever()
    {
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task };
        var time = Clock();
        using var both = await TwoProjects.OpenAsync(wire, time);
        var sending = await BeginAsync(both, "vote");
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        both.App.Links.Receive(LinkTo(TwoProjects.Twins), isShared: false);
        time.Advance(TimeSpan.FromSeconds(90));
        await UntilAsync(both, () => both.Session.Saved.ProjectId == TwoProjects.Twin);
        await sending;
        await Assert.That(both.App.Navigation.Top).IsEqualTo(new WorkItemScreen(4102));
        await Assert.That(both.App.TakeWords()).StartsWith("Sample Project: Your vote on !4830 may have been sent");
    }

    /// <summary>Locked, nothing of the link is shown or read; after the lock it opens in its project.</summary>
    [Test]
    public async Task A_link_to_the_other_project_waits_for_the_lock()
    {
        var wire = new Wire();
        using var both = await TwoProjects.OpenAsync(wire);
        both.App.Set(s => s with { AskFingerprint = true });
        both.App.OpenedAnew();
        wire.Clear();
        await Assert.That(both.App.Links.Receive(LinkTo(TwoProjects.Twins), isShared: false)).IsEqualTo(new LinkReceipt(OpensApp: true));
        await Assert.That((both.Session.Saved.ProjectId, wire.Read.Count)).IsEqualTo((TwoProjects.Sample, 0));
        await both.App.UnlockAsync();
        await UntilAsync(both, () => both.Session.Saved.ProjectId == TwoProjects.Twin);
        await Assert.That(both.App.Navigation.Top).IsEqualTo(new WorkItemScreen(4102));
    }

    /// <summary>A project that the phone does not have is the browser's, and one without its name in the address is of the one on screen.</summary>
    [Test]
    public async Task A_link_goes_to_the_project_it_names()
    {
        using var both = await TwoProjects.OpenAsync();
        await Assert.That(both.App.Links.Receive(LinkTo("Platform"), isShared: false)).IsEqualTo(new LinkReceipt(OpensApp: false, new Uri(LinkTo("Platform"))));
        both.App.Links.Receive(LinkTo(TwoProjects.Twins), isShared: false);
        await UntilAsync(both, () => both.Session.Saved.ProjectId == TwoProjects.Twin);
        both.App.Links.Receive(LinkTo(TwoProjects.Twins), isShared: false);
        await Assert.That((both.Session.Saved.ProjectId, both.App.Navigation.Top)).IsEqualTo((TwoProjects.Twin, new WorkItemScreen(4102)));
    }

    private static string LinkTo(string project) => $"{InventedApp.Address}/{Uri.EscapeDataString(project)}/_workitems/edit/4102";

    private static FakeTimeProvider Clock() => new(new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero));

    private static async Task UntilAsync(TwoProjects both, Func<bool> isThere)
    {
        var there = new TaskCompletionSource();
        void Look()
        {
            if (isThere() && !both.App.Projects.IsSwitching)
            {
                _ = there.TrySetResult();
            }
        }

        both.App.Changed += Look;
        Look();
        await there.Task.WaitAsync(TimeSpan.FromSeconds(30));
        both.App.Changed -= Look;
    }

    private static async Task<CommentPage> WriteAsync(TwoProjects both, string text)
    {
        var page = both.Session.Comment(_onItem);
        await page.OpenAsync();
        page.Write(text);
        return page;
    }

    // Confirmed, and on its way: the write that comes back is not waited for.
    private static async Task<Task> BeginAsync(TwoProjects both, string kind)
    {
        var (app, session) = (both.App, both.Session);
        app.Set(s => s.WithShown(p => p with { ChangePullRequests = true }));
        switch (kind)
        {
            case "comment":
                return (await WriteAsync(both, "An invented comment")).SendAsync();
            case "edit":
                var edit = session.Comment(new(CommentOn.WorkItem, Item, new OwnComment(205)));
                await edit.OpenAsync();
                edit.Write("An invented change");
                return edit.SendAsync();
            case "state":
                app.Navigation.Push(new WorkItemScreen(Item));
                await session.WorkItem(Item).OpenAsync();
                return session.States.TapAsync(session.States.ChoicesOf(session.WorkItem(Item)).Single(c => c.State.Name == "Active").Move!);
            case "approval":
                app.Profiles.ChoosingFor = TwoProjects.Sample;
                app.Profiles.Choose("team.json", _profile);
                app.Navigation.Push(new ApprovalScreen(_approval));
                await session.Approval(_approval).OpenAsync();
                session.Answers.Tap(session.Approval(_approval), approves: true);
                session.Answers.Asking!.Typed = session.Answers.Asking.Name ?? string.Empty;
                return session.Answers.ConfirmAsync(session.Answers.Asking, _ => Task.FromResult(true));
            case "deployment":
                app.Profiles.ChoosingFor = TwoProjects.Sample;
                app.Profiles.Choose("team.json", _profile);
                await app.TurnDeploymentsOnAsync(() => Task.FromResult(true));
                var again = new DeployScreen(Phone.Team.DeployKind.Redeploy, "orders-api/Prod");
                app.Navigation.Push(again);
                await session.Team!.Deploy(again)!.OpenAsync();
                await session.Team.Deploy(again)!.CheckAsync();
                session.Starts.Asking!.Names[0].Typed = "Prod";
                return session.Starts.ConfirmAsync(session.Starts.Asking, _ => Task.FromResult(true));
            case "tag":
                app.Profiles.ChoosingFor = TwoProjects.Sample;
                app.Profiles.Choose("team.json", _profile);
                await app.TurnDeploymentsOnAsync(() => Task.FromResult(true));
                await session.Team!.Releases!.OpenAsync();
                app.Navigation.Push(new TagScreen("next:2.8.1"));
                var tag = session.Team.Tag(new TagScreen("next:2.8.1"))!;
                await tag.OpenAsync();
                tag.Question!.Names[0].Typed = "Prod";
                return tag.ConfirmAsync(_ => Task.FromResult(true));
            case "vote":
                await session.Votes.TapAsync(await PullRequestAsync(4830), PullRequestVote.Approve);
                return session.Votes.ConfirmAsync(session.Votes.Asking!, _ => Task.FromResult(true));
            case "auto-complete":
                await session.AutoComplete.TapAsync(await PullRequestAsync(4821), AutoCompleteChange.Cancel);
                return session.AutoComplete.ConfirmAsync(session.AutoComplete.Asking!, _ => Task.FromResult(true));
            case "publish":
                session.Publishing.Tap(await PullRequestAsync(4802));
                return session.Publishing.ConfirmAsync(session.Publishing.Asking!, _ => Task.FromResult(true));
            case "like":
                var liked = await PullRequestAsync(4821);
                return session.Likes.TapAsync(liked, 2, 2);
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }

        async Task<Phone.PullRequests.PullRequestPage> PullRequestAsync(int id)
        {
            app.Navigation.Push(new PullRequestScreen(id));
            await session.PullRequest(id).OpenAsync();
            return session.PullRequest(id);
        }
    }
}
