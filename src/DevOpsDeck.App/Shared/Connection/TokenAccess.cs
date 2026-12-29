using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>What "Check the token" saw for one scope.</summary>
public enum ScopeSeen
{
    /// <summary>The read worked and only this scope (or one that includes it) allows it.</summary>
    Works,

    /// <summary>The read worked, but other scopes allow it too.</summary>
    NotCertain,

    /// <summary>403, or 401 while the token itself is accepted: the scope is missing or the account lacks the permission.</summary>
    Refused,

    /// <summary>No answer, throttled, a server error or an unexpected one, or the token itself was not accepted.</summary>
    CouldNotCheck,

    /// <summary>No request can show it.</summary>
    NotChecked,
}

/// <summary>One scope's result, with why when it is not "works".</summary>
public sealed record ScopeResult(TokenScope Scope, ScopeSeen Seen, string? Why = null);

/// <summary>One check of the token: by itself after connecting and after a new token, else when asked.</summary>
/// <param name="At">When.</param>
/// <param name="Results">A result for every scope in <see cref="TokenScopes.All"/>.</param>
/// <param name="TokenProblem">Why the token itself was not accepted, or could not be asked; null when it was.</param>
/// <param name="IsTokenRejected">Whether Azure DevOps did not accept the token itself (not: no answer).</param>
/// <param name="Project">The project it was made in: a permission is a project's.</param>
public sealed record TokenCheck(
    DateTimeOffset At, IReadOnlyList<ScopeResult> Results, string? TokenProblem = null, bool IsTokenRejected = false, string? Project = null)
{
    public ScopeResult For(TokenScope scope) => Results.First(r => r.Scope.Scope == scope.Scope);
}

/// <summary>
/// A write seen on this connection: nothing but the project, the scope, the kind of action, whether it was refused and
/// when. Kept per project and scope: the last that proved the scope, and the last refused since something worked.
/// </summary>
/// <param name="Project">The project's id (its name while the id is not known): a permission is a project's.</param>
/// <param name="IsUncertain">It worked, but another scope may have allowed it (<see cref="WriteScope.KeepsSuccess"/>).</param>
public sealed record TokenWrite(string Project, string Scope, string What, bool Refused, DateTimeOffset At, bool IsUncertain = false);

/// <summary>The writes kept with the connection's local data.</summary>
public sealed record TokenWrites(IReadOnlyList<TokenWrite> Writes);

/// <summary>One scope's result as it is kept.</summary>
public sealed record KeptScope(string Scope, ScopeSeen Seen, string? Why);

/// <summary>The last check as it is kept with the connection's local data, never with the token; without results: none.</summary>
public sealed record KeptCheck(DateTimeOffset At, IReadOnlyList<KeptScope>? Results, string? TokenProblem, bool IsTokenRejected, string? Project);

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(TokenWrites))]
[JsonSerializable(typeof(KeptCheck))]
internal sealed partial class TokenAccessJsonContext : JsonSerializerContext;

/// <summary>
/// What the app has seen the current connection's token do: the last check and the last write of
/// each scope in each project. Both are kept with the connection's local data, so Disconnect and Clear stored lists delete
/// them; a changed token deletes them too (<see cref="ForgetStoredAsync"/>). A token cannot list its scopes, so this says only what was seen. Nothing here is
/// logged. A sign-in with the Azure CLI has no scopes to choose, so nothing of it is checked or kept. A store that fails (a full disk) loses only what was seen: it never fails who waits for it. Used on the UI
/// thread.
/// </summary>
public sealed class TokenAccess(Func<ActiveConnection?> current, ISnapshotStore store, TimeProvider time)
{
    /// <summary>The snapshot key the writes are kept under, beside the connection's cached lists.</summary>
    public const string SourceKey = "token-writes";

    /// <summary>The snapshot key the last check is kept under.</summary>
    public const string CheckKey = "token-check";

    private int _generation;
    private (string CacheKey, TokenCheck Check)? _last;
    private (int Generation, string CacheKey, Task<TokenCheck?> Task)? _running;
    private Task _saving = Task.CompletedTask;

    /// <summary>Raised when a check started or ended, a write was kept, or what was seen was forgotten.</summary>
    public event EventHandler? Changed;

