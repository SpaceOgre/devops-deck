using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Shared.Checkouts;

/// <summary>A found clone offered with a check box.</summary>
public sealed partial class CloneChoice : ObservableObject
{
    public CloneChoice(CloneMatch match)
    {
        Match = match ?? throw new ArgumentNullException(nameof(match));
    }

    public CloneMatch Match { get; }

    public string Folder => Match.Folder;

    public string Text => Match.Branch is { } branch ? $"{Match.Folder} (on {branch})" : Match.Folder;

    /// <summary>The project, to tell two repositories of one name apart; null when it need not be named.</summary>
    public string? Project { get; init; }

    public string Repository => Project is null ? Match.Repository.Name : $"{Match.Repository.Name} in {Project}";

    [ObservableProperty]
    public partial bool IsChecked { get; set; }
}

/// <summary>What the dialog's folder is to the folders a repository already has.</summary>
public enum LinkFolderMode
{
    /// <summary>Opening a file found no usable folder: the linked one is shown, and another is added.</summary>
    Open,

    /// <summary>"Repository: link a folder": another folder is added.</summary>
    Add,

    /// <summary>Settings' "Change...": the folder shown is replaced.</summary>
    Change,
}

/// <summary>
/// "Link a folder to {repository}": a folder typed or picked, checked as it changes, or clones found and ticked. Nothing
/// is linked without "Link and open" (or "Link it anyway"). Holds no Avalonia type.
/// </summary>
public sealed partial class LinkFolderViewModel : ObservableObject, IDisposable
{
    private readonly CheckoutService _service;
    private readonly IFileDialogs _dialogs;
    private readonly TaskCompletionSource<bool> _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenSource? _find;
    private FolderCheck? _check;
    private readonly string? _replaced;
    private int _checks;

