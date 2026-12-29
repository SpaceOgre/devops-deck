using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Team;

/// <summary>What became of a version in one environment: an icon, or a dash where nothing deployed it.</summary>
/// <param name="Environment">The environment.</param>
/// <param name="Status">The icon; null: a dash.</param>
/// <param name="Word">What stands in place of the dash: that the environment went past it to a higher patch; else null.</param>
/// <param name="Sentence">The same in words, for a screen reader.</param>
public sealed record ReleaseCell(EnvironmentName Environment, StatusKind? Status, string? Word, string Sentence)
{
    internal static ReleaseCell Of(EnvironmentLine line, ConnectionProfile profile) =>
        new(EnvironmentName.Of(profile, line.Environment), line.Ran ? line.Status : null, line.State == ReleaseCellState.Skipped ? TargetFact.WordOf(line.State) : null, line.Sentence + line.RunAgainText);
}

/// <summary>A version in the list.</summary>
/// <param name="Key">What its screen is opened with.</param>
/// <param name="Name">The tag, or what it will be.</param>
/// <param name="Note">When it was tagged, or what is known of one that is not tagged yet.</param>
/// <param name="IsNext">It is not tagged yet.</param>
/// <param name="Cells">One for each environment; none for a version that is not tagged, or while the deployments are not known.</param>
public sealed record ReleaseRow(string Key, string Name, string Note, bool IsNext, IReadOnlyList<ReleaseCell> Cells)
{
    public Screen Opens => new ReleaseScreen(Key);

    public string Spoken => string.Join(". ", Cells.Select(c => $"{c.Environment.Name}: {c.Sentence}").Prepend($"{Name}, {Note}"));

    /// <param name="entry">The version.</param>
    /// <param name="profile">The team profile.</param>
    /// <param name="last">The version its branch has no commits since; null when it has some, or when that is not known.</param>
    internal static ReleaseRow Of(ReleaseEntry entry, ConnectionProfile profile, string? last) => new(
        entry.Key,
        NameOf(entry, profile),
        WordText.Capital(entry.Tag is { } tag
            ? (tag.Day is { } day ? $"tagged {ReleaseGroups.Day(day)}" : "tagged") + ReleaseWords.RunNewsText(entry.RunNews)
            : ReleaseWords.NextText(entry.Next!, last)),
        entry.Next is not null,
        [.. entry.Cells.Select(c => ReleaseCell.Of(c, profile))]);

    internal static string NameOf(ReleaseEntry entry, ConnectionProfile profile) =>
        entry.Tag?.Name ?? VersionNames.TagName(profile.Versioning!.Tag, entry.Next!.Version);
}

/// <summary>A sprint with its versions.</summary>
/// <param name="Sprint">The sprint's id.</param>
/// <param name="Title"><c>Sprint 23, v2.8</c>.</param>
/// <param name="Phase"><c>Test, 5 days left</c>, or null when neither is known.</param>
/// <param name="Dates">The days that matter.</param>
/// <param name="Note">That it has not reached production, or null.</param>
/// <param name="Empty">Why it has no version, or null.</param>
/// <param name="Rows">Its versions, the newest first, then the next one.</param>
/// <param name="Hotfixes">Patches of older versions that were tagged during it.</param>
/// <param name="MoreOrFewer">What shows the older ones, or hides them again; null when there are none.</param>
public sealed record ReleaseGroup(
    Guid Sprint, string Title, string? Phase, string Dates, string? Note, string? Empty, IReadOnlyList<ReleaseRow> Rows, IReadOnlyList<ReleaseRow> Hotfixes, string? MoreOrFewer);

/// <summary>
/// The Releases tab: the versions of the profile's repository by sprint, as the desktop's rules group them, with what
/// became of each in every environment. Where a version is deployed comes from <see cref="DeploymentsPage"/>, read with
/// it; while that is not known no environment is shown, and a line says so.
/// </summary>
public sealed class ReleasesPage
{
    private readonly ActiveConnection _others;
    private readonly ISnapshotStore _store;
    private readonly TimeProvider _time;
    private readonly HashSet<Guid> _opened = [];
    private readonly HashSet<Guid> _expanded = [];
    private readonly HashSet<string> _looked = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyList<string> _environments;
    private IReadOnlyList<ReleaseSection> _sections = [];
    private ShownSprints _shown = new([], 0, 0);
    private readonly ReadTurn _turn;
    private bool _isStopped;