    /// <summary>The last check of the current connection's token, or null; a kept one is there once <see cref="ReadCheckAsync"/> read it.</summary>
    public TokenCheck? LastCheck => _last is { } last && last.CacheKey == current()?.CacheKey ? last.Check : null;

    /// <summary>Whether the current token is being checked.</summary>
    public bool IsChecking => Running is not null;

    private Task<TokenCheck?>? Running =>
        _running is { } running && running.Generation == _generation && running.CacheKey == current()?.CacheKey && !running.Task.IsCompleted
            ? running.Task
            : null;

    /// <summary>Completes once a check started by <see cref="StartCheck"/> has ended; never faults.</summary>
    public Task Started { get; private set; } = Task.CompletedTask;

    /// <summary>Completes once what was seen so far is stored, or could not be; never faults.</summary>
    public Task Saved => _saving;

    /// <summary>
    /// The writes kept for <paramref name="of"/>'s project, without one for the current connection's first; none when they
    /// cannot be read.
    /// </summary>
    public async Task<IReadOnlyList<TokenWrite>> ReadWritesAsync(ActiveConnection? of = null, CancellationToken cancellationToken = default)
    {
        if ((of ?? current()) is not { } connection)
        {
            return [];
        }

        await _saving;
        try
        {
            var kept = await store.GetAsync(connection.CacheKey, SourceKey, TokenAccessJsonContext.Default.TokenWrites, cancellationToken);
            var project = ProjectKey(connection);
            return [.. (kept?.Value.Writes ?? []).Where(w => w.Project == project)];
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !cancellationToken.IsCancellationRequested)
        {
            return [];
        }
    }

    /// <summary>Reads the kept check of the current connection into <see cref="LastCheck"/>, unless there is one already.</summary>
    public async Task ReadCheckAsync(CancellationToken cancellationToken = default)
    {
        if (LastCheck is not null || current() is not { } connection)
        {
            return;
        }

        var generation = _generation;
        KeptCheck? kept;
        try
        {
            await _saving;
            kept = (await store.GetAsync(connection.CacheKey, CheckKey, TokenAccessJsonContext.Default.KeptCheck, cancellationToken))?.Value;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !cancellationToken.IsCancellationRequested)
        {
            return;
        }

        if (kept?.Results is not { } results || generation != _generation || LastCheck is not null)
        {
            return;
        }

        _last = (connection.CacheKey, new TokenCheck(
            kept.At,
            [.. TokenScopes.All.Select(s => results.FirstOrDefault(r => r.Scope == s.Scope) is { } r
                ? new ScopeResult(s, r.Seen, r.Why)
                : new ScopeResult(s, ScopeSeen.NotChecked))],
            kept.TokenProblem,
            kept.IsTokenRejected,
            kept.Project));
    }

    /// <summary>
    /// Called before the write named <paramref name="name"/> is sent; the returned action is told how it ended (null: it
    /// was accepted). Kept for <paramref name="of"/>, the project it writes to; without one, for the first. Null for a name
    /// that writes nothing, and without an access token. What ends after the token or the connection changed is dropped.
    /// </summary>
    public Action<AdoApiException?>? Track(string? name, ActiveConnection? of = null)
    {
        if (WriteScopes.For(name) is not { } write || (of ?? current()) is not { } connection || !HasToken(connection))
        {
            return null;
        }

        var generation = _generation;
        return error =>
        {
            if (generation != _generation || !ReferenceEquals(connection.Http, current()?.Http))
            {
                return;
            }

            // Only a 403 on the write itself says anything: a read the action makes first is not the write. A 401 is about the
            // token, but where reads with it worked right before.
            var refused = error is not null && !IsRead(error.RequestPath)
                && (error.Kind == AdoErrorKind.Forbidden || (error.Kind == AdoErrorKind.Unauthorized && write.Reads401AsRefused));
            if (refused || error is null)
            {
                // A success another scope may have allowed proves nothing, but ends what was refused before it.
                var seen = new TokenWrite(ProjectKey(connection), write.Scope.Scope, write.What, refused, time.GetUtcNow(), !refused && !write.ProvesOnSuccess);
                _saving = SaveAsync(_saving, connection.CacheKey, seen, refused || write.ProvesOnSuccess || write.KeepsSuccess, generation);
            }
        };
    }

