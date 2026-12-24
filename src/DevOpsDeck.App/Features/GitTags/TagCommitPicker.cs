using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>A commit in the list a tag's commit is chosen from.</summary>
public sealed record TagCommitRow(TagCommit Commit, CommitBuild Build, IReadOnlyList<string> Tags, string Byline)
{
    public string Id => Commit.ShortId;

    public string Title => Commit.Title.Length > 0 ? Commit.Title : "(no title)";

    public string BuildText => Build.ShortText;

    /// <summary>Its build as a colour; the words beside it say the same.</summary>
    public StatusKind Status => StatusOf(Build);

    public static StatusKind StatusOf(CommitBuild build) => (build ?? throw new ArgumentNullException(nameof(build))).State switch
    {
        CommitBuildState.Passed => StatusKind.Succeeded,
        CommitBuildState.Failed => StatusKind.Failed,
        CommitBuildState.Running => StatusKind.Running,
        CommitBuildState.PartlyPassed or CommitBuildState.Cancelled => StatusKind.Waiting,
        _ => StatusKind.Neutral,
    };

    public string TagsText => string.Join(", ", Tags);

    public bool HasTags => Tags.Count > 0;
}

/// <summary>
/// The commit a tag is put on: the branch's newest one until another is chosen from the list, which shows the branch's commits
/// newest first with their builds and tags, searches what is read, and looks a pasted id up.
/// </summary>
public sealed partial class TagCommitPicker : ObservableObject, IDisposable
{
    /// <summary>How long typing pauses before an id is looked up.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(400);

    private readonly TagReads _reads;
    private readonly TimeProvider _time;
    private readonly Action _changed;
    private readonly SelectionLoad _load = new();
    private readonly SelectionLoad _more = new();
    private readonly SelectionLoad _find = new();
    private readonly List<TagCommit> _commits = [];
    private ILookup<string, string> _tags = Array.Empty<string>().ToLookup(t => t);
    private BranchCommits? _read;
    private FoundCommit? _found;

    public TagCommitPicker(TagReads reads, TimeProvider time, Action changed)
    {
        _reads = reads ?? throw new ArgumentNullException(nameof(reads));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        foreach (var load in new[] { _load, _more, _find })
        {
            load.PropertyChanged += (_, _) => Shown();
        }
    }

    /// <summary>The branch the commits are of.</summary>
    public string? Branch { get; private set; }

    /// <summary>The branch's newest commit as it was read.</summary>
    public string? Tip => _read?.Tip;

    public TagCommit? Chosen { get; private set; }

    /// <summary>Whether the newest commit is meant, not this one in particular: when the branch moves, the dialog asks.</summary>
    public bool FollowsTip { get; private set; } = true;

    public bool IsNewest => Chosen is { } chosen && chosen.Id == Tip;

    public CommitBuild Build => Chosen is { } chosen ? BuildOf(chosen) : CommitBuild.NotRead;

    public bool IsLoading => _load.IsLoading;

    public string? Error => _load.Error;

    /// <summary>Why the builds are not shown, or null.</summary>
    public string? BuildsProblem => _read?.RunsProblem is { } problem ? $"The builds could not be read: {problem}" : null;

