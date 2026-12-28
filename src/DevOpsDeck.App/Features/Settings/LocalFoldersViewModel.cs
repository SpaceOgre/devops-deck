using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>One repository of the project in Settings › Folders and editor: its linked folder and what state that is in.</summary>
public sealed partial class RepositoryFolderRow(RepositoryRef repository) : ObservableObject
{
    public RepositoryRef Repository { get; } = repository;

    public string Name => Repository.Name;

    /// <summary>The linked folders, or null without a link.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLinked), nameof(FolderText), nameof(Note), nameof(ButtonText), nameof(ChangeName))]
    public partial RepositoryLink? Link { get; set; }

    public bool IsLinked => Link is not null;

    public string FolderText => Link is { } link ? string.Join(Environment.NewLine, link.Folders) : string.Empty;

    /// <summary>The folder's state: <c>On main, 3 worktrees</c>, or why it cannot be used.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Note))]
    public partial string? State { get; set; }

    /// <summary>The line under the name.</summary>
    public string? Note => IsLinked ? State : State ?? "Not linked";

    [ObservableProperty]
    public partial bool IsProblem { get; set; }

    public string ButtonText => IsLinked ? "Change..." : "Link...";

    public string ChangeName => $"{(IsLinked ? "Change" : "Link")} the folder of {Name}";

    public string RemoveName => $"Remove the link of {Name}";
}

/// <summary>
/// Settings › Folders and editor: the project's repositories with their linked folders, a search for copies under folders the user
/// names, and what opens a file. Kept on this computer only. The repositories are read (one request) when the tab is first
/// shown; folders are read each time it is.
/// </summary>
public sealed partial class LocalFoldersViewModel : ObservableObject, IDisposable
{
    /// <summary>The placeholders of another program's arguments.</summary>
    public const string ArgumentsHint = "One argument per line. {file}, {line}, {column} and {folder} are filled in.";

    private readonly AppServices _services;
    private readonly LocalCheckouts _local;
    private CancellationTokenSource? _find;
    private (ProjectKey Project, string Name)? _readFor;
    private ((ProjectKey Project, string Name) Key, Task Task)? _listing;
    private bool _reading;

    public LocalFoldersViewModel(AppServices services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _local = services.Checkouts;
        _local.Service.LinksChanged += OnLinksChanged;
        ReadSettings();
    }

    /// <summary>Completes once what was asked for last is read (tests, screenshots).</summary>
    public Task Loaded { get; private set; } = Task.CompletedTask;

    public Task Searched { get; private set; } = Task.CompletedTask;

    public ObservableCollection<RepositoryFolderRow> Repositories { get; } = [];

    public ObservableCollection<string> SearchFolders { get; } = [];

    /// <summary>The clones found that are not linked yet, each with a check box.</summary>
    public ObservableCollection<CloneChoice> Clones { get; } = [];

    /// <summary>Loading, not connected, or why the repositories could not be read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; private set; }

    public bool HasStatus => Status is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    public partial string? SearchText { get; private set; }

    public bool HasSearchText => SearchText is not null;

    public bool HasSearchFolders => SearchFolders.Count > 0;

    public bool HasClones => Clones.Count > 0;

    [ObservableProperty]
    public partial bool IsSearching { get; private set; }

    private bool CanLinkSelected => Clones.Any(c => c.IsChecked);

    public bool UsesVsCode => Kind == EditorKind.VsCode;

    public bool UsesProgram => Kind == EditorKind.Program;

    /// <summary>What opens a file.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesVsCode), nameof(UsesProgram), nameof(EditorNote))]
    public partial EditorKind Kind { get; private set; }