    // The newest commit of each branch, as read with the versions; null until then, and empty when they could not be read.
    private IReadOnlyDictionary<string, string>? _tips;

    internal ReleasesPage(ActiveConnection connection, ActiveConnection others, DeploymentsPage? deployments, ISnapshotStore store, TimeProvider time)
    {
        Connection = connection;
        _others = others;
        _store = store;
        _time = time;
        _environments = ReleaseAttempts.Environments(connection.Profile);
        Deployments = ReleaseAttempts.NeedsDeployments(connection) ? deployments : null;
        Contents = new LoadVersionContents(connection, store, time);
        Versions = new(ReadSubject.Versions, time);
        _turn = new(ReadAsync);
        Versions.Changed += Work;
        Deployments?.Changed += Work;
    }

    public event Action? Changed;

    /// <summary>What <see cref="WasRead"/> says of when a read began.</summary>
    internal Func<int> Moment { get; init; } = static () => 0;

    /// <summary>Whether the branches of the next versions are read too, one request: what has no new commits is nothing to tag.</summary>
    internal Func<bool> ReadsBranches { get; init; } = static () => false;

    /// <summary>The versions were read, by a read that began at this <see cref="Moment"/>.</summary>
    internal event Action<int, ReleaseData>? WasRead;

    /// <summary>The team's sprints and the version tags.</summary>
    public Load<ReleaseData> Versions { get; }

    /// <summary>Where the versions are deployed; null when the profile has no environments for them.</summary>
    public DeploymentsPage? Deployments { get; }

    /// <summary>The sprints that matter now, with those that were opened. Null until everything they need was read, or could not be.</summary>
    public IReadOnlyList<ReleaseGroup>? Groups { get; private set; }

    /// <summary>The words over the calendar, from the sprints shown by themselves; null without any.</summary>
    public ReleaseHead? Head { get; private set; }

    /// <summary>The desktop's calendar of the same sprints; null without any. It reads nothing of its own.</summary>
    public ReleaseCalendar? Calendar { get; private set; }

    /// <summary>The environments of the calendar's rows, in its order: also while where they are is not known.</summary>
    public IReadOnlyList<EnvironmentName> CalendarEnvironments => [.. _environments.Select(e => EnvironmentName.Of(Connection.Profile, e))];

    /// <summary>The columns: every environment that a version can be deployed to, in the profile's order; none while the deployments are not known.</summary>
    public IReadOnlyList<EnvironmentName> Environments => AreDeploymentsKnown ? [.. _environments.Select(e => EnvironmentName.Of(Connection.Profile, e))] : [];

    /// <summary>What cannot be told: about production, or where the versions are at all. Else null.</summary>
    public string? NotKnown { get; private set; }

    /// <summary>That the oldest tags are not shown, or null.</summary>
    public string? Cut => Versions.Value?.MayHaveMoreTags == true ? "The repository has more tags than were read; the oldest are not shown." : null;

    /// <summary>Why there is nothing, or null.</summary>
    public string? None => Groups is not { Count: 0 } ? null
        : Versions.Value is { Tags.Count: 0 } ? NoTags
        : SprintRhythm.Of(Connection.Profile).NoSprintText;

    /// <summary>That no tag has the form the profile says, or null.</summary>
    public string? NoTags => Versions.Value is { Tags.Count: 0 } && Connection.Profile.Versioning is { } versioning
        ? $"No version tag matches {versioning.Tag} on {versioning.Repository}."
        : null;

    /// <summary>An earlier sprint can be shown, from what was read.</summary>
    public bool CanShowEarlier => _shown.NextEarlier is not null;

    public bool CanShowLater => _shown.NextLater is not null;

    /// <summary>What puts the opened earlier sprints away, or null when none is open.</summary>
    public string? HideEarlierText => _shown.HideEarlierText;

    public string? HideLaterText => _shown.HideLaterText;

    /// <summary>When all that is shown was read: the older time, of the versions or of where they are.</summary>
    public DateTimeOffset? ReadAt => Versions.ReadAt is { } versions && Deployments?.Runs.ReadAt is { } runs && runs < versions ? runs : Versions.ReadAt;

    public PlaceLine Line => DeploymentsPage.LineOf(Versions, _time, ReadAt);

    /// <summary>Since when what is shown is, once the versions or where they are could not be read again; else null.</summary>
    public string? Old => OldText(ofOne: false);

    internal ActiveConnection Connection { get; }

    /// <summary>What the versions hold; it keeps what does not change.</summary>
    internal LoadVersionContents Contents { get; private set; }

