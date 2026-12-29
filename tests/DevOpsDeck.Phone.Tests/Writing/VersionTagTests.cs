using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Requests;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>Tagging the next version, over the whole app without its screens; Android's question is the test's.</summary>
public sealed partial class VersionTagTests
{
    private const string Tip = "8a0b1c2d3e4f5061728394a5b6c7d8e9f0a1b2c3";
    private const string MainTip = "5d1e7a20b3c4d5e6f708192a3b4c5d6e7f8091a2";
    private const string Sent = "POST /fabrikam-sample/Sample%20Project/_apis/git/repositories/orders-api/refs?api-version=7.1 "
        + "[{\"name\":\"refs/tags/v2.8.1\",\"oldObjectId\":\"0000000000000000000000000000000000000000\",\"newObjectId\":\"" + Tip + "\"}]";

    private static readonly TagScreen _next = new("next:2.8.1");
    private static readonly string _profile = File.ReadAllText(Path.Combine(InventedPhone.Fixtures("default"), "team.profile.json"));

    /// <summary>Everything it does is said, its production is typed, and one ref goes: the shown commit under the profile's name.</summary>
    [Test]
    public async Task The_next_version_is_shown_confirmed_and_tagged_once()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        await Assert.That(Releases(phone).Groups!.SelectMany(g => g.Rows.Concat(g.Hotfixes)).Where(Releases(phone).CanTag).Select(r => (r.Key, r.Name, r.IsNext))).IsEquivalentTo(
            [("next:2.8.1", "v2.8.1", true), ("next:2.9.0", "v2.9.0", true)]);
        await Assert.That(Rows(phone).Single(r => r.Key == "next:2.7.2").Note).Contains("no new commits since v2.6.8");
        var question = await AskAsync(phone, isTyped: false);
        await Assert.That((question.Title, question.Repository, question.Branch)).IsEqualTo(("Create the tag v2.8.1?", "orders-api", "release/2.8"));
        await Assert.That((question.Commit.Id, question.Commit.Title, question.Commit.Author, question.Commit.ShortId)).IsEqualTo((Tip, "Hotfix: do not round a paid order again", "Robin Sample", "8a0b1c2d"));
        await Assert.That(question.At).IsNotNull();
        await Assert.That(question.BuildText).StartsWith("Build failed ").And.EndsWith("(orders-api CI)");
        await Assert.That(question.Starts).IsEqualTo("Pipelines that start on a new tag will start. v2.8.0 started orders-api Deploy and orders-api CI, which may deploy it to:");
        await Assert.That(question.Deploys.Select(d => d[..d.IndexOf(':', StringComparison.Ordinal)])).IsEquivalentTo(["orders-api · Test", "orders-api · Prod (production)", "orders-api · Demo", "orders-api docs · Test"]);
        await Assert.That(question.Warnings.Single()).StartsWith("Build failed ").And.EndsWith(": the tag is created all the same.");
        await Assert.That(TagQuestion.NoWayBack).IsEqualTo("The app cannot take a tag back. It is removed in the browser, and what it started goes on.");
        await Assert.That(question.Production).IsEqualTo("This may deploy to Prod. Asked because v2.8.0's pipelines may deploy it there.");
        await Assert.That((question.PromptTitle, question.PromptText)).IsEqualTo(("Create the tag v2.8.1", "orders-api, 8a0b1c2d of release/2.8, may deploy to Prod"));
        await Assert.That(question.Names.Select(n => n.Name)).IsEquivalentTo(["Prod"]);
        await Assert.That(wire.Written).IsEmpty();

        question.Names[0].Typed = "Prod";
        var asked = 0;
        await Page(phone).ConfirmAsync(q =>
        {
            asked++;
            return Task.FromResult(q == question);
        });
        await Assert.That(asked).IsEqualTo(1);
        await Assert.That(wire.Written).IsEquivalentTo([Sent]);
        await Assert.That(phone.App.Navigation.Stack.Any(s => s is TagScreen)).IsFalse();
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Created the tag v2.8.1 on 8a0b1c2d. A tag is removed in the browser.");
        await Assert.That((Tags(phone).IsBusy, Tags(phone).MayTurnUp, IsStored(phone))).IsEqualTo((false, null, false));

        // The Releases tab reads it by itself when it is shown again, and the version after it is next.
        await Releases(phone).OpenAsync();
        await Assert.That(Releases(phone).Find("v2.8.1")!.Tag!.CommitId).IsEqualTo(Tip);
        await Assert.That(Releases(phone).Find("next:2.8.2")).IsNotNull();

