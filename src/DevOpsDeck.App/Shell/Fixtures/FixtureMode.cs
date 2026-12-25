using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shell.Fixtures;

/// <summary>
/// <c>--fixtures &lt;folder&gt;</c>: the app runs with no network and no token. Requests are answered from the
/// folder (<see cref="FixtureHandler"/>), the token is a dummy in an in-memory secret store, and settings and the
/// snapshot database live in a fresh temporary folder, seeded with the manifest's connection, so the app starts
/// already connected and the user's own files are never touched.
/// </summary>
public sealed class FixtureMode : IDisposable
{
    public const string ManifestName = FixtureManifest.FileName;

    /// <summary>The dummy token fixture mode stores; nothing ever checks it.</summary>
    public const string Token = "fixture-token";

    private FixtureMode(string folder, FixtureManifest manifest, AdoOrganization organization, AppPaths paths, IReadOnlyList<SavedProject> moreProjects)
    {
        MoreProjects = moreProjects;
        Folder = folder;
        Manifest = manifest;
        Organization = organization;
        Paths = paths;
        Handler = new FixtureHandler(folder, organization.BaseUri, manifest.Responses ?? [], organization.Name) { Refused = manifest.Refused ?? [], WikiChanges = manifest.WikiChanges ?? [] };
        Time = manifest.Now is { } now ? new FixtureClock(now, TimeProvider.System) : TimeProvider.System;
    }

    public string Folder { get; }

    /// <summary>The invented clones, links and files (<see cref="FixtureCheckouts.FileName"/>).</summary>
    public FixtureCheckouts Checkouts => _checkouts ??= FixtureCheckouts.Read(Folder);

    private FixtureCheckouts? _checkouts;

    /// <summary>The links and search folders the app starts with, read when first asked for.</summary>
    public LocalCheckoutSettings CheckoutSettings() => Checkouts.Settings(Organization.BaseUri.AbsoluteUri);

    public FixtureManifest Manifest { get; }

    public AdoOrganization Organization { get; }

    /// <summary>The manifest's other projects (<see cref="FixtureManifest.MoreProjects"/>) as the settings keep them; empty for one project.</summary>
    public IReadOnlyList<SavedProject> MoreProjects { get; }

    /// <summary>The temporary data folder, removed on dispose.</summary>
    public AppPaths Paths { get; }

    public FixtureHandler Handler { get; }

    /// <summary>The app's clock in fixture mode: the manifest's <c>now</c> at start, running on; the real clock without one.</summary>
    public TimeProvider Time { get; }

