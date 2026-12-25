using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.Phone.Connection;

/// <summary>A project or a team to choose.</summary>
public sealed record Choice(Guid Id, string Name);

public enum PartState
{
    /// <summary>The token reads it.</summary>
    Works,

    /// <summary>The token does not read it, and the app needs it.</summary>
    Missing,

    /// <summary>The token does not read it, and the app does without.</summary>
    Without,

    /// <summary>Azure DevOps did not answer that: not known.</summary>
    Unknown,
}

/// <summary>What the token gives of one part of the app.</summary>
/// <param name="Name">The part, in the app's words.</param>
/// <param name="State">Whether it works.</param>
/// <param name="Detail">What is missing and what to tick, or null when it works.</param>
public sealed record TokenPart(string Name, PartState State, string? Detail = null);

/// <summary>What a token gives: whose it is, what it reads, and where.</summary>
/// <param name="UserId">Whose it is.</param>
/// <param name="UserName">Their name.</param>
/// <param name="Parts">What works and what is missing.</param>
/// <param name="Projects">The projects it sees, by name.</param>
/// <param name="Project">The one of the connection or the link, or the only one; null until the person chose.</param>
/// <param name="Teams">That project's teams, by name.</param>
/// <param name="Team">The one to start with.</param>
public sealed record TokenReport(
    Guid UserId, string UserName, IReadOnlyList<TokenPart> Parts, IReadOnlyList<Choice> Projects, Choice? Project, IReadOnlyList<Choice> Teams, Choice? Team);

/// <summary>
/// "Check it": one small read for each scope the app uses. Who the token belongs to needs no scope, so it is asked first and
/// tells a refused token from one that lacks a scope. Nothing is written, and nothing is asked twice.
/// </summary>
internal sealed class TokenCheck : IDisposable
{
    private readonly HttpClient _client;
    private readonly AdoOrganization _organisation;
    private readonly CoreClient _core;
    private readonly GitClient _git;
    private readonly WorkClient _work;
    private readonly BuildClient _builds;
    private readonly TestClient _tests;
    private readonly WikiClient _wikis;
    private readonly IdentitiesClient _identities;
    private readonly AvatarClient _avatars;

    internal TokenCheck(AdoOrganization organisation, string token, HttpMessageHandler network, TimeProvider time)
    {
        _organisation = organisation;
        _client = PhoneSession.ClientFor(organisation, null, network);
        var http = new AdoHttp(_client, organisation, new PatCredential(token), PhoneSession.Options(time)).WithoutRetries();
        _core = new CoreClient(http);
        _git = new GitClient(http);
        _work = new WorkClient(http);
        _builds = new BuildClient(http);
        _tests = new TestClient(http);
        _wikis = new WikiClient(http);
        _identities = new IdentitiesClient(http);
        _avatars = new AvatarClient(http);
    }

    public void Dispose() => _client.Dispose();

    /// <param name="project">The project to start with, by id or name, when it is known.</param>
    /// <param name="team">The team to start with, by id, when it is known.</param>
    /// <param name="time">The clock.</param>
    /// <param name="cancellationToken">Stops the check.</param>
    /// <exception cref="TokenRefusedException">The token itself cannot be used; its trouble says why.</exception>
    internal async Task<TokenReport> RunAsync(string? project, Guid? team, TimeProvider time, CancellationToken cancellationToken)
    {
        Guid userId;
        string name;
        string? picture;
        try
        {
            var me = (await _core.GetConnectionDataAsync(cancellationToken)).AuthenticatedUser;
            (userId, name, picture) = (me.Id, me.DisplayName ?? me.UniqueName ?? "an unnamed account", me.SubjectDescriptor);
        }
        catch (AdoApiException ex)
        {
            throw new TokenRefusedException(ex.Kind switch
            {
                AdoErrorKind.SignInRequired or AdoErrorKind.Unauthorized or AdoErrorKind.Forbidden => new Trouble(TroubleKind.TokenRefused,
                    $"Azure DevOps does not accept this token. Check that all of it was pasted, that it has not expired, and that it was made for {_organisation.Name}."),
                AdoErrorKind.NotFound => new Trouble(TroubleKind.CannotBeRead,
                    $"Azure DevOps has no organisation called {_organisation.Name}, or this account may not see it. Go back and check the address."),
                AdoErrorKind.Network => new Trouble(TroubleKind.NoNetwork, "No network. The token could not be checked, and it is not kept."),
                AdoErrorKind.RateLimited or AdoErrorKind.Server or AdoErrorKind.OtherProject or AdoErrorKind.Unexpected => Trouble.Of(ex, new ReadSubject("your account", string.Empty), time),
            });
        }

        List<TokenPart> parts = [];
        var (projects, noProjects) = await AskAsync(async () => await _core.ListProjectsAsync(cancellationToken).ToListAsync(cancellationToken));
        IReadOnlyList<Choice> all = [.. (projects ?? []).Select(p => new Choice(p.Id, p.Name)).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];

        // Two of the reads need a project: any will do, but one the person did not name is not chosen for them.
        var known = all.FirstOrDefault(p => IsNamed(p, project)) ?? (all.Count == 1 ? all[0] : null);
        var chosen = known ?? (all.Count > 0 ? all[0] : null);
        var (teams, mine, noTeams) = chosen is null ? ([], null, null) : await TeamsAsync(chosen, cancellationToken);
        if ((noProjects ?? noTeams) is { } refusal)
        {
            parts.Add(Part("Projects and teams", refusal, "Project and Team: Read"));
        }
        else if (chosen is null)
        {
            parts.Add(new TokenPart("Projects and teams", PartState.Missing, "This account sees no project in this organisation."));
        }

        var start = teams.FirstOrDefault(t => t.Id == team) ?? mine;
        if (chosen is not null)
        {
            var code = AskAsync(() => _git.ListRepositoriesAsync(chosen.Name, cancellationToken));
            var runs = AskAsync(() => _builds.ListProjectRunsAsync(chosen.Name, time.GetUtcNow().AddDays(-1), 1, cancellationToken: cancellationToken));

            // Any run will do: a token with the scope gets an answer for one that does not exist, too.
            var tests = AskAsync(() => _tests.ListRunsForBuildAsync(chosen.Name, 1, 1, cancellationToken));
            var wiki = AskAsync(() => _wikis.ListAsync(chosen.Name, cancellationToken));
            var work = start is null ? null : AskAsync(() => _work.ListTeamIterationsAsync(chosen.Name, start.Name, cancellationToken));
            parts.Insert(0, Part("Pull requests and code", (await code).Refusal, "Code: Read"));
            if (work is not null)
            {
                parts.Insert(1, Part("Work items and sprints", (await work).Refusal, "Work Items: Read"));
            }

            parts.Add(Optional("Pipelines and approvals", (await runs).Refusal, "they are not shown", "Build: Read"));
            parts.Add(Optional("Failed tests of a run", (await tests).Refusal, "they are not shown", "Test Management: Read"));
            parts.Add(Optional("Wiki", (await wiki).Refusal, "it is not shown", "Wiki: Read"));
        }

        var pictures = picture is null ? null : AskAsync(() => _avatars.GetAvatarAsync(picture, cancellationToken));
        var names = AskAsync(() => _identities.ReadAsync([userId], cancellationToken));
        if (pictures is not null)
        {
            parts.Add(Optional("Pictures", (await pictures).Refusal, "initials are shown", "Graph: Read"));
        }

        if (Optional("Names of mentioned people", (await names).Refusal, "some mentions show no name", "Identity: Read") is { State: not PartState.Works } unnamed)
        {
            parts.Add(unnamed);
        }

        return new TokenReport(userId, name, parts, all, known, known is null ? [] : teams, known is null ? null : start);
    }

