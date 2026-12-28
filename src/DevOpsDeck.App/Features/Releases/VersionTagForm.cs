using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>A version offered as a button; <see cref="Name"/> is null for "Other…", which shows a box to type in.</summary>
public sealed record VersionButton(string? Name, bool IsNext, bool IsSelected, IRelayCommand Command)
{
    public string Text => Name is null ? "Other…" : IsNext ? $"{Name} next" : Name;
}

/// <summary>
/// The dialog that tags a new version: the profile's repository, its main and release branches first, and the versions that come
/// next on the branch by the tags as they are when it opens. Another name is typed.
/// </summary>
public sealed partial class VersionTagForm : TagForm
{
    private readonly VersioningSettings _versioning;
    private readonly ReleaseData _data;
    private readonly LoadVersionContents _contents;
    private readonly string? _wanted;
    private readonly string _startBranch;
    private readonly SelectionLoad _tagsLoad = new();
    private readonly SelectionLoad _contentsLoad = new();
    private IReadOnlyList<RepositoryTag> _tags = [];
    private IReadOnlyList<VersionTag>? _versions;
    private string? _chosen;
    private bool _isOther;
    private string? _contentsText;
    private string? _nothingNew;
    private string? _replaced;
    private bool _isPicked;
    private bool _hasAllTags = true;

    /// <param name="context">What it reads and sends with.</param>
    /// <param name="versioning">The profile's versioning.</param>
    /// <param name="data">The release data the page holds: the tags' dates are taken from it.</param>
    /// <param name="contents">Counts what the version would have, as the version pane does.</param>
    /// <param name="branch">The branch it starts on.</param>
    /// <param name="wanted">The version it was opened for, by its tag's name, or null.</param>
    public VersionTagForm(TagFormContext context, VersioningSettings versioning, ReleaseData data, LoadVersionContents contents, string branch, string? wanted)
        : base(context, branch)
    {
        _versioning = versioning ?? throw new ArgumentNullException(nameof(versioning));
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _contents = contents ?? throw new ArgumentNullException(nameof(contents));
        _wanted = wanted;
        _startBranch = branch;
        _tagsLoad.PropertyChanged += (_, _) => Shown();
        _contentsLoad.PropertyChanged += (_, _) => Shown();
        _tagsLoad.Start(ReadTagsAsync, ApplyTags, "Could not read the versions");
        Begin();
    }

    /// <summary>The versions offered, then "Other…".</summary>
    public ObservableCollection<VersionButton> Versions { get; } = [];

    /// <summary>Whether the name is typed.</summary>
    public bool IsOther => _isOther;

    [ObservableProperty]
    public partial string OtherName { get; set; } = string.Empty;

    public override string TagName => (_isOther ? OtherName.Trim() : _chosen) ?? string.Empty;

    /// <summary>What the commit has since the last version on its line: <c>5 work items · 9 commits since v2.8.0</c>.</summary>
    public override string? CommitNote => _contentsLoad.IsLoading ? "Counting what is in it…" : _contentsLoad.Error ?? _contentsText;

    protected override IReadOnlyList<string> OrderBranches(IEnumerable<string> names) => VersionTagChoices.Order(names, _versioning);

    protected override string SuggestedMessage =>
        VersionNames.TryParseTag(_versioning.Tag, TagName) is { } version ? $"Version {version}" : string.Empty;

    protected override string? ReadingProblem => _tagsLoad.Error ?? (_versions is null ? "Reading the versions…" : null);

    protected override string? NameProblem =>
        _tags.FirstOrDefault(t => string.Equals(t.Name, TagName, StringComparison.OrdinalIgnoreCase)) is { } taken
            ? $"{taken.Name} exists already, on {TagCommit.Shorten(taken.CommitId)}: choose another name."
            : null;

    protected override IReadOnlyList<string> CommitNotes => _nothingNew is null ? base.CommitNotes : [.. base.CommitNotes, _nothingNew];

    protected override IReadOnlyList<string> NameNotes =>
    [
        .. _replaced is { } replaced ? [replaced] : Array.Empty<string>(),
        .. _hasAllTags ? Array.Empty<string>()
            : [$"Only {_tags.Count} tags were read, and there may be more: check that {TagName} is the version that comes next."],
        .. VersionTagChoices.CutBranch(Branch.Branch, TagName, Branch.Names, _versioning) is { } cut
            ? [$"{cut} is there already: {TagName} is usually tagged on it."] : Array.Empty<string>(),
        // It was offered as the next one by tags that were read earlier.
        .. _wanted is not null && TagName != _wanted && _tags.FirstOrDefault(t => t.Name == _wanted) is { } made
            ? [$"{made.Name} was created meanwhile, on {TagCommit.Shorten(made.CommitId)}."] : Array.Empty<string>(),
        .. VersionTagChoices.Notes(Branch.Branch, TagName, _versions ?? [], _versioning),
    ];

    /// <summary>As the form's own, and <c>version:v3.0.0</c>: one that is offered, else as typed under "Other…".</summary>
    public override bool Fill(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!name.StartsWith("version:", StringComparison.OrdinalIgnoreCase))
        {
            return base.Fill(name);
        }

        var version = name["version:".Length..].Trim();
        if (Versions.Any(v => v.Name == version))
        {
            Choose(version);
        }
        else
        {
            Choose(null);
            IsFilling = true;
            OtherName = version;
            IsFilling = false;
        }

