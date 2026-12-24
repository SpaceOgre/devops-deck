using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.Phone.Code;

/// <summary>
/// Code that a link names, while its repository is known by name only: the repositories are read, as the Code place reads them,
/// and one of them gives the id and the default branch.
/// </summary>
public sealed class CodeLinkPage
{
    private readonly CodeLinkScreen _screen;
    private readonly RepositoriesPage _repositories;
    private readonly Func<CodeLinkScreen, CodeFolderScreen?> _find;
    private bool _wasAsked;

    internal CodeLinkPage(CodeLinkScreen screen, ActiveConnection connection, RepositoriesPage repositories, Func<CodeLinkScreen, CodeFolderScreen?> find)
    {
        _screen = screen;
        _repositories = repositories;
        _find = find;
        Address = CodePaths.Address(connection, screen.Repository, CodePaths.Folder(screen.Path), screen.Branch ?? string.Empty);
        repositories.Changed += OnChanged;
    }

    public event Action? Changed;

    /// <summary>The repository's name, as the link has it.</summary>
    public string Repository => _screen.Repository;

    /// <summary>Its page in the browser.</summary>
    public Uri? Address { get; }

    /// <summary>What it is the link of; null while that is not known, or when it is not here.</summary>
    public CodeFolderScreen? Found => _find(_screen);

    public bool IsReading => _repositories.All.IsReading;

    public bool IsSlow => _repositories.All.IsSlow;

    public Trouble? Trouble => IsReading ? null : _repositories.Trouble;

    /// <summary>The repositories were read, and the one of the link cannot be shown.</summary>
    public bool IsNotHere => _wasAsked && !IsReading && Trouble is null && Found is null;

    public async Task OpenAsync()
    {
        await _repositories.OpenAsync();
        _wasAsked = true;
        OnChanged();
    }

    public async Task RefreshAsync()
    {
        await _repositories.RefreshAsync();
        _wasAsked = true;
        OnChanged();
    }

    public void Close() => _repositories.Changed -= OnChanged;

    private void OnChanged() => Changed?.Invoke();
}