    /// <summary>A project's teams, and one the person is in; or why they cannot be read.</summary>
    internal async Task<(IReadOnlyList<Choice> Teams, Choice? Mine, AdoApiException? Refusal)> TeamsAsync(Choice project, CancellationToken cancellationToken)
    {
        var id = project.Id.ToString("D");
        var all = AskAsync(async () => await _core.ListTeamsAsync(id, cancellationToken: cancellationToken).ToListAsync(cancellationToken));
        var mine = AskAsync(async () => await _core.ListTeamsAsync(id, mine: true, cancellationToken).ToListAsync(cancellationToken));
        var (teams, refusal) = await all;
        var ofMine = ((await mine).Answer ?? []).Select(t => t.Id).ToHashSet();
        IReadOnlyList<Choice> choices = [.. (teams ?? []).Select(t => new Choice(t.Id, t.Name)).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)];
        return (choices, choices.FirstOrDefault(t => ofMine.Contains(t.Id)) ?? (choices.Count > 0 ? choices[0] : null), refusal);
    }

    private static bool IsNamed(Choice project, string? wanted) =>
        wanted is not null && (Guid.TryParse(wanted, out var id) ? project.Id == id : string.Equals(project.Name, wanted, StringComparison.OrdinalIgnoreCase));

    private static async Task<(T? Answer, AdoApiException? Refusal)> AskAsync<T>(Func<Task<T>> read)
        where T : class
    {
        try
        {
            return (await read(), null);
        }
        catch (AdoApiException ex)
        {
            return (null, ex);
        }
    }

    // The token itself was accepted, so 401 is a scope it lacks, as 403 is.
    private static bool IsMissing(AdoApiException refusal) => refusal.Kind is AdoErrorKind.Forbidden or AdoErrorKind.Unauthorized or AdoErrorKind.SignInRequired;

    private static TokenPart Part(string name, AdoApiException? refusal, string scope) => refusal switch
    {
        null => new TokenPart(name, PartState.Works),
        _ when IsMissing(refusal) => new TokenPart(name, PartState.Missing, $"Tick {scope} on the token in Azure DevOps, then check it again. If it is ticked, you may not have access."),
        _ => new TokenPart(name, PartState.Unknown, NotKnown(refusal)),
    };

    private static TokenPart Optional(string name, AdoApiException? refusal, string instead, string scope) => refusal switch
    {
        // No picture of this person is an answer too. Any other refusal is a missing scope or not known, whatever its kind.
        null or { Kind: AdoErrorKind.NotFound } => new TokenPart(name, PartState.Works),
        _ when IsMissing(refusal) => new TokenPart(name, PartState.Without, $"Not in this token: {instead}. {scope} adds them."),
        _ => new TokenPart(name, PartState.Unknown, NotKnown(refusal)),
    };

    private static string NotKnown(AdoApiException refusal) => refusal.Kind switch
    {
        AdoErrorKind.Network => "Not known: the network went away.",
        AdoErrorKind.RateLimited => "Not known: Azure DevOps asks the app to wait.",
        AdoErrorKind.SignInRequired or AdoErrorKind.Unauthorized or AdoErrorKind.Forbidden or AdoErrorKind.NotFound or AdoErrorKind.Server
            or AdoErrorKind.OtherProject or AdoErrorKind.Unexpected => "Not known: Azure DevOps did not answer as expected.",
    };
}

/// <summary>A token that cannot be used, with why in words.</summary>
internal sealed class TokenRefusedException(Trouble trouble) : Exception(trouble.Text)
{
    internal Trouble Trouble { get; } = trouble;
}
