using System.Text;
using System.Text.Json;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Tests.Projects;

/// <summary>The projects of the phone: adding, another team, removing, their profiles, and what a version with one project left.</summary>
public sealed class ProjectSettingsTests
{
    private static readonly string _good = File.ReadAllText(Path.Combine(InventedPhone.Fixtures("default"), "team.profile.json"));
    private static readonly CommentScreen _onItem = new(CommentOn.WorkItem, 4101);

    // ---- Adding, and another team ----

    /// <summary>With the token there is, offering only what the phone does not have; four, and then no more.</summary>
    [Test]
    public async Task Adding_offers_the_projects_that_are_not_there_until_there_are_four()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        await Assert.That((phone.App.Projects.HasSeveral, phone.App.Projects.CanAdd)).IsEqualTo((false, true));
        foreach (var name in new[] { "Platform", "Analytics", "Åland Ferries" })
        {
            await Assert.That(phone.App.Projects.CanAdd).IsTrue();
            phone.App.Projects.Add();
            var flow = phone.App.Connecting!;
            await Assert.That(flow.Choice).IsEqualTo(ProjectChoice.Add);
            await CheckedAsync(flow);
            await Assert.That(flow.Offered.Select(p => p.Name)).DoesNotContain("Sample Project").And.Contains(name);
            await phone.App.SaveAsync(phone.Invented.Connection with { Project = name, ProjectId = flow.Offered.Single(p => p.Name == name).Id }, InventedAzureDevOps.Token);
        }

