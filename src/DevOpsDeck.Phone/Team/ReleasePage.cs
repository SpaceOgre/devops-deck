using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.Phone.WorkItems;

namespace DevOpsDeck.Phone.Team;

/// <summary>A run of the version that waits for my approval, which is given in the browser.</summary>
/// <param name="Place">Where it would be deployed.</param>
/// <param name="Run">The run's page.</param>
/// <param name="Since">Since when the approval waits, or null.</param>
public sealed record ReleaseWait(string Place, Uri Run, DateTimeOffset? Since);

/// <summary>What became of the version in an environment, or on one app of it.</summary>
/// <param name="Environment">The environment.</param>
/// <param name="Text">In words.</param>
/// <param name="Note">When, or why; null for neither.</param>
/// <param name="Status">The icon; null: a dash.</param>
/// <param name="Opens">Its run, or null when there is none to open.</param>
public sealed record ReleaseFact(EnvironmentName Environment, string Text, string? Note, StatusKind? Status, Screen? Opens);

/// <summary>A work item of the version: under the one it belongs to, when that leads a group.</summary>
/// <param name="Item">The work item.</param>
/// <param name="IsUnder">It belongs to the one above it.</param>
/// <param name="Note">That the version does not have the one that leads the group itself; else null.</param>
public sealed record ReleaseItem(WorkItemRow Item, bool IsUnder, string? Note);

/// <summary>
/// The page of a version: where it is, what needs attention, and what is in it. The versions and the deployments are read
/// first, as the desktop reads them; what is in it is compared with the version before it, so it is read only after those.
/// </summary>
public sealed class ReleasePage
{
    private readonly ReleasesPage _releases;
    private readonly ReadTurn _turn;
    private string? _contentsOf;
    private bool _isClosed;

    internal ReleasePage(string version, ReleasesPage releases)
    {
        Version = version;
        _releases = releases;
        Contents = new(ReadSubject.VersionContents, releases.Time);
        _turn = new(ReadAsync);
        Contents.Changed += OnChanged;
        releases.Changed += OnChanged;
    }

    public event Action? Changed;

    /// <summary>What the screen was opened with.</summary>
    public string Version { get; }

    public Load<VersionContents> Contents { get; }

    /// <summary>The versions and the deployments, whose failures are this page's too.</summary>
    public ReleasesPage Releases => _releases;

    /// <summary>The tag, or what it will be.</summary>
    public string Name => Entry is { } entry ? ReleaseRow.NameOf(entry, _releases.Connection.Profile)
        : Version.StartsWith("next:", StringComparison.Ordinal) ? Version["next:".Length..] : Version;

    /// <summary>The version is known: it is among the tags that were read, or the next one.</summary>
    public bool IsFound => Entry is not null;

    /// <summary>That there is no such version, once the tags were read for it; else null.</summary>
    public string? NotFound => Entry is not null || _releases.Versions is not { Value: { } data, IsReading: false, Trouble: null } || !_releases.IsLookedFor(Version) ? null
        : data.MayHaveMoreTags ? $"{Name} is not among the version tags that were read. The repository has more; the oldest were not read."
        : $"{_releases.Connection.Profile.Versioning!.Repository} has no version tag {Name}.";

    /// <summary>
    /// Since when what is said of it is: once it could not be read again, and until the first read when it comes from what the
    /// phone kept (a link opens this page alone). Else null.
    /// </summary>
    public string? Old => Entry is null ? null : _releases.OldText(ofOne: true);

    /// <summary>Since when its work items are, once they could not be read again; else null.</summary>
    public string? OldContents => Contents is { Trouble: not null, Value: not null, ReadAt: { } at } ? $"What is in it is from {Trouble.Clock(at, _releases.Time)}." : null;

    /// <summary>When it was tagged, or that it is not.</summary>
    public string? About => Entry is not { } entry ? null
        : entry.Tag is not { } tag ? "Not tagged yet"
        : tag.Date is { } date ? $"Tagged {ReleaseWords.TimeOf(date)}"
        : "Tagged (date not read)";

    /// <summary>Its page in the browser, known from its tag alone; a version that is not tagged has its branch's, or the repository's.</summary>
    public Uri Address => Entry is { Next: { Branch.Length: > 0 } next }
        ? VersionAddress.Url(_releases.Connection, null, next)
        : VersionAddress.Url(_releases.Connection, Entry?.Tag?.Name ?? (Version.StartsWith("next:", StringComparison.Ordinal) ? null : Version));

    /// <summary>What needs attention first, in the desktop's words, and whose approval it waits for when that was just read; null for nothing.</summary>
    public PaneAttention? Attention => Entry is { } entry
        ? ReleaseAttention.Of(entry.Next, entry.RunNews, entry.Cells, _releases.RunsReadSince, r => WhoseIs(r.Deployment.Deployment))
        : null;

    /// <summary>The approvals that wait for me; empty while it is not known whose they are.</summary>
    public IReadOnlyList<ReleaseWait> MyWaits => Entry is not { } entry ? [] :
    [
        .. ReleaseAttention.Waiting(entry.Cells)
            .Where(r => WhoseIs(r.Deployment.Deployment) == ApprovalWaitsFor.Me)
            .GroupBy(r => r.Deployment.Deployment.RunId)
            .Select(g => new ReleaseWait(
                WordText.Join([.. g.Select(r => r.Place).Distinct()]),
                PipelineRunAddress.Url(_releases.Connection, g.Key),
                g.SelectMany(r => ApprovalsOf(r.Deployment.Deployment)).Select(a => _releases.Deployments?.WaitsSince(a)).Min())),
    ];

