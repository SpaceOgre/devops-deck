using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shared.Checkouts;

/// <summary>
/// A repository as links are kept and remotes compared: the connection's organisation (its URL keys the link, its name is
/// what a remote carries), the project, the repository's id and name.
/// </summary>
public sealed record RepositoryRef(string Organisation, string OrganisationName, string Project, Guid Id, string Name)
{
    /// <summary>
    /// The repository of the connected organisation: the project and name from the repository's web page when Azure
    /// DevOps sent it (a pull request read by id can be of another project), else the connected project.
    /// </summary>
    public static RepositoryRef Of(ActiveConnection connection, Guid id, string name, string? webUrl = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(name);
        var organisation = connection.Organization.Name;
        var web = GitRemote.TryParse(webUrl);
        return web is not null && string.Equals(web.Organisation, organisation, StringComparison.OrdinalIgnoreCase)
            ? new RepositoryRef(connection.CacheKey, organisation, web.Project ?? web.Repository, id, web.Repository)
            : new RepositoryRef(connection.CacheKey, organisation, connection.Project, id, name);
    }

    public bool IsNamedBy(IEnumerable<string> remotes) =>
        remotes.Any(r => GitRemote.TryParse(r)?.Names(OrganisationName, Project, Name) == true);
}

/// <summary>What a folder is to a repository (the dialog, the Settings rows).</summary>
public enum FolderCheckState
{
    Ok,
    OtherRepository,
    Missing,
    NotGit,
    Unreadable,
    TooSlow,
}

/// <summary>A folder checked against a repository.</summary>
/// <param name="RemoteName">The repository its remote names, when it names another one; null without an Azure DevOps remote.</param>
public sealed record FolderCheck(FolderCheckState State, string? Branch = null, bool IsDetached = false, int Worktrees = 0, string? RemoteName = null)
{
    /// <summary>Whether the folder may be linked by hand although it is not verified.</summary>
    public bool CanLinkAnyway => State is FolderCheckState.OtherRepository or FolderCheckState.Unreadable;
}

/// <summary>Where a linked repository's files are read from, for a pull request's branch.</summary>
public enum CheckoutState
{
    /// <summary>No link: no line under a diff's header.</summary>
    NotLinked,

    /// <summary>The folder is found (<see cref="Checkout.Folder"/>).</summary>
    Found,

    /// <summary>No linked folder can be used (<see cref="Checkout.Problem"/>).</summary>
    Broken,
}

/// <summary>The folder chosen for a repository and branch.</summary>
public sealed record Checkout(
    CheckoutState State, string? Folder = null, string? Branch = null, bool IsDetached = false, bool OnBranch = false,
    FolderCheck? Problem = null)
{
    public static Checkout NotLinked { get; } = new(CheckoutState.NotLinked);
}

/// <summary>A local file against the pull request's version of it.</summary>
public enum LocalFileState
{
    Same,
    Differs,
    Missing,

    /// <summary>The path is a folder here (a submodule, a directory).</summary>
    Folder,

    /// <summary>The path was refused (<see cref="RepoPath"/>): nothing is opened.</summary>
    Refused,

    /// <summary>It could not be compared (too large, unreadable, too slow, no version to compare with).</summary>
    Unknown,
}

/// <summary>A file looked for in a folder.</summary>
public sealed record LocalFile(LocalFileState State, string? FullPath = null);

/// <summary>A clone found for a repository by searching folders.</summary>
public sealed record CloneMatch(RepositoryRef Repository, string Folder, string? Branch);

/// <summary>What a search over several repositories found.</summary>
public sealed record CloneMatches(IReadOnlyList<CloneMatch> Matches, bool HitLimit, bool Failed = false);

/// <summary>
/// The user's links between repositories and local folders: kept in the settings, verified by reading <c>.git</c> (never
/// running git), off the UI thread and with a time limit so a slow or missing network drive cannot freeze the window.
/// A folder's read is kept for <see cref="CacheFor"/>. Nothing is read on a timer. The log names the kind of result and
/// the error type only, never a folder, path, branch or repository.
/// </summary>
public sealed class CheckoutService
{
    public static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(1);

    /// <summary>The most bytes a local file may have to be compared.</summary>
    public const long MaxFileBytes = 20 << 20;

    private readonly SettingsStore _settings;
    private readonly ICheckoutFiles _files;
    private readonly TimeProvider _time;
    private readonly IAppLog _log;
    private readonly Lock _gate = new();
    private Func<LocalCheckoutSettings>? _seed;
    private readonly Dictionary<string, FolderRead> _cache = new(StringComparer.OrdinalIgnoreCase);

