using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.Phone.Code;

public enum FolderEntryKind
{
    Folder,
    File,

    /// <summary>Another repository at a commit: it is not in this one, so it does not open.</summary>
    Submodule,
}

/// <summary>What is directly in a folder.</summary>
public sealed record FolderEntry(string Name, string Path, FolderEntryKind Kind, string? ObjectId);

/// <summary>What a path of a repository holds.</summary>
/// <param name="Entries">Folders before files, each by name.</param>
/// <param name="File">The path is a file's, written so; null for a folder.</param>
public sealed record FolderContent(IReadOnlyList<FolderEntry> Entries, string? File);

/// <summary>A folder's README.</summary>
/// <param name="Name">The file's name.</param>
/// <param name="ObjectId">Which version of it.</param>
public closed record Readme(string Name, string ObjectId);

/// <summary>A README with its text.</summary>
/// <param name="Name">The file's name.</param>
/// <param name="ObjectId">Which version of it.</param>
/// <param name="Markdown">Its text.</param>
public sealed record ReadmeShown(string Name, string ObjectId, string Markdown) : Readme(Name, ObjectId);

/// <summary>A README that is there and is not shown.</summary>
/// <param name="Name">The file's name.</param>
/// <param name="ObjectId">Which version of it.</param>
/// <param name="Reason">Why not.</param>
public sealed record ReadmeNotShown(string Name, string ObjectId, string Reason) : Readme(Name, ObjectId);

/// <summary>
/// One folder of a repository on one branch: one request for what is in it, one level, and one for its README. Nothing of
/// it is ever stored.
/// </summary>
public sealed class FolderPage
{
    /// <summary>The largest README shown under the files.</summary>
    public const int MaxReadmeBytes = 256 * 1024;

    private readonly ActiveConnection _connection;
    private readonly RepositoriesPage _repositories;
    private Task? _reading;
    private bool _isClosed;
    private (Readme From, string Folder, string? Repository, string Text)? _text;

    internal FolderPage(CodeFolderScreen screen, ActiveConnection connection, RepositoriesPage repositories)
    {
        _connection = connection;
        _repositories = repositories;
        (Repository, Branch, Path) = (screen.Repository, screen.Branch, CodePaths.Folder(screen.Path));
        Content = repositories.Stops.New<FolderContent>(Path == "/" ? ReadSubject.RepositoryOnBranch : ReadSubject.FolderOnBranch);
        Readme = repositories.Stops.New<Readme>(ReadSubject.Readme);
        Content.Changed += OnChanged;
        Readme.Changed += OnChanged;
        repositories.Changed += OnChanged;
    }

    public event Action? Changed;

    public Guid Repository { get; }

    public string Branch { get; }

    /// <summary>The path, with a slash first and none at the end; <c>/</c> is the root.</summary>
    public string Path { get; }

    public string? RepositoryName => _repositories.NameOf(Repository);

    public Load<FolderContent> Content { get; }

    /// <summary>The README of the folder; without a value while it has none.</summary>
    public Load<Readme> Readme { get; }

    /// <summary>Nothing was ever pushed to the repository, so there is nothing to ask for.</summary>
    public bool IsEmpty => Branch.Length == 0;

    public Trouble? Trouble => IsEmpty ? null : Content.Trouble ?? (Content is { Value: null, IsReading: false } ? _repositories.Stops.Current : null);

    /// <summary>The folder's page in the browser; null while the repository's name is not known.</summary>
    public Uri? Address => CodePaths.Address(_connection, RepositoryName, Path, Branch);

    /// <summary>The README's text, with links to files and folders of the repository as addresses the app opens itself.</summary>
    public string? ReadmeText
    {
        get
        {
            if (Readme.Value is not ReadmeShown { Markdown: var markdown } readme)
            {
                return null;
            }

            var name = RepositoryName;
            if (_text is not { } known || known.From != readme || known.Repository != name)
            {
                _text = known = (readme, Path, name, CodePaths.WithLinks(markdown, Path, path => CodePaths.Address(_connection, name, path, Branch)));
            }

            return known.Text;
        }
    }

    public Task OpenAsync() => ReadAsync(pulled: false);

    public Task RefreshAsync() => ReadAsync(pulled: true);

    public void Close()
    {
        _isClosed = true;
        _repositories.Changed -= OnChanged;
        Content.Stop();
        Readme.Stop();
    }

    private void OnChanged() => Changed?.Invoke();

    private Task ReadAsync(bool pulled)
    {
        if (_isClosed)
        {
            return Task.CompletedTask;
        }

        return _reading is { IsCompleted: false } running ? running : _reading = RunAsync();

        async Task RunAsync()
        {
            if (IsEmpty)
            {
                return;
            }

            // After a restart only its id is known: its name is for the bar and the addresses.
            var name = RepositoryName is null ? _repositories.OpenAsync() : Task.CompletedTask;
            if (pulled || Content.IsDue && _repositories.Stops.Current is null)
            {
                await Content.RunAsync(async ct => Of(await _connection.Git.ListItemsAsync(_connection.Project, Repository, Path, Branch, ct), Path));
            }

            await name;
            if (_isClosed || Content is not { Trouble: null, Value: { File: null } content })
            {
                return;
            }

            _repositories.Opened(Repository, Branch);
            if (content.Entries.FirstOrDefault(e => e.Kind == FolderEntryKind.File && CodePaths.IsReadme(e.Name)) is not { ObjectId: { } id } file)
            {
                Readme.Clear();
            }
            else if (Readme.Value?.ObjectId != id && (pulled || Readme.IsDue || Readme.Value is not null) && (pulled || _repositories.Stops.Current is null))
            {
                // A version of a file never changes: the same one is not read twice.
                await Readme.RunAsync(ct => ReadReadmeAsync(file.Name, id, ct));
            }
        }
    }

    private async Task<Readme> ReadReadmeAsync(string name, string id, CancellationToken cancellationToken)
    {
        var bytes = await _connection.Git.GetBlobAsync(_connection.Project, Repository, id, MaxReadmeBytes, cancellationToken);
        if (bytes is null)
        {
            return new ReadmeNotShown(name, id, $"It is larger than {LoadFileDiff.Size(MaxReadmeBytes)}, so it is not shown here. Open the file to read it.");
        }

        var text = DiffText.Read(bytes);
        return text.IsBinary ? new ReadmeNotShown(name, id, "It is not a text.") : new ReadmeShown(name, id, string.Join('\n', text.Lines));
    }

    private static FolderContent Of(IReadOnlyList<GitItem> items, string path)
    {
        // The folder itself is among what is in it; the path of a file gives that file alone.
        if (items.FirstOrDefault(i => IsAt(i, path)) is { } self && !IsFolder(self))
        {
            return new([], self.Path);
        }

        return new([.. items
            .Where(i => i.Path is { Length: > 1 } && !IsAt(i, path))
            .Select(i => new FolderEntry(
                i.Path![(i.Path!.LastIndexOf('/') + 1)..],
                i.Path!,
                IsFolder(i) ? FolderEntryKind.Folder : i.GitObjectType == GitObjectType.Commit ? FolderEntryKind.Submodule : FolderEntryKind.File,
                i.ObjectId))
            .OrderBy(e => e.Kind == FolderEntryKind.File ? 1 : 0)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)], null);

        static bool IsFolder(GitItem item) => item.IsFolder == true || item.GitObjectType == GitObjectType.Tree;

        static bool IsAt(GitItem item, string path) => string.Equals(CodePaths.Folder(item.Path ?? string.Empty), path, StringComparison.OrdinalIgnoreCase);
    }
}