    /// <summary>Reads <c>manifest.json</c> from <paramref name="folder"/> and prepares a temporary data folder.</summary>
    /// <param name="folder">The fixture folder.</param>
    /// <param name="mode">The fixture mode, when it loaded.</param>
    /// <param name="error">Why it did not.</param>
    /// <param name="now">The clock's start in place of the manifest's <c>now</c> (<c>--now</c>), or null.</param>
    public static bool TryLoad(string folder, [NotNullWhen(true)] out FixtureMode? mode, [NotNullWhen(false)] out string? error, DateTimeOffset? now = null)
    {
        mode = null;
        var full = Path.GetFullPath(folder);
        if (!TryRead(full, out var manifest, out error))
        {
            return false;
        }

        if (manifest?.BasedOn is { } other)
        {
            var (own, ownFolder) = (manifest, full);
            full = Path.GetFullPath(Path.Combine(full, other));
            if (!TryRead(full, out manifest, out error))
            {
                return false;
            }

            manifest = manifest is null ? null : manifest with
            {
                Refused = own.Refused,
                LeftOut = own.LeftOut,
                MoreProjects = own.MoreProjects?.Select(p => p with { From = Path.Combine(ownFolder, p.From) }).ToList() ?? manifest.MoreProjects,
                Connection = own.Connection ?? manifest.Connection,

                // Its own answers first: of two that match a request as well, the first is taken.
                Responses = [.. (own.Responses ?? []).Select(r => r with { File = Path.Combine(ownFolder, r.File) }), .. manifest.Responses ?? []],
            };
        }

        var manifestPath = Path.Combine(full, ManifestName);

        if (manifest?.Connection is not { } connection)
        {
            error = $"--fixtures: {manifestPath} has no \"connection\".";
            return false;
        }

        if (!AdoOrganization.TryParse(connection.OrganizationUrl, out var organization, out var urlError))
        {
            error = $"--fixtures: {manifestPath}, \"connection.organizationUrl\": {urlError}";
            return false;
        }

        if (!TryReadMore(full, manifest, organization, out var moreProjects, out var moreResponses, out error))
        {
            return false;
        }

        manifest = manifest with { Responses = [.. moreResponses, .. manifest.Responses ?? []] };
        var missing = (manifest.Responses ?? []).FirstOrDefault(r => !File.Exists(Path.Combine(full, r.File)));
        if (missing is not null)
        {
            error = $"--fixtures: {missing.File} (for {missing.Path}) does not exist in {full}.";
            return false;
        }

        var data = Path.Combine(Path.GetTempPath(), "DevOpsDeck-fixtures", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(data);
        mode = new FixtureMode(full, now is null ? manifest : manifest with { Now = now }, organization, new AppPaths(data), moreProjects);
        error = null;
        return true;
    }

    private static bool IsOf(FixtureConnection project, string path) =>
        path.StartsWith(project.Project + "/", StringComparison.OrdinalIgnoreCase) || path.Contains(project.ProjectId.ToString("D"), StringComparison.OrdinalIgnoreCase);

    private static bool TryReadMore(
        string folder,
        FixtureManifest manifest,
        AdoOrganization organization,
        out List<SavedProject> projects,
        out List<FixtureResponse> responses,
        [NotNullWhen(false)] out string? error)
    {
        (projects, responses, error) = ([], [], null);
        foreach (var more in manifest.MoreProjects ?? [])
        {
            var from = Path.GetFullPath(Path.Combine(folder, more.From));
            if (!TryRead(from, out var other, out error))
            {
                return false;
            }

            if (other?.Connection is not { } connection || !AdoOrganization.TryParse(connection.OrganizationUrl, out var its, out _) || its.BaseUri != organization.BaseUri)
            {
                error = $"--fixtures: {from} is no other project of {organization.Name}.";
                return false;
            }

            var text = connection.ProfileFile is { } file && Path.Combine(from, file) is var path && File.Exists(path) ? File.ReadAllText(path) : null;
            projects.Add(SavedProject.Create(connection.Project, connection.ProjectId, connection.Team, connection.TeamId, ProjectFollow.Everything, connection.Profile, text));

            // Only what is the project's own: its addresses, those of the organisation that name it, and reads of its work items.
            responses.AddRange((other.Responses ?? [])
                .SelectMany(r => r.Path == WorkItemsClient.BatchPath
                    ? (more.WorkItems ?? []).Select(start => r with { Body = [.. r.Body ?? [], $"\"ids\":[{start}"] })
                    : IsOf(connection, r.Path) ? [r] : [])
                .Select(r => r with { File = Path.Combine(from, r.File) }));
        }

        error = null;
        return true;
    }

    private static bool TryRead(string folder, out FixtureManifest? manifest, [NotNullWhen(false)] out string? error)
    {
        manifest = null;
        error = null;
        var path = Path.Combine(folder, ManifestName);
        if (!File.Exists(path))
        {
            error = $"--fixtures: {path} does not exist.";
            return false;
        }

        try
        {
            manifest = JsonSerializer.Deserialize(File.ReadAllText(path), FixtureJsonContext.Default.FixtureManifest);
            return true;
        }
        catch (JsonException ex)
        {
            error = $"--fixtures: {path} is not valid (line {ex.LineNumber + 1}): {ex.Message}";
            return false;
        }
    }

    /// <summary>The text of the manifest's <see cref="FixtureConnection.ProfileFile"/>, or null without one.</summary>
    public string? ProfileText
    {
        get
        {
            if (Manifest.Connection?.ProfileFile is not { } file)
            {
                return null;
            }

            var path = Path.GetFullPath(Path.Combine(Folder, file));
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
    }

    /// <summary>
    /// Seeds the temporary settings with the manifest's connection and the dummy token: with its profile (its sections and
    /// the text of its profile file), or, with <paramref name="withProfile"/> false (<c>--no-profile</c>), with none. With <paramref name="connected"/> false (<c>--no-connection</c>) there is nothing to seed but the theme.
    /// </summary>
    public void Seed(SettingsStore settings, ISecretStore secrets, Shared.Design.ThemePreference theme, bool withProfile = true, bool connected = true)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(secrets);
        if (!connected)
        {
            settings.Save(new AppSettings(theme));
            return;
        }

        var connection = Manifest.Connection!;
        settings.Save(new AppSettings(theme, SavedConnection.Create(
            Organization.BaseUri.AbsoluteUri,
            connection.Project,
            connection.ProjectId,
            connection.Team,
            connection.TeamId,
            connection.SignedInAs,
            userId: null,
            withProfile ? connection.Profile : null,
            profileDocument: withProfile ? ProfileText : null) with
        {
            MoreProjects = MoreProjects.Count == 0 ? null
                : withProfile ? MoreProjects
                : [.. MoreProjects.Select(p => SavedProject.Create(p.Project, p.ProjectId, p.Team, p.TeamId, p.Follow, profile: null))],
        }));
        if (Manifest.LeftOut is { Count: > 0 } known)
        {
            settings.Update(s => s with { Access = AccessSettings.Of(s).WithRefused([.. known.Select(AccessArea.Find).OfType<AccessArea>()], Time.GetUtcNow()) });
        }

        secrets.Write(ConnectionService.SecretKey(Organization), Token);
    }

    public void Dispose()
    {
        Handler.Dispose();
        try
        {
            Directory.Delete(Paths.DataDirectory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The snapshot database may still be closing; the OS cleans the temp folder.
        }
    }
}