    // One read at a time per folder, and the folders that did not answer: a dead drive holds one thread, not one per ask.
    private readonly Dictionary<string, Task<FolderRead>> _reading = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _slow = new(StringComparer.OrdinalIgnoreCase);

    public CheckoutService(SettingsStore settings, ICheckoutFiles files, TimeProvider? time = null, IAppLog? log = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _time = time ?? TimeProvider.System;
        _log = log ?? NullAppLog.Instance;
    }

    /// <summary>Raised on the caller's thread after a link was added, changed or removed.</summary>
    public event EventHandler? LinksChanged;

    /// <summary>How long a folder may take to answer.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long "Search your folders" may take before it gives up.</summary>
    public TimeSpan FindTimeout { get; init; } = TimeSpan.FromMinutes(1);

    public ICheckoutFiles Files => _files;

    /// <summary>Settings to start with, read when first asked for and not before (fixture mode's links).</summary>
    public Func<LocalCheckoutSettings>? Seed
    {
        private get => _seed;
        init => _seed = value;
    }

    public LocalCheckoutSettings Settings
    {
        get
        {
            if (Interlocked.Exchange(ref _seed, null) is { } seed)
            {
                _settings.Update(s => s with { LocalCheckouts = seed() });
            }

            return _settings.Current.LocalCheckoutOptions;
        }
    }

    public RepositoryLink? LinkOf(RepositoryRef repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        return Settings.LinkOf(repository.Organisation, repository.Id);
    }

