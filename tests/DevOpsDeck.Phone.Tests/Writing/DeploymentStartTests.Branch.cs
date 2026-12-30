using System.Net;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>A branch, which goes at the commit that was shown or not at all.</summary>
public sealed partial class DeploymentStartTests
{
    private const string Repository = "5a3c1e00-0000-4000-8000-000000000501";
    private const string Main = "5d1e7a20b3c4d5e6f708192a3b4c5d6e7f8091a2";
    private const string Release28 = "8a0b1c2d3e4f5061728394a5b6c7d8e9f0a1b2c3";
    private const string HeadOfMain = Repository + "/refs?filter=heads%2Fmain&";

    private static readonly string _newer = new('b', 40);

    private static readonly string _trialBody = BodyOf("refs/heads/main", Main);

    /// <summary>Chosen, checked at its commit, asked about and started once with what was checked.</summary>
    [Test]
    public async Task A_branch_is_checked_asked_about_and_started_once()
    {
        var wire = new Wire { Answer = _ => Started(Main) };
        using var phone = await OpenAsync(wire);
        var page = await TrialAsync(phone);
        await Assert.That((page.WhatPick, page.Mode, page.What, page.WhyNot)).IsEqualTo((DeployPick.Branch, "Trial", "main", null));
        await Assert.That(page.WhatNote!).StartsWith("Round order totals per line\n5d1e7a2 · Noor Sample · ").And.EndsWith(" ago");
        await Assert.That(page.AllowedText).IsEqualTo("Only branches that the team profile allows for Trial.");
        await Assert.That(page.Facts.Select(f => $"{f.Label}: {f.Text}")).IsEquivalentTo(
        [
            $"Runs there now: {DeployWords.Runs(Deployments(phone).Targets.Single(t => t.Key == OnTest))}", "Also deploys: nothing else",
            $"Order: {DeployWords.NotCompared}", $"Pipeline file: {DeployWords.OwnFile}", "Parameters: environment = Trial", "Approval: asked in Azure DevOps if needed",
        ]);
        await page.CheckAsync();
        await Assert.That(wire.Checked).IsEquivalentTo([$"{Post(51)} {{\"previewRun\":true,{_trialBody[1..]}"]);

        var question = Starts(phone).Asking!;
        await Assert.That((question.Title, question.IsReady)).IsEqualTo(("Deploy main to Test?", true));
        await Assert.That(question.Puts.Select(p => $"{p.What} on {p.Environment.Name}")).IsEquivalentTo(["main on Test"]);
        await Assert.That(question.Facts[0]).IsEqualTo(new DeployFact("Commit", "Round order totals per line", page.WhatNote!.Split('\n')[1]));
        await Assert.That(question.Facts.Select(f => $"{f.Label}: {f.Text}")).Contains("Also deploys: nothing else").And.Contains($"Pipeline file: {DeployWords.OwnFile}").And.Contains("Mode: Trial");
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEquivalentTo([$"{Post(51)} {_trialBody}"]);
        await Assert.That(phone.App.TakeWords()).IsEqualTo("Started orders-api main to Test.");
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new RunScreen(Deployed));
    }

    /// <summary>The default branch first, then the newest commit; a part of the name finds it, and no request goes per branch.</summary>
    [Test]
    public async Task The_list_holds_what_the_mode_allows()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var page = await TrialAsync(phone);
        await Assert.That(page.RowsOf(DeployPick.Branch).Select(r => r.Key)).IsEquivalentTo(
            ["main", "feature/export-retry", "release/2.8", "feature/order-notes", "release/2.7", "feature/export-csv"]);
        await Assert.That(page.RowsOf(DeployPick.Branch)[0].Key).IsEqualTo("main");
        await Assert.That(page.RowsOf(DeployPick.Branch)[0].IsChosen).IsTrue();
        await Assert.That(page.RowsOf(DeployPick.Branch)[0].Note!).StartsWith("Round order totals per line\n").And.EndsWith(" ago · Noor Sample");
        wire.Clear();
        page.Find("EXPORT");
        await Assert.That(page.RowsOf(DeployPick.Branch).Select(r => r.Key).Order(StringComparer.Ordinal)).IsEquivalentTo(["feature/export-csv", "feature/export-retry"]);
        page.Find("nothing like it");
        await Assert.That((page.RowsOf(DeployPick.Branch).Count, page.CutOf(DeployPick.Branch))).IsEqualTo((0, "None of these branches has that in its name."));

        page.Find(string.Empty);
        page.Choose(DeployPick.Branch, "release/2.8");
        await Assert.That((page.What, page.WhyNot)).IsEqualTo(("release/2.8", null));
        await Assert.That(wire.Read).IsEmpty();
        await page.CheckAsync();
        await Assert.That(wire.Checked.Single()).EndsWith($"{{\"previewRun\":true,{BodyOf("refs/heads/release/2.8", Release28)[1..]}");
    }

    /// <summary>More than are read at once: that is said, and a whole name is read by itself, one that the mode allows alone.</summary>
    [Test]
    public async Task A_name_that_a_cut_list_does_not_hold_is_read_by_itself()
    {
        var wire = new Wire { Rewrite = static (path, text) => path.Contains("filter=heads%2Ffeature%2F&", StringComparison.Ordinal) ? Many(text) : text };
        using var phone = await OpenAsync(wire);
        var page = await TrialAsync(phone);
        await Assert.That(page.CutOf(DeployPick.Branch)!).StartsWith("There are more branches than the list holds.");

        // Too many to read each one's commit: that of the chosen one is.
        await Assert.That((page.What, page.WhyNot)).IsEqualTo(("main", null));
        await Assert.That(page.RowsOf(DeployPick.Branch).Any(r => r.Key == "feature/export-csv")).IsFalse();
        wire.Clear();
        page.Find("hotfix/other");
        wire.OnRead = ("filter=heads%2Ffeature%2Fnone&", static () => Task.FromResult(Json("""{"count":0,"value":[]}""")));
        page.Find("feature/none");
        await UntilAsync(page, () => page.CutOf(DeployPick.Branch) == "There is no branch feature/none in orders-api.", "that there is none");
        page.Find("feature/export-cs");
        page.Find("feature/export-csv");
        await Assert.That(page.CutOf(DeployPick.Branch)).IsEqualTo("Looking for feature/export-csv.");
        await UntilAsync(page, () => page.RowsOf(DeployPick.Branch).Any(r => r.Key == "feature/export-csv"), "the branch that was typed");
        await Assert.That(wire.Read.Count(r => r.Contains("/refs?", StringComparison.Ordinal))).IsEqualTo(2);
        page.Choose(DeployPick.Branch, "feature/export-csv");
        await Assert.That((page.What, page.WhyNot)).IsEqualTo(("feature/export-csv", null));
    }

    /// <summary>At Check it a branch that is not as it was shown is not checked; its new commit is shown and waits for another tap.</summary>
    [Test]
    [Arguments("moved", "Nothing was started. main has moved since it was read. Look at its latest commit and check again.")]
    [Arguments("deleted", "Nothing was started: there is no branch main any more.")]
    [Arguments("not read", "Nothing was started: main could not be read again. Azure DevOps had a problem on its side, so the branches could not be read.")]
    [Arguments("refused", "Nothing was started: main could not be read again. The token may not read the branches. It needs Code: Read")]
    public async Task What_changed_before_the_check_checks_nothing(string what, string says)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var page = await TrialAsync(phone);
        Turn(wire, what);
        await page.CheckAsync();
        await Assert.That(page.Problem!).StartsWith(says);
        await Assert.That((wire.Checked.Count, wire.Written.Count, Starts(phone).Asking)).IsEqualTo((0, 0, null));
        if (what == "moved")
        {
            await Assert.That((page.WhyNot, page.WhatNote!.Contains("\nbbbbbbb", StringComparison.Ordinal))).IsEqualTo((null, true));
            await page.CheckAsync();
            await Assert.That(wire.Checked.Single()).Contains($"\"version\":\"{_newer}\"");
            await Assert.That(Starts(phone).Asking).IsNotNull();
        }
        else if (what == "deleted")
        {
            await Assert.That(page.WhyNot).IsEqualTo("There is no branch main in orders-api.");
        }
    }

    /// <summary>Right before the send it is read once more, with the repository the pipeline builds.</summary>
    [Test]
    [Arguments("moved", "Nothing was started. main has moved since you checked it. Look at its latest commit and check again.")]
    [Arguments("deleted", "there is no branch main any more.")]
    [Arguments("not read", "main could not be read again just before the send.")]
    [Arguments("refused", "main could not be read again just before the send.")]
    [Arguments("elsewhere", "which is not in Azure Repos")]
    [Arguments("another project", "which is in another project")]
    [Arguments("no pipeline", "main could not be read again just before the send.")]
    public async Task What_changed_before_the_send_sends_nothing(string what, string says)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var page = await TrialAsync(phone);
        await page.CheckAsync();
        Turn(wire, what);
        await ConfirmAsync(phone);
        await Assert.That((wire.Written.Count, wire.Checked.Count)).IsEqualTo((0, 1));
        await Assert.That(page.Problem!).StartsWith("Nothing was ").And.Contains(says);
        await Assert.That(phone.App.Navigation.Top).IsEqualTo(new DeployScreen(DeployKind.Deploy, OnTest));
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "changes"))).IsFalse();
        if (what == "moved")
        {
            // The new commit is shown, and nothing goes on by itself. The screen is on top again, so it reads what runs there.
            await page.OpenAsync();
            await UntilAsync(page, () => page.WhatNote?.Contains("\nbbbbbbb", StringComparison.Ordinal) == true, "the newer commit");
            await Assert.That((page.WhyNot, Starts(phone).Asking, wire.Checked.Count)).IsEqualTo((null, null, 1));
        }
    }

    /// <summary>A profile that came in between ends the question, also one that no longer allows the branch.</summary>
    [Test]
    public async Task Another_profile_ends_the_question_of_a_branch()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var page = await TrialAsync(phone);
        await page.CheckAsync();
        var (starts, question) = (Starts(phone), Starts(phone).Asking!);
        phone.App.Profiles.Choose("team.json", With(p => (Mode(p, "Trial")["branches"], Mode(p, "Trial")["defaultBranch"]) = (new JsonArray("release/*"), null)));
        await starts.ConfirmAsync(question, NotAsked);
        await Assert.That((wire.Written.Count, Starts(phone).Asking)).IsEqualTo((0, null));
        await Assert.That(phone.App.Navigation.Stack.Any(s => s is DeployScreen or DeployAskScreen)).IsFalse();

        // It starts at no branch then: main is not allowed any more.
        var again = await PageAsync(phone, "Trial");
        await Assert.That((again.What, again.WhyNot)).IsEqualTo((null, "Pick the branch to deploy."));
        await Assert.That(again.RowsOf(DeployPick.Branch).Select(r => r.Key)).IsEquivalentTo(["release/2.8", "release/2.7"]);
    }

    /// <summary>A mode that always deploys one branch: there is nothing to choose, and it goes at the commit that is shown.</summary>
    [Test]
    public async Task A_modes_own_branch_is_shown_and_sent_with_its_commit()
    {
        var wire = new Wire { Answer = _ => Started(Main) };
        using var phone = await OpenAsync(wire, With(p => (Mode(p, "Trial")["ref"], Mode(p, "Trial")["branches"], Mode(p, "Trial")["defaultBranch"]) = ("refs/heads/main", null, null)));
        var page = await TrialAsync(phone);
        await Assert.That((page.WhatPick, page.What, page.AllowedText)).IsEqualTo((null, "main", null));
        await Assert.That(wire.Read.Where(r => r.Contains(Repository + "/refs?", StringComparison.Ordinal))).HasSingleItem();

        // Another one cannot be put in its place.
        page.Choose(DeployPick.Branch, "release/2.8");
        page.Choose(DeployPick.Version, "v2.8.0");
        await Assert.That(page.What).IsEqualTo("main");
        await page.CheckAsync();
        await Assert.That(wire.Checked.Single()).EndsWith(_trialBody[1..]);
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).IsEquivalentTo([$"{Post(51)} {_trialBody}"]);
    }

    /// <summary>Versions and branches each under their own name; one of the same name as the other is never taken for it.</summary>
    [Test]
    public async Task A_mode_with_both_tells_a_branch_from_a_version_of_its_name()
    {
        var wire = new Wire { Rewrite = static (path, text) => path.Contains("filter=heads/feature/", StringComparison.Ordinal) ? text.Replace("feature/export-csv", "v2.8.0", StringComparison.Ordinal) : text };
        using var phone = await OpenAsync(wire, With(p => (Mode(p, "Trial")["ref"], Mode(p, "Trial")["branches"], Mode(p, "Trial")["defaultBranch"]) = ("any", new JsonArray("*"), null)));

        // Every branch is one read, which the invented answers have by the start of a name alone.
        wire.OnRead = (Repository + "/refs?filter=heads%2F&", static async () => Json((await FixtureAsync("refs-feature.json")).Replace("feature/export-csv", "v2.8.0", StringComparison.Ordinal)));
        var page = await PageAsync(phone, "Trial");
        await UntilAsync(page, () => page.RowsOf(DeployPick.Branch).Count > 0, "the branches");
        await Assert.That((page.WhatPick, page.What, page.WhyNot)).IsEqualTo((DeployPick.Source, "v2.8.0", null));
        await Assert.That(page.RowsOf(DeployPick.Version)[0].IsChosen).IsTrue();
        await Assert.That(page.RowsOf(DeployPick.Branch).Any(r => r.IsChosen)).IsFalse();
        await page.CheckAsync();
        await Assert.That(Starts(phone).Asking!.Title).IsEqualTo("Deploy v2.8.0 to Test?");
        await Assert.That(wire.Checked[^1]).Contains("\"refName\":\"refs/tags/v2.8.0\"}").And.DoesNotContain("\"version\"");
        phone.App.Back();

        page.Choose(DeployPick.Branch, "v2.8.0");
        await Assert.That(page.RowsOf(DeployPick.Version).Any(r => r.IsChosen)).IsFalse();
        await Assert.That(page.RowsOf(DeployPick.Branch).Single(r => r.IsChosen).Key).IsEqualTo("v2.8.0");
        wire.OnRead = (Repository + "/refs?filter=heads%2Fv2.8.0", static async () => Json((await FixtureAsync("refs-feature-export-csv.json")).Replace("feature/export-csv", "v2.8.0", StringComparison.Ordinal)));
        await page.CheckAsync();
        await Assert.That(page.Problem).IsNull();
        await Assert.That(wire.Checked[^1]).Contains("\"refName\":\"refs/heads/v2.8.0\",\"version\":\"4b7d0c91e2f3a4b5c6d7e8f901a2b3c4d5e6f708\"}");

        // It is never asked about as if it was the version.
        var question = Starts(phone).Asking!;
        await Assert.That((question.Title, question.PromptTitle, question.Subject)).IsEqualTo(("Deploy branch v2.8.0 to Test?", "Deploy branch v2.8.0 to Test", "orders-api branch v2.8.0 to Test"));
        await Assert.That(question.Puts.Select(p => p.What)).IsEquivalentTo(["branch v2.8.0"]);
    }

    /// <summary>A branch is called one where its name is a version's, also one that has no tag; any other name says what it is by itself.</summary>
    [Test]
    [Arguments("v9.8.7", "branch v9.8.7")]
    [Arguments("V2.8.0", "branch V2.8.0")]
    [Arguments("release/2.8", "release/2.8")]
    [Arguments("main", "main")]
    public async Task A_branch_with_the_name_of_a_version_is_called_a_branch(string name, string called)
    {
        using var phone = await OpenAsync(new Wire());
        _ = await PageAsync(phone, "Release");
        var team = phone.App.Session!.Team!;
        await Assert.That(DeployWords.Called(new DeployBranch(name, Main), [new DeployVersion("v2.8.0", null, Main)], team.Connection.Profile)).IsEqualTo(called);
    }

    /// <summary>
    /// The versions that the phone kept are read when a mode that takes them is chosen after one that takes none: "being read" is
    /// only said while something is.
    /// </summary>
    [Test]
    public async Task Stored_versions_are_read_once_they_are_needed()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, With(static p =>
        {
            var modes = p["deployments"]!["deploy"]!["modes"]!.AsArray();
            _ = modes.Remove(Mode(p, "Release"));
            _ = modes.Remove(Mode(p, "Docs"));
        }));
        _ = await PageAsync(phone, null, OnProd);
        await phone.Again().StartAsync();
        wire.Clear();

        // Every mode to Test deploys a branch, so no version is read there.
        var page = await PageAsync(phone, null);
        await UntilAsync(page, () => page.WhyNot is null, "the branch");
        await Assert.That((page.What, phone.App.Session!.Team!.Releases!.Versions.IsStored)).IsEqualTo(("main", true));
        await Assert.That(wire.Read.Any(r => r.Contains("filter=tags", StringComparison.Ordinal))).IsFalse();
        page.Choose(DeployPick.Where, OnProd);
        await UntilAsync(page, () => page.WhyNot is null && page.Facts.Any(f => f.Label == "New in it") && page.Facts.All(f => f.Text != "Reading"), "the versions, and what is new in the newest");
        await Assert.That(page.What).IsEqualTo("v2.8.0");

        // Outdated: the app wrote a tag since. They are read once more, once.
        phone.App.Session!.Team!.Releases!.Versions.Outdate(null);
        wire.Clear();
        page.Choose(DeployPick.Where, OnTest);
        await Assert.That(wire.Read.Any(r => r.Contains("filter=tags", StringComparison.Ordinal))).IsFalse();
        page.Choose(DeployPick.Where, OnProd);
        await UntilAsync(page, () => phone.App.Session!.Team!.Releases!.Versions is { IsOutdated: false, IsReading: false }, "the versions again");
        await Assert.That(wire.Read.Count(r => r.Contains("filter=tags", StringComparison.Ordinal))).IsEqualTo(1);
    }

    /// <summary>What could not be read is not said to be on its way.</summary>
    [Test]
    public async Task What_is_new_is_not_reading_when_nothing_is_read()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        _ = await PageAsync(phone, "Release", OnProd);
        await phone.Again().StartAsync();
        wire.OnRead = ("filter=tags", static () => Task.FromResult(Wire.Answered(500)));
        var page = await PageAsync(phone, "Release", OnProd);
        page.Choose(DeployPick.Version, "v2.8.0");
        await Assert.That(page.Facts.Any(f => f.Label == "New in it")).IsTrue();
        await Assert.That(page.WhyNot).IsEqualTo("The versions could not be read. Pull down to read it again.");
        await Assert.That(page.Facts.Any(f => f.Text == "Reading")).IsFalse();
    }

    /// <summary>Another place starts at its mode's own branch: one that was chosen for the place before is not carried there. A version is.</summary>
    [Test]
    public async Task Another_place_starts_at_its_modes_own_branch()
    {
        using var phone = await OpenAsync(new Wire(), With(static p => (Mode(p, "Trial")["ref"], Mode(p, "Trial")["environments"]) = ("any", new JsonArray("Test", "Prod"))));
        var page = await TrialAsync(phone);
        page.Choose(DeployPick.Branch, "release/2.8");
        await Assert.That(page.What).IsEqualTo("release/2.8");
        page.Choose(DeployPick.Where, OnProd);
        page.Choose(DeployPick.Mode, "Trial");
        await Assert.That((page.What, page.RowsOf(DeployPick.Branch).Single(r => r.IsChosen).Key)).IsEqualTo(("main", "main"));

        page.Choose(DeployPick.Version, "v2.7.1");
        page.Choose(DeployPick.Where, OnTest);
        page.Choose(DeployPick.Mode, "Trial");
        await Assert.That(page.What).IsEqualTo("v2.7.1");
    }

    /// <summary>That one branch could not be read is not said of the next while that is being read.</summary>
    [Test]
    public async Task A_failure_is_said_of_its_own_branch_alone()
    {
        var wire = new Wire { Rewrite = static (path, text) => path.Contains("filter=heads%2Ffeature%2F&", StringComparison.Ordinal) ? Many(text) : text };
        using var phone = await OpenAsync(wire);
        var page = await TrialAsync(phone);
        wire.OnRead = ("filter=heads%2Frelease%2F2.8&", static () => Task.FromResult(Wire.Answered(500)));
        page.Choose(DeployPick.Branch, "release/2.8");
        await UntilAsync(page, () => page.WhyNot == "The latest commit of release/2.8 could not be read. Pull down to read it again.", "the failure");
        var answer = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        wire.OnRead = ("filter=heads%2Frelease%2F2.7&", () => answer.Task);
        page.Choose(DeployPick.Branch, "release/2.7");
        await Assert.That(page.WhyNot).IsEqualTo("The latest commit of release/2.7 is being read.");
        answer.SetResult(Wire.Answered(500));
        await UntilAsync(page, () => page.WhyNot == "The latest commit of release/2.7 could not be read. Pull down to read it again.", "its own failure");

        // Chosen again, the first one is read again.
        wire.OnRead = null;
        page.Choose(DeployPick.Branch, "release/2.8");
        await Assert.That(page.WhyNot).IsEqualTo("The latest commit of release/2.8 is being read.");
        await UntilAsync(page, () => page.WhyNot is null, "the first branch");
    }

    /// <summary>A hundred lines are drawn, so what is typed whole comes first: before the mode's own start, the newer ones and the higher versions.</summary>
    [Test]
    public async Task A_name_that_is_typed_whole_comes_first()
    {
        var wire = new Wire
        {
            Rewrite = static (path, text) => path.Contains("filter=heads%2Ffeature%2F&", StringComparison.Ordinal) ? Many(text)
                : path.Contains("filter=tags", StringComparison.Ordinal) ? text.Replace("v2.8.0", "v2.7.10", StringComparison.Ordinal) : text,
        };
        using var phone = await OpenAsync(wire, With(static p => (Mode(p, "Trial")["ref"], Mode(p, "Trial")["defaultBranch"]) = ("any", "feature/n10")));
        var page = await PageAsync(phone, "Trial");
        page.Find("feature/n1");
        var rows = page.RowsOf(DeployPick.Branch);
        await Assert.That(rows.Count).IsGreaterThan(100);
        await Assert.That((rows[0].Key, rows[1].Key)).IsEqualTo(("feature/n1", "feature/n10"));
        page.Find("v2.7.1");
        await Assert.That(page.RowsOf(DeployPick.Version).Select(r => r.Key).ToArray()).IsEquivalentTo(["v2.7.1", "v2.7.10"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    /// <summary>A profile that no longer allows the branch, before it is checked: the screen is closed, and what it still holds asks nothing.</summary>
    [Test]
    public async Task Another_profile_before_the_check_checks_nothing()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var page = await TrialAsync(phone);
        phone.App.Profiles.Choose("team.json", With(static p => (Mode(p, "Trial")["branches"], Mode(p, "Trial")["defaultBranch"]) = (new JsonArray("release/*"), null)));
        await page.CheckAsync();
        await Assert.That((wire.Checked.Count, wire.Written.Count, Starts(phone).Asking)).IsEqualTo((0, 0, null));
        await Assert.That(phone.App.Navigation.Stack.Any(s => s is DeployScreen)).IsFalse();
    }

    /// <summary>With a branch chosen, the versions beside it never read as none: they are being read, were not read, or have another name.</summary>
    [Test]
    public async Task Beside_a_branch_the_versions_say_why_there_are_none()
    {
        var answer = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var wire = new Wire { OnRead = ("filter=tags", () => answer.Task) };
        using var phone = await OpenAsync(wire, With(static p => Mode(p, "Trial")["ref"] = "any"));
        var screen = new DeployScreen(DeployKind.Deploy, OnTest);
        phone.App.Navigation.Push(screen);
        var page = phone.App.Session!.Team!.Deploy(screen)!;
        var opened = page.OpenAsync();
        await UntilAsync(page, () => page.CutOf(DeployPick.Version) == "The versions are being read.", "that the versions are being read");
        answer.SetResult(Wire.Answered(500));
        await opened;
        page.Choose(DeployPick.Mode, "Trial");
        await UntilAsync(page, () => page.WhyNot is null, "the branch");
        await Assert.That((page.WhatPick, page.What)).IsEqualTo((DeployPick.Source, "main"));
        await Assert.That((page.RowsOf(DeployPick.Version).Count, page.CutOf(DeployPick.Version))).IsEqualTo((0, "The versions could not be read. Pull down to read it again."));

        wire.OnRead = null;
        await page.RefreshAsync();
        await Assert.That(page.RowsOf(DeployPick.Version).Count).IsGreaterThan(0);
        page.Find("feature");
        await Assert.That((page.RowsOf(DeployPick.Version).Count, page.CutOf(DeployPick.Version))).IsEqualTo((0, "None of these versions has that in its name."));
    }

    /// <summary>A repository that the app does not read, or may not: a reason, and nothing is offered.</summary>
    [Test]
    [Arguments("elsewhere", "The pipeline builds orders-api, which is not in Azure Repos: the app cannot read its branches, so it deploys none.")]
    [Arguments("another project", "The pipeline builds orders-api, which is in another project: the app reads this project alone, so it deploys none of its branches.")]
    [Arguments("no code", "The branches could not be read. Pull down to read it again.")]
    [Arguments("no pipeline", "The branches could not be read. Pull down to read it again.")]
    public async Task Without_the_repository_no_branch_is_offered(string what, string says)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        Turn(wire, what);
        var page = await PageAsync(phone, "Trial");
        await Assert.That((page.WhyNot, page.RowsOf(DeployPick.Branch).Count)).IsEqualTo((says, 0));
        await Assert.That(page.CutOf(DeployPick.Branch)).IsEqualTo(says);
        if (what == "no code")
        {
            await Assert.That(page.Trouble!.Text).Contains("Code: Read");
        }

        await page.CheckAsync();
        await Assert.That(wire.Checked).IsEmpty();

        // A version still goes: it needs none of this.
        page.Choose(DeployPick.Mode, "Release");
        await Assert.That((page.WhyNot, page.Trouble)).IsEqualTo((null, null));
    }

    /// <summary>With Start deployments off no branch is read, and none for a mode that takes versions.</summary>
    [Test]
    [Arguments(false, "Trial")]
    [Arguments(true, "Release")]
    public async Task No_branch_is_read_where_none_can_be_deployed(bool isOn, string mode)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, isOn: isOn);
        var page = await PageAsync(phone, mode);
        await page.RefreshAsync();
        page.Find("main");
        await Assert.That(wire.Read.Any(r => r.Contains("/definitions/", StringComparison.Ordinal) || r.Contains(Repository, StringComparison.Ordinal))).IsFalse();
    }

    /// <summary>An answer with another commit, or with none, is said.</summary>
    [Test]
    [Arguments(null)]
    [Arguments("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")]
    public async Task Another_commit_in_the_answer_is_said(string? commit)
    {
        var wire = new Wire { Answer = _ => Started(commit) };
        using var phone = await OpenAsync(wire);
        await (await TrialAsync(phone)).CheckAsync();
        await ConfirmAsync(phone);
        var said = phone.App.TakeWords()!;
        await Assert.That(said).StartsWith("Started orders-api main to Test. ");
        await Assert.That(said).Contains(commit is null ? "Azure DevOps did not say which commit it builds." : "bbbbbbb");
    }

    /// <summary>One without an answer is over with when a run of that branch at that commit is seen, not one of another commit. What is stored names neither.</summary>
    [Test]
    [Arguments(Main, true)]
    [Arguments(Release28, false)]
    public async Task A_run_of_a_branch_is_known_by_its_commit(string commit, bool ends)
    {
        var me = Guid.Parse("5a3c1e00-0000-4000-8000-000000000001");
        var wire = new Wire { Answer = _ => Wire.Answered(500) };
        using var phone = await OpenAsync(wire, environment: built => built with { Invented = (built.Invented!.Value.Connection with { UserId = me }, built.Invented.Value.Token) });
        await (await TrialAsync(phone)).CheckAsync();
        await ConfirmAsync(phone);
        await Assert.That(wire.Written).HasSingleItem();
        await Assert.That(phone.App.TakeWords()!).StartsWith("It is not known whether the run was started (orders-api main to Test)");
        await Assert.That(phone.App.Unsure.Flush()).IsTrue();
        foreach (var file in Directory.EnumerateFiles(phone.Folder, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".new", StringComparison.Ordinal)))
        {
            // The kept runs name what each deployed, so it is this branch's commit and the words of it that are looked for.
            await Assert.That(await File.ReadAllTextAsync(file)).DoesNotContain(Main).And.DoesNotContain("Round order totals");
        }

        var now = phone.Invented.Time.GetUtcNow();
        wire.Rewrite = (path, text) => WithRun(path, text, run =>
        {
            (run["id"], run["sourceBranch"], run["sourceVersion"], run["queueTime"]) = (9197, "refs/heads/main", commit, now.ToString("O"));
            run["templateParameters"]!["environment"] = "Trial";
            run["requestedFor"]!["id"] = me.ToString("D");
        });
        wire.OnRead = ("/builds/9197/timeline", static async () => Json(await File.ReadAllTextAsync(Path.Combine(InventedPhone.Fixtures("default"), "deployments", "timeline-9129.json"))));
        await Deployments(phone).RefreshAsync();
        await Assert.That(Deployments(phone).Runs.Value!.List.Runs.Select(r => r.Id)).Contains(9197);
        await Assert.That(Starts(phone).MayTurnUp(51) is null).IsEqualTo(ends);
    }

    /// <summary>Something else chosen, or the screen closed, while the branch is read again: nothing is checked.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Leaving_while_the_branch_is_read_again_checks_nothing(bool chooses)
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var page = await TrialAsync(phone);
        var (reached, goOn) = (new TaskCompletionSource(), new TaskCompletionSource());
        wire.Hold = path =>
        {
            reached.TrySetResult();
            return goOn.Task;
        };
        var check = page.CheckAsync();
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That(page.IsChecking).IsTrue();
        if (chooses)
        {
            page.Choose(DeployPick.Branch, "release/2.8");
        }
        else
        {
            phone.App.Back();
            phone.App.Session!.Keep(phone.App.Navigation.Stack);
        }

        goOn.SetResult();
        await check;
        await Assert.That((wire.Checked.Count, Starts(phone).Asking, Starts(phone).IsChecking)).IsEqualTo((0, null, false));
    }

    /// <summary>A branch to production is typed, whatever runs there.</summary>
    [Test]
    public async Task A_branch_to_production_is_typed()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, With(p => Mode(p, "Trial")["environments"] = new JsonArray("Prod")));
        var page = await PageAsync(phone, "Trial", OnProd);
        await UntilAsync(page, () => page.WhyNot is null, "the branch");
        await page.CheckAsync();
        var question = Starts(phone).Asking!;
        await Assert.That((question.Names.Single().Name, question.IsReady)).IsEqualTo(("Prod", false));
        await Assert.That(question.Warnings.Any(w => w.Contains("a branch has no version", StringComparison.Ordinal))).IsTrue();
        await Starts(phone).ConfirmAsync(question, NotAsked);
        await Assert.That(wire.Written).IsEmpty();
    }

    /// <summary>What a commit's title or author holds that is not seen, or turns the writing around, is left out.</summary>
    [Test]
    public async Task A_commits_words_are_shown_without_what_is_not_seen()
    {
        var branch = new DeployBranch("main", Main) { IsCommitRead = true, Title = "Round\u202E totals\u200B", Author = "\u2066Noor Sample" };
        await Assert.That(DeployWords.CommitOf(branch, DateTimeOffset.UnixEpoch)).IsEqualTo(new DeployFact("Commit", "Round totals", "5d1e7a2 · Noor Sample"));
        await Assert.That(DeployWords.CommitOf(branch with { Title = "\u200B" }, DateTimeOffset.UnixEpoch).Text).IsEqualTo("(its title could not be read)");
    }

    /// <summary>What a branch costs beyond a version: the numbers of the guide.</summary>
    [Test]
    public async Task The_requests_of_a_branch()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire);
        var page = await PageAsync(phone, null);
        wire.Clear();
        page.Choose(DeployPick.Mode, "Trial");
        await UntilAsync(page, () => page.WhyNot is null, "the branches");
        await Assert.That(Sorted(wire)).IsEquivalentTo(["commitsbatch", "definitions", "refs", "refs", "refs"]);
        wire.Clear();
        await page.CheckAsync();
        await Assert.That(Sorted(wire)).IsEquivalentTo(["refs"]);
        wire.Clear();
        await ConfirmAsync(phone);
        await Assert.That(Sorted(wire).Where(r => r is "definitions" or "refs")).IsEquivalentTo(["definitions", "refs"]);
        await Assert.That((wire.Read.Count, wire.Written.Count)).IsEqualTo((16, 1));
    }

    private static List<string> Sorted(Wire wire) =>
        [.. wire.Read.Select(r => r.Split('?')[0].Split('/') is var parts && parts[^2] == "definitions" ? parts[^2] : parts[^1]).Order(StringComparer.Ordinal)];

    private static JsonNode Mode(JsonNode profile, string name) =>
        profile["deployments"]!["deploy"]!["modes"]!.AsArray().Single(m => (string?)m!["name"] == name)!;

    private static string BodyOf(string refName, string commit) =>
        $$$$"""{"resources":{"repositories":{"self":{"refName":"{{{{refName}}}}","version":"{{{{commit}}}}"}}},"templateParameters":{"environment":"Trial","deployApi":"true","deployWeb":"true","includeDocs":"false"}}""";

    private static HttpResponseMessage Started(string? commit) => Json(new JsonObject
    {
        ["id"] = Deployed,
        ["state"] = "inProgress",
        ["name"] = "20261214.4",
        ["resources"] = commit is null ? null : new JsonObject { ["repositories"] = new JsonObject { ["self"] = new JsonObject { ["refName"] = "refs/heads/main", ["version"] = commit } } },
    }.ToJsonString());

    private static Task<string> FixtureAsync(string name) => File.ReadAllTextAsync(Path.Combine(InventedPhone.Fixtures("default"), "deployments", "branches", name));

    // A whole page of branches, without feature/export-csv.
    private static string Many(string text)
    {
        var read = JsonNode.Parse(text)!;
        read["value"] = new JsonArray([.. Enumerable.Range(0, 1000).Select(n => (JsonNode)new JsonObject { ["name"] = $"refs/heads/feature/n{n}", ["objectId"] = n.ToString("x40", null) })]);
        return read.ToJsonString();
    }

    private static void Turn(Wire wire, string what)
    {
        const string Definition = "/definitions/51";
        switch (what)
        {
            case "moved":
                wire.Rewrite = static (path, text) => path.Contains(HeadOfMain, StringComparison.Ordinal) ? text.Replace(Main, _newer, StringComparison.Ordinal) : text;
                break;
            case "deleted":
                wire.OnRead = (HeadOfMain, static () => Task.FromResult(Json("""{"count":0,"value":[]}""")));
                break;
            case "not read":
                wire.OnRead = (HeadOfMain, static () => Task.FromResult(Wire.Answered(500)));
                break;
            case "refused":
                wire.OnRead = (HeadOfMain, static () => Task.FromResult(Wire.Answered(403)));
                break;
            case "no code":
                wire.OnRead = (Repository + "/refs?", static () => Task.FromResult(Wire.Answered(403)));
                break;
            case "no pipeline":
                wire.OnRead = (Definition, static () => Task.FromResult(Wire.Answered(404)));
                break;
            case "elsewhere":
                wire.Rewrite = static (path, text) => path.Contains(Definition, StringComparison.Ordinal) ? text.Replace("TfsGit", "GitHub", StringComparison.Ordinal) : text;
                break;
            case "another project":
                wire.Rewrite = static (path, text) => path.Contains(Definition, StringComparison.Ordinal)
                    ? text.Replace("\"type\"", "\"url\":\"https://dev.azure.com/fabrikam-sample/Another%20Project/_git/orders-api\",\"type\"", StringComparison.Ordinal) : text;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(what), what, null);
        }
    }

    private static async Task<DeployPage> PageAsync(InventedApp phone, string? mode, string target = OnTest)
    {
        phone.App.Navigation.Push(new DeployScreen(DeployKind.Deploy, target));
        var page = Page(phone, DeployKind.Deploy, target);
        await page.OpenAsync();
        if (mode is not null)
        {
            page.Choose(DeployPick.Mode, mode);
            await UntilAsync(page, () => !page.IsReading, "what the mode deploys");
        }

        return page;
    }

    private static async Task<DeployPage> TrialAsync(InventedApp phone)
    {
        var page = await PageAsync(phone, "Trial");
        await UntilAsync(page, () => page.WhyNot is null, "the branch and its commit");
        return page;
    }

    // The page says whenever something of it is another.
    private static async Task UntilAsync(DeployPage page, Func<bool> isSo, string what)
    {
        var so = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Look()
        {
            if (isSo())
            {
                so.TrySetResult();
            }
        }

        page.Changed += Look;
        try
        {
            Look();
            await so.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
        catch (TimeoutException)
        {
            throw new InvalidOperationException($"Waited 30 s for {what}: {page.What}, {page.WhyNot}, {page.Problem}");
        }
        finally
        {
            page.Changed -= Look;
        }
    }
}