        // Its branch has nothing since, so that one is no tag to make.
        var after = Rows(phone).Single(r => r.Key == "next:2.8.2");
        await Assert.That((after.Note, Releases(phone).CanTag(after))).IsEqualTo(("Next · release/2.8, no new commits since v2.8.1", false));
    }

    /// <summary>The branches are read for it only while it can be tagged; when they cannot be, it is offered and the question looks for itself.</summary>
    [Test]
    public async Task A_branch_without_new_commits_is_not_offered()
    {
        var wire = new Wire { Rewrite = static (path, text) => WithTag(path, text, "v2.7.9", Tip) };
        using var phone = await OpenAsync(wire, isOn: false);
        await Assert.That(wire.Read.Any(p => p.Contains("filter=heads", StringComparison.Ordinal))).IsFalse();
        await Assert.That(Rows(phone).Single(r => r.Key == "next:2.8.1").Note).IsEqualTo("Next · release/2.8 since v2.8.0, not tagged yet");

        // Turned on after they were read: they are read with their branches as soon as the tab is shown.
        await phone.App.TurnDeploymentsOnAsync(() => Task.FromResult(true));
        await Releases(phone).OpenAsync();
        await Assert.That(wire.Read.Count(p => p.Contains("filter=heads", StringComparison.Ordinal))).IsEqualTo(1);
        var row = Rows(phone).Single(r => r.Key == "next:2.8.1");
        await Assert.That((row.Note, Releases(phone).CanTag(row), Releases(phone).ToTag(row.Key))).IsEqualTo(("Next · release/2.8, no new commits since v2.7.9", false, null));

        wire.OnRead = ("filter=heads", () => Task.FromResult(Wire.Answered(500)));
        await Releases(phone).RefreshAsync();
        await Assert.That((Releases(phone).Versions.Trouble, Releases(phone).CanTag(Rows(phone).Single(r => r.Key == "next:2.8.1")))).IsEqualTo((null, true));
    }

    /// <summary>A build that was not found, or whose runs were not read, is a warning with its reason.</summary>
    [Test]
    [Arguments("its build", "No build of 8a0b1c2d on release/2.8 was found: the tag is created all the same.")]
    [Arguments("the builds cannot be read", "It is not known whether 8a0b1c2d was built: the runs could not be read. ")]
    public async Task A_build_that_is_not_known_is_a_warning(string what, string says)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        Change(wire, what);
        var warning = (await AskAsync(phone)).Warnings[0];
        await Assert.That(warning).StartsWith(says);
        await Assert.That(warning.Length > says.Length).IsEqualTo(what == "the builds cannot be read");
    }

    /// <summary>The branch and the tags are the very last reads: what changed after they were read the first time, while the rest was, sends nothing.</summary>
    [Test]
    [Arguments("the branch moved", "release/2.8 has moved: its newest commit is 5d1e7a20 now, not 8a0b1c2d.")]
    [Arguments("the branch is gone", "There is no branch release/2.8.")]
    [Arguments("the tag is there", "v2.8.1 exists already, on bbbbbbbb.")]
    [Arguments("a later version is there", "is not the version that comes next")]
    [Arguments("its commit has a version", "There are no new commits on release/2.8 since v2.7.9")]
    [Arguments("the tags cannot be read", "what was shown could not be read again.")]
    [Arguments("the branches cannot be read", "what was shown could not be read again.")]
    [Arguments("back", VersionTags.ClosedWords)]
    [Arguments("nothing", null)]
    public async Task What_changed_during_the_last_look_sends_nothing(string what, string? says)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        wire.Clear();
        var question = await AskAsync(phone);
        var asked = wire.Read.Count;
        wire.Clear();
        var (reached, goOn) = (new TaskCompletionSource(), new TaskCompletionSource());

        // What runs there is the last of the look before.
        wire.Rewrite = (path, text) =>
        {
            if (path.Contains("tagFilters=", StringComparison.Ordinal))
            {
                wire.Rewrite = null;
                if (what == "back")
                {
                    wire.Hold = late =>
                    {
                        if (!late.Contains("/refs?", StringComparison.Ordinal))
                        {
                            return Task.CompletedTask;
                        }

                        reached.TrySetResult();
                        return goOn.Task;
                    };
                }
                else if (what != "nothing")
                {
                    Change(wire, what);
                }
            }

            return text;
        };
        var sent = Page(phone).ConfirmAsync(Yes);
        if (what == "back")
        {
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Interrupt(phone, question, "back");
            goOn.SetResult();
            await sent;
            await Assert.That(phone.App.TakeWords()).IsEqualTo($"v2.8.1: {says}");
        }
        else if (says is not null)
        {
            await sent;
            await Assert.That(Page(phone).Problem!).StartsWith("Nothing was created: ").And.Contains(says);
        }
        else
        {
            await sent;
            await Assert.That((asked, wire.Read.Count(p => !p.Contains("/refs?", StringComparison.Ordinal)))).IsEqualTo((19, 17));
            await Assert.That(wire.Read.TakeLast(2).All(p => p.Contains("/refs?", StringComparison.Ordinal))).IsTrue();
        }

        await Assert.That((wire.Written.Count, Tags(phone).IsBusy, IsStored(phone))).IsEqualTo((says is null ? 1 : 0, false, false));
    }

    /// <summary>What was read before a tag without an answer has to be read again, and the screen has the button for it.</summary>
    [Test]
    public async Task A_question_of_before_is_read_again_where_it_stands()
    {
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone);
        await Assert.That(Page(phone).CanReadAgain).IsFalse();
        await OtherAsync(phone);
        await Assert.That((Page(phone).CanConfirm, Page(phone).CanReadAgain, Page(phone).WhyNot)).IsEqualTo((false, true, "The tags have to be read again first. Tap Read again."));
        await Page(phone).RefreshAsync();
        await Assert.That((Page(phone).CanReadAgain, Page(phone).WhyNot)).IsEqualTo((false, null));
        await Assert.That(Page(phone).Question!.Warnings[0]).StartsWith("It is not known whether v2.9.0 was created at ");
    }

    /// <summary>No question is asked while a name is missing, whatever else is there.</summary>
    [Test]
    [Arguments("")]
    [Arguments("prod")]
    [Arguments("Prod.")]
    [Arguments("Demo")]
    public async Task Another_name_asks_nothing(string typed)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var question = await AskAsync(phone, isTyped: false);
        question.Names[0].Typed = typed;
        await Assert.That((question.IsReady, Page(phone).CanConfirm)).IsEqualTo((false, false));
        await Page(phone).ConfirmAsync(NotAsked);
        await Tags(phone).ConfirmAsync(question, NotAsked);
        await Assert.That((wire.Written.Count, question.Problem)).IsEqualTo((0, null));
    }

    /// <summary>Pulled down, or not to be read again: what stands there is not of now, so it cannot be confirmed.</summary>
    [Test]
    public async Task While_it_is_read_again_it_cannot_be_confirmed()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var question = await AskAsync(phone);
        await Assert.That(Page(phone).CanConfirm).IsTrue();
        var goOn = new TaskCompletionSource();
        wire.OnRead = ("filter=tags", async () =>
        {
            await goOn.Task;
            return Wire.Answered(500);
        }
        );
        var read = Page(phone).RefreshAsync();
        await Assert.That((Page(phone).Question, Page(phone).CanConfirm, Page(phone).WhyNot)).IsEqualTo((question, false, "What is there now is being read."));
        await Page(phone).ConfirmAsync(NotAsked);
        goOn.SetResult();
        await read;
        await Assert.That((Page(phone).CanConfirm, Page(phone).WhyNot)).IsEqualTo((false, "It could not be read again."));
        await Page(phone).ConfirmAsync(NotAsked);
        await Assert.That((wire.Written.Count, question.Problem)).IsEqualTo((0, null));
    }

    /// <summary>With what a tag starts not known, every production of the profile is typed, and every environment that may be one.</summary>
    [Test]
    [Arguments("the earlier runs cannot be read")]
    [Arguments("an earlier tag started nothing that deploys")]
    [Arguments("production is no target of tags")]
    [Arguments("none is marked")]
    [Arguments("none is marked, and none is a target of tags")]
    public async Task What_is_not_known_is_typed(string how)
    {
        var wire = new Wire();
        if (how is "the earlier runs cannot be read" or "none is marked, and none is a target of tags")
        {
            wire.OnRead = ("branchName=refs%2Ftags%2F", () => Task.FromResult(Wire.Answered(500)));
        }
        else if (how != "none is marked")
        {
            // Nothing that is known to deploy.
            wire.Rewrite = static (path, text) => path.Contains("branchName=refs%2Ftags%2F", StringComparison.Ordinal) ? OnlyChecked(text) : text;
        }

        using var phone = await OpenAsync(wire, With(profile =>
        {
            if (how.StartsWith("none is marked", StringComparison.Ordinal))
            {
                profile["environments"]!.AsArray().ToList().ForEach(e => e!.AsObject().Remove("production"));
            }

            if (how.Contains("target of tags", StringComparison.Ordinal))
            {
                profile["deployments"]!["targets"]!.AsArray().Where(t => (string?)t!["environment"] == "Prod" || how != "production is no target of tags").ToList().ForEach(t => t!["source"] = "branch");
            }
        }));
        var question = await AskAsync(phone, isTyped: false);
        await Assert.That(question.Names.Select(n => n.Name)).IsEquivalentTo((string[])(how.StartsWith("none", StringComparison.Ordinal) ? ["Test", "Prod", "Demo"] : ["Prod"]));
        await Assert.That(question.IsReady).IsFalse();
        if (how == "none is marked")
        {
            await Assert.That(question.Production!).Contains("The team profile does not say whether Test, Prod and Demo are production.");
            await Assert.That(question.Deploys.All(d => d.Contains(" (counts as production): runs ", StringComparison.Ordinal))).IsTrue();
        }
        else
        {
            await Assert.That(question.Starts).Contains("It is not known what it deploys.").Or.Contains("started none").Or.Contains("could not be read");
            await Assert.That(question.Production!).Contains("it is not known what it deploys");
        }

        await Page(phone).ConfirmAsync(NotAsked);
        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>Three earlier tags that were made of late and started nothing: there is nothing to type, it says why, and Android asks all the same.</summary>
    [Test]
    public async Task A_tag_that_starts_nothing_needs_no_name()
    {
        var wire = new Wire { Rewrite = static (path, text) => path.Contains("branchName=refs%2Ftags%2F", StringComparison.Ordinal) ? NoValues : text };
        using var phone = await OpenAsync(wire);
        var question = await AskAsync(phone, isTyped: false);
        await Assert.That((question.Names.Count, question.Production, question.IsReady)).IsEqualTo((0, null, true));
        await Assert.That(question.Warnings[^1]).EndsWith("started nothing, so no name is asked for.");
        await Assert.That(question.Starts).EndsWith("By the profile it may be:");
        await Assert.That(question.Deploys.Where(d => d.Contains("(production)", StringComparison.Ordinal)).Select(d => d[..d.IndexOf(':', StringComparison.Ordinal)])).IsEquivalentTo(["orders-api · Prod (production)"]);
        await Assert.That(question.PromptText).IsEqualTo("orders-api, 8a0b1c2d of release/2.8");
        var asked = 0;
        await Page(phone).ConfirmAsync(_ => Task.FromResult(++asked == 0));
        await Assert.That((asked, wire.Written.Count)).IsEqualTo((1, 0));
        await Page(phone).ConfirmAsync(Yes);
        await Assert.That(wire.Written).IsEquivalentTo([Sent]);
    }

    /// <summary>What can never be tagged from here says why, and has no button.</summary>
    [Test]
    [Arguments("the tag is there", "v2.8.1 exists already, on bbbbbbbb.")]
    [Arguments("the tag is there in capitals", "V2.8.1 exists already, on bbbbbbbb.")]
    [Arguments("a later version is there", "v2.8.1 is not the version that comes next on release/2.8 any more.")]
    [Arguments("its commit has a version", "There are no new commits on release/2.8 since v2.7.9, so there is nothing to tag.")]
    [Arguments("the branch is gone", "There is no branch release/2.8.")]
    [Arguments("the commit is not told", "Azure DevOps did not say what the newest commit of release/2.8 is.")]
    [Arguments("what runs there cannot be read", "What v2.8.1 would take the place of is not known.")]
    [Arguments("more tags than are read", "The repository has more tags than the app reads, so it is not known that v2.8.1 is next.")]
    public async Task What_cannot_be_tagged_says_why(string what, string says)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        Change(wire, what);
        phone.App.Navigation.Push(_next);
        await Page(phone).OpenAsync();
        await Assert.That((Page(phone).Question, Page(phone).CanConfirm)).IsEqualTo((null, false));
        await Assert.That(Page(phone).Problem!).StartsWith(says);
        await Assert.That((Page(phone).Title, Releases(phone).Versions.IsOutdated)).IsEqualTo(("Tag v2.8.1", true));

        // Where reading it again would ask for the same, the way on is Releases.
        var isOver = what is not ("the branch is gone" or "the commit is not told" or "what runs there cannot be read");
        await Assert.That((Page(phone).IsOver, Page(phone).CanReadAgain)).IsEqualTo((isOver, !isOver));
        await Page(phone).ConfirmAsync(NotAsked);
        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>Between the question and the send: nothing goes, it says why, and what is there now is another question with its names to type anew.</summary>
    [Test]
    [Arguments("the tag is there", "v2.8.1 exists already, on bbbbbbbb.")]
    [Arguments("the tag is there in capitals", "V2.8.1 exists already, on bbbbbbbb.")]
    [Arguments("a later version is there", "is not the version that comes next")]
    [Arguments("its commit has a version", "There are no new commits on release/2.8 since v2.7.9")]
    [Arguments("the branch is gone", "There is no branch release/2.8.")]
    [Arguments("the branch moved", "release/2.8 has moved: its newest commit is 5d1e7a20 now, not 8a0b1c2d.")]
    [Arguments("the commit's words", "The commit 8a0b1c2d is not as it was shown.")]
    [Arguments("its build", "The build of 8a0b1c2d is not as it was shown.")]
    [Arguments("what the earlier tag started", "What v2.8.1 starts, or what runs there, is not as it was shown.")]
    [Arguments("another pipeline of the earlier tag", "What v2.8.1 starts, or what runs there, is not as it was shown.")]
    [Arguments("what runs there", "What v2.8.1 starts, or what runs there, is not as it was shown.")]
    [Arguments("another tag on the commit", "What v2.8.1 starts, or what runs there, is not as it was shown.")]
    [Arguments("the tags cannot be read", "what was shown could not be read again.")]
    [Arguments("the branches cannot be read", "what was shown could not be read again.")]
    [Arguments("the commits cannot be read", "what was shown could not be read again.")]
    [Arguments("the builds cannot be read", "is not as it was shown.")]
    [Arguments("what runs there cannot be read", "What v2.8.1 would take the place of is not known.")]
    public async Task What_changed_since_it_was_shown_sends_nothing(string what, string says)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var question = await AskAsync(phone);
        Change(wire, what);
        await Page(phone).ConfirmAsync(Yes);
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(_next);
        await Until(phone, () => !Page(phone).Read.IsReading);
        await Assert.That(Page(phone).Problem!).StartsWith("Nothing was created: ").And.Contains(says);
        await Assert.That((Tags(phone).IsBusy, IsStored(phone))).IsEqualTo((false, false));

        // What could be read is another question, or none; after a read that failed it is the same one.
        await Assert.That(Page(phone).Question == question).IsEqualTo(what is "the tags cannot be read" or "the branches cannot be read" or "the commits cannot be read");
        if (Page(phone).Question is { } now && now != question)
        {
            await Assert.That((now.Names.Count(n => n.IsRight), now.IsReady)).IsEqualTo((0, now.Names.Count == 0));
        }

        // As soon as it can be read, and is typed, it goes with what is there.
        if (what is "the branch moved")
        {
            Page(phone).Question!.Names[0].Typed = "Prod";
            await Page(phone).ConfirmAsync(Yes);
            await Assert.That(wire.Written.Single()).Contains(MainTip);
        }
    }

    /// <summary>A yes that comes after the app was left, locked, sent elsewhere or turned off is nobody's.</summary>
    [Test]
    [Arguments("left")]
    [Arguments("locked")]
    [Arguments("back")]
    [Arguments("link")]
    [Arguments("disconnected")]
    [Arguments("profile")]
    [Arguments("no profile")]
    [Arguments("switch")]
    [Arguments("name")]
    public async Task A_late_yes_sends_nothing(string how)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        phone.App.Set(s => s with { AskFingerprint = how == "locked" });
        var tags = Tags(phone);
        var question = await AskAsync(phone);
        await Page(phone).ConfirmAsync(_ =>
        {
            Interrupt(phone, question, how);
            return Task.FromResult(true);
        });
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That(tags.IsBusy).IsFalse();
        if (how == "left")
        {
            await Assert.That(question.Problem).IsEqualTo("Nothing was created: the app was left while it asked who you are.");
        }
    }

    /// <summary>The same while it is looked at once more. What it says of a closed screen is said where the person is.</summary>
    [Test]
    [Arguments("left")]
    [Arguments("locked")]
    [Arguments("back")]
    [Arguments("link")]
    [Arguments("profile")]
    [Arguments("no profile")]
    [Arguments("switch")]
    public async Task Leaving_during_the_last_look_sends_nothing(string how)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        phone.App.Set(s => s with { AskFingerprint = how == "locked" });
        var tags = Tags(phone);
        var question = await AskAsync(phone);
        var (reached, goOn) = (new TaskCompletionSource(), new TaskCompletionSource());
        var read = new System.Collections.Concurrent.ConcurrentQueue<string>();
        wire.Hold = path =>
        {
            read.Enqueue(path);
            reached.TrySetResult();
            return goOn.Task;
        };
        var sent = Page(phone).ConfirmAsync(Yes);
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That((tags.IsSending(question), tags.IsOut(question))).IsEqualTo((true, false));
        Interrupt(phone, question, how);
        goOn.SetResult();
        await sent;
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That((tags.IsBusy, IsStored(phone))).IsEqualTo((false, false));
        if (how == "back")
        {
            // The rest of what was still to be looked at is given up.
            await Assert.That(read.Count).IsEqualTo(1);
        }

        if (how is "back" or "link")
        {
            await Assert.That(phone.App.TakeWords()).IsEqualTo($"v2.8.1: {VersionTags.ClosedWords}");
        }
        else if (how == "left")
        {
            await Assert.That(question.Problem).IsEqualTo(TagPermission.GoneWords);
        }
    }

    /// <summary>Once it has gone out nothing takes it back, and closing the screen does not say so either.</summary>
    [Test]
    [Arguments("back")]
    [Arguments("link")]
    [Arguments("left")]
    [Arguments("switch")]
    public async Task Leaving_after_it_went_out_stops_nothing(string how)
    {
        var until = new TaskCompletionSource();
        var wire = new Wire { Until = until.Task };
        using var phone = await OpenAsync(wire);
        var question = await AskAsync(phone);
        var sent = Page(phone).ConfirmAsync(Yes);
        await wire.Arrived.WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That((Tags(phone).IsSending(question), Tags(phone).IsOut(question))).IsEqualTo((true, true));
        Interrupt(phone, question, how);
        if (how != "switch")
        {
            await Assert.That(Tags(phone).WhyNot).IsEqualTo("The tag v2.8.1 is being created. Closing the screen did not stop it.");
        }

        until.SetResult();
        await sent;
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(phone.App.TakeWords()).StartsWith("Created the tag v2.8.1");
    }

    /// <summary>Another profile while it is asked: the screen closes, with a word.</summary>
    [Test]
    [Arguments("profile")]
    [Arguments("no profile")]
    public async Task Another_profile_closes_the_question(string how)
    {
        using var phone = await OpenAsync(new Wire());
        _ = await AskAsync(phone);
        Interrupt(phone, null, how);
        await Assert.That(phone.App.Navigation.Stack.Any(s => s is TagScreen)).IsFalse();
        await Assert.That(phone.App.TakeWords()).IsEqualTo("The team profile was replaced, so the tag you were looking at was closed.");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_question_of_the_phone_that_fails_sends_nothing(bool throws)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var question = await AskAsync(phone);
        await Page(phone).ConfirmAsync(_ => throws ? throw new InvalidOperationException("invented") : Task.FromResult(false));
        await Assert.That(wire.Written).IsEmpty();
        await Assert.That((question.Problem, question.Names[0].Typed)).IsEqualTo(("Nothing was created: the phone did not say who you are.", "Prod"));
        await Page(phone).ConfirmAsync(Yes);
        await Assert.That(wire.Written).HasSingleItem();
    }

    /// <summary>Every tap twice: one question, one tag.</summary>
    [Test]
    public async Task A_double_tap_creates_one_tag()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var question = await AskAsync(phone);
        var page = Page(phone);
        var known = new TaskCompletionSource<bool>();
        var asked = 0;
        var first = page.ConfirmAsync(Prompt);
        await Assert.That(page.ConfirmAsync(Prompt).IsCompleted).IsTrue();
        await Assert.That(Tags(phone).ConfirmAsync(question, Prompt).IsCompleted).IsTrue();
        await Assert.That(question.Problem).IsNull();
        known.SetResult(true);
        await Tags(phone).ConfirmAsync(question, Prompt);
        await first;

        // The same question once more finds the tag.
        await Tags(phone).ConfirmAsync(question, _ => Task.FromResult(true));
        await Assert.That((asked, wire.Written.Count)).IsEqualTo((1, 1));
        await Assert.That(question.Problem!).Contains("v2.8.1 exists already");

        Task<bool> Prompt(TagQuestion q)
        {
            asked++;
            return known.Task;
        }
    }

    /// <summary>Android's yes is for the one repository, name and commit that were shown, once: nothing else goes with it, whoever asks.</summary>
    [Test]
    public async Task A_yes_is_for_one_tag()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var plan = (await AskAsync(phone)).Plan;
        var send = phone.App.Session!.Send;
        foreach (var (repository, name, commit) in new[] { ("web", "v2.8.1", Tip), ("orders-api", "v2.8.2", Tip), ("orders-api", "v2.8.1", MainTip) })
        {
            await Assert.That(await send.CreateTagAsync(new TagPermission(repository, name, commit, TimeProvider.System), plan) is SendResult { Outcome: SendOutcome.NotSent }).IsTrue();
        }

        var ended = new TagPermission("orders-api", "v2.8.1", Tip, TimeProvider.System);
        ended.End();
        await Assert.That(await send.CreateTagAsync(ended, plan) is SendResult { Outcome: SendOutcome.NotSent }).IsTrue();
        await Assert.That(wire.Written).IsEmpty();
        var once = new TagPermission("orders-api", "v2.8.1", Tip, TimeProvider.System);
        await Assert.That(await send.CreateTagAsync(once, plan) is SendResult { Outcome: SendOutcome.Sent }).IsTrue();
        await Assert.That(await send.CreateTagAsync(once, plan) is SendResult { Outcome: SendOutcome.NotSent }).IsTrue();
        await Assert.That(wire.Written).IsEquivalentTo([Sent]);
    }

    /// <summary>Opening, coming back, reading again and a restart create nothing, and the question does not come back.</summary>
    [Test]
    public async Task Nothing_but_the_tap_sends()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        _ = await AskAsync(phone);
        phone.App.Left();
        phone.App.Returned();
        await Page(phone).RefreshAsync();
        await Releases(phone).RefreshAsync();
        var saved = phone.App.Navigation.Save();
        await Assert.That(saved).DoesNotContain("2.8.1");
        var next = phone.Again();
        await next.StartAsync();
        next.Navigation.Restore(saved);
        await Assert.That(next.Navigation.Stack.Any(s => s is TagScreen)).IsFalse();
        await Assert.That(wire.Written).IsEmpty();
    }

    private const string NoValues = """{"count":0,"value":[]}""";

    private static void Interrupt(InventedApp phone, TagQuestion? question, string how)
    {
        switch (how)
        {
            case "left":
                phone.App.Left();
                phone.App.Returned();
                break;
            case "locked":
                phone.App.Left();
                phone.Wait(600);
                phone.App.Returned();
                break;
            case "back":
                phone.App.Back();
                break;
            case "link":
                phone.App.Navigation.Arrive(new WorkItemScreen(4101), startsApp: false);
                break;
            case "disconnected":
                phone.App.Disconnect();
                break;
            case "profile":
                phone.App.Profiles.Choose("team.json", Encoding.UTF8.GetBytes(_profile.Replace("\"Hotfix\"", "\"Hurry\"", StringComparison.Ordinal)));
                break;
            case "no profile":
                phone.App.Profiles.Remove(phone.App.Session!.Saved.ProjectId);
                break;
            case "switch":
                phone.App.TurnDeploymentsOff();
                break;
            case "name":
                question!.Names[0].Typed = "Pro";
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(how), how, null);
        }
    }

    private static void Change(Wire wire, string what)
    {
        var other = new string('b', 40);
        switch (what)
        {
            case "the tag is there":
                wire.Rewrite = (path, text) => WithTag(path, text, "v2.8.1", other);
                break;
            case "the tag is there in capitals":
                wire.Rewrite = (path, text) => WithTag(path, text, "V2.8.1", other);
                break;
            case "a later version is there":
                wire.Rewrite = (path, text) => WithTag(path, text, "v2.8.4", other);
                break;
            case "another tag on the commit":
                wire.Rewrite = (path, text) => WithTag(path, text, "nightly", Tip);
                break;
            case "its commit has a version":
                wire.Rewrite = (path, text) => WithTag(path, text, "v2.7.9", Tip);
                break;
            case "the branch is gone":
                wire.Rewrite = static (path, text) => path.Contains("filter=heads", StringComparison.Ordinal) ? text.Replace("refs/heads/release/2.8", "refs/heads/release/9.9", StringComparison.Ordinal) : text;
                break;
            case "the branch moved":
                wire.Rewrite = static (path, text) => path.Contains("filter=heads", StringComparison.Ordinal) ? text.Replace(Tip, MainTip, StringComparison.Ordinal) : text;
                break;
            case "the commit is not told":
                wire.Rewrite = static (path, text) => path.Contains("/commits?", StringComparison.Ordinal) ? NoValues : text;
                break;
            case "the commit's words":
                wire.Rewrite = static (path, text) => path.Contains("/commits?", StringComparison.Ordinal) ? text.Replace("do not round a paid order again", "another text", StringComparison.Ordinal) : text;
                break;
            case "its build":
                wire.Rewrite = static (path, text) => path.Contains("branchName=refs%2Fheads%2F", StringComparison.Ordinal) ? NoValues : text;
                break;
            case "what the earlier tag started":
                wire.Rewrite = static (path, text) => path.Contains("branchName=refs%2Ftags%2F", StringComparison.Ordinal) ? NoValues : text;
                break;
            case "another pipeline of the earlier tag":
                wire.Rewrite = static (path, text) => path.Contains("branchName=refs%2Ftags%2F", StringComparison.Ordinal) ? Without(text, 41) : text;
                break;
            case "more tags than are read":
                wire.Rewrite = static (path, text) => !path.Contains("filter=tags", StringComparison.Ordinal) ? text
                    : new JsonObject { ["value"] = new JsonArray([.. Enumerable.Range(0, AzureDevOps.GitClient.MaxTags).Select(i => (JsonNode)new JsonObject { ["name"] = $"refs/tags/nightly-{i}", ["objectId"] = Tip })]) }.ToJsonString();
                break;
            case "what runs there":
                wire.Rewrite = static (path, text) => path.Contains("tagFilters=", StringComparison.Ordinal) ? text.Replace("refs/tags/v2.7.1", "refs/tags/v2.7.0", StringComparison.Ordinal) : text;
                break;
            case "the tags cannot be read":
                wire.OnRead = ("filter=tags", () => Task.FromResult(Wire.Answered(500)));
                break;
            case "the branches cannot be read":
                wire.OnRead = ("filter=heads", () => Task.FromResult(Wire.Answered(500)));
                break;
            case "the commits cannot be read":
                wire.OnRead = ("/commits?", () => Task.FromResult(Wire.Answered(500)));
                break;
            case "the builds cannot be read":
                wire.OnRead = ("branchName=refs%2Fheads%2F", () => Task.FromResult(Wire.Answered(500)));
                break;
            case "what runs there cannot be read":
                wire.OnRead = ("tagFilters=Prod", () => Task.FromResult(Wire.Answered(500)));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(what), what, null);
        }
    }

    // Of what a tag started, the runs of the pipelines that deploy nothing.
    private static string OnlyChecked(string text) => Without(text, 50, 51, 53, 54);

    private static string Without(string text, params int[] pipelines)
    {
        var read = JsonNode.Parse(text)!;
        var runs = read["value"]!.AsArray();
        runs.Where(r => pipelines.Contains((int)r!["definition"]!["id"]!)).ToList().ForEach(r => runs.Remove(r));
        return read.ToJsonString();
    }

    // The repository has one tag more, in every read of them that asks for it.
    private static string WithTag(string path, string text, string name, string commit)
    {
        var query = Uri.UnescapeDataString(path);
        const string Filter = "filter=tags/";
        if (query.IndexOf(Filter, StringComparison.Ordinal) is var at && (at < 0 || !name.StartsWith(query[(at + Filter.Length)..].Split('&')[0], StringComparison.Ordinal)))
        {
            return text;
        }

        var read = JsonNode.Parse(text)!;
        read["value"]!.AsArray().Add((JsonNode)new JsonObject { ["name"] = $"refs/tags/{name}", ["objectId"] = commit });
        return read.ToJsonString();
    }

    private static byte[] With(Action<JsonNode> change)
    {
        var profile = JsonNode.Parse(_profile, documentOptions: new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true })!;
        change(profile);
        return Encoding.UTF8.GetBytes(profile.ToJsonString());
    }

    private static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

    private static Task<bool> Yes(TagQuestion question) => Task.FromResult(true);

    private static Task<bool> NotAsked(TagQuestion question) => throw new InvalidOperationException("Android asked.");

    private static bool IsStored(InventedApp phone) => File.Exists(Path.Combine(phone.Folder, "changes"));

    private static async Task<InventedApp> OpenAsync(Wire wire, byte[]? profile = null, bool isOn = true, Func<PhoneEnvironment, PhoneEnvironment>? environment = null, bool isRead = true)
    {
        var phone = new InventedApp(startsConnected: true, network: wire.Around, environment: environment);
        await phone.App.StartAsync();
        phone.App.Profiles.Choose("team.json", profile ?? Encoding.UTF8.GetBytes(_profile));
        if (isOn)
        {
            await Assert.That(await phone.App.TurnDeploymentsOnAsync(() => Task.FromResult(true))).IsNull();
        }

        if (isRead)
        {
            await Releases(phone).OpenAsync();
        }

        return phone;
    }

    private static VersionTags Tags(InventedApp phone) => phone.App.Session!.Tags;

    private static ReleasesPage Releases(InventedApp phone) => phone.App.Session!.Team!.Releases!;

    private static TagPage Page(InventedApp phone) => phone.App.Session!.Team!.Tag(_next)!;

    private static IEnumerable<ReleaseRow> Rows(InventedApp phone) => Releases(phone).Groups!.SelectMany(g => g.Rows.Concat(g.Hotfixes));

    // The tag of another version, confirmed beside the one that is shown.
    private static async Task OtherAsync(InventedApp phone)
    {
        var other = phone.App.Session!.Team!.Tag(new TagScreen("next:2.9.0"))!;
        await other.OpenAsync();
        other.Question!.Names.ToList().ForEach(n => n.Typed = n.Name);
        await other.ConfirmAsync(Yes);
    }

    // Opens the question, as a tap on "Tag…" does, and types each name.
    private static async Task<TagQuestion> AskAsync(InventedApp phone, bool isTyped = true)
    {
        phone.App.Navigation.Push(_next);
        await Page(phone).OpenAsync();
        await Assert.That((Page(phone).Problem, Page(phone).WhyNot, Page(phone).Read.Trouble)).IsEqualTo((null, null, null));
        var question = Page(phone).Question!;
        if (isTyped)
        {
            question.Names.ToList().ForEach(n => n.Typed = n.Name);
        }

        return question;
    }

    private static async Task Until(InventedApp phone, Func<bool> isDone)
    {
        var done = new TaskCompletionSource();
        void Look()
        {
            if (isDone())
            {
                done.TrySetResult();
            }
        }

        var page = Page(phone);
        page.Changed += Look;
        Look();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(30));
        page.Changed -= Look;
    }
}