        return true;
    }

    public override async Task WhenCheckedAsync()
    {
        await _tagsLoad.Loaded;
        await base.WhenCheckedAsync();
        await _contentsLoad.Loaded;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tagsLoad.Dispose();
            _contentsLoad.Dispose();
        }

        base.Dispose(disposing);
    }

    protected override void OnBranchChosen() => Offer();

    protected override void OnCommitChosen() => Count();

    partial void OnOtherNameChanged(string value)
    {
        // What is typed is the person's choice, also where the dialog itself chose "Other…".
        _isPicked |= value.Trim().Length > 0;
        _replaced = null;
        NameChanged(TypingPause);
    }

    // All tags, since a typed name of another kind is compared with its own. In a repository with more than are read, the
    // versions are read by what they begin with too.
    private async Task<(IReadOnlyList<RepositoryTag> All, bool AreAll, IReadOnlyList<RepositoryTag> Versions, bool AreAllVersions)> ReadTagsAsync(CancellationToken cancellationToken)
    {
        var (all, areAll) = await Reads.AllTagsAsync(null, cancellationToken);
        var prefix = VersionNames.LiteralPrefix(_versioning.Tag);
        if (areAll || prefix.Length == 0)
        {
            return (all, areAll, [.. all.Where(t => t.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))], areAll);
        }

        var (versions, areAllVersions) = await Reads.AllTagsAsync(prefix, cancellationToken);
        return (all, false, versions, areAllVersions);
    }

    private void ApplyTags((IReadOnlyList<RepositoryTag> All, bool AreAll, IReadOnlyList<RepositoryTag> Versions, bool AreAllVersions) read)
    {
        var tags = read.Versions;
        (_tags, _hasAllTags) = (tags, read.AreAllVersions);
        var dates = _data.Tags.GroupBy(t => t.ObjectId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Date, StringComparer.Ordinal);
        _versions = VersionRules.NewestFirst(tags
            .Select(t => VersionNames.TryParseTag(_versioning.Tag, t.Name) is { } version
                ? new VersionTag(t.Name, version, t.ObjectId, t.CommitId, t.IsAnnotated, dates.GetValueOrDefault(t.ObjectId))
                : null)
            .OfType<VersionTag>());
        Commit.ShowTags(tags);
        // Where the list of all tags was cut, it may lack versions that their own list has.
        ShowEarlier([.. read.All.Concat(tags).DistinctBy(t => t.Name, StringComparer.Ordinal)], read.AreAll);
        Offer();
        Count();
    }

    // The branch's versions: the one the dialog was opened for when it is among them, else the first. What the person typed
    // stays; one they picked stays when this branch offers it, and is said when it does not.
    private void Offer()
    {
        if (_versions is not { } versions)
        {
            Show([]);
            return;
        }

        if (Branch.Branch is not { } branch)
        {
            // The branch of the row it was opened on is gone: its version is kept, for the branch that is chosen instead.
            if (_wanted is not null && !_isPicked && Branch.IsMissing(_startBranch))
            {
                (_isPicked, _isOther) = (true, true);
                // Not typed: nothing more of it is waited for.
                IsFilling = true;
                OtherName = _wanted;
                IsFilling = false;
            }

            Show([]);
            NameChanged();
            return;
        }

        var offered = VersionTagChoices.For(branch, versions, _versioning);
        _replaced = null;
        if (!(_isPicked && (_isOther || offered.Any(o => o.Name == _chosen))))
        {
            var before = _isPicked ? _chosen : null;
            _chosen = offered.FirstOrDefault(o => o.Name == _wanted)?.Name ?? (offered.Count > 0 ? offered[0].Name : null);
            _isOther = _chosen is null;
            _isPicked = false;
            _replaced = before is null ? null
                : $"{before} is not a version that comes next on {branch}{(_chosen is null ? "." : $": {_chosen} is chosen instead.")}";
        }

        Show(offered);
        NameChanged();
    }

    private void Choose(string? name)
    {
        (_isPicked, _isOther, _chosen, _replaced) = (true, name is null, name ?? _chosen, null);
        Show(Branch.Branch is { } branch && _versions is { } versions ? VersionTagChoices.For(branch, versions, _versioning) : []);
        NameChanged();
    }

    private void Show(IReadOnlyList<VersionChoice> offered)
    {
        Versions.Clear();
        foreach (var choice in offered)
        {
            Versions.Add(new VersionButton(choice.Name, choice.IsNext, !_isOther && choice.Name == _chosen, new RelayCommand(() => Choose(choice.Name))));
        }

        Versions.Add(new VersionButton(null, false, _isOther, new RelayCommand(() => Choose(null))));
    }

    private void Count()
    {
        (_contentsText, _nothingNew) = (null, null);
        _contentsLoad.Stop();
        if (_versions is not { } versions || Commit.Chosen is not { } commit)
        {
            return;
        }

        if (VersionTagChoices.Since(Commit.Branch, commit.Id, versions, _versioning) is not { } range)
        {
            _contentsText = versions.Count == 0 ? "There is no version yet to count from." : null;
            return;
        }

        if (Commit.ChosenTags.Contains(range.From.Name))
        {
            // It is that version itself: nothing to ask.
            _contentsText = $"nothing new since {range.From.Name}";
            return;
        }

        _contentsLoad.Start(
            ct => _contents.RunAsync(_data with { Tags = versions }, range, ct),
            contents =>
            {
                _contentsText = $"{VersionContentsWords.Of(contents).Summary} since {range.From.Name}";
                _nothingNew = contents is { CommitCount: 0, MayHaveMoreCommits: false }
                    ? $"There is nothing new since {range.From.Name}: {commit.ShortId} is in it already." : null;
                Shown();
            },
            "Could not count what is in it");
    }
}
