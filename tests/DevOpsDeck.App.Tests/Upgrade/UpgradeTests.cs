using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using Microsoft.Data.Sqlite;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Upgrade;

/// <summary>
/// A data folder (<c>Upgrade/one-project</c>) that the version before several projects wrote on the default fixtures: every
/// kind of notification checked once, two files of !4821 marked viewed, three drafts on it of which one was being sent, a
/// failed run hidden. Never write it anew with a later version: that it came from the older one is what it is for.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class UpgradeTests
{
    private const int HiddenRun = 9117;

    private const int PullRequest = 4821;

    private static readonly Guid _repository = Guid.Parse("5a3c1e00-0000-4000-8000-000000000501");

    private static string Files => Path.Combine(AppContext.BaseDirectory, "Upgrade", "one-project");

    [Test]
    public async Task What_was_stored_is_all_there_for_the_first_project()
    {
        using var fixtures = new DefaultFixtures();
        using var test = Started(fixtures);
        var project = test.Services.Connection.Primary!;

        await Assert.That(test.Services.Settings.LoadError).IsNull();
        await Assert.That(test.Services.Connection.Projects.Single().IsFirst).IsTrue();
        await Assert.That(project.Profile.HasDeployments).IsTrue();
        await Assert.That((test.Services.Settings.Current.ListPaneWidth, test.Services.Settings.Current.SidePaneWidth)).IsEqualTo((410d, 420d));

        await Assert.That(await test.Snapshots.GetAsync(project.CacheKey, LoadPullRequests.CreatedByMeKey(project), LoadPullRequests.ListType)).IsNotNull();
        await Assert.That((await MarksAsync(test, project, _repository)).Count).IsEqualTo(2);

        var drafts = test.Services.CommentDrafts.For(project.CacheKey);
        await Assert.That(drafts.Problem).IsNull();
        await Assert.That(string.Join(" ", drafts.On(project.UserId, _repository, PullRequest).Select(d => d.Text)))
            .IsEqualTo("Should the budget be per tenant? @Noor Sample yes, I will change it. This can overflow.");

        using var runs = new PipelineRunPanel(project, test.Services);
        await runs.WhenLoadedAsync();
        await Assert.That(runs.Failed.Select(r => r.Id)).DoesNotContain(HiddenRun);
        await Assert.That(runs.Failed).IsNotEmpty();
    }

    /// <summary>With one key taken out of the memory, that one is news: the silence of the rest is not that nothing was checked.</summary>
    [Test]
    [Arguments(null)]
    [Arguments("review:4830")]
    public async Task The_first_start_notifies_of_nothing_that_was_notified(string? forgotten)
    {
        using var folder = new TempFolder();
        Copy(Files, folder.Path);
        if (forgotten is not null)
        {
            Execute(folder.File("snapshots.db"), "DELETE FROM notification_seen WHERE key = '" + forgotten + "'");
        }

        using var fixtures = new DefaultFixtures();
        using var test = Started(fixtures, folder.Path);
        using var service = Service(test);

        service.Start();
        await test.Sync.WhenSettledAsync();
        await service.WhenIdleAsync();

        await Assert.That(string.Join(" ", test.Notifier.Shown.Select(t => $"review:{t.Item?.Id}"))).IsEqualTo(forgotten ?? string.Empty);
        await Assert.That(service.Subscribed.Count).IsEqualTo(NotificationKinds.All.Count);
    }

    [Test]
    public async Task A_second_project_sees_none_of_it_and_the_same_numbers_are_kept_apart()
    {
        using var two = new TwoProjects();
        using var test = Started(two.Fixtures);
        var service = test.Services.Connection;
        var second = service.AddProject(TwoProjects.Saved(two.Second))!;
        var first = service.Primary!;
        var itsRepository = Guid.Parse("5a3c1e00-0000-4000-8000-000000000999");
        var finished = test.Services.Settings.Current.PipelineRuns!.HiddenRuns!.Single().FinishedAt;
        PipelineRunSettings Options() => test.Services.Settings.Current.PipelineRunOptions;

        await Assert.That(second.IsFirst).IsFalse();
        await Assert.That(Options().IsRunHidden(first, HiddenRun, finished)).IsTrue();
        await Assert.That(Options().IsRunHidden(second, HiddenRun, finished)).IsFalse();
        await Assert.That((await test.Snapshots.GetNotificationsAsync(second.NotificationsKey, "review-requested")).HasBaseline).IsFalse();

        // Hidden, marked and written in the second project under the same numbers.
        test.Services.Settings.Update(s => s with { PipelineRuns = Options().WithRunHidden(second, HiddenRun, finished, test.Time.GetUtcNow()) });
        await Assert.That(Options().HiddenRuns!.Count).IsEqualTo(2);
        test.Services.Settings.Update(s => s with { PipelineRuns = Options().WithRunShown(first, HiddenRun, test.Time.GetUtcNow()) });
        await Assert.That(Options().IsRunHidden(first, HiddenRun, finished)).IsFalse();
        await Assert.That(Options().IsRunHidden(second, HiddenRun, finished)).IsTrue();

        await Assert.That(await MarksAsync(test, second, itsRepository)).IsEmpty();
        var drafts = test.Services.CommentDrafts.For(second.CacheKey);
        await Assert.That(drafts.On(second.UserId, itsRepository, PullRequest)).IsEmpty();
        drafts.Save(Draft(second, itsRepository));
        await Assert.That(drafts.On(second.UserId, itsRepository, PullRequest).Single().Project).IsEqualTo("Billing Engine");
        await Assert.That(drafts.On(first.UserId, _repository, PullRequest).Count).IsEqualTo(3);

        // Removed, it takes along what is its own; a text somebody wrote stays.
        await test.Snapshots.RecordNotificationsAsync(second.NotificationsKey, "review-requested", ["review:4830"], test.Time.GetUtcNow());
        await service.RemoveProjectAsync(second.Key);
        await Assert.That(Options().HiddenRuns).IsNull();
        await Assert.That((await test.Snapshots.GetNotificationsAsync(second.NotificationsKey, "review-requested")).HasBaseline).IsFalse();
        await Assert.That((await test.Snapshots.GetNotificationsAsync(first.NotificationsKey, "review-requested")).HasBaseline).IsTrue();
        await Assert.That((await MarksAsync(test, first, _repository)).Count).IsEqualTo(2);
        await Assert.That(drafts.All.Count).IsEqualTo(4);
    }

    /// <summary>What the older version looks for is where it looks, after this one worked with two projects on the same files.</summary>
    [Test]
    public async Task An_older_version_finds_its_project_as_it_was_and_what_it_writes_is_read_here()
    {
        using var two = new TwoProjects();
        using var test = Started(two.Fixtures);
        var second = test.Services.Connection.AddProject(TwoProjects.Saved(two.Second))!;
        var finished = test.Services.Settings.Current.PipelineRuns!.HiddenRuns!.Single().FinishedAt;
        test.Services.Settings.Update(s => s with { PipelineRuns = s.PipelineRunOptions.WithRunHidden(second, 7001, finished, test.Time.GetUtcNow()) });
        await test.Snapshots.RecordNotificationsAsync(second.NotificationsKey, "review-requested", ["review:1"], test.Time.GetUtcNow());
        test.Services.CommentDrafts.For(second.CacheKey).Save(Draft(second, Guid.Parse("5a3c1e00-0000-4000-8000-000000000999")));
        test.Snapshots.Dispose();

        var database = Path.Combine(test.DataDirectory, "snapshots.db");
        await Assert.That(Count(database, "notification_seen", second.CacheKey)).IsEqualTo(Count(Path.Combine(Files, "snapshots.db"), "notification_seen", second.CacheKey));
        await Assert.That(Count(database, "notification_baselines", second.CacheKey)).IsEqualTo(5);
        await Assert.That(Count(database, "viewed_files", second.CacheKey)).IsEqualTo(2);

        using (var drafts = JsonDocument.Parse(await File.ReadAllTextAsync(Directory.GetFiles(Path.Combine(test.DataDirectory, "drafts"), "*.json").Single())))
        {
            await Assert.That(drafts.RootElement.GetProperty("version").GetInt32()).IsEqualTo(1);
            await Assert.That(drafts.RootElement.GetProperty("drafts").GetArrayLength()).IsEqualTo(4);
        }

        // It writes the settings in its own shape: no other projects, and a hidden run without its project.
        var settings = Path.Combine(test.DataDirectory, "settings.json");
        var written = JsonNode.Parse(await File.ReadAllTextAsync(settings))!.AsObject();
        await Assert.That(written["connection"]!.AsObject().Remove("moreProjects")).IsTrue();
        written["pipelineRuns"] = JsonSerializer.SerializeToNode(written["pipelineRuns"].Deserialize<OldPipelineRuns>(_old), _old);
        written["listPaneWidth"] = 444;
        await File.WriteAllTextAsync(settings, written.ToJsonString(_old));
        await Assert.That(await File.ReadAllTextAsync(settings)).DoesNotContain(second.ProjectId.ToString("D"));

        using var fixtures = new DefaultFixtures();
        using var again = Started(fixtures, test.DataDirectory);
        var first = again.Services.Connection.Projects.Single();
        var options = again.Services.Settings.Current.PipelineRunOptions;
        await Assert.That(again.Services.Settings.LoadError).IsNull();
        await Assert.That(again.Services.Settings.Current.ListPaneWidth).IsEqualTo(444);
        await Assert.That(first.Project).IsEqualTo("Sample Project");
        await Assert.That(first.Profile.HasDeployments).IsTrue();
        await Assert.That(options.IsRunHidden(first, HiddenRun, finished)).IsTrue();

        // Which project the other one was of is lost: it counts as the first's.
        await Assert.That(options.IsRunHidden(first, 7001, finished)).IsTrue();
        await Assert.That(again.Services.CommentDrafts.For(first.CacheKey).All.Count).IsEqualTo(4);
    }

    private static TestServices Started(DefaultFixtures fixtures, string? files = null)
    {
        var test = TestServices.OnFiles(fixtures.Capture, files ?? Files);
        test.Secrets.Write(ConnectionService.SecretKey(fixtures.Connection.Organization), "fixture-token");
        return test.Services.Connection.LoadSaved() ? test : throw new InvalidOperationException(test.Services.Connection.Error);
    }

    private static NotificationService Service(TestServices test)
    {
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        return new NotificationService(builder.Registry.NotificationFeeds, test.Services, new RecordingNavigator());
    }

    private static Task<IReadOnlyList<ViewedFileMark>> MarksAsync(TestServices test, ActiveConnection project, Guid repository) =>
        test.Snapshots.GetViewedFilesAsync(project.CacheKey, $"{repository:D}/{PullRequest}");

    private static CommentDraft Draft(ActiveConnection project, Guid repository) => new()
    {
        Id = Guid.NewGuid(),
        AuthorId = project.UserId,
        Project = project.Project,
        RepositoryId = repository,
        PullRequestId = PullRequest,
        Kind = CommentDraftKind.New,
        Text = "In the other project",
        SavedAt = new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero),
    };

    private static void Copy(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private static void Execute(string database, string sql)
    {
        using var db = Open(database);
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    // As the version before reads them: under the organisation alone.
    private static long Count(string database, string table, string organisation)
    {
        using var db = Open(database);
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT count(*) FROM {table} WHERE connection = $connection";
        command.Parameters.AddWithValue("$connection", organisation);
        return (long)command.ExecuteScalar()!;
    }

    private static SqliteConnection Open(string database)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
        db.Open();
        return db;
    }

    private static readonly JsonSerializerOptions _old = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    // The records as they were: do not add to them.
    private sealed record OldPipelineRuns(string Scope, int WindowDays, string View, int FailedRunDays, IReadOnlyList<OldHiddenRun>? HiddenRuns);

    private sealed record OldHiddenRun(string Organization, int RunId, DateTimeOffset FinishedAt);
}
