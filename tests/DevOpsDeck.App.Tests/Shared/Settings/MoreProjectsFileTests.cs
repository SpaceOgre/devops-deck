using System.Text.Json;
using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Settings;

/// <summary>
/// <c>settings.json</c> between a version that knows <see cref="SavedConnection.MoreProjects"/> and one from before it:
/// each reads what the other wrote.
/// </summary>
public class MoreProjectsFileTests
{
    // As SettingsJsonContext, which was the same in the version before.
    private static readonly JsonSerializerOptions _old = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    [Test]
    public async Task An_older_version_reads_the_file_and_keeps_its_one_project_and_what_it_writes_is_read_here()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        var two = Two();
        new SettingsStore(path).Save(new AppSettings(ThemePreference.Light, two, ListPaneWidth: 410));

        var old = JsonSerializer.Deserialize<OldSettings>(await File.ReadAllTextAsync(path), _old)!;

        await Assert.That(old.Theme).IsEqualTo(ThemePreference.Light);
        await Assert.That(old.ListPaneWidth).IsEqualTo(410);
        await Assert.That(old.Connection!.Project).IsEqualTo("Sample Project");
        await Assert.That(old.Connection.TeamId).IsEqualTo(two.TeamId);
        await Assert.That(old.Connection.Release!.ReleasingDays).IsEqualTo(4);
        await Assert.That(old.Connection.ProfileDocument).IsEqualTo("{ }");

        // It writes the file: the other projects are gone from it, the first is as it was.
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(old with { ListPaneWidth = 420 }, _old));
        var store = new SettingsStore(path);

        await Assert.That(store.Current.ListPaneWidth).IsEqualTo(420);
        await Assert.That(store.LoadError).IsNull();
        await Assert.That(store.Current.Connection!.MoreProjects).IsNull();
        await Assert.That(JsonSerializer.Serialize(store.Current.Connection, _old)).IsEqualTo(JsonSerializer.Serialize(two with { MoreProjects = null }, _old));
    }

    [Test]
    public async Task A_file_with_one_project_is_written_as_before()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        var one = new OldSettings(ThemePreference.Dark, Old(Two()), 400);
        var before = JsonSerializer.Serialize(one, _old);
        await File.WriteAllTextAsync(path, before);

        var store = new SettingsStore(path);
        await Assert.That(store.Current.Connection!.MoreProjects).IsNull();
        store.Save(store.Current);

        var written = await File.ReadAllTextAsync(path);
        await Assert.That(written).DoesNotContain("moreProjects");
        await Assert.That(JsonSerializer.Serialize(JsonSerializer.Deserialize<OldSettings>(written, _old), _old)).IsEqualTo(before);
    }

    [Test]
    public async Task The_other_projects_read_back_with_their_team_profile_and_how_they_are_followed()
    {
        using var folder = new TempFolder();
        var path = folder.File("settings.json");
        new SettingsStore(path).Save(new AppSettings(Connection: Two()));

        var read = new SettingsStore(path).Current.Connection!.MoreProjects!.Single();

        await Assert.That(read).IsEqualTo(Two().MoreProjects!.Single());
        await Assert.That(await File.ReadAllTextAsync(path)).Contains("\"follow\": \"WhatNeedsMe\"");
    }

    private static SavedConnection Two() =>
        SavedConnection.Create(
            "https://dev.azure.com/sample-org/",
            "Sample Project",
            Guid.Parse("5a3c1e00-0000-4000-8000-000000000101"),
            "Sample Team",
            Guid.Parse("5a3c1e00-0000-4000-8000-000000000201"),
            "Test User",
            Guid.Parse("5a3c1e00-0000-4000-8000-000000000001"),
            new ConnectionProfile(Release: new ReleaseRhythm(null, null, 4, null)),
            profileDocument: "{ }") with
        {
            MoreProjects =
            [
                SavedProject.Create(
                    "Billing Engine",
                    Guid.Parse("5a3c1e00-0000-4000-8000-000000000112"),
                    "Ledger",
                    Guid.Parse("5a3c1e00-0000-4000-8000-000000000211"),
                    ProjectFollow.WhatNeedsMe,
                    new ConnectionProfile(Release: new ReleaseRhythm(null, null, 1, null)),
                    "{ \"name\": \"Ledger\" }"),
            ],
        };

    private static OldConnection Old(SavedConnection c) =>
        new(c.OrganizationUrl, c.Project, c.ProjectId, c.Team, c.TeamId, c.SignedInAs, c.UserId, c.MergeQueue, c.PullRequests, c.Release, c.UserDescriptor, c.Environments, c.Deployments, c.Versioning, c.ProfileDocument);

    // The records as they were before the other projects: do not add to them.
    private sealed record OldSettings(ThemePreference Theme = ThemePreference.System, OldConnection? Connection = null, double? ListPaneWidth = null);

    private sealed record OldConnection(
        string OrganizationUrl,
        string Project,
        Guid ProjectId,
        string Team,
        Guid TeamId,
        string? SignedInAs,
        Guid? UserId = null,
        MergeQueueSettings? MergeQueue = null,
        PullRequestSettings? PullRequests = null,
        ReleaseRhythm? Release = null,
        string? UserDescriptor = null,
        IReadOnlyList<EnvironmentSettings>? Environments = null,
        DeploymentSettings? Deployments = null,
        VersioningSettings? Versioning = null,
        string? ProfileDocument = null);
}
