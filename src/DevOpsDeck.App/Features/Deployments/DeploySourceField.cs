using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// What a deploy mode that offers branches is queued from (a <see cref="ComboField"/> in the Deploy dialog): a branch the mode
/// allows, or, in a mode that offers both, a version. The list shows only what the mode allows, each branch with its latest
/// commit's age and author; what is typed counts only when it is one of them. The branches are read once, when a mode that
/// offers them is first shown, and again when that failed and the user asks (<see cref="ReadAgain"/>); a name the list
/// cannot know is read alone once typing pauses (<see cref="Pause"/>).
/// </summary>
public sealed partial class DeploySourceField : ObservableObject, IDisposable
{
    /// <summary>How long typing must pause before a name the list does not hold is read.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(400);

    /// <summary>The most branches listed at once; more are found by typing.</summary>
    public const int MaxListed = 200;

    /// <summary>The most versions listed at once above the branches, so the branches are never far down; more are found by typing.</summary>
    public const int MaxListedVersions = 10;

    private readonly DeployBranches _reader;
    private readonly IReadOnlyList<string> _patterns;
    private readonly IReadOnlyList<FormChoice> _versions;
    private readonly TimeProvider _time;
    private readonly Action _changed;
    private readonly SelectionLoad _list = new();
    private readonly SelectionLoad _one = new();

    // The branches as last read, by name: the list's, then every one read alone since. Case counts, as in Git.
    private readonly Dictionary<string, DeployBranch> _heads = new(StringComparer.Ordinal);
    private readonly HashSet<string> _missing = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _movedFrom = new(StringComparer.Ordinal);
    private DeployBranchList? _read;
    private DeployMode? _mode;
    private string? _reading;
    private bool _typed;
    private bool _setting;

