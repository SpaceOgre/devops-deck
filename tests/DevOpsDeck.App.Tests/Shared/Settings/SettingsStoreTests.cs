using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Settings;

public class SettingsStoreTests
{
    [Test]
    public async Task A_missing_file_gives_the_defaults()
    {
        using var folder = new TempFolder();
        var store = new SettingsStore(folder.File("settings.json"));

        await Assert.That(store.Current).IsEqualTo(AppSettings.Default);
        await Assert.That(store.LoadError).IsNull();
    }

    [Test]
    public async Task Auto_complete_options_round_trip_and_an_older_file_without_them_reads_the_defaults()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");

        await File.WriteAllTextAsync(path, """{ "theme": "Dark", "listPaneWidth": 600 }""");
        var old = new SettingsStore(path).Current;
        await Assert.That(old.AutoComplete).IsNull();
        await Assert.That(old.AutoCompleteOptions).IsEqualTo(new AutoCompleteDefaults(DeleteSourceBranch: true, TransitionWorkItems: false));

        new SettingsStore(path).Update(s => s with { AutoComplete = new AutoCompleteDefaults(false, true) });
        var read = new SettingsStore(path).Current;
        await Assert.That(read.AutoCompleteOptions).IsEqualTo(new AutoCompleteDefaults(false, true));
        await Assert.That(read.Theme).IsEqualTo(ThemePreference.Dark);
        await Assert.That(await File.ReadAllTextAsync(path)).Contains("\"autoComplete\": {");