        await Assert.That(phone.App.Projects.All.Select(p => p.Letters).Distinct().Count()).IsEqualTo(4);
        await Assert.That(phone.App.Projects.All.Single(p => p.IsShown).Name).IsEqualTo("Åland Ferries");
        await Assert.That(phone.App.Projects.CanAdd).IsFalse();
        phone.App.Projects.Add();
        await Assert.That(phone.App.Connecting).IsNull();
    }

    /// <summary>The invented organisation of a fixture build answers for its second project, with that project's own.</summary>
    [Test]
    public async Task The_fixture_build_has_a_second_project_to_add()
    {
        using var phone = new InventedApp(startsConnected: true, fixtures: "two-projects");
        await phone.App.StartAsync();
        phone.App.Projects.Add();
        await CheckedAsync(phone.App.Connecting!);
        var billing = phone.App.Connecting!.Offered.Single(p => p.Name == "Billing Engine");
        await phone.App.SaveAsync(phone.Invented.Connection with { Project = billing.Name, ProjectId = billing.Id, Team = "Ledger", TeamId = Guid.Parse("5a3c1e00-0000-4000-8000-000000000211") }, InventedAzureDevOps.Token);
        await phone.App.Session!.RefreshAsync(Place.PullRequests, pulled: false);
        await Assert.That(phone.App.Session!.Lists.Created.Value!.Select(p => p.Id)).IsEquivalentTo([6101]);
    }

    /// <summary>Another team of a project that is not shown: the one on screen stays, and the lists of the other are read anew.</summary>
    [Test]
    public async Task Another_team_of_the_other_project_changes_nothing_on_screen()
    {
        using var both = await TwoProjects.OpenAsync();
        var session = both.Session;
        var other = both.App.Settings.Find(TwoProjects.Twin)!.Connection with { Team = "Another Team", TeamId = Guid.NewGuid() };
        both.App.SaveBeside(other);
        await Assert.That((both.App.Settings.Find(TwoProjects.Twin)!.Connection.Team, both.Session == session)).IsEqualTo(("Another Team", true));
        await both.ToAsync(TwoProjects.Twin);
        await Assert.That(both.Session.Saved.Team).IsEqualTo("Another Team");
    }

    /// <summary>A new token is for all of them, and nothing the old one was found to do is said of it.</summary>
    [Test]
    public async Task A_new_token_is_for_all_of_them()
    {
        using var both = await TwoProjects.OpenAsync();
        await both.Session.Send.CommentOnWorkItemAsync(4101, "An invented comment");
        await both.App.SaveAsync(both.App.Settings.Connection!, "another-invented-token");
        await Assert.That(both.App.Settings.Projects.Select(p => p.AboutToken)).IsEquivalentTo(new TokenNotes?[] { null, null });
        await both.ToAsync(TwoProjects.Twin);
        await Assert.That(both.App.StoredToken(both.Session.Saved).Token).IsEqualTo("another-invented-token");
    }

    /// <summary>Another organisation replaces everything, as before there were several.</summary>
    [Test]
    public async Task Another_organisation_replaces_them_all()
    {
        using var both = await TwoProjects.OpenAsync();
        both.App.Profiles.ChoosingFor = TwoProjects.Sample;
        both.App.Profiles.Choose("good.json", Bytes(_good));
        await both.App.SaveAsync(both.App.Settings.Connection! with { Organisation = "https://dev.azure.com/adatum-sample/" }, InventedAzureDevOps.Token);
        await Assert.That(both.App.Settings.Projects.Count).IsEqualTo(1);
        await Assert.That(Directory.Exists(Path.Combine(both.Phone.Folder, "profiles"))).IsFalse();
    }

    // ---- Removing ----

    /// <summary>Its lists and its profile go; a comment that is not sent stays, is counted, and is there when the project comes again.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Removing_takes_what_is_the_projects_and_leaves_what_was_written(bool isShown)
    {
        using var both = await TwoProjects.OpenAsync();
        both.App.Profiles.ChoosingFor = TwoProjects.Sample;
        both.App.Profiles.Choose("good.json", Bytes(_good));
        await both.Session.RefreshAsync(Place.PullRequests, pulled: false);
        var page = both.Session.Comment(_onItem);
        await page.OpenAsync();
        page.Write("begun");
        await both.App.Lists.InUse;
        var lists = Path.Combine(both.Phone.Folder, "lists", $"{TwoProjects.Sample:N}");
        await Assert.That(Directory.GetFiles(lists)).IsNotEmpty();
        if (!isShown)
        {
            await both.ToAsync(TwoProjects.Twin);
        }

        both.App.Navigation.Push(new ProjectScreen(TwoProjects.Sample));
        both.App.Navigation.Push(new RemoveProjectSheet(TwoProjects.Sample));
        await Assert.That(both.App.Projects.RemovingWords(TwoProjects.Sample)[1]).IsEqualTo(
            "1 comment or text that is not sent stays on this phone, encrypted. It is there again when you add Sample Project again. Disconnect deletes it.");
        await Assert.That(await both.App.Projects.RemoveAsync(TwoProjects.Sample)).IsTrue();
        await both.App.Lists.InUse;
        await Assert.That((both.Session.Saved.ProjectId, both.App.Projects.HasSeveral)).IsEqualTo((TwoProjects.Twin, false));
        await Assert.That(both.App.Navigation.Top).IsTypeOf<PlaceScreen>();
        await Assert.That(Directory.Exists(lists) && Directory.GetFiles(lists).Length > 0).IsFalse();
        await Assert.That(both.App.Profiles.Of(TwoProjects.Sample)).IsNull();
        await Assert.That(WatchedPhone.TextIn(both.Phone.Folder)).DoesNotContain("Fabrikam sample team");

        // The last one is not removed.
        await Assert.That(await both.App.Projects.RemoveAsync(TwoProjects.Twin)).IsFalse();
        await both.App.SaveAsync(both.Phone.Invented.Connection, InventedAzureDevOps.Token);
        await Assert.That(both.Session.Comment(_onItem).Text).IsEqualTo("begun");
    }

    // ---- Profiles ----

    [Test]
    public async Task Each_project_has_a_profile_of_its_own()
    {
        using var both = await TwoProjects.OpenAsync();
        both.App.Profiles.ChoosingFor = TwoProjects.Sample;
        both.App.Profiles.Choose("first.json", Bytes(_good));
        await both.ToAsync(TwoProjects.Twin);
        await Assert.That((both.Session.Team, both.App.Profiles.Of(TwoProjects.Twin))).IsEqualTo((null, null));
        both.App.Profiles.ChoosingFor = TwoProjects.Twin;
        both.App.Profiles.Choose("second.json", Bytes(OfTwin("The twin's team")));
        await Assert.That(both.Session.Team).IsNotNull();
        await both.Phone.Again().StartAsync();
        await Assert.That(both.App.Projects.All.Select(p => p.Profile)).IsEquivalentTo(["Team profile: Fabrikam sample team", "Team profile: The twin's team"]);
        both.App.Profiles.Remove(TwoProjects.Twin);
        await Assert.That((both.App.Profiles.Of(TwoProjects.Twin), both.App.Profiles.Of(TwoProjects.Sample)!.Name)).IsEqualTo((null, "Fabrikam sample team"));
    }

    /// <summary>A file that names the other project is asked about, and until the yes nothing is replaced.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_file_of_the_other_project_is_asked_about(bool uses)
    {
        using var both = await TwoProjects.OpenAsync();
        both.App.Profiles.ChoosingFor = TwoProjects.Sample;
        both.App.Profiles.Choose("first.json", Bytes(_good));
        both.App.Profiles.ChoosingFor = TwoProjects.Sample;
        both.App.Profiles.Choose("second.json", Bytes(OfTwin("The twin's team")));
        await Assert.That(both.App.Navigation.Top).IsEqualTo(new ProfileForSheet(TwoProjects.Twin));
        await Assert.That((both.App.Profiles.Of(TwoProjects.Sample)!.Name, both.App.Profiles.Of(TwoProjects.Twin))).IsEqualTo(("Fabrikam sample team", null));
        if (uses)
        {
            both.App.Profiles.UseOffered(TwoProjects.Twin);
        }
        else
        {
            both.App.Back();
            both.App.Profiles.UseOffered(TwoProjects.Twin);
        }

        await Assert.That(both.App.Navigation.Top).IsTypeOf<PlaceScreen>();
        await Assert.That((both.App.Profiles.Of(TwoProjects.Sample)!.Name, both.App.Profiles.Of(TwoProjects.Twin)?.Name)).IsEqualTo(("Fabrikam sample team", uses ? "The twin's team" : null));
    }

    // ---- What a version with one project left ----

    /// <summary>All of it is there after the update, in its project, and nothing is asked: also when the first start is stopped in each of its steps.</summary>
    [Test]
    [Arguments("whole")]
    [Arguments("settings written")]
    [Arguments("some lists moved")]
    [Arguments("profile copied")]
    public async Task An_update_loses_and_asks_nothing(string stopped)
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        phone.App.Profiles.Choose("team.json", Bytes(_good));
        await phone.App.Session!.RefreshAsync(Place.PullRequests, pulled: false);
        var page = phone.App.Session.Comment(_onItem);
        await page.OpenAsync();
        page.Write("begun before the update");
        var saved = phone.App.Session.Saved;
        phone.App.Unsure.Note(new ChangeFor(saved.Organisation, saved.UserId, saved.ProjectId, 4102), "Active");
        phone.App.Navigation.Go(Place.Sprints);
        phone.App.Navigation.Push(new WorkItemScreen(4101));
        await phone.App.Lists.InUse;
        phone.App.Texts.Flush();
        phone.App.Unsure.Flush();
        phone.App.Dispose();

        // As that version has it: one connection beside the rest, the lists in the folder itself and one file for the profile.
        var id = phone.Invented.Connection.ProjectId;
        var (settings, lists, mine) = (Path.Combine(phone.Folder, "settings.json"), Path.Combine(phone.Folder, "lists"), Path.Combine(phone.Folder, "lists", $"{id:N}"));
        var key = new ProjectKey(InventedApp.Address + "/", id).ToString();
        var connection = JsonSerializer.Serialize(phone.Invented.Connection);
        await File.WriteAllTextAsync(settings, $$$"""
            {"Connection":{{{connection}}},"AskFingerprint":false,"HideContent":true,"Theme":"Dark","RememberLists":true,"LeftUnheard":false,"ChangePullRequests":true,
             "HiddenPipelines":[{"Project":{{{JsonSerializer.Serialize(key)}}},"Ids":[12]}],
             "AboutToken":{"Check":null,"Writes":[{"Line":"Comment on work items","At":"2026-12-13T08:00:00+00:00","Worked":true}]}}
            """);
        var names = Directory.GetFiles(mine).Select(Path.GetFileName).ToList();
        await Assert.That(names).IsNotEmpty();
        foreach (var name in stopped == "some lists moved" ? names.Skip(1) : names)
        {
            File.Move(Path.Combine(mine, name!), Path.Combine(lists, name!));
        }

        var profile = Path.Combine(phone.Folder, "profiles", $"{id:N}.json");
        File.Copy(profile, Path.Combine(phone.Folder, "team-profile.json"));
        if (stopped != "profile copied")
        {
            File.Delete(profile);
        }

        if (stopped == "settings written")
        {
            var file = new SettingsFile(settings);
            file.Write(file.Read().Settings);
        }

        var app = phone.Again();
        app.RestoreScreens($$"""[{"$type":"place","Place":{{(int)Place.PullRequests}}},{"$type":"workItem","Id":4101}]""");
        await app.StartAsync();
        await Assert.That((app.Front, app.Connecting)).IsEqualTo((PhoneFront.Screens, null));
        await Assert.That(app.Settings.Projects.Count).IsEqualTo(1);
        var shown = app.Settings.Shown!;
        await Assert.That((shown.Connection.ProjectId, shown.Letters, shown.ChangePullRequests, shown.AboutToken!.Writes.Count)).IsEqualTo((id, "SP", true, 1));
        await Assert.That((app.Settings.Theme, app.Settings.HideContent)).IsEqualTo((ThemeChoice.Dark, true));
        await Assert.That(new PipelineRunSettings(Hidden: app.Settings.HiddenPipelines).HiddenIn(app.Session!.Pipelines.Project)).IsEquivalentTo([12]);
        await Assert.That(app.Session.Lists.Created.Value).IsNotNull();
        await Assert.That(app.Session.Team).IsNotNull();
        await Assert.That(app.Session.Comment(_onItem).Text).IsEqualTo("begun before the update");
        await Assert.That(app.TakeWords()).StartsWith("The app did not hear whether 4102 was changed to Active.");
        await Assert.That(app.Navigation.Stack).IsEquivalentTo(new Screen[] { new PlaceScreen(Place.PullRequests), new WorkItemScreen(4101) });
        await Assert.That(Directory.GetFiles(lists)).IsEmpty();
        await Assert.That(File.Exists(Path.Combine(phone.Folder, "team-profile.json"))).IsFalse();

        // Once more it is only read.
        app.Set(s => s with { Theme = ThemeChoice.Light });
        await phone.Again().StartAsync();
        await Assert.That((phone.App.Settings.Shown!.ChangePullRequests, phone.App.Profiles.Of(id)!.Name)).IsEqualTo((true, "Fabrikam sample team"));
        await Assert.That(await File.ReadAllTextAsync(settings)).DoesNotContain("\"Connection\":null");
    }

    /// <summary>One damaged project costs itself; the others and the token stay.</summary>
    [Test]
    public async Task A_damaged_project_costs_no_other()
    {
        using var both = await TwoProjects.OpenAsync();
        var file = Path.Combine(both.Phone.Folder, "settings.json");
        await both.ToAsync(TwoProjects.Twin);
        await File.WriteAllTextAsync(file, (await File.ReadAllTextAsync(file)).Replace($"\"ProjectId\":\"{TwoProjects.Twin:D}\"", "\"ProjectId\":\"no id\"", StringComparison.Ordinal));
        await both.Phone.Again().StartAsync();
        await Assert.That((both.Session.Saved.ProjectId, both.App.Settings.Projects.Count, both.Phone.HasToken)).IsEqualTo((TwoProjects.Sample, 1, true));
    }

    /// <summary>The letters tell the projects apart, and stay when another one comes.</summary>
    [Test]
    [Arguments("Sample Project", "", "SP")]
    [Arguments("Platform", "", "PL")]
    [Arguments("Web.Shop-Next", "", "WS")]
    [Arguments("X", "", "X")]
    [Arguments("Åland Ferries", "", "ÅF")]
    public async Task The_letters_are_of_the_name(string name, string taken, string letters) =>
        await Assert.That(ProjectLetters.Of(name, taken.Split(' ', StringSplitOptions.RemoveEmptyEntries))).IsEqualTo(letters);

    [Test]
    public async Task Two_projects_never_have_the_same_letters()
    {
        List<string> taken = [];
        foreach (var name in new[] { "Sales Portal", "Sample Project", "Support Pages", "Site Planner" })
        {
            taken.Add(ProjectLetters.Of(name, [.. taken]));
        }

        await Assert.That(taken.Distinct().Count()).IsEqualTo(4);
    }

    internal static async Task CheckedAsync(ConnectFlow flow)
    {
        var done = new TaskCompletionSource();
        void Look()
        {
            if (flow is { IsChecking: false, Report: not null })
            {
                _ = done.TrySetResult();
            }
        }

        flow.Changed += Look;
        Look();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(30));
        flow.Changed -= Look;
    }

    private static string OfTwin(string name) => _good.Replace("Sample Project", TwoProjects.Twins, StringComparison.Ordinal).Replace("Fabrikam sample team", name, StringComparison.Ordinal);

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
}
