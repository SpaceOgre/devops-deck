using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>How a new tag ends, what is stored of it, and the switch.</summary>
public sealed partial class VersionTagTests
{
    /// <summary>Azure DevOps said no: nothing is created, it says why in plain words, and it can be tried again.</summary>
    [Test]
    [Arguments(400, "Azure DevOps did not take the tag: a server's own words")]
    [Arguments(203, "")]
    [Arguments(401, "")]
    [Arguments(403, "The token may lack Code: Read & write, or you may not create tags in this repository.")]
    [Arguments(404, "The repository may be gone")]
    [Arguments(409, "Azure DevOps did not take the tag")]
    [Arguments(429, "")]
    public async Task A_refusal_creates_nothing(int status, string says)
    {
        var wire = new Wire { Answer = _ => Wire.Answered(status) };
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone);
        await Page(phone).ConfirmAsync(Yes);
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(_next);
        await Assert.That(Page(phone).Problem!).StartsWith("Nothing was created").And.Contains(says);
        await Assert.That((IsStored(phone), Tags(phone).MayTurnUp, Tags(phone).IsBusy)).IsEqualTo((false, null, false));
        await Assert.That(phone.App.TakeWords()).IsNull();
    }

    /// <summary>Azure DevOps answers a refused ref with a 200: only its own yes is one.</summary>
    [Test]
    [Arguments("staleOldObjectId")]
    [Arguments("createTagPermissionRequired")]
    [Arguments("rejectedByPolicy")]
    [Arguments("locked")]
    [Arguments("somethingNew")]
    public async Task A_refusal_within_a_yes_creates_nothing(string status)
    {
        var wire = new Wire { Answer = _ => Json($$"""{"count":1,"value":[{"name":"refs/tags/v2.8.1","newObjectId":"{{Tip}}","success":false,"updateStatus":"{{status}}"}]}""") };
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone);
        await Page(phone).ConfirmAsync(Yes);
        await Assert.That(Page(phone).Problem!).StartsWith("Nothing was created. ").And.DoesNotContain(status.Length > 6 ? status : "()");
        await Assert.That((phone.App.Navigation.Top, IsStored(phone))).IsEqualTo((_next, false));
    }

    /// <summary>A person who may not create tags is told that, and it says nothing about the token.</summary>
    [Test]
    public async Task A_missing_permission_is_not_a_missing_scope()
    {
        var wire = new Wire
        {
            Answer = _ => new(System.Net.HttpStatusCode.Forbidden)
            {
                Content = new StringContent("""{"message":"TF401027: You need the Git 'CreateTag' permission to perform this action."}""", System.Text.Encoding.UTF8, "application/json"),
            },
        };
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone);
        await Page(phone).ConfirmAsync(Yes);
        await Assert.That(Page(phone).Problem!).Contains(DevOpsDeck.App.Features.GitTags.TagWords.Permission);
        await Assert.That(Page(phone).Missing).IsNull();
    }

    /// <summary>A token without Code: Read &amp; write: Tag… says what is missing, before the next try too, and Deploy goes on.</summary>
    [Test]
    public async Task Without_the_scope_the_rest_still_works()
    {
        var wire = new Wire { Answer = r => r.RequestUri!.AbsolutePath.EndsWith("/refs", StringComparison.Ordinal) ? Wire.Answered(403) : throw new InvalidOperationException() };
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone);
        await Assert.That(Page(phone).Missing).IsNull();
        await Page(phone).ConfirmAsync(Yes);
        await Assert.That(Page(phone).Missing).IsEqualTo("The last tag with this token was refused. It may lack Code: Read & write.");
        await phone.App.CheckTokenAsync();
        await Assert.That(phone.App.Checking.Writes.Single(w => w.Name == "Tag the next version").Under).StartsWith("Refused ").And.EndsWith(", for one version");
        await Assert.That(phone.App.Session!.Starts.WhyNot(51)).IsNull();
        wire.Answer = null;
        phone.App.Navigation.Push(new DeployScreen(DeployKind.Deploy, "orders-api/Prod"));
        var deploy = phone.App.Session.Team!.Deploy(new DeployScreen(DeployKind.Deploy, "orders-api/Prod"))!;
        await deploy.OpenAsync();
        await deploy.CheckAsync();
        phone.App.Session.Starts.Asking!.Names.ToList().ForEach(n => n.Typed = n.Name);
        await phone.App.Session.Starts.ConfirmAsync(phone.App.Session.Starts.Asking!, _ => Task.FromResult(true));
        await Assert.That(wire.Written[^1]).Contains("/pipelines/51/runs");
    }

    /// <summary>No answer, or one that does not say so of this tag: it may be there. Nothing that was read before it goes any more, and it is never sent again by itself.</summary>
    [Test]
    [Arguments("500")]
    [Arguments("503")]
    [Arguments("302")]
    [Arguments("broken")]
    [Arguments("{}")]
    [Arguments("""{"count":1,"value":[{"name":"refs/tags/v2.8.1"}]}""")]
    [Arguments("""{"count":1,"value":[{"name":"refs/tags/v2.8.2","newObjectId":"8a0b1c2d3e4f5061728394a5b6c7d8e9f0a1b2c3","success":true}]}""")]
    [Arguments("""{"count":1,"value":[{"name":"refs/tags/v2.8.1","newObjectId":"5d1e7a20b3c4d5e6f708192a3b4c5d6e7f8091a2","success":true}]}""")]
    public async Task Without_an_answer_it_is_not_known_and_never_sent_again(string how)
    {
        var wire = new Wire
        {
            Answer = _ => how == "broken" ? throw new HttpRequestException(HttpRequestError.ResponseEnded, "invented") : how[0] == '{' ? Json(how) : Wire.Answered(int.Parse(how, null)),
        };
        using var phone = await OpenAsync(wire);
        var question = await AskAsync(phone);
        await Page(phone).ConfirmAsync(Yes);
        await Assert.That(phone.App.TakeWords()).IsEqualTo(
            "It is not known whether the tag v2.8.1 was created: the app did not hear from Azure DevOps. Look at Releases before you try again.");
        await Assert.That(phone.App.Navigation.Stack.Any(s => s is TagScreen)).IsFalse();
        await Assert.That((wire.Written.Count, IsStored(phone))).IsEqualTo((1, true));

        // The question of before does not go again.
        await Tags(phone).ConfirmAsync(question, NotAsked);
        await Assert.That(question.Problem).IsEqualTo("Nothing was created: the tags have to be read again first. Tap Read again.");

        // Read anew it is not there: it may be tried again, by the person, who is told that the first may still turn up.
        phone.App.Session!.Keep(phone.App.Navigation.Stack);
        wire.Answer = null;
        var again = await AskAsync(phone);
        await Assert.That(again.Warnings[0]).StartsWith("It is not known whether v2.8.1 was created at ").And.EndsWith("It may still turn up.");
        await Assert.That(wire.Written).HasSingleItem();
        await Page(phone).ConfirmAsync(Yes);
        await Assert.That(wire.Written.Count).IsEqualTo(2);
    }

    /// <summary>It is there after all: at that commit it is what was confirmed, and at another one it says what it is.</summary>
    [Test]
    [Arguments(Tip, false, "The tag v2.8.1 is there, on 8a0b1c2d.")]
    [Arguments(Tip, true, "The tag v2.8.1 is there, on 8a0b1c2d.")]
    [Arguments(MainTip, false, "The tag v2.8.1 is there, but on 5d1e7a20, not on 8a0b1c2d as you confirmed: somebody else may have created it.")]
    public async Task A_tag_that_turned_up_is_said_as_what_it_is(string commit, bool isByTheScreen, string says)
    {
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone);
        await Page(phone).ConfirmAsync(Yes);
        _ = phone.App.TakeWords();
        wire.Rewrite = (path, text) => WithTag(path, text, "v2.8.1", commit);
        if (isByTheScreen)
        {
            phone.App.Session!.Keep(phone.App.Navigation.Stack);
            phone.App.Navigation.Push(_next);
            await Page(phone).OpenAsync();
            await Assert.That(Page(phone).Problem).IsNotNull();
        }
        else
        {
            await Releases(phone).RefreshAsync();
        }

        await Assert.That(phone.App.TakeWords()).IsEqualTo(says);
        await Assert.That(Tags(phone).MayTurnUp).IsNull();
        await Assert.That(phone.App.Unsure.Flush()).IsTrue();
        await Assert.That(IsStored(phone)).IsFalse();
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>A read of the tags that began before it was sent, or that failed, says nothing about it.</summary>
    [Test]
    public async Task An_earlier_read_does_not_make_it_known()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone);
        var before = Tags(phone).Moment;
        await Page(phone).ConfirmAsync(Yes);
        Tags(phone).Seen(before, [("v2.8.1", MainTip)]);
        await Assert.That(Tags(phone).MayTurnUp).IsNotNull();
        wire.OnRead = ("filter=tags", () => Task.FromResult(Wire.Answered(500)));
        await Releases(phone).RefreshAsync();
        await Assert.That(Tags(phone).MayTurnUp).IsNotNull();
        Tags(phone).Seen(Tags(phone).Moment, [("v2.8.1", Tip)]);
        await Assert.That(Tags(phone).MayTurnUp).IsNull();
    }

    /// <summary>A tag that did not turn up in fifteen minutes is dropped.</summary>
    [Test]
    public async Task What_may_still_turn_up_stays_said_for_a_while()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        var time = new Later();
        using var phone = await OpenAsync(wire, environment: built => built with { Time = time });
        _ = await AskAsync(phone);
        await Page(phone).ConfirmAsync(Yes);
        time.By = TimeSpan.FromMinutes(14);
        await Releases(phone).RefreshAsync();
        await Assert.That(Tags(phone).MayTurnUp).IsNotNull();
        time.By = TimeSpan.FromMinutes(16);
        await Assert.That(Tags(phone).MayTurnUp).IsNull();
        await Releases(phone).RefreshAsync();
        await Assert.That(phone.App.Unsure.Flush()).IsTrue();
        await Assert.That(IsStored(phone)).IsFalse();
    }

    /// <summary>The phone stores when, whatever is kept beside it, and no name, version or commit. The next start says it once, in general words.</summary>
    [Test]
    [Arguments(true, false)]
    [Arguments(false, false)]
    [Arguments(true, true)]
    public async Task A_restart_knows_only_when(bool remembers, bool isStoppedOnTheWay)
    {
        var never = new TaskCompletionSource();
        var wire = new Wire { Answer = _ => Wire.Answered(500), Until = isStoppedOnTheWay ? never.Task : Task.CompletedTask };
        using var phone = await OpenAsync(wire);
        phone.App.Set(s => s with { RememberLists = remembers });
        _ = await AskAsync(phone);
        var sending = Page(phone).ConfirmAsync(Yes);
        await (isStoppedOnTheWay ? wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30)) : sending);
        var stored = new UnsureChanges(Path.Combine(phone.Folder, "changes"), phone.Keys, isOn: true);
        await stored.LoadAsync();
        var saved = phone.App.Session!.Saved;
        var (item, state) = stored.TagsOf(saved.Organisation, saved.UserId, saved.ProjectId).Single();
        await Assert.That(item).IsEqualTo(new ChangeFor(saved.Organisation, saved.UserId, saved.ProjectId, 0, IsTag: true));
        await Assert.That(DateTimeOffset.TryParseExact(state.State, "O", null, System.Globalization.DateTimeStyles.None, out _)).IsTrue();

        // It is no work item's change, and no deployment's.
        await Assert.That((stored.Of(saved.Organisation, saved.UserId, saved.ProjectId).Count, stored.DeploymentsOf(saved.Organisation, saved.UserId, saved.ProjectId).Count)).IsEqualTo((0, 0));

        var next = phone.Again();

        // Really stopped: its own last write is not in the way of the next one's.
        await sending;
        await next.StartAsync();
        await Assert.That(next.TakeWords()).StartsWith("It is not known whether a tag was created at ").And.EndsWith("Look at Releases.");
        await Assert.That(next.TakeWords()).IsNull();
        await Assert.That(next.Unsure.Flush()).IsTrue();
        var third = phone.Again();
        await third.StartAsync();
        await Assert.That(third.TakeWords()).IsNull();
        await Assert.That(third.Session!.Tags.MayTurnUp).IsNotNull();
        await Assert.That(next.Session!.Tags.MayTurnUp!).StartsWith("It is not known whether a tag was created at ").And.EndsWith("before the app was closed. Look at Releases first.");
        await Assert.That(wire.Written).HasSingleItem();
        never.TrySetCanceled();
    }

    /// <summary>While one is out, a read of the tags that is about an earlier one stores both: whichever way the app ends, the next start says it.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task What_is_out_stays_stored(bool turnsUp)
    {
        var never = new TaskCompletionSource();
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone);
        await Page(phone).ConfirmAsync(Yes);
        await Assert.That(phone.App.TakeWords()).IsNotNull();
        wire.Until = never.Task;
        var out_ = new TaskCompletionSource();
        var tags = Tags(phone);
        tags.Changed += () => _ = tags.IsAnyOut && out_.TrySetResult();
        var sending = OtherAsync(phone);
        await out_.Task.WaitAsync(TimeSpan.FromSeconds(30));
        wire.Rewrite = turnsUp ? static (path, text) => WithTag(path, text, "v2.8.1", Tip) : null;
        await Releases(phone).RefreshAsync();
        await Assert.That(Tags(phone).MayTurnUp is null).IsEqualTo(turnsUp);
        await Assert.That(sending.IsCompleted).IsFalse();
        await Assert.That(phone.App.Unsure.Flush()).IsTrue();
        // The file as Android would leave it, when it stops the app now.
        var stored = new UnsureChanges(Path.Combine(phone.Folder, "changes"), phone.Keys, isOn: true);
        await stored.LoadAsync();
        var saved = phone.App.Session!.Saved;
        var (_, state) = stored.TagsOf(saved.Organisation, saved.UserId, saved.ProjectId).Single();
        await Assert.That((state.State.Split(';').Length, state.IsSaid)).IsEqualTo((turnsUp ? 1 : 2, false));

        var next = phone.Again();

        // Really stopped: its own last write is not in the way of the next one's.
        await sending;
        await next.StartAsync();
        await Assert.That(next.TakeWords()!.Split("It is not known whether a tag was created").Length - 1).IsEqualTo(turnsUp ? 1 : 2);
        never.TrySetCanceled();
    }

    /// <summary>Only what the team profile has is named, each with the scope it needs, in Settings, for a new token and in the check of the token.</summary>
    [Test]
    [Arguments(true, true)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task Each_says_its_own_scope(bool deploys, bool tags)
    {
        using var phone = await OpenAsync(new Wire(), With(profile => new[] { deploys ? null : "deployments", tags ? null : "versioning" }.OfType<string>().ToList().ForEach(p => profile.AsObject().Remove(p))), isRead: false);
        var needs = StartNeeds.Of(phone.App.Session);
        await Assert.That(needs).IsEqualTo(new StartNeeds(deploys, tags));
        await Assert.That((needs.Under(InventedApp.Android).Contains("Deployments tab", StringComparison.Ordinal), needs.Under(InventedApp.Android).Contains("ag the next version", StringComparison.Ordinal))).IsEqualTo((deploys, tags));
        string[] scopes = [.. deploys ? [WriteScopes.Build] : Array.Empty<string>(), .. tags ? [WriteScopes.Code] : Array.Empty<string>()];
        await Assert.That(needs.Boxes.Select(b => b.Scope)).IsEquivalentTo(scopes);
        await Assert.That(needs.Boxes.Where(b => b.Scope == WriteScopes.Code).All(b => b.For.Contains("push code", StringComparison.Ordinal) && b.For.Contains("still deploy", StringComparison.Ordinal) == deploys)).IsTrue();
        await Assert.That(needs.ForToken(false, true).Select(n => n.Scope)).IsEquivalentTo(scopes);
        await Assert.That(needs.ForToken(false, false)).IsEmpty();
        await Assert.That(needs.ForToken(true, true).Single(n => n.Scope == WriteScopes.Code).For.Contains("tag the next version", StringComparison.Ordinal)).IsEqualTo(tags);
        await Assert.That(needs.ForToken(true, false).Single().For).DoesNotContain("tag");
        await phone.App.CheckTokenAsync();
        var named = phone.App.Checking.Writes.Select(w => w.Name).ToList();
        await Assert.That((named.Contains("Start deployments"), named.Contains("Roll back a deployment"), named.Contains("Tag the next version"))).IsEqualTo((deploys, deploys, tags));
    }

    /// <summary>A profile with neither says so, and names no scope; without a connection it is not known, and both are named.</summary>
    [Test]
    public async Task With_neither_no_scope_is_named()
    {
        await Assert.That(new StartNeeds(false, false).Under(InventedApp.Android)).Contains("nothing to deploy");
        await Assert.That((new StartNeeds(false, false).Boxes.Count, new StartNeeds(false, false).ForToken(false, true).Count)).IsEqualTo((0, 0));
        await Assert.That(StartNeeds.Of(null)).IsEqualTo(new StartNeeds(true, true));
    }

    /// <summary>What the phone cannot store is not sent, whether it keeps the rest or not.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task What_cannot_be_stored_is_not_sent(bool remembers)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        phone.App.Set(s => s with { RememberLists = remembers });
        _ = await AskAsync(phone);
        phone.Keys.Made = () => throw new IOException("No room, invented.");
        await Page(phone).ConfirmAsync(Yes);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(Page(phone).Problem!).Contains("the phone could not store that a tag may be created");
        phone.Keys.Made = null;
    }

    /// <summary>One write at a time: beside a comment that is on its way no tag goes, and it says so.</summary>
    [Test]
    public async Task Beside_another_write_nothing_goes()
    {
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task };
        using var phone = await OpenAsync(wire);
        var comment = phone.App.Session!.Send.CommentOnWorkItemAsync(4101, "invented");
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        _ = await AskAsync(phone);
        await Page(phone).ConfirmAsync(Yes);
        await Assert.That(wire.Written.Single()).Contains("/comments?");
        await Assert.That(Page(phone).Problem!).Contains("a comment or a change is on its way");
        await Assert.That(IsStored(phone)).IsFalse();
        until.SetResult();
        await comment;
    }

    /// <summary>Off, as it is at first: nothing is offered, nothing goes, and the token check does not name it.</summary>
    [Test]
    public async Task Off_there_is_nothing_of_it()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, isOn: false);
        await Assert.That((Tags(phone).IsOn, Tags(phone).WhyNot)).IsEqualTo((false, "Start deployments is off in Settings."));
        phone.App.Navigation.Push(_next);
        await Page(phone).OpenAsync();
        await Assert.That(Page(phone).CanConfirm).IsFalse();
        await phone.App.CheckTokenAsync();
        await Assert.That(phone.App.Checking.Writes.Select(w => w.Name)).DoesNotContain("Tag the next version");
        await phone.App.TurnDeploymentsOnAsync(() => Task.FromResult(true));
        await Assert.That(phone.App.Checking.Writes.Select(w => w.Name)).Contains("Tag the next version");

        // A phone that lost its screen lock creates nothing.
        phone.HasScreenLock = false;
        await Assert.That(Tags(phone).WhyNot!).StartsWith("This phone has no screen lock");
        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>A version whose one before it is not tagged yet, and one that is tagged, are not offered.</summary>
    [Test]
    public async Task Only_what_comes_next_is_offered()
    {
        using var phone = await OpenAsync(new Wire());
        await Assert.That(Releases(phone).ToTag("next:2.8.1")).IsEqualTo(new TagWanted("v2.8.1", "release/2.8", Guid.Parse("5a3c1e00-0000-4000-8000-000000000501")));
        await Assert.That(Releases(phone).ToTag("next:2.9.0")!.Branch).IsEqualTo("main");
        await Assert.That(Releases(phone).ToTag("v2.8.0")).IsNull();
        await Assert.That(Releases(phone).ToTag("next:9.9.9")).IsNull();
        phone.App.Navigation.Push(new TagScreen("next:9.9.9"));
        var page = phone.App.Session!.Team!.Tag(new TagScreen("next:9.9.9"))!;
        await page.OpenAsync();
        await Assert.That((page.Question, page.CanConfirm)).IsEqualTo((null, false));
        await Assert.That(page.Problem!).Contains("not among those that can be tagged now");
    }

    /// <summary>Removing everything from the phone waits for a tag that is out, and says of it what is known.</summary>
    [Test]
    [Arguments("it answers", "Your last tag was created.")]
    [Arguments("it breaks", "The app did not hear whether your last tag was created. Look at the repository's tags in the browser.")]
    [Arguments("stopped", "The app did not hear whether your last tag was created. Look at the repository's tags in the browser.")]
    public async Task Disconnecting_waits_for_it(string how, string says)
    {
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task, Answer = how == "it breaks" ? _ => Wire.Answered(500) : null };
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone);
        var sent = Page(phone).ConfirmAsync(Yes);
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        phone.App.Disconnect();
        await Assert.That((phone.App.IsDisconnecting, phone.App.Settings.LeftUnheardIsTag)).IsEqualTo((true, true));
        if (how == "stopped")
        {
            var next = phone.Again();
            await next.StartAsync();
            await Assert.That(next.Connecting!.Reason!).Contains(says).And.DoesNotContain("deployment");
            await Assert.That((next.Settings.LeftUnheard, next.Settings.LeftUnheardIsTag, next.Settings.LeftUnheardIsRun)).IsEqualTo((true, true, false));
            until.TrySetCanceled();
            return;
        }

        until.SetResult();
        await sent;
        await Assert.That(phone.App.IsDisconnecting).IsFalse();
        await Assert.That(phone.App.Connecting!.Reason!).Contains(says);
        await Assert.That(phone.App.Settings.LeftUnheardIsTag).IsEqualTo(how == "it breaks");
    }

    private sealed class Later : TimeProvider
    {
        private readonly TimeProvider _of = System;

        public TimeSpan By { get; set; }

        public override DateTimeOffset GetUtcNow() => _of.GetUtcNow() + By;
    }
}