    /// <summary>What became of it in each environment; empty while that is not known.</summary>
    public IReadOnlyList<ReleaseFact> Facts => Entry is not { } entry ? [] :
    [
        .. entry.Cells.SelectMany(cell => !cell.Ran
            ? [new ReleaseFact(EnvironmentName.Of(_releases.Connection.Profile, cell.Environment), WordText.Capital(cell.Text), cell.Note, null, null)]
            : cell.Lines.Select(l => new ReleaseFact(
                EnvironmentName.Of(_releases.Connection.Profile, cell.Environment),
                WordText.Capital(l.Text),
                cell.Lines.Count == 1 ? cell.Note : null,
                l.HasRun ? l.Status : null,
                l.Run is { Deployment.Deployment: { IsRunDeleted: false } run } ? new RunScreen(run.RunId) : null))),
    ];

    /// <summary>What it holds, in words; null while it is not read.</summary>
    public VersionContentsWords? Words => Contents.Value is { } contents ? VersionContentsWords.Of(contents) : null;

    /// <summary>Why there is nothing to compare it with, or null.</summary>
    public string? Nothing => Entry is not { } entry || RangeOf(entry) is not null ? null
        : entry.Next is null && _releases.Versions.Value?.MayHaveMoreTags == true
            ? "What it is compared with is not known: the repository has more tags than were read."
        : VersionContentsWords.Nothing(Name, entry.Next);

    /// <summary>Its work items, those that belong to another one under it.</summary>
    public IReadOnlyList<ReleaseItem> Items =>
    [
        .. (Contents.Value?.Groups ?? []).SelectMany(g => g.Children
            .Select(c => new ReleaseItem(WorkItemRow.Of(c), true, null))
            .Prepend(new ReleaseItem(WorkItemRow.Of(g.Head), false, g.IsLinked ? null : "not in this version itself"))),
    ];

    private ReleaseEntry? Entry => _releases.Find(Version);

    /// <summary>Reads what is due: the versions and the deployments, then what is in it.</summary>
    public Task OpenAsync() => _turn.Start(pulled: false);

    /// <summary>Reads all of it again (pulled down).</summary>
    public Task RefreshAsync() => _turn.Start(pulled: true);

    /// <summary>The state of a work item was changed: to what, or null when that is not known.</summary>
    internal void Outdate(ChangedState? now) => Contents.Outdate(now is null ? null : now.In);

    internal void Close()
    {
        _isClosed = true;
        Contents.Stop();
        _releases.Changed -= OnChanged;
    }

    private static IEnumerable<Guid> ApprovalsOf(Deployment deployment) =>
        (deployment.OtherApprovals ?? []).Concat(deployment.ApprovalId is { } id ? [id] : Array.Empty<Guid>());

    // Mine when one of them is; others' only when each of them is known to be, as on the desktop's cards.
    private ApprovalWaitsFor WhoseIs(Deployment deployment)
    {
        var all = ApprovalsOf(deployment).Select(a => _releases.Deployments?.WhoseIs(a) ?? ApprovalWaitsFor.NotKnown).ToList();
        return all.Contains(ApprovalWaitsFor.Me) ? ApprovalWaitsFor.Me
            : all.Count > 0 && all.TrueForAll(a => a == ApprovalWaitsFor.Others) ? ApprovalWaitsFor.Others
            : ApprovalWaitsFor.NotKnown;
    }

    private VersionRange? RangeOf(ReleaseEntry entry) =>
        entry.Next is { } next ? next.Range : VersionRanges.Of(entry.Tag!.Version, _releases.Versions.Value?.Tags ?? []);

    private void OnChanged() => Changed?.Invoke();

    private Task ReadAsync(bool pulled)
    {
        if (_isClosed)
        {
            return Task.CompletedTask;
        }

        return RunAsync();

        async Task RunAsync()
        {
            var before = _releases.Versions.Value;
            await (pulled ? _releases.RefreshAsync() : _releases.OpenAsync());
            if (!_isClosed)
            {
                await _releases.LookForAsync(Version, before);
            }

            // Which version comes before it rests on the tags of now, not on a list of before.
            if (_isClosed || _releases.Versions is not { Trouble: null, Value: { } data } || Entry is not { } entry || RangeOf(entry) is not { } range)
            {
                return;
            }

            if (_contentsOf != range.Key)
            {
                Contents.Clear();
            }

            if (Contents.Value is { KnewLevels: false, Groups.Count: > 0 })
            {
                await _releases.KnowLevelsAsync(CancellationToken.None);
            }

            var isOutdated = Contents.IsOutdated;
            if (pulled || Contents.IsDue && (isOutdated || Contents.Value is null || Contents.Trouble is not null || !range.IsFixed)
                || Contents.Value is { } shown && _releases.Contents.IsOutdated(shown))
            {
                _contentsOf = range.Key;
                await Contents.RunAsync(async ct =>
                {
                    await _releases.KnowLevelsAsync(ct);
                    return await _releases.Contents.RunAsync(data, range, ct, again: pulled || isOutdated);
                });
            }
        }
    }
}
