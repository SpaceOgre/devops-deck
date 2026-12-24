using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Shell.Fixtures;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shared.Connection;

/// <summary>The projects <see cref="ConnectionService"/> works with: loaded, added, removed, and kept through everything else it does.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ProjectsTests
{
    [Test]
    public async Task The_saved_projects_are_loaded_on_one_session_the_first_one_first()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        var service = test.Services.Connection;

        await Assert.That(service.Projects.Select(p => p.Project)).IsEquivalentTo(["Sample Project", "Billing Engine"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(service.Projects[0]).IsSameReferenceAs(service.Primary);
        await Assert.That(service.Projects.All(p => ReferenceEquals(p.Session, service.Session))).IsTrue();
        await Assert.That(service.Projects[1].Team).IsEqualTo("Ledger");
        await Assert.That(service.Now(two.Second)).IsSameReferenceAs(service.Projects[1]);
        await Assert.That(two.Fixtures.Capture.Sent).IsEmpty();
        await Assert.That(two.SecondCapture.Sent).IsEmpty();
    }

    [Test]
    public async Task What_a_file_written_by_hand_can_hold_does_not_become_a_project()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        var second = TwoProjects.Saved(two.Second);
        SavedProject Other(int n) => second with { Project = $"P{n}", ProjectId = Guid.Parse($"5a3c1e00-0000-4000-8000-00000000090{n}") };
        test.Services.Settings.Update(s => s with
        {
            Connection = s.Connection! with
            {
                MoreProjects = [null!, TwoProjects.Saved(two.First), second with { ProjectId = Guid.Empty }, second with { Project = " " }, second, second, Other(1), Other(2), Other(3)],
            },
        });

        await Assert.That(test.Services.Connection.LoadSaved()).IsTrue();

        await Assert.That(string.Join(", ", test.Services.Connection.Projects.Select(p => p.Project))).IsEqualTo("Sample Project, Billing Engine, P1, P2");

        // Nor does it stop what is done next with them.
        var service = test.Services.Connection;
        await Assert.That(await service.RemoveProjectAsync(service.Projects[3].Key)).IsNull();
        await Assert.That(service.AddProject(Other(3))).IsNotNull();
        test.Services.Settings.Update(s => s with { Connection = s.Connection! with { MoreProjects = [null!, .. s.Connection!.MoreProjects!] } });
        await SaveAsync(service, service.Projects[0], null);
        await Assert.That(string.Join(", ", service.Projects.Select(p => p.Project))).IsEqualTo("Sample Project, Billing Engine, P1, P3");
    }

    [Test]
    public async Task Adding_and_removing_a_project_keeps_the_page_the_tab_and_the_other_projects_as_they_are()
    {
        using var two = new TwoProjects();
        using var test = two.Fixtures.Services();
        var service = test.Services.Connection;
        service.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);
        shell.Start("pullrequests");
        await SettleAsync(shell, test);
        shell.OpenBeside(PullRequestItemTab.RefOf(4821));
        await SettleAsync(shell, test);
        var (page, tab, first) = (shell.CurrentPage, shell.SidePane.Tabs.Single().Tab, service.Primary);
        var (changed, projectsChanged) = (0, 0);
        service.Changed += (_, _) => changed++;
        service.ProjectsChanged += (_, _) => projectsChanged++;
        var requests = two.Fixtures.Requests.Count;

        var added = service.AddProject(TwoProjects.Saved(two.Second, ProjectFollow.WhatNeedsMe));
        await SettleAsync(shell, test);

        await Assert.That(added!.Session).IsSameReferenceAs(first!.Session);
        await Assert.That(added.Follow).IsEqualTo(ProjectFollow.WhatNeedsMe);
        await Assert.That(service.Projects).IsEquivalentTo([first, added]);
        await Assert.That(test.Services.Settings.Current.Connection!.MoreProjects!.Single().Project).IsEqualTo("Billing Engine");
        await Assert.That((changed, projectsChanged)).IsEqualTo((0, 1));

        await Assert.That(await service.RemoveProjectAsync(added.Key)).IsNull();
        await SettleAsync(shell, test);

        await Assert.That(service.Projects).IsEquivalentTo([first]);
        await Assert.That(service.Now(added)).IsNull();
        await Assert.That(test.Services.Settings.Current.Connection!.MoreProjects).IsNull();
        await Assert.That((changed, projectsChanged)).IsEqualTo((0, 2));
        await Assert.That(shell.CurrentPage).IsSameReferenceAs(page);
        await Assert.That(shell.SidePane.Tabs.Single().Tab).IsSameReferenceAs(tab);
        await Assert.That(two.Fixtures.Requests.Count).IsEqualTo(requests);
    }

    [Test]
    public async Task A_project_there_already_a_fifth_one_and_one_without_a_connection_are_not_added()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        var service = test.Services.Connection;
        SavedProject Other(int n) => TwoProjects.Saved(two.Second) with { ProjectId = Guid.Parse($"5a3c1e00-0000-4000-8000-00000000090{n}") };

        await Assert.That(service.AddProject(TwoProjects.Saved(two.First))).IsNull();
        await Assert.That(service.AddProject(TwoProjects.Saved(two.Second))).IsNull();
        await Assert.That(service.AddProject(Other(1))).IsNotNull();
        await Assert.That(service.AddProject(Other(2))).IsNotNull();
        await Assert.That(service.AddProject(Other(3))).IsNull();
        await Assert.That(service.Projects.Count).IsEqualTo(ConnectionService.MaxProjects);
        await Assert.That(test.Services.Settings.Current.Connection!.MoreProjects!.Count).IsEqualTo(3);

        using var none = new TestServices();
        await Assert.That(none.Services.Connection.AddProject(Other(1))).IsNull();
        await Assert.That(none.Services.Connection.Projects).IsEmpty();
    }

    [Test]
    public async Task Removing_a_project_stops_and_deletes_its_lists_and_nothing_of_the_others()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        var service = test.Services.Connection;
        var (one, other) = (service.Projects[0], service.Projects[1]);
        using var first = PullRequestLists.Acquire(one, test.Sync);
        using var second = PullRequestLists.Acquire(other, test.Sync);
        await first.Value.WhenLoadedAsync();
        await second.Value.WhenLoadedAsync();
        await test.Snapshots.SetAsync(one.CacheKey, TokenAccess.SourceKey, new TokenWrites([]), test.Time.GetUtcNow(), TokenAccessJsonContext.Default.TokenWrites);
        var kept = await test.Snapshots.CountAsync(one.CacheKey);

        test.Services.Settings.Update(s => s with { Wiki = s.WikiOptions.WithChosen(one.Key.ToString(), "one").WithChosen(other.Key.ToString(), "other") });

        // Not the first one: that is Disconnect, or another connection.
        await Assert.That(await service.RemoveProjectAsync(one.Key)).IsNull();
        await Assert.That(service.Projects.Count).IsEqualTo(2);
        await Assert.That(await test.Snapshots.CountAsync(one.CacheKey)).IsEqualTo(kept);

        // A read of it on its way when it is removed writes nothing back.
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        two.SecondCapture.Hold = _ =>
        {
            asked.TrySetResult();
            return release.Task;
        };
        var reading = second.Value.CreatedSource.RefreshNowAsync();
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var removing = service.RemoveProjectAsync(other.Key);
        release.SetResult();
        await Assert.That(await removing).IsNull();
        await Assert.That(await reading).IsFalse();
        await Assert.That(test.Services.Settings.Current.Wiki!.Chosen!.Single().Wiki).IsEqualTo("one");

        await Assert.That(await StoredAsync(test, other)).IsFalse();
        await Assert.That(await StoredAsync(test, one)).IsTrue();
        await Assert.That(await test.Snapshots.GetAsync(one.CacheKey, TokenAccess.SourceKey, TokenAccessJsonContext.Default.TokenWrites)).IsNotNull();
        await Assert.That(await second.Value.CreatedSource.RefreshNowAsync()).IsFalse();
        await Assert.That(await first.Value.CreatedSource.RefreshNowAsync()).IsTrue();
        await Assert.That(test.Secrets.Read(ConnectionService.SecretKey(one.Organization))).IsEqualTo(FixtureMode.Token);
    }

    /// <summary>
    /// The lists read once a day are read outside the sync sources, so nothing stops their reads: an answer that came after the
    /// deletion was stored again.
    /// </summary>
    [Test]
    [Arguments("remove")]
    [Arguments("disconnect")]
    [Arguments("clear")]
    [Arguments("another organisation")]
    public async Task What_was_being_read_once_a_day_is_not_stored_after_the_deletion(string what)
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        var service = test.Services.Connection;
        var project = service.Projects[1];
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = 0;
        two.SecondCapture.Hold = _ =>
        {
            Interlocked.Increment(ref asked);
            return release.Task;
        };
        var states = WorkItemStatesCache.For(project, test.Sync.Store, test.Time).GetAsync("Requirement", CancellationToken.None);
        var pipelines = PipelineDefinitions.For(project, test.Sync).GetAsync([], CancellationToken.None);
        await Wait.UntilAsync(() => Volatile.Read(ref asked) == 2, "both reads are sent");

        switch (what)
        {
            case "remove":
                await service.RemoveProjectAsync(project.Key);
                break;
            case "disconnect":
                await service.DisconnectAsync();
                break;
            case "clear":
                await service.ClearCachedDataAsync();
                break;
            default:
                await Assert.That(AdoOrganization.TryParse("https://dev.azure.com/another-sample", out var organization, out _)).IsTrue();
                await service.SaveAsync(organization!, "their-token", "P", Guid.Parse("5a3c1e00-0000-4000-8000-000000000901"), "T", Guid.Parse("5a3c1e00-0000-4000-8000-000000000902"), "Alex Example");
                break;
        }

        release.SetResult();

        // Who asked gets the answer all the same.
        await Assert.That((await states).States).IsNotEmpty();
        await Assert.That(await pipelines).IsNotEmpty();
        await Assert.That(await test.Snapshots.CountAsync(project.CacheKey)).IsEqualTo(0);
    }

    /// <summary>
    /// Each of these makes the connection anew first and deletes after: the read of the one before was not ended, and another
    /// person's answer lay where the new person reads.
    /// </summary>
    [Test]
    [Arguments("another person", "clear")]
    [Arguments("another person", "disconnect")]
    [Arguments("team", "clear")]
    [Arguments("profile", "clear")]
    [Arguments("project", "disconnect")]
    [Arguments("project", "clear")]
    public async Task A_read_of_a_connection_replaced_before_the_deletion_stores_nothing_after_it(string replacedBy, string deletion)
    {
        using var two = new TwoProjects();
        using var test = two.Fixtures.Services();
        var service = test.Services.Connection;
        service.LoadSaved();
        var before = service.Primary!;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = 0;
        two.Fixtures.Capture.Hold = uri =>
        {
            if (!uri.Contains("/_apis/build/definitions", StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            Interlocked.Increment(ref asked);
            return release.Task;
        };
        var pipelines = PipelineDefinitions.For(before, test.Sync).GetAsync([], CancellationToken.None);
        await Wait.UntilAsync(() => Volatile.Read(ref asked) == 1, "the read is sent");

        switch (replacedBy)
        {
            case "another person":
                await service.SaveAsync(before.Organization, "their-token", before.Project, before.ProjectId, before.Team, before.TeamId, "Someone Else", Guid.NewGuid());
                break;
            case "team":
                await service.SaveAsync(before.Organization, null, before.Project, before.ProjectId, "T", Guid.NewGuid(), "Alex Example", DefaultFixtures.Me);
                break;
            case "profile":
                service.ApplyProfile(ConnectionProfile.None, null);
                break;
            default:
                await SaveAsync(service, two.Second, null);
                break;
        }

        await Assert.That(service.Primary).IsNotSameReferenceAs(before);
        await Assert.That(before.Ended.IsCancellationRequested).IsFalse();
        await (deletion == "clear" ? service.ClearCachedDataAsync() : service.DisconnectAsync());
        release.SetResult();

        await Assert.That(await pipelines).IsNotEmpty();
        await Assert.That(await test.Snapshots.CountAsync(before.CacheKey)).IsEqualTo(0);
        await Assert.That(service.Primary?.Ended.IsCancellationRequested ?? false).IsFalse();
    }

    /// <summary>The question said the profile is replaced, and the one there stayed.</summary>
    [Test]
    public async Task A_profile_file_without_sections_replaces_a_listed_projects_profile_which_can_be_exported_first()
    {
        using var folder = new TempFolder();
        using var two = new TwoProjects();
        using var test = two.Services(defaultIsSecond: true);
        var (service, actions) = (test.Services.Connection, test.Services.Actions);
        var text = $$"""{ "name": "Empty", "organizationUrl": "{{two.First.Organization.BaseUri}}", "project": "Sample Project", "team": "Sample Project Team" }""";
        var file = folder.File("listed.profile.json");
        test.Dialogs.NextSave = file;

        var applying = test.Services.Switcher.ApplyAsync(ProfileReader.Check(text, "Profile").Profile!, text, "Empty");
        await Wait.UntilAsync(() => actions.Pending is not null);
        await Assert.That(actions.Pending!.Title).IsEqualTo("Replace the team profile of Sample Project?");
        await actions.RunOfferCommand.ExecuteAsync(null);
        await Assert.That(await File.ReadAllTextAsync(file)).Contains("deploy_prod");
        actions.Confirm();

        await Assert.That(await applying).IsTrue();
        await Assert.That(service.Primary!.Project).IsEqualTo("Sample Project");
        await Assert.That(service.Primary.Profile).IsEqualTo(ConnectionProfile.None);
        await Assert.That(service.ProfileDocument).IsEqualTo(text);
    }

    [Test]
    public async Task Disconnect_removes_everything_of_every_project()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        var service = test.Services.Connection;
        var (one, other) = (service.Projects[0], service.Projects[1]);
        using var first = PullRequestLists.Acquire(one, test.Sync);
        using var second = PullRequestLists.Acquire(other, test.Sync);
        await first.Value.WhenLoadedAsync();
        await second.Value.WhenLoadedAsync();

        await service.DisconnectAsync();

        await Assert.That(service.Projects).IsEmpty();
        await Assert.That(service.Session).IsNull();
        await Assert.That(test.Services.Settings.Current.Connection).IsNull();
        await Assert.That(await test.Snapshots.CountAsync(one.CacheKey)).IsEqualTo(0);
        await Assert.That(await second.Value.CreatedSource.RefreshNowAsync()).IsFalse();
        await Assert.That(test.Secrets.Read(ConnectionService.SecretKey(one.Organization))).IsNull();
    }

    /// <summary>A session is new after both, and the transport tells only the last one made about people.</summary>
    [Test]
    [Arguments("profile")]
    [Arguments("clear")]
    public async Task A_profile_applied_and_Clear_stored_lists_keep_every_project_on_one_session(string what)
    {
        using var two = new TwoProjects();
        using var test = two.Services(defaultIsSecond: true);
        var service = test.Services.Connection;
        var before = service.Projects;
        var changed = 0;
        service.Changed += (_, _) => changed++;

        if (what == "profile")
        {
            await Assert.That(service.ApplyProfile(ConnectionProfile.None with { Release = new ReleaseRhythm(null, null, 2, null) }, null)).IsTrue();
        }
        else
        {
            await service.ClearCachedDataAsync();
        }

        await Assert.That(changed).IsEqualTo(1);
        await Assert.That(service.Projects.Select(p => p.Key)).IsEquivalentTo(before.Select(p => p.Key));
        await Assert.That(service.Projects.All(p => ReferenceEquals(p.Session, service.Session) && ReferenceEquals(p.Http, before[0].Http))).IsTrue();
        await Assert.That(service.Session).IsNotSameReferenceAs(before[0].Session);
        await Assert.That(service.Projects[1].Profile).IsSameReferenceAs(before[1].Profile);
        await Assert.That(service.Projects[1].Memory).IsSameReferenceAs(before[1].Memory);
        await Assert.That(test.Services.Settings.Current.Connection!.MoreProjects!.Single().Profile.HasDeployments).IsTrue();

        await LoadPullRequests.CreatedByMeAsync(service.Projects[1], CancellationToken.None);
        await Assert.That(service.Primary!.Descriptors.Find("5a3c1e00-0000-4000-8000-000000000011")).IsNotNull();
    }

    [Test]
    public async Task A_new_token_a_new_team_and_a_check_of_the_token_keep_the_other_projects()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        var service = test.Services.Connection;
        var before = service.Projects;

        await service.VerifyAsync();
        await Assert.That(test.Services.Settings.Current.Connection!.MoreProjects!.Count).IsEqualTo(1);

        await SaveAsync(service, before[0], "another-token");

        await Assert.That(service.Projects.Select(p => p.Key)).IsEquivalentTo(before.Select(p => p.Key));
        await Assert.That(service.Projects.All(p => ReferenceEquals(p.Session, service.Session))).IsTrue();
        await Assert.That(service.Projects[1].Http).IsNotSameReferenceAs(before[1].Http);
        await Assert.That(service.Projects[1].Memory).IsSameReferenceAs(before[1].Memory);

        // The token is the organisation's: once in the secret store, never in the settings.
        await Assert.That(test.Secrets.Read(ConnectionService.SecretKey(before[0].Organization))).IsEqualTo("another-token");
        var written = await File.ReadAllTextAsync(test.Services.Paths.SettingsFile);
        await Assert.That(written).DoesNotContain("another-token");
        await Assert.That(written).DoesNotContain(FixtureMode.Token);
    }

    [Test]
    public async Task Another_organisation_takes_none_of_the_projects_along()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        var service = test.Services.Connection;
        await Assert.That(AdoOrganization.TryParse("https://dev.azure.com/another-sample", out var organization, out _)).IsTrue();

        await service.SaveAsync(organization!, "their-token", "P", Guid.Parse("5a3c1e00-0000-4000-8000-000000000901"), "T", Guid.Parse("5a3c1e00-0000-4000-8000-000000000902"), "Alex Example");

        await Assert.That(service.Projects.Select(p => p.Project)).IsEquivalentTo(["P"]);
        await Assert.That(test.Services.Settings.Current.Connection!.MoreProjects).IsNull();
    }

    [Test]
    public async Task Connecting_to_one_of_the_other_projects_changes_places_each_with_its_own_profile()
    {
        using var two = new TwoProjects();
        using var test = two.Services(defaultIsSecond: true);
        var service = test.Services.Connection;
        var other = service.Projects[1];

        await SaveAsync(service, other, null);

        await Assert.That(string.Join(", ", service.Projects.Select(p => $"{p.Project} {p.IsFirst} {p.Profile.HasDeployments}")))
            .IsEqualTo("Sample Project True True, Billing Engine False False");
        await Assert.That(test.Services.Settings.Current.Connection!.MoreProjects!.Single().Project).IsEqualTo("Billing Engine");
    }

    /// <summary>The profile of the one left was given to the other, whose own was gone; Undo then had nothing to put back.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Switching_to_one_of_the_others_and_Undo_keep_both_profiles_and_how_it_is_followed(bool keepProfile)
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        var service = test.Services.Connection;
        await service.RemoveProjectAsync(two.Second.Key);
        service.AddProject(TwoProjects.Saved(two.Second, ProjectFollow.WhatNeedsMe) with { ProfileDocument = "{ \"name\": \"Ledger\" }" });
        var before = test.Services.Settings.Current.Connection!;
        test.Services.Settings.Update(s => s with { PipelineRuns = s.PipelineRunOptions with { HiddenRuns = [new HiddenRun(two.First.CacheKey, 1, test.Time.GetUtcNow())] } });

        await Assert.That(await test.Services.Switcher.SwitchAsync(
            new ConnectOption(two.Second.ProjectId, two.Second.Project), new ConnectOption(two.Second.TeamId, two.Second.Team), keepProfile)).IsTrue();

        await Assert.That(service.Primary!.Project).IsEqualTo("Billing Engine");
        await Assert.That(service.ProfileDocument).IsEqualTo("{ \"name\": \"Ledger\" }");
        await Assert.That(service.Primary.Profile.HasDeployments).IsFalse();
        await Assert.That(service.Projects[1].Profile.HasDeployments).IsTrue();
        await Assert.That(test.Services.Actions.LastResult!.Message).DoesNotContain("profile");

        // A run hidden without a project was the first project's: it still is, now that another one is the first.
        await Assert.That(test.Services.Settings.Current.PipelineRuns!.HiddenRuns!.Single().Is(service.Projects[1], 1)).IsTrue();
        await Assert.That(test.Services.Settings.Current.PipelineRuns!.HiddenRuns!.Single().Is(service.Primary, 1)).IsFalse();

        test.Services.Actions.PendingUndo!.Run();
        await test.Sync.WhenSettledAsync();

        await Assert.That(service.Primary!.Project).IsEqualTo("Sample Project");
        await Assert.That(service.Primary.Profile.HasDeployments).IsTrue();
        await Assert.That(service.Projects[1].Follow).IsEqualTo(ProjectFollow.WhatNeedsMe);
        await Assert.That(test.Services.Settings.Current.Connection!.MoreProjects!.Single()).IsEqualTo(before.MoreProjects!.Single());
    }

    /// <summary>With the organisation's key alone, a refusal in one project hid the pages of the other.</summary>
    [Test]
    public async Task What_another_project_refuses_leaves_nothing_of_the_first_out()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        var access = test.Services.Access;
        var (one, other) = (test.Services.Connection.Projects[0], test.Services.Connection.Projects[1]);
        two.SecondCapture.Status = (_, uri) => uri.Contains("/_apis/git/pullrequests", StringComparison.Ordinal) ? System.Net.HttpStatusCode.Forbidden : null;
        using var second = PullRequestLists.Acquire(other, test.Sync);
        await second.Value.WhenLoadedAsync();
        await second.Value.CreatedSource.RefreshNowAsync();
        await second.Value.CreatedSource.RefreshNowAsync();
        await test.Sync.WhenSettledAsync();

        await Assert.That(second.Value.Error).IsNotNull();
        await Assert.That(access.Current.Areas).IsEmpty();

        // It is kept for the project that refuses, and goes with it.
        await Assert.That(test.Sync.IsRefused(other.Key, AccessArea.PullRequests)).IsTrue();
        await Assert.That(test.Sync.IsRefused(one.Key, AccessArea.PullRequests)).IsFalse();
        await Assert.That(test.Services.Settings.Current.MoreAccess!.Single().ProjectId).IsEqualTo(other.ProjectId);

        // And what the first refuses says nothing of the other.
        test.Services.Settings.Update(s => s with { Access = AccessSettings.Of(s).WithRefused([AccessArea.Approvals], test.Time.GetUtcNow()) });
        await Assert.That(test.Sync.IsRefused(one.Key, AccessArea.Approvals)).IsTrue();
        await Assert.That(test.Sync.IsRefused(other.Key, AccessArea.Approvals)).IsFalse();

        await test.Services.Connection.RemoveProjectAsync(other.Key);
        await Assert.That(test.Services.Settings.Current.MoreAccess).IsNull();
        await Assert.That(test.Sync.IsRefused(one.Key, AccessArea.Approvals)).IsTrue();
    }

    [Test]
    public async Task The_two_projects_fixture_set_has_a_second_project_that_answers()
    {
        await Assert.That(FixtureMode.TryLoad(Path.Combine(AppContext.BaseDirectory, "fixtures", "two-projects"), out var mode, out var error)).IsTrue().Because(error ?? string.Empty);
        using var fixtures = mode!;
        using var test = TestServices.Over(fixtures.Handler);
        fixtures.Seed(test.Services.Settings, test.Secrets, DevOpsDeck.App.Shared.Design.ThemePreference.Dark);
        await Assert.That(test.Services.Connection.LoadSaved()).IsTrue();
        var projects = test.Services.Connection.Projects;

        await Assert.That((await LoadPullRequests.CreatedByMeAsync(projects[0], CancellationToken.None)).Items.Select(i => i.Id)).Contains(4821);
        await Assert.That((await LoadPullRequests.CreatedByMeAsync(projects[1], CancellationToken.None)).Items.Select(i => i.Id)).IsEquivalentTo([6101]);

        // What is asked of the organisation is answered for the project it is about.
        var teams = new List<string?>();
        await foreach (var team in projects[1].Session.Core.ListTeamsAsync(projects[1].ProjectId.ToString("D")))
        {
            teams.Add(team.Name);
        }

        await Assert.That(teams).Contains("Ledger");
        await Assert.That((await projects[1].WorkItems.GetBatchAsync([6001], ["System.Id"], CancellationToken.None)).Select(i => i.Id)).Contains(6001);
        await Assert.That((await projects[0].WorkItems.GetBatchAsync([4101], ["System.Id"], CancellationToken.None)).Select(i => i.Id)).Contains(4101);
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
    }

    private static Task<string?> SaveAsync(ConnectionService service, ActiveConnection to, string? token) =>
        service.SaveAsync(to.Organization, token, to.Project, to.ProjectId, to.Team, to.TeamId, "Alex Example", DefaultFixtures.Me);

    private static async Task<bool> StoredAsync(TestServices test, ActiveConnection connection) =>
        await test.Snapshots.GetAsync(connection.CacheKey, LoadPullRequests.CreatedByMeKey(connection), LoadPullRequests.ListType) is not null;

    private static async Task SettleAsync(MainWindowViewModel shell, TestServices test)
    {
        await shell.WhenIdleAsync();
        await test.Sync.WhenSettledAsync();
    }
}
