using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>Where a tag dialog starts: what is known of a run or a pull request.</summary>
/// <param name="RepositoryId">Its repository.</param>
/// <param name="Branch">Its branch without <c>refs/heads/</c>, or null for the repository's default one.</param>
/// <param name="Commit">Its commit, by its whole id.</param>
public sealed record TagStart(Guid RepositoryId, string? Branch, string Commit);

/// <summary>
/// The dialog that creates any tag: a repository of the project, a branch of it, a name that is typed, a commit, and a message
/// that can be left out. It knows no convention for names; the versions of the profile have a dialog of their own.
/// </summary>
public sealed partial class GitTagForm : TagForm
{
    private readonly SelectionLoad _tagsLoad = new();
    private readonly TagStart? _start;
    private Guid? _repository;
    private string? _default;
    private IReadOnlyList<RepositoryTag>? _tags;
    private IReadOnlyList<string>? _alike;
    private bool _hasAllTags;

    /// <param name="context">What it reads and sends with; its repository is none yet.</param>
    /// <param name="start">Where it starts, or null: the repository is chosen in it.</param>
    public GitTagForm(TagFormContext context, TagStart? start)
        : base(context, string.Empty)
    {
        _start = start;
        StartsAtName = start is not null;
        _tagsLoad.PropertyChanged += (_, _) => Shown();
        Repository = new TagRepositoryField(Reads.Connection, start?.RepositoryId, Time, OnRepositoryChanged);
        Repository.Load();
    }

    public TagRepositoryField Repository { get; }

    /// <summary>Whether only the name is left to type, so the keyboard starts there.</summary>
    public bool StartsAtName { get; }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    public override string TagName => Name.Trim();

    protected override string? RepositoryProblem => Repository.Problem;

    protected override string? ReadingProblem => _tagsLoad.Error ?? (_tags is null ? "Reading the tags…" : null);

    protected override string? NameProblem =>
        _tags?.FirstOrDefault(t => string.Equals(t.Name, TagName, StringComparison.OrdinalIgnoreCase)) is { } taken
            ? $"{taken.Name} exists already, on {TagCommit.Shorten(taken.CommitId)}: choose another name."
            : null;

    /// <summary>As the form's own, and <c>repository:docs-site</c> and <c>name:web-1.4.0</c>.</summary>
    public override bool Fill(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith("repository:", StringComparison.OrdinalIgnoreCase))
        {
            Repository.Choose(name["repository:".Length..].Trim());
            return true;
        }

        if (name.StartsWith("name:", StringComparison.OrdinalIgnoreCase))
        {
            IsFilling = true;
            Name = name["name:".Length..].Trim();
            IsFilling = false;
            return true;
        }

        return base.Fill(name);
    }

    public override async Task WhenCheckedAsync()
    {
        await Repository.WhenLoadedAsync();
        await _tagsLoad.Loaded;
        await base.WhenCheckedAsync();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Repository.Dispose();
            _tagsLoad.Dispose();
        }

        base.Dispose(disposing);
    }

    // The default branch first: nothing else is known of what a team's branches are called.
    protected override IReadOnlyList<string> OrderBranches(IEnumerable<string> names) =>
        [.. names.OrderBy(n => n != _default).ThenBy(n => n, StringComparer.OrdinalIgnoreCase)];

    partial void OnNameChanged(string value)
    {
        ReadAlike(TypingPause);
        NameChanged(TypingPause);
    }

    private void OnRepositoryChanged()
    {
        // Raised while the field is being built, too.
        if (Repository is null)
        {
            return;
        }

        if (Repository.Chosen?.Id != _repository)
        {
            Use(Repository.Chosen);
        }

        Shown();
    }

    private void Use(GitRepositoryRef? repository)
    {
        // What it was opened for is of that repository only.
        var start = _start is { } wanted && wanted.RepositoryId == repository?.Id ? wanted : null;
        _repository = repository?.Id;
        _default = repository?.DefaultBranch is { Length: > 0 } branch ? GitRefs.Branch(branch) : null;
        (_tags, _alike) = (null, null);
        _tagsLoad.Stop();
        var reads = new TagReads(Reads.Connection, repository?.Name ?? string.Empty, repository?.Id);
        UseRepository(reads, repository?.Name ?? string.Empty, start?.Branch ?? _default ?? string.Empty, start?.Commit);
        if (repository is null)
        {
            return;
        }

        _tagsLoad.Start(ct => reads.AllTagsAsync(null, ct), ApplyTags, "Could not read the tags");
        Begin();
    }

    private void ApplyTags((IReadOnlyList<RepositoryTag> Tags, bool IsAll) read)
    {
        (_tags, _hasAllTags) = read;
        Commit.ShowTags(read.Tags);
        ReadAlike(TimeSpan.Zero);
        Shown();
    }

    // What the last tags named like this one started: read once for a kind of name, when typing pauses.
    private void ReadAlike(TimeSpan pause)
    {
        if (_tags is null || GitTagNames.Problem(TagName) is not null)
        {
            return;
        }

        IReadOnlyList<string> alike = [.. TagsAlike.Of(TagName, _tags.Select(t => t.Name)).Take(TagReads.EarlierTags)];
        if (_alike is null || !_alike.SequenceEqual(alike))
        {
            _alike = alike;
            ReadStartedBy([.. alike.Select(name => _tags.First(t => t.Name == name))], _hasAllTags, pause);
        }
    }
}
