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
        CommitBuildState.None or CommitBuildState.NotRead => StatusKind.Neutral,
    };

    public string TagsText => string.Join(", ", Tags);

    public bool HasTags => Tags.Count > 0;

    /// <summary>The whole row for a screen reader.</summary>
    public string Name => string.Join(", ", new[] { Id, Title, HasTags ? $"tag {TagsText}" : null, Byline.Length > 0 ? Byline : null, BuildText }.OfType<string>());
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
    private readonly SelectionLoad _again = new();
    private readonly List<TagCommit> _commits = [];
    private ILookup<string, string> _tags = Array.Empty<string>().ToLookup(t => t);
    private BranchCommits? _read;
    private FoundCommit? _found;
    private string? _tip;
    private TagCommit? _picked;
    private string? _wanted;

    public TagCommitPicker(TagReads reads, TimeProvider time, Action changed)
    {
        _reads = reads ?? throw new ArgumentNullException(nameof(reads));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        foreach (var load in new[] { _load, _more, _find, _again })
        {
            load.PropertyChanged += (_, _) => Shown();
        }
    }

    /// <summary>The branch the commits are of.</summary>
    public string? Branch { get; private set; }

    /// <summary>The branch's newest commit as it was last seen.</summary>
    public string? Tip => _tip;

    /// <summary>That the commit that was chosen is not on the branch chosen since, or null.</summary>
    public string? Notice { get; private set; }

    /// <summary>The tags on the chosen commit.</summary>
    public IReadOnlyList<string> ChosenTags => Chosen is { } chosen ? [.. _tags[chosen.Id]] : [];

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
        : IsLoading ? "Reading the commits…" : Error is not null ? "Not read" : _commits.Count > 0 ? "Choose a commit" : "Choose a branch first";

    /// <summary>The field for a screen reader: its text, and that it is the newest.</summary>
    public string FieldName => IsNewest ? $"{Text}, newest" : Text;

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

    public bool CanShowMore => _read?.HasMore == true && !_more.IsLoading && !_again.IsLoading && Search.Trim().Length == 0;

    /// <summary>What the list says under it: that the newest commit did not build, why nothing is found, what cannot be read.</summary>
    public string? Note
    {
        get
        {
            if ((Error ?? _more.Error ?? _find.Error ?? _again.Error) is { } error)
            {
                return error;
            }

            if (_find.IsLoading)
            {
                return "Looking the commit up…";
            }

            if (_found?.Value is CommitRefused refused)
            {
                return refused.Why;
            }

            if (Rows.Count == 0 && Search.Trim().Length > 0)
            {
                return $"None of the {WordText.Count(_commits.Count, "commit")} read has that. Paste a commit's id to look an older one up.";
            }

            return _commits.Count > 0 && BuildOf(_commits[0]).State == CommitBuildState.Failed
                ? "The newest commit did not build. The app says so, and you choose."
                : BuildsProblem;
        }
    }

    /// <summary>
    /// The commit the dialog was opened for, by its whole id: chosen, and meant itself, on every branch that has it. On one that
    /// does not, none is chosen, so another is never tagged in its place. Until the person chooses one.
    /// </summary>
    public void Want(string? id) => _wanted = id?.ToLowerInvariant();

    /// <summary>
    /// Shows <paramref name="branch"/>'s commits from <paramref name="tip"/>; null for no branch. A commit the person chose stays
    /// chosen when it is on this branch too, else the newest one is.
    /// </summary>
    public void Show(string? branch, string? tip)
    {
        Branch = branch;
        _tip = tip;
        _read = null;
        _found = null;
        _commits.Clear();
        (Chosen, FollowsTip) = (null, true);
        IsOpen = false;
        _more.Stop();
        _find.Stop();
        _load.Stop();
        _again.Stop();
        if (branch is not null && tip is not null)
        {
            Notice = null;
            _load.Start(ct => ReadAsync(branch, tip, _picked, _wanted, ct), Apply, $"Could not read the commits of {branch}");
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

    /// <summary>The branch has moved to <paramref name="tip"/>: the chosen commit stays, from now on meant itself, and the list is read again.</summary>
    public void Moved(string tip)
    {
        (_tip, _picked, FollowsTip) = (tip, Chosen, false);
        _more.Stop();
        if (Branch is { } branch)
        {
            _again.Start(
                ct => _reads.CommitsAsync(branch, tip, ct),
                read =>
                {
                    Fill(read);
                    Changed();
                },
                $"Could not read the new commits of {branch}");
        }

        Changed();
    }

    /// <summary>Chooses the branch's newest commit, <paramref name="tip"/>, in place of the one that was chosen.</summary>
    public void TakeNewest(string tip)
    {
        (_picked, _wanted) = (null, null);
        Show(Branch, tip);
    }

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
        await _again.Loaded;
    }

    public void Dispose()
    {
        _load.Dispose();
        _more.Dispose();
        _find.Dispose();
        _again.Dispose();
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
        _picked = FollowsTip ? null : commit;
        _wanted = null;
        Notice = null;
        IsOpen = false;
        Changed();
    }

    // The commits, and whether the one the person chose is on this branch: one more request when it is not among them. The one
    // the dialog was opened for is looked up too, with two at most.
    private async Task<(BranchCommits Read, bool HasPicked, FoundCommit? Wanted)> ReadAsync(
        string branch, string tip, TagCommit? picked, string? wanted, CancellationToken cancellationToken)
    {
        var read = await _reads.CommitsAsync(branch, tip, cancellationToken);
        if (wanted is not null)
        {
            return (read, false, read.Commits.FirstOrDefault(c => c.Id == wanted) is { } there ? (FoundCommit)there : await _reads.FindAsync(wanted, branch, tip, cancellationToken));
        }

        return (read, picked is not null && (read.Commits.Any(c => c.Id == picked.Id) || await _reads.IsOnAsync(picked.Id, tip, cancellationToken)), null);
    }

    private void Apply((BranchCommits Read, bool HasPicked, FoundCommit? Wanted) answer)
    {
        if (answer.Wanted is { } wanted)
        {
            var (commit, refusal) = wanted switch
            {
                TagCommit taken => (taken, (string?)null),
                CommitRefused refused => ((TagCommit?)null, refused.Why),
            };
            Notice = refusal is null ? null : $"{refusal} Choose a branch that has it, or another commit.";
            FollowsTip = false;
            Fill(answer.Read);
            Chosen = commit;
            Changed();
            return;
        }

        if (_picked is { } picked && !answer.HasPicked)
        {
            Notice = $"{picked.ShortId} is not on {Branch}: its newest commit is chosen instead.";
            _picked = null;
        }

        FollowsTip = _picked is null;
        Fill(answer.Read);
        Chosen = _picked ?? _commits.FirstOrDefault(c => c.Id == answer.Read.Tip) ?? _commits.FirstOrDefault();
        Changed();
    }

    private void Fill(BranchCommits read)
    {
        _read = read;
        _commits.Clear();
        _commits.AddRange(read.Commits);
        Refill();
    }

    partial void OnSearchChanged(string value)
    {
        _found = null;
        _find.Stop();
        Refill();
        var typed = value.Trim();
        if (GitClient.IsCommitIdStart(typed) && !_commits.Any(c => IsId(c, typed)) && _read is { } read && Branch is { } branch)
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
        // What looks like an id means that commit: it comes first, and a title that only names it is never taken for it.
        List<TagCommit> named = text.Length == 0 ? [] : [.. _commits.Where(c => IsId(c, text))];
        if (named.Count == 0 && _found?.Value is TagCommit found)
        {
            named.Add(found);
        }

        var shown = text.Length == 0 ? _commits : _commits.Where(c =>
            c.Title.Contains(text, StringComparison.OrdinalIgnoreCase)
            || c.Author?.Contains(text, StringComparison.OrdinalIgnoreCase) == true
            || _tags[c.Id].Any(t => t.Contains(text, StringComparison.OrdinalIgnoreCase)));

        Rows.Clear();
        foreach (var commit in named.Concat(shown).DistinctBy(c => c.Id).ToList())
        {
            Rows.Add(new TagCommitRow(commit, BuildOf(commit), [.. _tags[commit.Id]], Byline(commit)));
        }

        Highlighted = GitClient.IsCommitIdStart(text)
            ? named.Count > 0 ? Rows[0] : null
            : Rows.FirstOrDefault(r => r.Commit.Id == before) ?? Rows.FirstOrDefault();
        Shown();
    }

    private static bool IsId(TagCommit commit, string text) => commit.Id.StartsWith(text, StringComparison.OrdinalIgnoreCase);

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