    /// <summary>The field's text: <c>b7e1c2d3 Round the VAT once</c>.</summary>
    public string Text => Chosen is { } chosen ? $"{chosen.ShortId}  {chosen.Title}"
        : IsLoading ? "Reading the commits…" : Error is not null ? "Not read" : "Choose a branch first";

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial string Search { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UseText))]
    [NotifyCanExecuteChangedFor(nameof(UseCommand))]
    public partial TagCommitRow? Highlighted { get; set; }

    public ObservableCollection<TagCommitRow> Rows { get; } = [];

    public string Title => $"Choose a commit on {Branch}";

    public string UseText => Highlighted is { } row ? $"Use {row.Id}" : "Use the commit";

    public bool CanShowMore => _read?.HasMore == true && !_more.IsLoading && Search.Trim().Length == 0;

    /// <summary>What the list says under it: that the newest commit did not build, why nothing is found, what cannot be read.</summary>
    public string? Note
    {
        get
        {
            if ((Error ?? _more.Error ?? _find.Error) is { } error)
            {
                return error;
            }

            if (Rows.Count == 0 && Search.Trim().Length > 0)
            {
                return _find.IsLoading ? "Looking the commit up…"
                    : _found?.Problem ?? $"None of the {WordText.Count(_commits.Count, "commit")} read has that. Paste a commit's id to look an older one up.";
            }

            return _commits.Count > 0 && BuildOf(_commits[0]).State == CommitBuildState.Failed
                ? "The newest commit did not build. The app says so, and you choose."
                : BuildsProblem;
        }
    }

    /// <summary>Shows <paramref name="branch"/>'s commits from <paramref name="tip"/>, the newest one chosen; null for no branch.</summary>
    public void Show(string? branch, string? tip)
    {
        Branch = branch;
        _read = null;
        _found = null;
        _commits.Clear();
        (Chosen, FollowsTip) = (null, true);
        IsOpen = false;
        _more.Stop();
        _find.Stop();
        _load.Stop();
        if (branch is not null && tip is not null)
        {
            _load.Start(ct => _reads.CommitsAsync(branch, tip, ct), Apply, $"Could not read the commits of {branch}");
        }

        Refill();
        Changed();
    }

    /// <summary>The tags the rows show, by their commit.</summary>
    public void ShowTags(IEnumerable<RepositoryTag> tags)
    {
        _tags = tags.ToLookup(t => t.CommitId, t => t.Name, StringComparer.OrdinalIgnoreCase);
        Refill();
    }

    /// <summary>Keeps the chosen commit although the branch has moved: from now on it is meant itself.</summary>
    public void Pin() => FollowsTip = false;

    /// <summary>Chooses the commit whose id starts with <paramref name="id"/> among those read (<c>--action</c> and tests).</summary>
    public bool Choose(string id)
    {
        if (id.Length == 0 || _commits.FirstOrDefault(c => c.Id.StartsWith(id, StringComparison.OrdinalIgnoreCase)) is not { } commit)
        {
            return false;
        }

        Choose(commit);
        return true;
    }

    public CommitBuild BuildOf(TagCommit commit) => CommitBuild.Of((commit ?? throw new ArgumentNullException(nameof(commit))).Id, commit.At, _read?.Runs);

    /// <summary>Completes when everything it reads now has been read.</summary>
    public async Task WhenLoadedAsync()
    {
        await _load.Loaded;
        await _more.Loaded;
        await _find.Loaded;
    }

    public void Dispose()
    {
        _load.Dispose();
        _more.Dispose();
        _find.Dispose();
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private void Open()
    {
        Search = string.Empty;
        IsOpen = true;
        Highlighted = Rows.FirstOrDefault(r => r.Commit.Id == Chosen?.Id) ?? Rows.FirstOrDefault();
        _changed();
    }

    private bool CanOpen() => _commits.Count > 0;

    /// <summary>Back to the dialog's fields, the commit as it was.</summary>
    [RelayCommand]
    public void Close()
    {
        IsOpen = false;
        _changed();
    }

    [RelayCommand(CanExecute = nameof(CanUse))]
    private void Use()
    {
        if (Highlighted is { } row)
        {
            Choose(row.Commit);
        }
    }

    private bool CanUse() => Highlighted is not null;

    [RelayCommand(CanExecute = nameof(CanShowMore))]
    private void ShowMore()
    {
        if (_read is { } read)
        {
            _more.Start(
                ct => _reads.PageAsync(read.Tip, _commits.Count, ct),
                page =>
                {
                    _commits.AddRange(page.Where(c => _commits.All(k => k.Id != c.Id)));
                    _read = _read! with { HasMore = page.Count >= TagReads.PageSize };
                    Refill();
                },
                "Could not read more commits");
        }
    }

    private void Choose(TagCommit commit)
    {
        Chosen = commit;
        FollowsTip = commit.Id == Tip;
        IsOpen = false;
        Changed();
    }

    private void Apply(BranchCommits read)
    {
        _read = read;
        _commits.AddRange(read.Commits);
        Chosen = _commits.FirstOrDefault(c => c.Id == read.Tip) ?? _commits.FirstOrDefault();
        Refill();
        Changed();
    }

    partial void OnSearchChanged(string value)
    {
        _found = null;
        _find.Stop();
        Refill();
        var typed = value.Trim();
        if (Rows.Count == 0 && GitClient.IsCommitIdStart(typed) && _read is { } read && Branch is { } branch)
        {
            _find.Start(
                async ct =>
                {
                    await Task.Delay(Pause, _time, ct);
                    return await _reads.FindAsync(typed, branch, read.Tip, ct);
                },
                found =>
                {
                    _found = found;
                    Refill();
                },
                "Could not look the commit up");
        }
    }

    private void Refill()
    {
        var text = Search.Trim();
        var before = Highlighted?.Commit.Id;
        IEnumerable<TagCommit> shown = text.Length == 0 ? _commits : _commits.Where(c =>
            c.Id.StartsWith(text, StringComparison.OrdinalIgnoreCase)
            || c.Title.Contains(text, StringComparison.OrdinalIgnoreCase)
            || c.Author?.Contains(text, StringComparison.OrdinalIgnoreCase) == true
            || _tags[c.Id].Any(t => t.Contains(text, StringComparison.OrdinalIgnoreCase)));
        var rows = shown.ToList();
        if (rows.Count == 0 && _found?.Commit is { } found)
        {
            rows.Add(found);
        }

        Rows.Clear();
        foreach (var commit in rows)
        {
            Rows.Add(new TagCommitRow(commit, BuildOf(commit), [.. _tags[commit.Id]], Byline(commit)));
        }

        Highlighted = Rows.FirstOrDefault(r => r.Commit.Id == before) ?? Rows.FirstOrDefault();
        Shown();
    }

    private string Byline(TagCommit commit) =>
        string.Join(" · ", new[] { commit.Author, commit.At is { } at ? TimeText.Ago(at, _time.GetUtcNow()) : null }.OfType<string>());

    private void Changed()
    {
        Shown();
        _changed();
    }

    private void Shown()
    {
        OnPropertyChanged(string.Empty);
        OpenCommand.NotifyCanExecuteChanged();
        ShowMoreCommand.NotifyCanExecuteChanged();
    }
}