    public LinkFolderViewModel(
        CheckoutService service, IFileDialogs dialogs, RepositoryRef repository, bool thenOpens, LinkFolderMode mode = LinkFolderMode.Open)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        Repository = repository ?? throw new ArgumentNullException(nameof(repository));
        PrimaryText = thenOpens ? "Link and open" : "Link";
        var linked = mode == LinkFolderMode.Add ? null : service.LinkOf(repository)?.Folders[0];
        _replaced = mode == LinkFolderMode.Change ? linked : null;
        Folder = linked ?? string.Empty;
    }

    public RepositoryRef Repository { get; }

    public string Title => $"Link a folder to {Repository.Name}";

    public string Consequence { get; } = "The app opens files from it. The link is kept on this computer only.";

    public string PrimaryText { get; }

    /// <summary>Completes with true once linked, false once cancelled.</summary>
    public Task<bool> Completed => _completed.Task;

    /// <summary>Completes when the folder typed last is checked and a search has ended (tests, screenshots).</summary>
    public Task WhenIdleAsync() => Task.WhenAll(Checked, Searched);

    public Task Checked { get; private set; } = Task.CompletedTask;

    public Task Searched { get; private set; } = Task.CompletedTask;

    /// <summary>How long the folder box rests before what it holds is checked: typing a path asks no drive on the way.</summary>
    public TimeSpan Debounce { get; init; } = TimeSpan.FromMilliseconds(300);

    [ObservableProperty]
    public partial string Folder { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult), nameof(GoodText), nameof(DetailText), nameof(WarningText), nameof(CanLinkAnyway), nameof(HasWarning))]
    [NotifyCanExecuteChangedFor(nameof(LinkCommand), nameof(LinkAnywayCommand))]
    public partial bool IsChecking { get; private set; }

    public bool HasResult => !IsChecking && _check is not null;

    /// <summary><c>✓ This is orders-api.</c>, or null.</summary>
    public string? GoodText => !IsChecking && _check?.State == FolderCheckState.Ok ? $"✓ This is {Repository.Name}." : null;

    /// <summary><c>On main, with 3 worktrees</c>, or null.</summary>
    public string? DetailText => !IsChecking && _check is { State: FolderCheckState.Ok } ok ? CheckoutText.Branch(ok, ", with ") : null;

    public bool HasWarning => WarningText is not null;

    /// <summary>Why the folder is not verified, or null.</summary>
    public string? WarningText => IsChecking ? null : _check?.State switch
    {
        FolderCheckState.OtherRepository => _check.RemoteName is { } other
            ? $"This folder's remote is {other}, not {Repository.Name}."
            : $"This folder has no Azure DevOps remote for {Repository.Name}.",
        FolderCheckState.Missing => "This folder does not exist.",
        FolderCheckState.NotGit => "This folder has no .git: choose the repository's root folder.",
        FolderCheckState.Unreadable => "This folder's .git could not be read.",
        FolderCheckState.TooSlow => "This folder did not answer in time.",
        FolderCheckState.Ok or null => null,
    };

    public bool CanLinkAnyway => !IsChecking && _check?.CanLinkAnyway == true;

    /// <summary>The clones found, each with a check box.</summary>
    public ObservableCollection<CloneChoice> Clones { get; } = [];

    /// <summary>What a search says: looking, what it found, or nothing.</summary>
    [ObservableProperty]
    public partial string? SearchText { get; private set; }

    [ObservableProperty]
    public partial bool IsSearching { get; private set; }

    private bool CanLink => (!IsChecking && _check?.State == FolderCheckState.Ok) || Clones.Any(c => c.IsChecked);

    partial void OnFolderChanged(string value) => Checked = CheckAsync(value);

    [RelayCommand]
    public async Task ChooseAsync()
    {
        if (await _dialogs.PickFolderAsync($"Folder of {Repository.Name}") is { } folder)
        {
            Folder = folder;
        }
    }

    /// <summary>Looks under the search folders (asking for one first when there is none).</summary>
    [RelayCommand]
    public Task FindClonesAsync() => Searched = SearchAsync(askForFolder: _service.Settings.SearchFolders is not { Count: > 0 });

    /// <summary>Names another folder to search, then searches.</summary>
    [RelayCommand]
    public Task AddSearchFolderAsync() => Searched = SearchAsync(askForFolder: true);

    [RelayCommand]
    public void CancelSearch() => _find?.Cancel();

    [RelayCommand(CanExecute = nameof(CanLink))]
    public void Link()
    {
        if (!CanLink)
        {
            return;
        }

        var ticked = Clones.Where(c => c.IsChecked).Select(c => c.Folder).ToList();
        var folders = _check?.State == FolderCheckState.Ok && !IsChecking
            ? Folders(Trimmed(Folder))
            : [.. _service.LinkOf(Repository)?.Folders ?? []];
        _service.Link(Repository, [.. folders, .. ticked]);
        _completed.TrySetResult(true);
    }

    [RelayCommand(CanExecute = nameof(CanLinkAnyway))]
    public void LinkAnyway()
    {
        if (CanLinkAnyway)
        {
            var folder = Trimmed(Folder);
            _service.Link(Repository, [.. Folders(folder), .. Clones.Where(c => c.IsChecked).Select(c => c.Folder)], manual: [folder]);
            _completed.TrySetResult(true);
        }
    }

    [RelayCommand]
    public void Cancel()
    {
        _find?.Cancel();
        _completed.TrySetResult(false);
    }

    /// <summary>
    /// The dialog's <c>--action</c>s, filled as a user would: <c>link-folder:&lt;path&gt;</c>, <c>link-find-clones</c> and
    /// <c>link-tick:&lt;n&gt;</c>. Nothing is linked: the button stays the user's.
    /// </summary>
    public bool Fill(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith("link-folder:", StringComparison.OrdinalIgnoreCase))
        {
            Folder = name["link-folder:".Length..];
            return true;
        }

        if (name.Equals("link-find-clones", StringComparison.OrdinalIgnoreCase))
        {
            _ = FindClonesAsync();
            return true;
        }

        if (name.StartsWith("link-tick:", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(name["link-tick:".Length..], out var number) && number >= 1 && number <= Clones.Count)
        {
            Clones[number - 1].IsChecked = true;
            return true;
        }

        return false;
    }

    public void Dispose()
    {
        _find?.Cancel();
        _find?.Dispose();
        _find = null;
    }

    // The repository's folders with the dialog's one: in the place of the folder "Change..." was pressed for, else first
    // when it is new. The others stay linked.
    private List<string> Folders(string folder)
    {
        var folders = _service.LinkOf(Repository)?.Folders.ToList() ?? [];
        if (folders.Contains(folder, LocalPaths.SameFolder))
        {
            return folders;
        }

        var at = _replaced is null ? -1 : folders.FindIndex(f => LocalPaths.SameFolder.Equals(f, _replaced));
        if (at < 0)
        {
            folders.Insert(0, folder);
        }
        else
        {
            folders[at] = folder;
        }

        return folders;
    }

    // Quotes come with "Copy as path".
    private static string Trimmed(string folder) => folder.Trim().Trim('"');

    private async Task CheckAsync(string folder)
    {
        var check = ++_checks;
        var path = Trimmed(folder);
        _check = null;
        IsChecking = path.Length > 0;
        Changed();
        if (path.Length == 0)
        {
            return;
        }

        await Task.Delay(Debounce);
        if (check != _checks)
        {
            return;
        }

        var result = await _service.CheckFolderAsync(Repository, path);
        if (check != _checks)
        {
            return;
        }

        _check = result;
        IsChecking = false;
        Changed();
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(HasResult));
        OnPropertyChanged(nameof(GoodText));
        OnPropertyChanged(nameof(DetailText));
        OnPropertyChanged(nameof(WarningText));
        OnPropertyChanged(nameof(HasWarning));
        OnPropertyChanged(nameof(CanLinkAnyway));
        LinkCommand.NotifyCanExecuteChanged();
        LinkAnywayCommand.NotifyCanExecuteChanged();
    }

    private async Task SearchAsync(bool askForFolder)
    {
        var folders = _service.Settings.SearchFolders?.ToList() ?? [];
        if (askForFolder)
        {
            if (await _dialogs.PickFolderAsync("Folder to search for a copy of the repository in") is not { } picked)
            {
                return;
            }

            if (!folders.Contains(picked, StringComparer.OrdinalIgnoreCase))
            {
                folders.Add(picked);
                _service.SaveSearchFolders(folders);
            }
        }

        _find?.Cancel();
        _find?.Dispose();
        var search = _find = new CancellationTokenSource();
        Clones.Clear();
        IsSearching = true;
        SearchText = $"Looking under {string.Join(", ", folders)}…";
        try
        {
            var found = await _service.FindClonesAsync([Repository], folders, search.Token);
            foreach (var match in found.Matches)
            {
                var choice = new CloneChoice(match);
                choice.PropertyChanged += (_, _) => LinkCommand.NotifyCanExecuteChanged();
                Clones.Add(choice);
            }

            SearchText = found.Failed ? "The search failed."
                : found.Matches.Count == 0 ? $"No copy of {Repository.Name} under {string.Join(", ", folders)}."
                : $"Tick the folders to link, found under {string.Join(", ", folders)}.";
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
            LinkCommand.NotifyCanExecuteChanged();
        }
    }
}