    internal TimeProvider Time => _time;

    /// <summary>The state of a work item was changed: what a version holds is read again when it is shown next.</summary>
    internal void ForgetContents() => Contents = new LoadVersionContents(Connection, _store, _time);

    /// <summary>Since when the runs read cover every environment; null when some has none read.</summary>
    internal DateTimeOffset? RunsReadSince { get; private set; }

    internal bool AreDeploymentsKnown => Deployments is { Runs.Value.List.IsCurrent: true };

    private VersionDeployments Deployed { get; set; } = VersionDeployments.None;

    private string StoreKey => LoadVersionTags.SourceKey(Connection);

    /// <summary>What was stored since <paramref name="since"/>, until it is read.</summary>
    internal async Task ShowStoredAsync(DateTimeOffset since)
    {
        if (await _store.GetAsync(Connection.CacheKey, StoreKey, TeamJsonContext.Default.ReleaseData) is { } stored && stored.FetchedAt >= since)
        {
            Versions.Show(stored.Value, stored.FetchedAt);
        }
    }

    /// <summary>Reads the versions, and where they are deployed, when they are due.</summary>
    public Task OpenAsync() => _turn.Start(pulled: false);

    /// <summary>Reads both again (pulled down).</summary>
    public Task RefreshAsync() => _turn.Start(pulled: true);

    /// <summary>Reads the versions alone again.</summary>
    internal Task RefreshVersionsAsync() => _isStopped ? Task.CompletedTask : ReadVersionsAsync();

    public void ShowEarlier() => Show(_shown.NextEarlier);

    public void ShowLater() => Show(_shown.NextLater);

    /// <summary>Puts away every sprint that was opened before the usual ones; the next one to open is worked out again.</summary>
    public void HideEarlier() => Hide(_shown.OpenedEarlier);

    public void HideLater() => Hide(_shown.OpenedLater);

    /// <summary>Shows every version of a sprint, or only the newest again.</summary>
    public void ShowMoreOrFewer(Guid sprint)
    {
        if (!_expanded.Remove(sprint))
        {
            _expanded.Add(sprint);
        }

        Work();
    }

    /// <summary>The version of a screen; null when no tag has it, or nothing was read. One that was tagged since is found by its tag.</summary>
    internal ReleaseEntry? Find(string key)
    {
        if (_sections.SelectMany(s => s.Entries.Concat(s.Hotfixes)).FirstOrDefault(e => Is(e.Tag, e.Key, key)) is { } shown)
        {
            return shown;
        }

        return Versions.Value?.Tags.FirstOrDefault(t => Is(t, t.Name, key)) is { } tag
            ? ReleaseGroups.EntryOf(Dated(tag), AreDeploymentsKnown ? _environments : [], Deployed, AreDeploymentsKnown, _time.GetUtcNow())
            : null;
    }

    /// <summary>What the next version of this key is tagged as, or null: it is no next version, the one before it has to be tagged first, or its branch has nothing new.</summary>
    internal TagWanted? ToTag(string key) => Find(key) is { Next: { Range: not null, Branch.Length: > 0 } next } entry && LastOf(entry) is null && Connection.Profile.Versioning is { } versioning
        ? new TagWanted(VersionNames.TagName(versioning.Tag, next.Version), next.Branch, Versions.Value?.RepositoryId)
        : null;

    // The version its branch has no commits since, as far as the branches were read.
    private string? LastOf(ReleaseEntry entry) => entry.Next is { Range: not null, Branch: var branch } && _tips?.GetValueOrDefault(branch) is { } tip
        ? TagPlan.VersionOn(tip, Versions.Value?.Tags ?? [])?.Name : null;

    /// <summary>The row's version can be tagged from the phone, once Start deployments is on.</summary>
    public bool CanTag(ReleaseRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.IsNext && ToTag(row.Key) is not null;
    }

    /// <summary><see cref="Old"/>, or the same for the page of one version, which says it also of what the phone kept and has not read yet.</summary>
    internal string? OldText(bool ofOne)
    {
        var versions = Versions is { Value: not null, ReadAt: { } v } && (Versions.Trouble is not null || ofOne && Versions.IsStored) ? Trouble.Clock(v, _time) : null;
        var runs = AreDeploymentsKnown && Deployments!.Runs is { ReadAt: { } r } read && (read.Trouble is not null || ofOne && read.IsStored) ? Trouble.Clock(r, _time) : null;
        return (versions, runs) switch
        {
            (null, null) => null,
            (null, _) => $"Where {(ofOne ? "it is" : "they are")} deployed is from {runs}.",
            _ when runs == versions || !AreDeploymentsKnown => $"{(ofOne ? "This is" : "These are")} from {versions}.",
            (_, null) => $"The versions are from {versions}.",
            _ => $"The versions are from {versions}, where {(ofOne ? "it is" : "they are")} deployed from {runs}.",
        };
    }