    /// <summary>
    /// Links a repository to <paramref name="folders"/> (the whole list). Those of <paramref name="manual"/>, and those
    /// linked by hand before that are still in the list, are linked by hand.
    /// </summary>
    public void Link(RepositoryRef repository, IReadOnlyList<string> folders, IReadOnlyList<string>? manual = null)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(folders);
        List<string> kept = [.. folders.Distinct(LocalPaths.SameFolder)];
        var before = LinkOf(repository)?.ManualFolders ?? [];
        List<string> byHand = [.. kept.Where(f => before.Contains(f, LocalPaths.SameFolder) || manual?.Contains(f, LocalPaths.SameFolder) == true)];
        Save(s => s.With(new RepositoryLink(repository.Organisation, repository.Id, kept, byHand.Count == 0 ? null : byHand)));
        _log.Info("checkouts", manual is { Count: > 0 } ? "Linked a repository by hand" : "Linked a repository");
    }

    public void Unlink(RepositoryRef repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        Save(s => s.Without(repository.Organisation, repository.Id));
        _log.Info("checkouts", "Removed a repository's link");
    }

    public void SaveSearchFolders(IReadOnlyList<string> folders) =>
        _settings.Update(s => s with { LocalCheckouts = s.LocalCheckoutOptions with { SearchFolders = [.. folders] } });

    public void SaveEditor(EditorChoice editor) =>
        _settings.Update(s => s with { LocalCheckouts = s.LocalCheckoutOptions with { Editor = editor } });

    /// <summary>A folder against a repository, read now.</summary>
    public Task<FolderCheck> CheckFolderAsync(RepositoryRef repository, string folder, bool manual = false, bool fresh = true)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(folder);
        return CheckAsync(repository, folder, manual, fresh);
    }

    /// <summary>
    /// The folder for a repository and a pull request's source branch: a linked folder or worktree on that branch, else the
    /// first linked folder that can be used.
    /// </summary>
    public Task<Checkout> ResolveAsync(RepositoryRef repository, string? sourceBranch, bool fresh = false)
    {
        ArgumentNullException.ThrowIfNull(repository);
        if (LinkOf(repository) is not { } link)
        {
            return Task.FromResult(Checkout.NotLinked);
        }

        return ChooseAsync(repository, link, sourceBranch, fresh);
    }

    /// <summary>The file in a folder, compared with the pull request's blob <paramref name="objectId"/> (null: not compared).</summary>
    public Task<LocalFile> FileAsync(string folder, string repositoryPath, string? objectId)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(repositoryPath);
        if (IsSlow(folder))
        {
            return Task.FromResult(new LocalFile(LocalFileState.Unknown));
        }

        return OffThread(
            folder,
            () =>
            {
                if (!RepoPath.TryResolve(_files, folder, repositoryPath, out var full))
                {
                    return new LocalFile(LocalFileState.Refused);
                }

                if (_files.DirectoryExists(full))
                {
                    return new LocalFile(LocalFileState.Folder, full);
                }

                if (!_files.FileExists(full))
                {
                    return new LocalFile(LocalFileState.Missing, full);
                }

                return objectId is { Length: 40 } && _files.Read(full, MaxFileBytes) is { } bytes
                    ? new LocalFile(BlobId.Matches(bytes, objectId) ? LocalFileState.Same : LocalFileState.Differs, full)
                    : new LocalFile(LocalFileState.Unknown, full);
            });
    }

    /// <summary>
    /// As <see cref="FileAsync"/>, and when the file is not there under <paramref name="repositoryPath"/> but is under
    /// <paramref name="renamedPath"/> (what the pull request calls it now), that one; <c>Renamed</c> says which.
    /// </summary>
    public async Task<(LocalFile File, bool Renamed)> FileOrRenamedAsync(string folder, string repositoryPath, string? renamedPath, string? objectId)
    {
        var found = await FileAsync(folder, repositoryPath, objectId);
        if (found.State == LocalFileState.Missing && renamedPath is not null)
        {
            var renamed = await FileAsync(folder, renamedPath, objectId);
            if (renamed.State is LocalFileState.Same or LocalFileState.Differs or LocalFileState.Unknown && renamed.FullPath is not null)
            {
                return (renamed, true);
            }
        }

        return (found, false);
    }

    /// <summary>Clones of any of <paramref name="repositories"/> under <paramref name="searchFolders"/>. Cancellable.</summary>
    public async Task<CloneMatches> FindClonesAsync(IReadOnlyList<RepositoryRef> repositories, IReadOnlyList<string> searchFolders, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repositories);
        ArgumentNullException.ThrowIfNull(searchFolders);
        // Given up on (cancelled or too long), the search is told to stop too.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = stop.Token;
        try
        {
            // Searched and matched off the UI thread. WaitAsync: Cancel returns at once, also while a drive does not answer.
            var (found, matches) = await Task.Run(
                () =>
                {
                    var search = CloneFinder.Find(_files, searchFolders, token);
                    var parsed = search.Clones.Select(c => (Clone: c.Folder, Remotes: c.Folder.Remotes.Select(GitRemote.TryParse).OfType<GitRemote>().ToList())).ToList();
                    var matching = (from clone in parsed
                                    from repository in repositories
                                    where clone.Remotes.Any(r => r.Names(repository.OrganisationName, repository.Project, repository.Name))
                                    orderby repository.Name, clone.Clone.Root
                                    select new CloneMatch(repository, clone.Clone.Root, clone.Clone.Branch)).ToList();
                    return (search, matching);
                },
                token).WaitAsync(FindTimeout, cancellationToken);
            _log.Info("checkouts", $"Find clones: {found.Clones.Count} clones, {matches.Count} matches{(found.HitLimit ? ", stopped at the limit" : string.Empty)}");
            return new CloneMatches(matches, found.HitLimit);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or TimeoutException)
        {
            _log.Warning("checkouts", $"Find clones failed: {ex.GetType().Name}");
            return new CloneMatches([], HitLimit: false, Failed: true);
        }
        finally
        {
            // Here too when the caller cancelled: leaving disposes the source, maybe before its token was told.
            await stop.CancelAsync();
        }
    }

    private async Task<Checkout> ChooseAsync(RepositoryRef repository, RepositoryLink link, string? sourceBranch, bool fresh)
    {
        var usable = new List<(GitWorktree Head, IReadOnlyList<GitWorktree> Worktrees)>();
        FolderCheck? problem = null;
        foreach (var folder in link.Folders)
        {
            var read = await ReadAsync(folder, fresh);
            var check = Check(repository, read, link.IsManual(folder));
            if (check.State != FolderCheckState.Ok && !(link.IsManual(folder) && check.State is FolderCheckState.Unreadable or FolderCheckState.NotGit))
            {
                problem ??= check;
                continue;
            }

            usable.Add((new GitWorktree(folder, check.Branch, check.IsDetached), read.Worktrees));
        }

        if (usable.Count == 0)
        {
            return new Checkout(CheckoutState.Broken, link.Folders[0], Problem: problem);
        }

        // The linked folders first, then their worktrees: the first on the pull request's branch.
        var candidates = usable.Select(u => u.Head).Concat(usable.SelectMany(u => u.Worktrees));
        var onBranch = string.IsNullOrEmpty(sourceBranch) ? null : candidates.FirstOrDefault(w => w.Branch == sourceBranch);
        var chosen = onBranch ?? usable[0].Head;
        return new Checkout(CheckoutState.Found, chosen.Folder, chosen.Branch, chosen.IsDetached, onBranch is not null);
    }

    private async Task<FolderCheck> CheckAsync(RepositoryRef repository, string folder, bool manual, bool fresh) =>
        Check(repository, await ReadAsync(folder, fresh), manual);

    private FolderCheck Check(RepositoryRef repository, FolderRead folder, bool manual)
    {
        var read = folder.Read;
        if (read.ErrorType is { } error)
        {
            _log.Warning("checkouts", $"Could not read a folder's .git: {error}");
        }

        return read.State switch
        {
            GitFolderState.Missing => new FolderCheck(FolderCheckState.Missing),
            GitFolderState.NotGit => new FolderCheck(FolderCheckState.NotGit),
            GitFolderState.Unreadable => new FolderCheck(FolderCheckState.Unreadable),
            GitFolderState.TooSlow => new FolderCheck(FolderCheckState.TooSlow),
            GitFolderState.Ok => new FolderCheck(
                manual || repository.IsNamedBy(read.Folder!.Remotes) ? FolderCheckState.Ok : FolderCheckState.OtherRepository,
                read.Folder!.Branch,
                read.Folder.IsDetached,
                folder.Worktrees.Count - 1,
                read.Folder.Remotes.Select(GitRemote.TryParse).FirstOrDefault(r => r is not null)?.Repository),
        };
    }

    private bool IsSlow(string folder)
    {
        lock (_gate)
        {
            return _slow.TryGetValue(folder, out var at) && _time.GetUtcNow() - at < CacheFor;
        }
    }

    private void MarkSlow(string folder)
    {
        lock (_gate)
        {
            _slow[folder] = _time.GetUtcNow();
        }

        _log.Warning("checkouts", "A local folder did not answer in time");
    }

    // A folder's .git, from the minute's cache unless fresh. A folder that did not answer is not asked again for a minute
    // (unless its read ends after all), and everyone asking while a read runs shares it.
    private async Task<FolderRead> ReadAsync(string folder, bool fresh)
    {
        var tooSlow = new FolderRead(new GitRead(GitFolderState.TooSlow), [], default);
        Task<FolderRead>? reading;
        lock (_gate)
        {
            if (IsSlow(folder))
            {
                return tooSlow;
            }

            if (!fresh && _cache.TryGetValue(folder, out var kept) && _time.GetUtcNow() - kept.At < CacheFor)
            {
                return kept;
            }

            if (!_reading.TryGetValue(folder, out reading))
            {
                _reading[folder] = reading = Task.Run(() => ReadNow(folder));
            }
        }

        try
        {
            return await reading.WaitAsync(Timeout);
        }
        catch (TimeoutException)
        {
            MarkSlow(folder);
            return tooSlow;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _log.Warning("checkouts", $"Could not read a local folder: {ex.GetType().Name}");
            return new FolderRead(new GitRead(GitFolderState.Unreadable), [], default);
        }
    }

    private FolderRead ReadNow(string folder)
    {
        try
        {
            var read = GitFolder.Read(_files, folder);
            var entry = new FolderRead(read, read.Folder?.Worktrees(_files) ?? [], _time.GetUtcNow());
            lock (_gate)
            {
                _cache[folder] = entry;
                _slow.Remove(folder);
            }

            return entry;
        }
        finally
        {
            lock (_gate)
            {
                _reading.Remove(folder);
            }
        }
    }

    private void Save(Func<LocalCheckoutSettings, LocalCheckoutSettings> change)
    {
        _settings.Update(s => s with { LocalCheckouts = change(s.LocalCheckoutOptions) });
        LinksChanged?.Invoke(this, EventArgs.Empty);
    }

    // On a thread pool thread: a drive that does not answer leaves that thread waiting, never the window.
    private async Task<LocalFile> OffThread(string folder, Func<LocalFile> read)
    {
        try
        {
            return await Task.Run(read).WaitAsync(Timeout);
        }
        catch (TimeoutException)
        {
            MarkSlow(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _log.Warning("checkouts", $"Could not read a local folder: {ex.GetType().Name}");
        }

        return new LocalFile(LocalFileState.Unknown);
    }

    private sealed record FolderRead(GitRead Read, IReadOnlyList<GitWorktree> Worktrees, DateTimeOffset At);
}