        // A group with one option left out keeps that option's default.
        await File.WriteAllTextAsync(path, """{ "autoComplete": { "transitionWorkItems": true } }""");
        await Assert.That(new SettingsStore(path).Current.AutoCompleteOptions).IsEqualTo(new AutoCompleteDefaults(true, true));
    }

    [Test]
    public async Task The_close_button_choice_round_trips_by_name_and_an_older_file_without_it_exits()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");

        await File.WriteAllTextAsync(path, """{ "theme": "Dark" }""");
        await Assert.That(new SettingsStore(path).Current.Window).IsNull();
        await Assert.That(new SettingsStore(path).Current.WindowOptions).IsEqualTo(new WindowSettings(CloseWindowAction.Exit, TrayExplained: false));

        new SettingsStore(path).Update(s => s with { Window = new WindowSettings(CloseWindowAction.KeepRunningInTray, TrayExplained: true) });
        await Assert.That(await File.ReadAllTextAsync(path)).Contains("\"onClose\": \"KeepRunningInTray\"");
        await Assert.That(new SettingsStore(path).Current.WindowOptions.KeepsRunningInTray).IsTrue();
    }

    [Test]
    public async Task The_merge_queue_page_switch_round_trips_and_an_older_file_shows_the_page()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");

        await File.WriteAllTextAsync(path, """{ "theme": "Dark" }""");
        await Assert.That(new SettingsStore(path).Current.MergeQueue).IsNull();
        await Assert.That(new SettingsStore(path).Current.MergeQueueOptions.ShowPage).IsTrue();

        new SettingsStore(path).Update(s => s with { MergeQueue = new MergeQueuePageSettings(ShowPage: false) });
        await Assert.That(await File.ReadAllTextAsync(path)).Contains("\"showPage\": false");
        await Assert.That(new SettingsStore(path).Current.MergeQueueOptions.ShowPage).IsFalse();
    }

    [Test]
    public async Task A_hand_edited_merge_queue_choice_with_null_or_blank_entries_is_ignored()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        var one = new ProjectKey("https://dev.azure.com/fabrikam-sample/", new Guid("5a3c1e00-0000-4000-8000-000000000101")).ToString();
        await File.WriteAllTextAsync(path, $$"""
            { "mergeQueue": { "chosen": [ null, { "project": "{{one}}" }, { "project": "{{one}}", "repository": "", "branch": "main" },
              { "project": "{{one}}", "repository": "orders-api", "branch": "main" } ] } }
            """);

        var options = new SettingsStore(path).Current.MergeQueueOptions;

        await Assert.That(options.ChosenIn(one)).IsEqualTo(new ChosenMergeQueueSetting(one, "orders-api", "main"));
        await Assert.That(options.WithChosen(one, null, null).Chosen).IsNull();
        await Assert.That(new SettingsStore(folder.File("other.json")).Current.MergeQueueOptions.ChosenIn(one)).IsNull();
    }

    [Test]
    public async Task The_merge_queue_choice_round_trips_per_project_and_an_older_file_shows_all_queues()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        var one = new ProjectKey("https://dev.azure.com/fabrikam-sample/", new Guid("5a3c1e00-0000-4000-8000-000000000101")).ToString();
        var other = new ProjectKey("https://dev.azure.com/fabrikam-sample/", new Guid("5a3c1e00-0000-4000-8000-000000000102")).ToString();

        // Written before the choice existed: all queues, and the switch kept.
        await File.WriteAllTextAsync(path, """{ "mergeQueue": { "showPage": false } }""");
        await Assert.That(new SettingsStore(path).Current.MergeQueueOptions.ChosenIn(one)).IsNull();
        await Assert.That(new SettingsStore(path).Current.MergeQueueOptions.ShowPage).IsFalse();

        new SettingsStore(path).Update(s => s with { MergeQueue = s.MergeQueueOptions.WithChosen(one, "orders-api", "release/2026.12") });
        await Assert.That(await File.ReadAllTextAsync(path)).Contains("\"repository\": \"orders-api\"");
        var saved = new SettingsStore(path).Current.MergeQueueOptions;
        await Assert.That(saved.ChosenIn(one)).IsEqualTo(new ChosenMergeQueueSetting(one, "orders-api", "release/2026.12"));
        await Assert.That(saved.ChosenIn(other)).IsNull();
        await Assert.That(saved.ShowPage).IsFalse();

        // Another project keeps its own; All queues removes the entry.
        var both = saved.WithChosen(other, "billing-web", "main");
        await Assert.That(both.ChosenIn(one)!.Branch).IsEqualTo("release/2026.12");
        await Assert.That(both.WithChosen(one, null, null).WithChosen(other, null, null).Chosen).IsNull();
    }

    [Test]
    public async Task The_pipelines_window_and_hidden_pipelines_round_trip_per_project_and_an_older_file_reads_7_days_and_none()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        var one = new ProjectKey("https://dev.azure.com/fabrikam-sample/", new Guid("5a3c1e00-0000-4000-8000-000000000101")).ToString();
        var other = new ProjectKey("https://dev.azure.com/fabrikam-sample/", new Guid("5a3c1e00-0000-4000-8000-000000000102")).ToString();

        // Written before the window and the hide-list existed: only the scope.
        await File.WriteAllTextAsync(path, """{ "pipelineRuns": { "scope": "Mine" } }""");
        var older = new SettingsStore(path).Current.PipelineRunOptions;
        await Assert.That(older.Scope).IsEqualTo(PipelineRunScope.Mine);
        await Assert.That(older.Window).IsEqualTo(7);
        await Assert.That(older.HiddenIn(one)).IsEmpty();

        new SettingsStore(path).Update(s => s with { PipelineRuns = s.PipelineRunOptions.WithHidden(one, [52, 46, 46]) with { WindowDays = 30 } });
        var saved = new SettingsStore(path).Current.PipelineRunOptions;
        await Assert.That(saved.Window).IsEqualTo(30);
        await Assert.That(saved.HiddenIn(one)).IsEquivalentTo([46, 52], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(saved.HiddenIn(other)).IsEmpty();
        await Assert.That(await File.ReadAllTextAsync(path)).Contains("\"windowDays\": 30");

        // Another project keeps its own list; emptying one drops its entry.
        var both = saved.WithHidden(other, [41]);
        await Assert.That(both.Hidden!.Count).IsEqualTo(2);
        await Assert.That(both.WithHidden(one, []).Hidden!.Select(h => h.Project)).IsEquivalentTo([other]);
        await Assert.That(both.WithHidden(one, []).WithHidden(other, []).Hidden).IsNull();

        // A window the page does not offer reads as 7 days.
        await Assert.That((saved with { WindowDays = 14 }).Window).IsEqualTo(7);
    }

    [Test]
    public async Task The_diff_mode_round_trips_by_name_and_an_older_file_without_it_reads_unified()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");

        await File.WriteAllTextAsync(path, """{ "theme": "Dark" }""");
        await Assert.That(new SettingsStore(path).Current.Diff).IsNull();
        await Assert.That(new SettingsStore(path).Current.DiffOptions.Mode).IsEqualTo(DevOpsDeck.App.Shared.Design.Diff.DiffMode.Unified);

        new SettingsStore(path).Update(s => s with { Diff = new DiffSettings(DevOpsDeck.App.Shared.Design.Diff.DiffMode.SideBySide) });
        await Assert.That(new SettingsStore(path).Current.DiffOptions.Mode).IsEqualTo(DevOpsDeck.App.Shared.Design.Diff.DiffMode.SideBySide);
        await Assert.That(await File.ReadAllTextAsync(path)).Contains("\"mode\": \"SideBySide\"");
    }

    [Test]
    public async Task Whole_file_round_trips_and_an_older_file_without_it_reads_off()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");

        await File.WriteAllTextAsync(path, """{ "diff": { "mode": "SideBySide" } }""");
        await Assert.That(new SettingsStore(path).Current.DiffOptions.WholeFile).IsFalse();
        await Assert.That(new SettingsStore(path).Current.DiffOptions.Mode).IsEqualTo(DevOpsDeck.App.Shared.Design.Diff.DiffMode.SideBySide);

        new SettingsStore(path).Update(s => s with { Diff = s.DiffOptions with { WholeFile = true } });
        await Assert.That(new SettingsStore(path).Current.DiffOptions.WholeFile).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(path)).Contains("\"wholeFile\": true");
    }

    [Test]
    public async Task The_comment_order_round_trips_and_an_older_file_without_it_reads_newest_first()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");

        await File.WriteAllTextAsync(path, """{ "diff": { "mode": "SideBySide" } }""");
        await Assert.That(new SettingsStore(path).Current.CommentOptions.Order).IsEqualTo(ThreadOrder.NewestFirst);

        new SettingsStore(path).Update(s => s with { Comments = s.CommentOptions with { Order = ThreadOrder.OldestFirst } });
        await Assert.That(new SettingsStore(path).Current.CommentOptions.Order).IsEqualTo(ThreadOrder.OldestFirst);
        await Assert.That(await File.ReadAllTextAsync(path)).Contains("\"order\": \"OldestFirst\"");
    }

    [Test]
    [Arguments("\"Sideways\"")]
    [Arguments("7")]
    [Arguments("-1")]
    [Arguments("null")]
    [Arguments("{ \"x\": 1 }")]
    [Arguments("true")]
    public async Task An_unknown_comment_order_reads_newest_first_and_keeps_the_rest_of_the_file(string order)
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        await File.WriteAllTextAsync(path, $$"""{ "diff": { "mode": "SideBySide" }, "comments": { "order": {{order}} } }""");

        var settings = new SettingsStore(path).Current;

        await Assert.That(settings.CommentOptions.Order).IsEqualTo(ThreadOrder.NewestFirst);
        await Assert.That(settings.DiffOptions.Mode).IsEqualTo(DevOpsDeck.App.Shared.Design.Diff.DiffMode.SideBySide);
    }

    [Test]
    public async Task A_comment_order_reads_in_any_case_and_as_its_number()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        foreach (var (order, expected) in new[] { ("\"oldestFirst\"", ThreadOrder.OldestFirst), ("\"NEWESTFIRST\"", ThreadOrder.NewestFirst), ("1", ThreadOrder.OldestFirst) })
        {
            await File.WriteAllTextAsync(path, $$"""{ "comments": { "order": {{order}} } }""");
            await Assert.That(new SettingsStore(path).Current.CommentOptions.Order).IsEqualTo(expected);
        }
    }

    [Test]
    public async Task Saved_pull_request_views_round_trip_and_an_older_file_without_them_reads_none()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");

        await File.WriteAllTextAsync(path, """{ "theme": "Dark" }""");
        var old = new SettingsStore(path).Current;
        await Assert.That(old.PullRequestViews).IsNull();
        await Assert.That(old.PullRequestViewOptions.Views).IsEmpty();
        await Assert.That(old.PullRequestViewOptions.LastView).IsNull();

        var view = new SavedPullRequestView("Billing", PullRequestScope.AllActive, new PullRequestFilter(Repository: "billing-web", Draft: DraftFilter.NoDrafts));
        new SettingsStore(path).Update(s => s with { PullRequestViews = new PullRequestViewSettings([view], "Billing") });
        var read = new SettingsStore(path).Current.PullRequestViewOptions;
        await Assert.That(read.Views.Single()).IsEqualTo(view);
        await Assert.That(read.LastView).IsEqualTo("Billing");
        var json = await File.ReadAllTextAsync(path);
        await Assert.That(json).Contains("\"pullRequestViews\": {");
        await Assert.That(json).Contains("\"scope\": \"AllActive\"");
    }

    [Test]
    public async Task A_saved_view_keeps_flagged_by_me_and_one_saved_before_it_reads_off()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");

        // A view saved before the flag filter existed: no "flaggedByMe".
        await File.WriteAllTextAsync(path, """{ "pullRequestViews": { "saved": [ { "name": "Old", "scope": "Mine", "filter": { "repository": "orders-api" } } ] } }""");
        await Assert.That(new SettingsStore(path).Current.PullRequestViewOptions.Views.Single().Filter).IsEqualTo(new PullRequestFilter(Repository: "orders-api"));

        var view = new SavedPullRequestView("Started", PullRequestScope.Mine, new PullRequestFilter(FlaggedByMe: true));
        new SettingsStore(path).Update(s => s with { PullRequestViews = new PullRequestViewSettings([view], "Started") });

        await Assert.That(new SettingsStore(path).Current.PullRequestViewOptions.Views.Single().Filter.FlaggedByMe).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(path)).Contains("\"flaggedByMe\": true");
    }

    [Test]
    public async Task A_saved_view_keeps_the_abandoned_tick_and_one_saved_before_it_reads_off()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");

        // A view saved before the abandoned tick existed: no "abandoned".
        await File.WriteAllTextAsync(path, """{ "pullRequestViews": { "saved": [ { "name": "Old", "scope": "AllActive", "filter": { "flaggedByMe": true } } ] } }""");
        var old = new SettingsStore(path).Current.PullRequestViewOptions.Views.Single().Filter;
        await Assert.That(old.Abandoned).IsFalse();
        await Assert.That(old).IsEqualTo(new PullRequestFilter(FlaggedByMe: true));

        var view = new SavedPullRequestView("Closed lately", PullRequestScope.AllActive, new PullRequestFilter(Repository: "orders-api", Abandoned: true));
        new SettingsStore(path).Update(s => s with { PullRequestViews = new PullRequestViewSettings([view], "Closed lately") });

        await Assert.That(new SettingsStore(path).Current.PullRequestViewOptions.Views.Single()).IsEqualTo(view);
        await Assert.That(await File.ReadAllTextAsync(path)).Contains("\"abandoned\": true");
    }

    [Test]
    public async Task Saved_settings_read_back_in_a_new_store()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        var connection = new SavedConnection("https://dev.azure.com/sample-org/", "Sample Project", Guid.NewGuid(), "Sample Team", Guid.NewGuid(), "Test User");

        new SettingsStore(path).Save(new AppSettings(ThemePreference.Light, connection));
        var read = new SettingsStore(path).Current;

        await Assert.That(read.Theme).IsEqualTo(ThemePreference.Light);
        await Assert.That(read.Connection).IsEqualTo(connection);
        await Assert.That(await File.ReadAllTextAsync(path)).Contains("\"theme\": \"Light\"");
    }

    [Test]
    public async Task A_saved_connection_keeps_the_profile_sections_flat_as_before()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        // settings.json as written before the profile's sections became one record in code.
        await File.WriteAllTextAsync(path, """
            {
              "theme": "Dark",
              "connection": {
                "organizationUrl": "https://dev.azure.com/sample-org/",
                "project": "Sample Project",
                "projectId": "5a3c1e00-0000-4000-8000-000000000101",
                "team": "Sample Team",
                "teamId": "5a3c1e00-0000-4000-8000-000000000201",
                "signedInAs": "Test User",
                "mergeQueue": { "statusContext": "release-train/position", "priorityLabel": "priority" },
                "pullRequests": { "defaultMergeStrategy": "rebase" },
                "release": { "releasingDays": 4 }
              }
            }
            """);
        var store = new SettingsStore(path);

        var profile = store.Current.Connection!.Profile;
        store.Save(store.Current);
        var written = await File.ReadAllTextAsync(path);

        await Assert.That(profile.MergeQueue!.StatusContext).IsEqualTo("release-train/position");
        await Assert.That(profile.PullRequests!.DefaultMergeStrategy).IsEqualTo(DevOpsDeck.AzureDevOps.Dtos.PullRequestMergeStrategy.Rebase);
        await Assert.That(profile.Release!.ReleasingDays).IsEqualTo(4);
        await Assert.That(written).Contains("\"releasingDays\": 4");
        await Assert.That(written).DoesNotContain("\"profile\"");
        await Assert.That(new SettingsStore(path).Current.Connection!.Profile).IsEqualTo(profile);
    }

    [Test]
    public async Task A_connection_saved_before_alternatives_reads_and_saves_its_when_as_it_was()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        await File.WriteAllTextAsync(path, """
            { "connection": { "organizationUrl": "https://dev.azure.com/sample-org/", "project": "P",
              "projectId": "5a3c1e00-0000-4000-8000-000000000101", "team": "T", "teamId": "5a3c1e00-0000-4000-8000-000000000201",
              "environments": [ { "name": "Test" } ],
              "deployments": {
                "targets": [ { "app": "orders-api", "environment": "Test", "pipelines": [51], "stage": "deploy_test", "when": { "deployApi": "true" } } ],
                "parameterDefaults": { "deployApi": "true" },
                "deploy": { "pipeline": 51, "modes": [ { "name": "Release", "ref": "tag" } ], "parts": [ { "parameter": "deployApi" } ] } } } }
            """);

        var store = new SettingsStore(path);
        var read = store.Current.Connection!.Profile;
        await Assert.That(read.Target("orders-api/Test")!.When!.Single()["deployApi"]).IsEqualTo("true");
        await Assert.That(read.Deployments!.PipelineParameterDefaults).IsNull();
        await Assert.That(read.Deployments.AppDeploys).IsNull();
        await Assert.That(read.Deployments.Deploy!.Modes![0].Parts).IsNull();
        await Assert.That(read.Deployments.Deploy.PartsOf(read.Deployments.Deploy.Modes[0]).Single().Parameter).IsEqualTo("deployApi");

        // Saved again: one group stays the map, and no newer property is written.
        store.Save(store.Current);
        var written = string.Concat((await File.ReadAllTextAsync(path)).Where(c => !char.IsWhiteSpace(c)));
        await Assert.That(written).Contains("\"when\":{\"deployApi\":\"true\"}");
        await Assert.That(written).DoesNotContain("pipelineParameterDefaults");
        await Assert.That(written).DoesNotContain("appDeploys");
        await Assert.That(new SettingsStore(path).Current.Connection!.Profile.Target("orders-api/Test")!.When!.Single()["deployApi"]).IsEqualTo("true");
    }

    [Test]
    public async Task The_described_merge_queue_round_trips_and_an_older_connection_describes_no_statuses()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        var queue = SampleMergeQueue.Settings;
        new SettingsStore(path).Save(new AppSettings(Connection: SavedConnection.Create(
            "https://dev.azure.com/sample-org/", "Sample Project", Guid.NewGuid(), "Sample Team", Guid.NewGuid(), "Test User", null,
            new DevOpsDeck.App.Shared.Profiles.ConnectionProfile(queue))));

        var read = new SettingsStore(path).Current.Connection!.Profile.MergeQueue!;
        await Assert.That(read.Statuses!).IsEquivalentTo(queue.Statuses!, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(read with { Statuses = queue.Statuses }).IsEqualTo(queue);
        await Assert.That(read.IsJoinedByAutoComplete).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(path)).DoesNotContain("describesStatuses");

        await File.WriteAllTextAsync(path, """
            { "connection": { "organizationUrl": "https://dev.azure.com/sample-org/", "project": "P",
              "projectId": "5a3c1e00-0000-4000-8000-000000000101", "team": "T", "teamId": "5a3c1e00-0000-4000-8000-000000000201",
              "mergeQueue": { "statusContext": "release-train/position", "priorityLabel": "express" } } }
            """);
        var older = new SettingsStore(path).Current.Connection!.Profile.MergeQueue!;
        await Assert.That(older.StatusContext).IsEqualTo("release-train/position");
        await Assert.That(older.DescribesStatuses).IsFalse();
        await Assert.That(older.IsJoinedByAutoComplete).IsFalse();
    }

    [Test]
    public async Task The_deployment_sections_round_trip_and_an_older_connection_has_none()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        var profile = new DevOpsDeck.App.Shared.Profiles.ConnectionProfile(
            Release: new DevOpsDeck.App.Shared.Profiles.ReleaseRhythm(null, null, 4, null, "monday-of-last-week", "monday"),
            Environments: [new("Test", "#E07B39", "Custom.OnTest"), new("Prod", null, null, true)],
            Deployments: new(
                [new("orders-api", "Test", [51, 53], "deploy_test", "Test", DevOpsDeck.App.Shared.Profiles.DeploySource.Tag, [new Dictionary<string, string> { ["deployApi"] = "true" }], 15),
                 new("web", "Prod", [50], "deploy_prod", Source: DevOpsDeck.App.Shared.Profiles.DeploySource.Branch, Rollback: false)],
                new Dictionary<string, string> { ["deployApi"] = "true" },
                new(51, [new("Release", "tag", new Dictionary<string, string> { ["environment"] = "Release" }, ["Test", "Prod"])], [new("deployApi", "API")]),
                new(53, "environment", "redeployOf", [new("deployApi", "API", true)])),
            Versioning: new("orders-api", "v{major}.{minor}.{patch}", "main", "release/{major}.{minor}", true, [-3, 7]));
        var store = new SettingsStore(path);
        store.Save(new AppSettings(Connection: SavedConnection.Create(
            "https://dev.azure.com/sample-org/", "Sample Project", Guid.NewGuid(), "Sample Team", Guid.NewGuid(), "Test User", null, profile)));

        var read = new SettingsStore(path).Current.Connection!.Profile;
        var written = await File.ReadAllTextAsync(path);

        await Assert.That(read.Release).IsEqualTo(profile.Release);
        await Assert.That(read.EnvironmentList).IsEquivalentTo(profile.EnvironmentList, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(read.Targets.Select(t => t.Key)).IsEquivalentTo(["orders-api/Test", "web/Prod"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(read.Target("orders-api/Test")!.Pipelines).IsEquivalentTo([51, 53], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(read.Target("orders-api/Test")!.When![0]["deployApi"]).IsEqualTo("true");
        await Assert.That(read.Target("orders-api/Test")!.Runs).IsEqualTo(15);
        await Assert.That(read.Target("web/Prod")!.Source).IsEqualTo(DevOpsDeck.App.Shared.Profiles.DeploySource.Branch);
        await Assert.That(read.Target("web/Prod")!.Rollback).IsFalse();
        await Assert.That(read.Deployments!.Deploy!.Modes![0].Parameters!["environment"]).IsEqualTo("Release");
        await Assert.That(read.Deployments.Deploy.Parts![0]).IsEqualTo(new DevOpsDeck.App.Shared.Profiles.DeployPart("deployApi", "API"));
        await Assert.That(read.Deployments.Redeploy!.SourceRunParameter).IsEqualTo("redeployOf");
        await Assert.That(read.Deployments.Redeploy.Parts![0].Default).IsTrue();
        await Assert.That(read.Versioning!.FreezeWindow).IsEqualTo((-3, 7));
        await Assert.That(read.IsProduction("Prod")).IsTrue();
        // Flat beside the project, as the older sections are, and nothing worked out is written.
        await Assert.That(written).Contains("\"deployments\": {");
        await Assert.That(written).Contains("\"versioning\": {");
        await Assert.That(written).Contains("\"source\": \"Branch\"");
        await Assert.That(written).DoesNotContain("\"key\"");
        await Assert.That(written).DoesNotContain("\"mainBranchName\"");

        // A settings file written before this step: its connection reads with none of the new sections.
        await File.WriteAllTextAsync(path, """
            { "connection": { "organizationUrl": "https://dev.azure.com/sample-org/", "project": "P",
              "projectId": "5a3c1e00-0000-4000-8000-000000000101", "team": "T", "teamId": "5a3c1e00-0000-4000-8000-000000000201",
              "release": { "sprintWeeks": 3, "testWeeks": 1, "releasingDays": 4, "productionEnvironment": "Prod" } } }
            """);
        var older = new SettingsStore(path).Current.Connection!.Profile;
        await Assert.That(older.Release!.ReleasingDays).IsEqualTo(4);
        await Assert.That(older.HasDeployments).IsFalse();
        await Assert.That(older.HasVersioning).IsFalse();
        await Assert.That(older.EnvironmentList).IsEmpty();
    }

    [Test]
    public async Task A_damaged_file_gives_the_defaults_and_says_why()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        await File.WriteAllTextAsync(path, "{ \"theme\": ");

        var store = new SettingsStore(path);

        await Assert.That(store.Current).IsEqualTo(AppSettings.Default);
        await Assert.That(store.LoadError).Contains("damaged");
    }

    [Test]
    public async Task Unknown_properties_are_ignored()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        await File.WriteAllTextAsync(path, "{ \"theme\": \"Dark\", \"later\": 1 }");

        await Assert.That(new SettingsStore(path).Current.Theme).IsEqualTo(ThemePreference.Dark);
    }

    [Test]
    public async Task Update_raises_changed()
    {
        using var folder = new TempFolder();
        var store = new SettingsStore(folder.File("sub/settings.json"));
        AppSettings? seen = null;
        store.Changed += (_, s) => seen = s;

        store.Update(s => s with { Theme = ThemePreference.Dark });

        await Assert.That(seen?.Theme).IsEqualTo(ThemePreference.Dark);
        await Assert.That(File.Exists(folder.File("sub/settings.json"))).IsTrue();
    }

    [Test]
    public async Task Notification_settings_round_trip_and_an_older_file_reads_them_off()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");

        await File.WriteAllTextAsync(path, """{ "theme": "Dark" }""");
        var old = new SettingsStore(path).Current;
        await Assert.That(old.Notifications).IsNull();
        await Assert.That(old.NotificationOptions.Enabled).IsFalse();
        await Assert.That(NotificationKinds.All.All(old.NotificationOptions.KindOptions.IsOn)).IsTrue();

        new SettingsStore(path).Update(s => s with
        {
            Notifications = new NotificationSettings(true, NotificationKindSettings.Default with { ApprovalWaiting = false }, NotificationTextMode.IdsOnly),
        });
        var read = new SettingsStore(path).Current.NotificationOptions;
        await Assert.That(read.Enabled).IsTrue();
        await Assert.That(read.IsOn(NotificationKind.ApprovalWaiting)).IsFalse();
        await Assert.That(read.IsOn(NotificationKind.WorkItemAssigned)).IsTrue();
        await Assert.That(read.Text).IsEqualTo(NotificationTextMode.IdsOnly);
        await Assert.That(await File.ReadAllTextAsync(path)).Contains("\"notifications\": {");
        await Assert.That(await File.ReadAllTextAsync(path)).Contains("\"IdsOnly\"");

        // A group with a kind left out keeps that kind's default (on).
        await File.WriteAllTextAsync(path, """{ "notifications": { "enabled": true, "kinds": { "myRunFailed": false } } }""");
        var partial = new SettingsStore(path).Current.NotificationOptions;
        await Assert.That(partial.IsOn(NotificationKind.MyRunFailed)).IsFalse();
        await Assert.That(partial.IsOn(NotificationKind.ReviewRequested)).IsTrue();
    }
}