    /// <param name="reader">Reads the branches.</param>
    /// <param name="patterns">Every branch pattern of the dialog's modes: read together, once.</param>
    /// <param name="versions">The versions offered (a <see cref="DeployVersion"/> each), newest first.</param>
    /// <param name="time">The clock ages are told by.</param>
    /// <param name="changed">Called after what is chosen, or what is known about it, changed.</param>
    public DeploySourceField(DeployBranches reader, IReadOnlyList<string> patterns, IReadOnlyList<FormChoice> versions, TimeProvider time, Action changed)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _patterns = patterns ?? throw new ArgumentNullException(nameof(patterns));
        _versions = versions ?? throw new ArgumentNullException(nameof(versions));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        _list.PropertyChanged += (_, _) => Shown();
        _one.PropertyChanged += (_, _) => Shown();
    }

    /// <summary>Whether the chosen mode offers branches (the field is shown).</summary>
    [ObservableProperty]
    public partial bool IsVisible { get; private set; }

    /// <summary>The branch or version: typed, or put there by a pick.</summary>
    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    /// <summary>What is typed while the list is open (empty: every option); the control sets it.</summary>
    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsDropDownOpen { get; set; }

    /// <summary>What the mode allows and <see cref="Query"/> matches: the versions and the branches, each group under its heading when both are offered.</summary>
    public ObservableCollection<PickOption> Matches { get; } = [];

    /// <summary>The field's label: <c>Branch</c>, or <c>Version or branch</c>.</summary>
    public string Label => _mode is null ? string.Empty : WordText.Capital(DeploymentActionRules.Offered(_mode));

    public string Placeholder => _mode is null ? string.Empty : $"Type or pick the {DeploymentActionRules.Offered(_mode)}";

    /// <summary>The quiet line under the field: which branches the mode allows, and what the list does not hold.</summary>
    public string? Note
    {
        get
        {
            if (_mode is null)
            {
                return null;
            }

            var allowed = $"This mode allows the branches {WordText.Join(_mode.Branches ?? [])}.";
            if (_list.IsLoading)
            {
                return $"{allowed} Reading them…";
            }

            return _read switch
            {
                null or { RepositoryId: null } => allowed,
                { Problem: { } problem } => $"{allowed} {problem} Type the branch's whole name.",
                { IsComplete: false } => $"{allowed} There are more than the list holds: type the whole name of one it does not show.",
                _ => allowed,
            };
        }
    }

    /// <summary>Whether the branches could not be read, so that reading them can be tried again (a button under the field).</summary>
    public bool CanReadAgain => IsVisible && !_list.IsLoading && (_list.Failed || _read is { RepositoryId: not null, Problem: not null });

    /// <summary>What is wrong with what is typed, in words under the field; null while the list is open or something is still being read.</summary>
    public string? Warning => IsDropDownOpen || Text.Trim().Length == 0 ? null : Chosen.Warning ?? BranchWarning;

    /// <summary>The version chosen, or null.</summary>
    public DeployVersion? Version => Chosen.Version;

    /// <summary>The branch chosen, once it and its latest commit were read; null before, and for a version.</summary>
    public DeployBranch? Branch => Chosen.Branch is { } name && _heads.TryGetValue(name, out var head) && head.IsCommitRead ? head : null;

    /// <summary>The commit the chosen branch had when the list was read, when it has moved since; else null.</summary>
    public string? MovedFrom => Branch is { } branch && _movedFrom.TryGetValue(branch.Name, out var first)
        && !string.Equals(first, branch.Commit, StringComparison.Ordinal) ? first : null;

    /// <summary>Why nothing can be deployed as chosen, for the line beside the buttons; null when a version or a read branch is chosen.</summary>
    public string? Problem
    {
        get
        {
            if (_mode is null || !IsVisible)
            {
                return null;
            }

            var (version, name, warning) = Chosen;
            if (version is not null || Branch is not null)
            {
                return null;
            }

            return name is null || warning is not null ? $"Pick the {DeploymentActionRules.Offered(_mode)} to deploy."
                : _list.Error ?? (BranchWarning is not null ? "Pick a branch that exists." : $"Reading the latest commit of {name}…");
        }
    }

    // Why the branch named cannot be deployed, once that is known.
    private string? BranchWarning => Chosen.Branch is not { } name || Branch is not null ? null
        : _list.Error
        ?? (_read is { RepositoryId: null, Problem: { } problem } ? problem
            : IsMissing(name) ? $"There is no branch {name} in {_read!.RepositoryName}. A branch's name is matched exactly, capitals too."
            : _one.Error);

    private bool IsMissing(string name) =>
        _missing.Contains(name) || (_read is { RepositoryId: not null, IsComplete: true } && !_heads.ContainsKey(name));

    // What the text names: a version, or the name of a branch the mode allows, or neither and why.
    private (DeployVersion? Version, string? Branch, string? Warning) Chosen
    {
        get
        {
            var text = Text.Trim();
            if (_mode is not { } mode || text.Length == 0)
            {
                return default;
            }

            if (text.StartsWith(GitRefs.TagsPrefix, StringComparison.Ordinal))
            {
                var tag = GitRefs.Tag(text);
                return !mode.OffersVersions ? (null, null, $"The mode {mode.Name} deploys branches only, and {tag} is given as a version.")
                    : VersionNamed(tag) is { } named ? (named, null, null)
                    : (null, null, $"{tag} is not one of the versions.");
            }

            var name = GitRefs.Branch(text);
            if (!text.StartsWith(GitRefs.HeadsPrefix, StringComparison.Ordinal) && mode.OffersVersions && VersionNamed(name) is { } version)
            {
                return IsBoth(name)
                    ? (null, null, $"There is both a version and a branch called {name}: pick the one you mean from the list.")
                    : (version, null, null);
            }

            return mode.AllowsBranch(name)
                ? (null, name, null)
                : (null, null, mode.OffersVersions
                    ? $"{name} is not one of the versions. As a branch: {DeploymentActionRules.NotAllowed(mode, name)}"
                    : DeploymentActionRules.NotAllowed(mode, name));
        }
    }

    private DeployVersion? VersionNamed(string name) =>
        _versions.FirstOrDefault(v => string.Equals(v.Label, name, StringComparison.Ordinal))?.Value as DeployVersion;

    private bool IsBoth(string name) => _mode is { OffersVersions: true } && VersionNamed(name) is not null && _heads.ContainsKey(name) && _mode.AllowsBranch(name);

    /// <summary>
    /// Shows the field for <paramref name="mode"/> (hidden for one without branches). What was typed stays when the mode offers
    /// it too, else the field starts at the mode's <c>defaultBranch</c>, the newest version, or empty.
    /// </summary>
    public void Show(DeployMode? mode)
    {
        if (ReferenceEquals(mode, _mode))
        {
            return;
        }

        _mode = mode;
        IsVisible = mode?.OffersBranches == true;
        if (IsVisible)
        {
            if (_read is null && !_list.IsLoading)
            {
                ReadList();
            }

            if (!_typed || Chosen is (null, null, _))
            {
                _typed = false;
                // As a branch, also where a version has that name.
                Set(mode!.DefaultBranch is { } branch ? AsBranch(branch) : (mode.OffersVersions && _versions.Count > 0 ? _versions[0].Label : string.Empty));
            }

            Refilter();
            ReadChosen();
        }

        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(Placeholder));
        Shown();
    }

    /// <summary>Puts a branch in the field, as its full ref where a version has the same name.</summary>
    public void PutBranch(string name) => Text = AsBranch(name);

    private string AsBranch(string name) => VersionNamed(name) is null ? name : GitRefs.HeadsPrefix + name;

    /// <summary>Puts a version in the field, as its full ref where a branch has the same name.</summary>
    public void PutVersion(string name) => Text = IsBoth(name) ? GitRefs.TagsPrefix + name : name;

    /// <summary>Stops the reads under way: the dialog was closed.</summary>
    public void Dispose()
    {
        _list.Dispose();
        _one.Dispose();
    }

    /// <summary>Completes when no branch is being read (tests and screenshots wait for it).</summary>
    public async Task WhenLoadedAsync()
    {
        await _list.Loaded;
        await _one.Loaded;
    }

    /// <summary>
    /// Reads the chosen branch again and shows its latest commit as it is now: run just before the dry run. When another
    /// branch is chosen meanwhile, that one is read. A branch that is gone, or cannot be read, stops the check
    /// (<see cref="ActionNotSentException"/>, in words to show).
    /// </summary>
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        while (IsVisible && Branch is { } before && _read?.RepositoryId is { } repository)
        {
            DeployBranch? now;
            try
            {
                now = await _reader.ReadOneAsync(repository, before.Name, before, cancellationToken);
            }
            catch (AdoApiException ex)
            {
                throw new ActionNotSentException($"Nothing was checked: {before.Name} could not be read again. {ex.Message}", ex);
            }

            if (now is null)
            {
                Forget(before.Name);
                throw new ActionNotSentException($"Nothing was checked: there is no branch {before.Name} any more.");
            }

            Keep(now);
            if (string.Equals(Branch?.Name, before.Name, StringComparison.Ordinal))
            {
                return;
            }
        }
    }

    /// <summary>
    /// The latest commit of the branch <paramref name="name"/> as it is now (its id), or null when the branch is gone: what the
    /// send compares with the commit checked.
    /// </summary>
    public async Task<string?> CommitNowAsync(string name, CancellationToken cancellationToken) =>
        _read?.RepositoryId is { } repository ? (await _reader.HeadAsync(repository, name, cancellationToken))?.Commit : null;

    /// <summary>Reads the branches again after a read that failed; what is typed stays.</summary>
    [RelayCommand(CanExecute = nameof(CanReadAgain))]
    private void ReadAgain() => ReadList();

    private void ReadList() => _list.Start(ct => _reader.ReadAsync(_patterns, ct), Apply, "Could not read which repository the pipeline builds");

    private void Apply(DeployBranchList read)
    {
        _read = read;
        foreach (var branch in read.Branches)
        {
            // One read alone while the list could not be: where it was then still tells that it moved.
            _missing.Remove(branch.Name);
            if (_heads.TryGetValue(branch.Name, out var before) && !string.Equals(before.Commit, branch.Commit, StringComparison.Ordinal))
            {
                _movedFrom.TryAdd(branch.Name, before.Commit);
            }
            else if (before is { IsCommitRead: true } && !branch.IsCommitRead)
            {
                continue;
            }

            _heads[branch.Name] = branch;
        }

        Refilter();
        ReadChosen();
        Shown();
    }

    // A branch as just read; when it moved, the commit the dialog showed first is said.
    private void Keep(DeployBranch now)
    {
        if (_heads.TryGetValue(now.Name, out var before) && !string.Equals(before.Commit, now.Commit, StringComparison.Ordinal))
        {
            _movedFrom.TryAdd(now.Name, before.Commit);
        }

        _missing.Remove(now.Name);
        _heads[now.Name] = now;
        Refilter();
        Shown();
    }

    private void Forget(string name)
    {
        _heads.Remove(name);
        _missing.Add(name);
        Refilter();
        Shown();
    }

    // Reads the chosen branch alone when the list does not say enough about it (it was cut, or has no commits): once typing
    // pauses, so typing on stops the read before it is sent.
    private void ReadChosen()
    {
        var name = _read?.RepositoryId is not null && Branch is null && Chosen.Branch is { } chosen && !IsMissing(chosen) ? chosen : null;
        if (name is null)
        {
            _reading = null;
            _one.Stop();
            return;
        }

        if (string.Equals(name, _reading, StringComparison.Ordinal))
        {
            return;
        }

        _reading = name;
        var repository = _read!.RepositoryId!;
        var known = _heads.GetValueOrDefault(name);
        _one.Start(
            async ct =>
            {
                await Task.Delay(Pause, _time, ct);
                return await _reader.ReadOneAsync(repository, name, known, ct);
            },
            branch =>
            {
                _reading = null;
                if (branch is null)
                {
                    Forget(name);
                }
                else
                {
                    Keep(branch);
                }
            },
            $"Could not read the branch {name}");
    }

    private void Refilter()
    {
        Matches.Clear();
        if (_mode is not { OffersBranches: true } mode)
        {
            return;
        }

        var query = Query.Trim();
        bool Wanted(string name) => query.Length == 0 || name.Contains(query, StringComparison.OrdinalIgnoreCase);
        var versions = mode.OffersVersions ? _versions.Where(v => Wanted(v.Label)).ToList() : [];
        var branches = _heads.Values
            .Where(b => mode.AllowsBranch(b.Name) && Wanted(b.Name))
            .OrderByDescending(b => string.Equals(b.Name, mode.DefaultBranch, StringComparison.Ordinal))
            .ThenByDescending(b => b.At ?? DateTimeOffset.MinValue)
            .ThenBy(b => b.Name, StringComparer.Ordinal)
            .ToList();
        if (mode.OffersVersions && versions.Count > 0)
        {
            Matches.Add(PickOption.Heading("Versions"));
            foreach (var version in versions.Take(MaxListedVersions))
            {
                Matches.Add(new PickOption(IsBoth(version.Label) ? GitRefs.TagsPrefix + version.Label : version.Label, version.Label) { EndDetail = version.Note });
            }

            AddMore(versions.Count - MaxListedVersions);
        }

        if (mode.OffersVersions && branches.Count > 0)
        {
            Matches.Add(PickOption.Heading("Branches"));
        }

        var first = true;
        foreach (var branch in branches.Take(MaxListed))
        {
            var note = CommitNote(branch, first);
            first &= note is null;
            Matches.Add(new PickOption(IsBoth(branch.Name) ? GitRefs.HeadsPrefix + branch.Name : branch.Name, branch.Name) { EndDetail = note });
        }

        AddMore(branches.Count - MaxListed);
    }

    private void AddMore(int count)
    {
        if (count > 0)
        {
            Matches.Add(PickOption.Heading($"{count.ToString(CultureInfo.InvariantCulture)} more: type more of the name"));
        }
    }

    // "latest commit 45m ago, Alex Example" on the first dated row, "3h ago, Robin Sample" on the others.
    private string? CommitNote(DeployBranch branch, bool first)
    {
        if (branch.At is not { } at)
        {
            return null;
        }

        var text = $"{Ago(at)}{(branch.Author is { Length: > 0 } author ? $", {author}" : string.Empty)}";
        return first ? $"latest commit {text}" : text;
    }

    /// <summary>How long ago <paramref name="at"/> was: <c>45m ago</c>, <c>just now</c>.</summary>
    public string Ago(DateTimeOffset at) => TimeText.Age(at, _time.GetUtcNow()) is var age && age == "now" ? "just now" : $"{age} ago";

    private void Set(string text)
    {
        _setting = true;
        try
        {
            Text = text;
        }
        finally
        {
            _setting = false;
        }
    }

    // What is known changed: the lines about it, then everything the form says from it.
    private void Shown()
    {
        OnPropertyChanged(nameof(Note));
        OnPropertyChanged(nameof(Warning));
        OnPropertyChanged(nameof(CanReadAgain));
        ReadAgainCommand.NotifyCanExecuteChanged();
        _changed();
    }

    partial void OnTextChanged(string value)
    {
        if (_setting)
        {
            return;
        }

        _typed = true;
        ReadChosen();
        Shown();
    }

    partial void OnQueryChanged(string value) => Refilter();

    partial void OnIsDropDownOpenChanged(bool value) => OnPropertyChanged(nameof(Warning));
}