    /// <summary>
    /// Makes the team's own level of stories known to <see cref="Contents"/>, which would else go by the names of the standard
    /// processes. It is read on the other screens' connection, so it costs nothing when one of them has it.
    /// </summary>
    internal async Task KnowLevelsAsync(CancellationToken cancellationToken)
    {
        if (await TeamBacklog.TryEnsureAsync(_others, _time, cancellationToken) is { } levels)
        {
            TeamBacklog.Remember(Connection, levels);
        }
    }

    /// <summary>Whether the tags were read for <paramref name="version"/>, so that it can be said that none has it.</summary>
    internal bool IsLookedFor(string version) => _looked.Contains(version);

    /// <summary>
    /// Reads the tags for a version that none of them has, once: it may be younger than they are. Not when they were read
    /// since <paramref name="before"/>.
    /// </summary>
    internal async Task LookForAsync(string version, ReleaseData? before)
    {
        if (Versions is not { Trouble: null, Value: { } tags } || Find(version) is not null || !_looked.Add(version))
        {
            return;
        }

        if (ReferenceEquals(tags, before))
        {
            await ReadVersionsAsync();
        }
        else
        {
            Changed?.Invoke();
        }
    }

    internal void Stop()
    {
        _isStopped = true;
        Versions.Stop();
    }

    private static bool Is(VersionTag? tag, string name, string key) =>
        string.Equals(name, key, StringComparison.OrdinalIgnoreCase) || tag is not null && key == $"next:{tag.Version}";

    private void Hide(OpenedSprints opened)
    {
        _opened.ExceptWith(opened.Ids);
        Work();
    }

    private void Show(Guid? sprint)
    {
        if (sprint is { } id && _opened.Add(id))
        {
            Work();
        }
    }

    private Task ReadAsync(bool pulled)
    {
        return _isStopped ? Task.CompletedTask : Task.WhenAll(
            pulled || Versions.IsDue || _tips is null && ReadsBranches() ? ReadVersionsAsync() : Task.CompletedTask,
            (pulled ? Deployments?.RefreshAsync() : Deployments?.OpenAsync()) ?? Task.CompletedTask);
    }

    private async Task ReadVersionsAsync()
    {
        var moment = Moment();
        if (!_isStopped && await Versions.RunAsync(ReadWithBranchesAsync) && !_isStopped && Versions is { Value: { } read, ReadAt: { } at })
        {
            await _store.SetAsync(Connection.CacheKey, StoreKey, read, at, TeamJsonContext.Default.ReleaseData);
            WasRead?.Invoke(moment, read);
        }
    }

    private async Task<ReleaseData> ReadWithBranchesAsync(CancellationToken cancellationToken)
    {
        var branches = ReadsBranches() ? ReadTipsAsync(cancellationToken) : null;
        var read = await LoadVersionTags.RunAsync(Connection, Versions.Value, cancellationToken);
        _tips = branches is null ? null : await branches;
        return read;
    }

    // Without them every next version is offered: the question looks for itself.
    private async Task<IReadOnlyDictionary<string, string>> ReadTipsAsync(CancellationToken cancellationToken)
    {
        try
        {
            return (await new TagReads(Connection, Connection.Profile.Versioning!.Repository, null).BranchesAsync(cancellationToken)).Tips;
        }
        catch (AdoApiException)
        {
            return new Dictionary<string, string>();
        }
    }

    // The dates of tags that an older version of the app stored mean something else.
    private VersionTag Dated(VersionTag tag) => Versions.Value is { IsCurrent: false } ? tag with { Date = null } : tag;