    /// <summary>
    /// Forgets the check and drops writes still being sent, around <paramref name="delete"/>, which deletes what is stored:
    /// the token, the connection or its cached data changed. A write being stored is waited for first, so it cannot come
    /// back after; and it forgets again at the end, because an open page may have read the old check meanwhile.
    /// </summary>
    public async Task ForgetAsync(Func<Task> delete)
    {
        ArgumentNullException.ThrowIfNull(delete);
        Forget();
        try
        {
            await _saving;
            await delete();
        }
        finally
        {
            Forget();
        }
    }

    /// <summary>
    /// <see cref="ForgetAsync"/> with what is stored of <paramref name="cacheKey"/>: a new token. A store that fails does not
    /// keep the new token from being used.
    /// </summary>
    public Task ForgetStoredAsync(string cacheKey) => ForgetAsync(async () =>
    {
        try
        {
            await store.SetAsync(cacheKey, SourceKey, new TokenWrites([]), time.GetUtcNow(), TokenAccessJsonContext.Default.TokenWrites);
            await store.SetAsync(cacheKey, CheckKey, new KeptCheck(time.GetUtcNow(), null, null, false, null), time.GetUtcNow(), TokenAccessJsonContext.Default.KeptCheck);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // What the old token was seen to do stays stored; the check of the new one replaces it.
        }
    });