    public string VsCodeNote => _local.Editor.IsVsCodeFound ? "Found on this computer" : "Not found on this computer";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgramText))]
    public partial string? Program { get; private set; }

    public string ProgramText => Program ?? "No program chosen";

    /// <summary>The arguments, one per line.</summary>
    [ObservableProperty]
    public partial string Arguments { get; set; } = string.Empty;

    /// <summary>Why the program chosen would not be started, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgramProblem))]
    public partial string? ProgramProblem { get; private set; }

    /// <summary>Completes once <see cref="ProgramProblem"/> is up to date (tests).</summary>
    public Task ProgramChecked { get; private set; } = Task.CompletedTask;

    public bool HasProgramProblem => ProgramProblem is not null;

    /// <summary>The line under "Open files with": about the one chosen.</summary>
    public string EditorNote => UsesVsCode ? VsCodeNote : "You choose it and what is passed to it";

    /// <summary>The tab is shown: reads the repositories (once per connection) and each linked folder.</summary>
    public Task ShowAsync()
    {
        ProgramChecked = CheckProgramAsync();
        return Loaded = LoadAsync();
    }

    /// <summary>Whether the connection is another one than the repositories were read (or are being read) for.</summary>
    public bool ConnectionChanged() => (_listing?.Key ?? _readFor) != Key;

    /// <summary>Another connection: nothing of the last one stays.</summary>
    public void Reset()
    {
        _listing = null;
        _find?.Cancel();
        _readFor = null;
        Repositories.Clear();
        ClearClones();
        SearchText = null;
        Status = null;
    }

    [RelayCommand]
    public async Task ChangeAsync(RepositoryFolderRow? row)
    {
        if (row is not null)
        {
            await _local.AskForFolderAsync(row.Repository, thenOpens: false, row.IsLinked ? LinkFolderMode.Change : LinkFolderMode.Add);
        }
    }

    [RelayCommand]
    public void Remove(RepositoryFolderRow? row)
    {
        if (row is { IsLinked: true })
        {
            _local.Service.Unlink(row.Repository);
        }
    }

    [RelayCommand]
    public async Task AddSearchFolderAsync()
    {
        if (await _local.Dialogs.PickFolderAsync("Folder to search for copies of your repositories in") is { } folder
            && !SearchFolders.Contains(folder, StringComparer.OrdinalIgnoreCase))
        {
            _local.Service.SaveSearchFolders([.. SearchFolders, folder]);
            ReadSearchFolders();
        }
    }

    [RelayCommand]
    public void RemoveSearchFolder(string? folder)
    {
        if (folder is not null)
        {
            _local.Service.SaveSearchFolders([.. SearchFolders.Where(f => f != folder)]);
            ReadSearchFolders();
        }
    }

    /// <summary>Only when pressed, and only under the folders named: asks for one first when there is none.</summary>
    [RelayCommand]
    public Task FindClonesAsync() => Searched = SearchAsync();

    [RelayCommand]
    public void CancelSearch() => _find?.Cancel();

    /// <summary>Links the ticked clones, after the folders a repository already has.</summary>
    [RelayCommand(CanExecute = nameof(CanLinkSelected))]
    public void LinkSelected()
    {
        var picked = Clones.Where(c => c.IsChecked).ToList();
        foreach (var group in picked.GroupBy(c => c.Match.Repository.Id))
        {
            var repository = group.First().Match.Repository;
            var kept = _local.Service.LinkOf(repository);
            _local.Service.Link(repository, [.. kept?.Folders ?? [], .. group.Select(c => c.Folder)]);
        }

        foreach (var choice in picked)
        {
            Clones.Remove(choice);
        }

        OnPropertyChanged(nameof(HasClones));
        LinkSelectedCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    public void UseVsCode() => SetKind(EditorKind.VsCode);

    [RelayCommand]
    public void UseProgram() => SetKind(EditorKind.Program);

    [RelayCommand]
    public async Task ChooseProgramAsync()
    {
        string[] patterns = OperatingSystem.IsWindows() ? ["*.exe"] : ["*"];
        if (await _local.Dialogs.PickFileAsync("Program that opens files", "Programs", patterns) is { } program)
        {
            Program = program;
            SaveEditor();
        }
    }

    /// <summary><c>local-find-clones</c>, <c>local-tick:&lt;n&gt;</c> and <c>local-editor:vscode|program</c>.</summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Equals("local-find-clones", StringComparison.OrdinalIgnoreCase))
        {
            // After the repositories are in: the search matches against them.
            Searched = FindAfterLoadAsync();
            return true;
        }

        if (name.StartsWith("local-tick:", StringComparison.OrdinalIgnoreCase))
        {
            if (!int.TryParse(name["local-tick:".Length..], out var number) || number < 1 || number > Clones.Count)
            {
                return false;
            }

            Clones[number - 1].IsChecked = true;
            return true;
        }

        if (name.Equals("local-editor:vscode", StringComparison.OrdinalIgnoreCase))
        {
            UseVsCode();
            return true;
        }

        if (name.Equals("local-editor:program", StringComparison.OrdinalIgnoreCase))
        {
            UseProgram();
            return true;
        }

        return false;
    }

    public void Dispose()
    {
        _local.Service.LinksChanged -= OnLinksChanged;
        _find?.Cancel();
        _find?.Dispose();
        _find = null;
    }

    partial void OnArgumentsChanged(string value)
    {
        if (!_reading)
        {
            SaveEditor();
        }
    }

    private async Task FindAfterLoadAsync()
    {
        await Loaded;
        await SearchAsync();
    }

    private void SetKind(EditorKind kind)
    {
        Kind = kind;
        SaveEditor();
    }

    // An argument per line; empty lines are dropped. Nothing typed: the launcher's {file}.
    private void SaveEditor()
    {
        var arguments = Arguments.Split('\n').Select(a => a.TrimEnd('\r')).Where(a => a.Length > 0).ToList();
        // "Another program" is not the choice until one is picked: files would open nowhere.
        var kind = Kind == EditorKind.Program && Program is null ? EditorKind.VsCode : Kind;
        _local.Service.SaveEditor(new EditorChoice(kind, Program, arguments.Count == 0 ? null : arguments));
        ProgramChecked = CheckProgramAsync();
    }

    // Off the UI thread: the program may be on a drive that does not answer.
    private async Task CheckProgramAsync()
    {
        var (kind, program, files) = (Kind, Program, _local.Service.Files);
        var problem = kind == EditorKind.Program ? await Task.Run(() => EditorProgram.Problem(program, files)) : null;
        if (kind == Kind && program == Program)
        {
            ProgramProblem = problem;
        }
    }

    private void ReadSettings()
    {
        _reading = true;
        var editor = _local.Service.Settings.Editor ?? EditorChoice.Default;
        Kind = editor.Kind;
        Program = editor.Program;
        Arguments = string.Join(Environment.NewLine, editor.Arguments ?? ["{file}"]);
        _reading = false;
        ReadSearchFolders();
    }

    private void ReadSearchFolders()
    {
        SearchFolders.Clear();
        foreach (var folder in _local.Service.Settings.SearchFolders ?? [])
        {
            SearchFolders.Add(folder);
        }

        OnPropertyChanged(nameof(HasSearchFolders));
    }

    private void ClearClones()
    {
        Clones.Clear();
        OnPropertyChanged(nameof(HasClones));
        LinkSelectedCommand.NotifyCanExecuteChanged();
    }

    private async Task LoadAsync()
    {
        if (_services.Connection.Primary is not { } connection)
        {
            Reset();
            Status = "Not connected.";
            return;
        }

        var key = Key!.Value;
        if (_readFor != key)
        {
            // Shown again while it is being read: the one request.
            if (_listing is not { } listing || listing.Key != key)
            {
                Repositories.Clear();
                Status = "Loading the repositories…";
                _listing = listing = (key, ListAsync(connection, key));
            }

            await listing.Task;
            if (_readFor != key)
            {
                return;
            }
        }

        await ReadFoldersAsync();
    }

    // With the name: a renamed project's rows hold the old one.
    private (ProjectKey Project, string Name)? Key => _services.Connection.Primary is { } connection ? (connection.Key, connection.Project) : null;

    private async Task ListAsync(ActiveConnection connection, (ProjectKey Project, string Name) key)
    {
        try
        {
            var repositories = await ProjectRepositories.For(connection, _services.Time).GetAsync(CancellationToken.None);
            if (Key != key)
            {
                return;
            }

            Repositories.Clear();
            foreach (var repository in repositories.Where(r => r.Name is not null).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
            {
                Repositories.Add(new RepositoryFolderRow(RepositoryRef.Of(connection, repository.Id, repository.Name!, repository.WebUrl)));
            }

            _readFor = key;
            Status = null;
        }
        catch (AdoApiException ex) when (Key == key)
        {
            Status = $"Could not load the repositories: {ex.Message}";
        }
        finally
        {
            // Done or failed: a failed read is asked again when the tab is shown again.
            if (Key == key)
            {
                _listing = null;
            }
        }
    }

    // Each linked folder, read off the UI thread and at the same time, so one that does not answer holds up no other.
    private Task ReadFoldersAsync() => Task.WhenAll(Repositories.ToList().Select(ReadFolderAsync));

    private async Task ReadFolderAsync(RepositoryFolderRow row)
    {
        row.Link = _local.Service.LinkOf(row.Repository);
        if (row.Link is not { } link)
        {
            (row.State, row.IsProblem) = (null, false);
            return;
        }

        var manual = link.IsManual(link.Folders[0]);
        var check = await _local.Service.CheckFolderAsync(row.Repository, link.Folders[0], manual, fresh: false);
        if (!ReferenceEquals(row.Link, link))
        {
            return;
        }

        var usable = check.State == FolderCheckState.Ok
            || (manual && check.State is FolderCheckState.Unreadable or FolderCheckState.NotGit);
        row.IsProblem = !usable;
        row.State = check.State switch
        {
            FolderCheckState.Ok => CheckoutText.Branch(check) + (manual ? ". Linked by hand" : string.Empty),
            FolderCheckState.NotGit or FolderCheckState.Unreadable when usable => "Linked by hand",
            FolderCheckState.Missing => "The folder no longer exists",
            FolderCheckState.NotGit => "The folder has no .git",
            FolderCheckState.OtherRepository => "The folder is another repository now",
            FolderCheckState.TooSlow => "The folder did not answer in time",
            FolderCheckState.Unreadable => "The folder could not be read",
        };
    }

    private async Task SearchAsync()
    {
        if (Repositories.Count == 0)
        {
            return;
        }

        if (SearchFolders.Count == 0)
        {
            await AddSearchFolderAsync();
            if (SearchFolders.Count == 0)
            {
                return;
            }
        }

        _find?.Cancel();
        _find?.Dispose();
        var search = _find = new CancellationTokenSource();
        ClearClones();
        IsSearching = true;
        SearchText = "Searching your folders…";
        try
        {
            var found = await _local.Service.FindClonesAsync([.. Repositories.Select(r => r.Repository)], [.. SearchFolders], search.Token);
            foreach (var match in found.Matches.Where(m => _local.Service.LinkOf(m.Repository)?.Folders.Contains(m.Folder, LocalPaths.SameFolder) != true))
            {
                var choice = new CloneChoice(match);
                choice.PropertyChanged += (_, _) => LinkSelectedCommand.NotifyCanExecuteChanged();
                Clones.Add(choice);
            }

            OnPropertyChanged(nameof(HasClones));
            SearchText = found.Failed ? "The search failed."
                : Clones.Count == 0 ? "No copy found that is not linked already."
                : "Tick the folders to link.";
            if (found.HitLimit)
            {
                SearchText += $" The search stopped after {CloneFinder.MaxFolders} folders.";
            }
        }
        catch (OperationCanceledException)
        {
            SearchText = "The search was cancelled.";
        }

        if (ReferenceEquals(search, _find))
        {
            IsSearching = false;
        }
    }

    private void OnLinksChanged(object? sender, EventArgs e) => Loaded = ReadFoldersAsync();
}