    // The groups as the desktop's Releases page works them out, from one reading of the clock.
    private void Work()
    {
        if (Versions.Value is not { } data || Connection.Profile.Versioning is not { } versioning || !AreDeploymentsKnown && Deployments is { Runs: { Trouble: null } })
        {
            // A read that takes the place of one that failed leaves the versions in sight.
            if (Versions.Value is null)
            {
                (Groups, _sections, NotKnown, Head, Calendar) = (null, [], null, null, null);
            }

            Changed?.Invoke();
            return;
        }

        var profile = Connection.Profile;
        var isKnown = AreDeploymentsKnown;
        IReadOnlyList<string> environments = isKnown ? _environments : [];
        IReadOnlyList<VersionTag> tags = [.. data.Tags.Select(Dated)];
        Deployed = VersionDeployments.Of(isKnown ? Deployments!.Targets : [], profile);
        var coverage = Deployed.Coverage;
        RunsReadSince = environments.Count > 0 && coverage is not null && environments.All(e => coverage.SinceOf(e) is not null)
            ? environments.Max(e => coverage.SinceOf(e)!.Value)
            : null;
        var production = isKnown ? ProductionAttempts.Of(profile, environments, Deployed.Attempts) : null;
        NotKnown = Deployments is not null && !isKnown ? "Where each version is deployed is not known: the deployments could not be read." : production?.Why;

        var local = _time.GetLocalNow();
        var today = DateOnly.FromDateTime(local.DateTime);
        var rhythm = SprintRhythm.Of(profile);
        var dates = ReleaseDates.Of(data.Sprints, profile.Release);
        var versions = SprintVersions.Assign(dates, tags, versioning);
        var shown = _shown = ReleaseSprints.Shown(
            dates, SprintPhaseRules.Relevant(data.Sprints, today, rhythm), versions, tags, production, today, rhythm.ReleasingDays ?? 0, _opened);
        _sections = ReleaseGroups.Build(shown.Sprints, versions, tags, environments, Deployed, versioning, isKnown, production, local.ToUniversalTime());
        Groups = [.. _sections.Select(s => GroupOf(s, profile, versioning))];

        // The head is drawn from the sprints the page shows by itself, whatever was opened.
        var own = _opened.Count == 0 ? _sections : ReleaseGroups.Build(
            ReleaseSprints.Shown(dates, SprintPhaseRules.Relevant(data.Sprints, today, rhythm), versions, tags, production, today, rhythm.ReleasingDays ?? 0).Sprints,
            versions, tags, environments, Deployed, versioning, isKnown, production, local.ToUniversalTime());
        var counted = ReleaseAttempts.Counted(profile).Select(t => t.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<TargetDeployments> targets = [.. (isKnown ? Deployments!.Targets : []).Where(t => counted.Contains(t.Target.Key))];
        Head = ReleaseHead.Of(own, versioning, today, profile.IsProduction, profile.EnvironmentList.Any(e => e.Production));
        var calendar = ReleaseCalendar.Of(own, _environments, targets, versioning, local.ToUniversalTime(), _time.LocalTimeZone);
        Calendar = calendar is not null && Calendar?.StandsFor(calendar) == true ? Calendar : calendar;
        Changed?.Invoke();
    }

    private ReleaseGroup GroupOf(ReleaseSection section, ConnectionProfile profile, VersioningSettings versioning)
    {
        var showsAll = _expanded.Contains(section.Sprint.Sprint.Id);
        IReadOnlyList<ReleaseEntry> tagged = [.. section.Entries.Where(e => e.Tag is not null)];
        var rows = showsAll ? tagged : [.. tagged.Take(ReleaseGroups.ShownTags)];
        var hotfixes = showsAll ? section.Hotfixes : [.. section.Hotfixes.Take(ReleaseGroups.ShownTags)];
        var line = section.Version?.Line is { } version ? $", {ReleaseGroups.LineName(versioning, version)}{(section.Version.IsExpected ? " expected" : string.Empty)}" : null;
        var hidden = tagged.Count - rows.Count + section.Hotfixes.Count - hotfixes.Count;
        var phase = string.Join(", ", new[] { section.Sprint.PhaseName, section.Sprint.DaysLeftText }.OfType<string>());
        return new(
            section.Sprint.Sprint.Id,
            section.Sprint.Sprint.Name + line,
            phase.Length == 0 ? null : WordText.Capital(phase),
            WordText.Capital(ReleaseGroups.DatesLine(section)),
            section.Note,
            ReleaseGroups.EmptyText(section, versioning),
            [.. rows.Concat(section.Entries.Where(e => e.Tag is null)).Select(e => ReleaseRow.Of(e, profile, LastOf(e)))],
            [.. hotfixes.Select(e => ReleaseRow.Of(e, profile, LastOf(e)))],
            hidden > 0 ? ReleaseGroups.OlderText(hidden) : showsAll && ReleaseGroups.HasOlder(section) ? ReleaseGroups.FewerText : null);
    }
}