    private void Forget()
    {
        _generation++;
        _last = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// "Check the token": one small read per scope on the current connection, one after the other. Nothing is written. It
    /// sends nothing more once the connection changed (null then, and without one), <paramref name="cancellationToken"/>
    /// is cancelled, or Azure DevOps asked to wait or did not answer (the rest could not be checked); no read is retried.
    /// Another project or team with the same token does not stop it. While one is running a second is not sent: this waits
    /// for that one.
    /// </summary>
    public async Task<TokenCheck?> CheckAsync(CancellationToken cancellationToken = default)
    {
        if (Running is { } running)
        {
            return await running.WaitAsync(cancellationToken);
        }

        if (current() is not { } connection || !HasToken(connection))
        {
            return null;
        }

        var check = CheckCoreAsync(connection, cancellationToken);
        _running = (_generation, connection.CacheKey, check);
        Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            return await check;
        }
        finally
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// The same reads for a connection that is not saved yet (Connect's last step): nothing is kept until it is
    /// (<see cref="Keep(TokenCheck)"/>).
    /// </summary>
    public Task<TokenCheck?> CheckAsync(ActiveConnection candidate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return HasToken(candidate) ? RunAsync(WithoutRetries(candidate), () => true, cancellationToken) : Task.FromResult<TokenCheck?>(null);
    }

    /// <summary>Keeps a check made before the current connection was saved, as if it had been made with it.</summary>
    public void Keep(TokenCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        if (current() is { } connection)
        {
            Keep(connection, check);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Keep(ActiveConnection connection, TokenCheck check)
    {
        _last = (connection.CacheKey, check);
        _saving = KeepAsync(_saving, connection.CacheKey, check, _generation);
    }

    private static bool HasToken(ActiveConnection connection) => connection.Http.SignIn == AdoSignIn.AccessToken;

    // The same organisation, project and token, over a transport that does not retry.
    private static ActiveConnection WithoutRetries(ActiveConnection connection) =>
        new(connection.Http.WithoutRetries(), connection.Project, connection.ProjectId, connection.Team, connection.TeamId);

    /// <summary>
    /// The check that runs by itself, once after connecting and once after the token was replaced: <see cref="CheckAsync"/>,
    /// not waited for and with no page to stop it. What goes wrong leaves the token unchecked.
    /// </summary>
    public void StartCheck()
    {
        Started = StartAsync();

        async Task StartAsync()
        {
            try
            {
                await CheckAsync();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Nothing waits for it: Settings then says that the token was not checked.
            }
        }
    }

    private async Task<TokenCheck?> CheckCoreAsync(ActiveConnection connection, CancellationToken cancellationToken)
    {
        var generation = _generation;
        bool IsCurrent() => generation == _generation && connection.CacheKey == current()?.CacheKey;

        var check = await RunAsync(WithoutRetries(connection), IsCurrent, cancellationToken);
        if (check is null || !IsCurrent())
        {
            return null;
        }

        Keep(connection, check);
        return check;
    }

    private async Task<TokenCheck?> RunAsync(ActiveConnection connection, Func<bool> isCurrent, CancellationToken cancellationToken)
    {
        // Who am I needs no scope: it tells a rejected token from a missing scope, and gives the ids two reads need.
        Guid userId;
        string? descriptor;
        try
        {
            var me = await connection.Core.GetConnectionDataAsync(cancellationToken);
            userId = me.AuthenticatedUser.Id;
            descriptor = me.AuthenticatedUser.SubjectDescriptor;
        }
        catch (AdoApiException ex)
        {
            var isRejected = ex.Kind is AdoErrorKind.Unauthorized or AdoErrorKind.SignInRequired or AdoErrorKind.Forbidden;
            var problem = isRejected
                ? "Azure DevOps did not accept the token: it may have expired or been revoked. No scope was checked."
                : $"{Why(ex)} No scope was checked.";
            return new TokenCheck(
                time.GetUtcNow(),
                [.. TokenScopes.All.Select(s => new ScopeResult(s, ScopeSeen.CouldNotCheck))],
                problem,
                isRejected,
                connection.Project);
        }

        var project = connection.Project;
        var team = connection.TeamId == Guid.Empty ? connection.Team : connection.TeamId.ToString("D");
        var projectKey = connection.ProjectId == Guid.Empty ? project : connection.ProjectId.ToString("D");
        var results = new List<ScopeResult>();
        string? stopped = null;
        foreach (var scope in TokenScopes.All)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!isCurrent())
            {
                return null;
            }

            if (stopped is not null && scope != TokenScopes.PipelineResources)
            {
                results.Add(new ScopeResult(scope, ScopeSeen.CouldNotCheck, stopped));
                continue;
            }

            results.Add(scope.Scope switch
            {
                _ when scope == TokenScopes.Code => await ReadAsync(scope, () => connection.Git.ListRepositoriesAsync(project, cancellationToken)),
                _ when scope == TokenScopes.Build => await ReadAsync(scope, () => connection.Builds.ListProjectRunsAsync(project, time.GetUtcNow().AddDays(-1), 1, cancellationToken: cancellationToken)),
                _ when scope == TokenScopes.WorkItems => await ReadAsync(scope, () => connection.Work.GetTeamSettingsAsync(project, connection.Team, cancellationToken)),
                _ when scope == TokenScopes.ProjectAndTeam => await ReadAsync(
                    scope,
                    () => connection.Core.ListTeamMembersAsync(projectKey, team, 1, cancellationToken),
                    ScopeSeen.NotCertain,
                    "The read works, but Code, Build and Work Items allow it too."),
                _ when scope == TokenScopes.PipelineResources => new ScopeResult(
                    scope,
                    ScopeSeen.NotChecked,
                    "No read needs it: only answering an approval does."),
                _ when scope == TokenScopes.Identity => await ReadAsync(scope, () => connection.Identities.ReadAsync([userId], cancellationToken)),
                _ when scope == TokenScopes.Graph => string.IsNullOrWhiteSpace(descriptor)
                    ? new ScopeResult(scope, ScopeSeen.NotChecked, "Azure DevOps sent no picture address for you.")
                    : await ReadAsync(scope, () => connection.Avatars.GetAvatarAsync(descriptor, cancellationToken)),
                _ when scope == TokenScopes.TestManagement => await ReadAsync(scope, () => connection.Tests.ListRunsForBuildAsync(project, 1, 1, cancellationToken)),
                _ when scope == TokenScopes.Wiki => await ReadAsync(scope, () => connection.Wikis.ListAsync(project, cancellationToken)),
                _ when scope == TokenScopes.WikiEditing => new ScopeResult(
                    scope,
                    ScopeSeen.NotChecked,
                    "No read tells it from Wiki (Read): only saving a page does."),
                _ when scope == TokenScopes.VariableGroups => await ReadAsync(scope, () => connection.VariableGroups.ListAsync(project, 1, cancellationToken)),
                _ when scope == TokenScopes.VariableGroupsManage => new ScopeResult(
                    scope,
                    ScopeSeen.NotChecked,
                    "No read tells it from Variable Groups (Read): only saving a variable group does."),
                _ when scope == TokenScopes.TagMessages => new ScopeResult(
                    scope,
                    ScopeSeen.NotChecked,
                    "No read tells it from Code: only creating a tag with a message does."),
                _ => new ScopeResult(scope, ScopeSeen.NotChecked, "No check for it yet."),
            });
        }

        return new TokenCheck(time.GetUtcNow(), results, Project: project);

        async Task<ScopeResult> ReadAsync<T>(TokenScope scope, Func<Task<T>> read, ScopeSeen worked = ScopeSeen.Works, string? why = null)
        {
            try
            {
                await read();
                return new ScopeResult(scope, worked, why);
            }
            catch (AdoApiException ex) when (ex.Kind is AdoErrorKind.Forbidden or AdoErrorKind.Unauthorized)
            {
                return new ScopeResult(scope, ScopeSeen.Refused);
            }
            catch (AdoApiException ex)
            {
                // The next read would wait as long for nothing, or make the throttling worse.
                stopped = ex.Kind is AdoErrorKind.RateLimited or AdoErrorKind.Network ? Why(ex) : null;
                return new ScopeResult(scope, ScopeSeen.CouldNotCheck, Why(ex));
            }
        }
    }

    private static string ProjectKey(ActiveConnection connection) =>
        connection.ProjectId == Guid.Empty ? connection.Project : connection.ProjectId.ToString("D");

    private static string Why(AdoApiException ex) => ex.Kind switch
    {
        AdoErrorKind.Network => "No answer from Azure DevOps.",
        AdoErrorKind.RateLimited => "Azure DevOps asked the app to wait.",
        AdoErrorKind.Server => "Azure DevOps had a problem.",
        AdoErrorKind.SignInRequired => "Azure DevOps asked to sign in.",
        AdoErrorKind.NotFound => "Azure DevOps did not find it.",
        AdoErrorKind.Unauthorized or AdoErrorKind.Forbidden or AdoErrorKind.OtherProject or AdoErrorKind.Unexpected => "Azure DevOps gave an unexpected answer.",
    };

    // The reads that are sent as POSTs are reads too.
    private static bool IsRead(string? path) => path is not null
        && (path.StartsWith("GET ", StringComparison.Ordinal)
            || path.Contains("wiql", StringComparison.OrdinalIgnoreCase)
            || path.Contains("workitemsbatch", StringComparison.OrdinalIgnoreCase));

    // Never faults, as SaveAsync.
    private async Task KeepAsync(Task earlier, string cacheKey, TokenCheck check, int generation)
    {
        try
        {
            await earlier;
            if (generation != _generation)
            {
                return;
            }

            var kept = new KeptCheck(
                check.At, [.. check.Results.Select(r => new KeptScope(r.Scope.Scope, r.Seen, r.Why))], check.TokenProblem, check.IsTokenRejected, check.Project);
            await store.SetAsync(cacheKey, CheckKey, kept, check.At, TokenAccessJsonContext.Default.KeptCheck);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // It stays in memory only.
        }
    }

    // Never faults: Disconnect, Clear stored lists and a new token wait for it.
    private async Task SaveAsync(Task earlier, string cacheKey, TokenWrite seen, bool keep, int generation)
    {
        try
        {
            await earlier;
            var kept = await store.GetAsync(cacheKey, SourceKey, TokenAccessJsonContext.Default.TokenWrites);
            if (generation != _generation)
            {
                return;
            }

            // What worked stays beside a later refusal; what was refused goes with anything that works after it.
            var before = kept?.Value.Writes ?? [];
            var rest = before.Where(w => w.Project != seen.Project || w.Scope != seen.Scope || (!w.Refused && (seen.Refused || !keep))).ToList();
            if (!keep && rest.Count == before.Count)
            {
                return;
            }

            await store.SetAsync(cacheKey, SourceKey, new TokenWrites(keep ? [.. rest, seen] : rest), seen.At, TokenAccessJsonContext.Default.TokenWrites);
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The app is closing, the disk is full or the database is locked: what was seen is not kept.
        }
    }
}
