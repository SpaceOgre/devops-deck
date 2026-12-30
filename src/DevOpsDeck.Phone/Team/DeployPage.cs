using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Team;

/// <summary>What is chosen on the screen of a deployment.</summary>
public enum DeployPick
{
    Where,
    Mode,
    Version,
    Run,
    Branch,

    /// <summary>A version or a branch: a mode may deploy either.</summary>
    Source,
}

/// <summary>One line of a choice.</summary>
/// <param name="Key">What it is chosen by.</param>
/// <param name="Title">Its name.</param>
/// <param name="Note">What to know of it.</param>
/// <param name="Environment">The environment, in the choice of where.</param>
/// <param name="IsChosen">It is what is chosen.</param>
/// <param name="WhyNot">Why it cannot be chosen; null when it can.</param>
public sealed record DeployRow(string Key, string Title, string? Note, EnvironmentName? Environment, bool IsChosen, string? WhyNot = null);

/// <summary>What is known of the deployment that is chosen.</summary>
/// <param name="Label">What it is about.</param>
/// <param name="Text">What is so.</param>
/// <param name="Note">More of it, on a line of its own; null for none.</param>
public sealed record DeployFact(string Label, string Text, string? Note = null);

/// <summary>
/// The first screen of Deploy, of Redeploy and of Roll back: where, what, and what that means. It sends nothing; Check it asks Azure DevOps
/// whether the run could start (<see cref="DeploymentStarts.CheckAsync"/>). A roll back cannot be checked, so Go on asks the person at once.
/// </summary>
public sealed class DeployPage
{
    internal const string LookText = "Pull down to read it again.";

    private readonly TeamPages _team;
    private readonly DeploymentsPage _deployments;
    private readonly DeploymentStarts _starts;
    private readonly LoadApprovalContents? _contents;
    private readonly DeployBranchReads? _branches;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, bool> _ticks = new(StringComparer.Ordinal);

    private string? _target;
    private string? _mode;
    private string? _version;
    private string? _branch;
    private int? _run;

    // In a mode that takes either, what the person chose last: a branch or a version. Null while they chose none.
    private bool? _isBranchPicked;
    private string _find = string.Empty;

    // The last reason that was seen, and that one of Check it is on its way, which reads a branch again by itself.
    private string? _told;
    private bool _isAsking;

    // What was chosen for the person is chosen once: a read that finds a newer version does not change it under them.
    private bool _isVersionChosen;
    private bool _isRunChosen;
    private bool _isClosed;

    internal DeployPage(DeployKind kind, string? target, TeamPages team, DeploymentsPage deployments, DeploymentStarts starts, ISnapshotStore store, TimeProvider time)
    {
        (Kind, _target, _team, _deployments, _starts, _time) = (kind, target, team, deployments, starts, time);
        if (kind == DeployKind.Deploy && Profile.Deployments?.Deploy is { } deploy)
        {
            _branches = new DeployBranchReads(team.Connection, deploy, time, Work);
        }

        _contents = team.Releases is null ? null : new LoadApprovalContents(team.Connection, store, time);
        News = new(ReadSubject.VersionContents, time);
        News.Changed += Tell;
        _deployments.Changed += Work;
        _team.Releases?.Changed += Work;
        _starts.Changed += OnStarts;
        Work();
    }

    public event Action? Changed;

    /// <summary>Deploy, Redeploy or Roll back.</summary>
    public DeployKind Kind { get; }

    public string Title => Kind switch
    {
        DeployKind.Deploy => "Deploy",
        DeployKind.Redeploy => "Redeploy",
        DeployKind.RollBack => "Roll back",
    };

    /// <summary>The app that is deployed; null while no target is chosen.</summary>
    public string? App => Target?.Target.App;

    public EnvironmentName? Where => Target is { } target ? EnvironmentName.Of(Profile, target.Target.Environment) : null;

    /// <summary>That <see cref="Where"/> is production, or counts as it, for a roll back, which goes there first; else null.</summary>
    public string? WhereMark => Kind == DeployKind.RollBack && Plan is { } plan ? DeployWords.MarkOf(plan, plan.Target.Target.Environment) : null;

    /// <summary>The mode; null when there is none to choose between.</summary>
    public string? Mode { get; private set; }

    /// <summary>Every environment the run goes to, production marked; empty for a redeploy, which goes to <see cref="Where"/> alone.</summary>
    public IReadOnlyList<DeployGoes> Goes { get; private set; } = [];

    /// <summary>What there is to choose of what is deployed; null when the mode always deploys the same.</summary>
    public DeployPick? WhatPick => Kind != DeployKind.Deploy ? DeployPick.Run : ChosenMode switch
    {
        { OwnBranch: not null } => null,
        { } mode when DeployWords.TakesBranches(mode) => DeployWords.TakesVersions(mode, Profile) ? DeployPick.Source : DeployPick.Branch,
        _ => DeployPick.Version,
    };

    /// <summary>The version or the branch, or that of the run to deploy again or to go back to.</summary>
    public string? What { get; private set; }

    public string? WhatNote { get; private set; }

    public IReadOnlyList<DeployPartChoice> Parts { get; private set; } = [];

    public IReadOnlyList<DeployFact> Facts { get; private set; } = [];

    public IReadOnlyList<string> Warnings { get; private set; } = [];

    /// <summary>What is new in the version against the one that runs there.</summary>
    internal Load<ApprovalContents> News { get; }

    /// <summary>Something it needs is being read.</summary>
    public bool IsReading => _deployments.Runs.IsReading || (IsOfBranch ? _branches!.IsReading : Kind == DeployKind.Deploy && _team.Releases?.Versions.IsReading == true);

    /// <summary>What could not be read of what it needs, or null.</summary>
    public Trouble? Trouble => _deployments.Runs.Trouble ?? (IsOfBranch ? _branches!.Trouble : Kind == DeployKind.Deploy ? _team.Releases?.Versions.Trouble : null);

    public bool IsChecking => _starts.IsCheckingFor(this);

    /// <summary>What became of the last try, or null.</summary>
    public string? Problem => Pipeline is { } pipeline ? _starts.ProblemOf(pipeline) : null;

    /// <summary>That a run before this one, whose answer did not come, may still turn up; or null. It stays whatever is chosen, and before anything is.</summary>
    public string? MayTurnUp => Pipelines.Select(_starts.MayTurnUp).OfType<string>().ToList() is { Count: > 0 } lines ? string.Join('\n', lines) : null;

    /// <summary>Why it cannot be checked, or asked about, now; null when it can.</summary>
    public string? WhyNot
    {
        get
        {
            if (!_starts.IsOn)
            {
                return $"{WriteScopes.StartDeployments} is off in Settings.";
            }

            if (NotRead is { } notRead)
            {
                return notRead;
            }

            if (Target is not { } target)
            {
                return _target is null ? "Choose where." : "This target is not among the deployments any more.";
            }

            return DeployWords.Check(Kind, target, Profile, RunOf).Reason
                ?? (Plan is not { } plan ? "Choose what to deploy." : Pipelines.Select(_starts.WhyNot).FirstOrDefault(w => w is not null) ?? plan.Problem);
        }
    }

    internal DeploymentPlan? Plan { get; private set; }

    // The one it goes through; none for a roll back without a run.
    private int? Pipeline => Plan switch
    {
        QueuedRunPlan run => run.Pipeline,
        RollBackPlan { Run: { } back } => back.PipelineId,
        _ => null,
    };

    // That one, or each it may go through once a run is chosen.
    private IReadOnlyList<int> Pipelines => Pipeline is { } pipeline ? [pipeline] : Plan is RollBackPlan { Target.Target.Pipelines: var any } ? [.. any] : [];

    private ConnectionProfile Profile => _team.Connection.Profile;

    private IReadOnlyList<TargetDeployments> Targets => _deployments.Targets;

    private TargetDeployments? Target => Targets.FirstOrDefault(t => string.Equals(t.Key, _target, StringComparison.OrdinalIgnoreCase));

    // The mode deploys a branch, as chosen.
    private bool IsOfBranch => _branches is not null && ChosenMode is { } mode && DeployWords.TakesBranches(mode)
        && (!DeployWords.TakesVersions(mode, Profile) || (_isBranchPicked ?? mode.DefaultBranch is not null));

    // The name of the branch: the mode's own, the one chosen while the mode allows it, else the one the mode starts at.
    private string? BranchName => !IsOfBranch || ChosenMode is not { } mode ? null
        : mode.OwnBranch ?? (mode.AllowsBranch(_branch) ? _branch : mode.AllowsBranch(mode.DefaultBranch) ? mode.DefaultBranch : null);

    // Only what was read of now is deployed on: what the phone kept may be from yesterday.
    private string? NotRead
    {
        get
        {
            var versions = Kind == DeployKind.Deploy ? _team.Releases?.Versions : null;
            return _deployments.Runs switch
            {
                { Trouble: not null } => $"What runs where could not be read. {LookText}",
                { IsReading: true } or { Value: null } or { IsStored: true } or { IsOutdated: true } => "What runs where is being read.",
                { Value.List.IsPartial: true } => $"A part of the deployments could not be read. {LookText}",
                _ when IsOfBranch => BranchName is { } branch ? _branches!.WhyNot(branch) : _branches!.NotRead,
                _ => versions switch
                {
                    { Trouble: not null } => $"The versions could not be read. {LookText}",
                    { IsReading: true } or { Value: null } or { IsStored: true } => "The versions are being read.",
                    _ => null,
                },
            };
        }
    }

    /// <summary>The lines of a choice.</summary>
    public IReadOnlyList<DeployRow> RowsOf(DeployPick pick) => pick switch
    {
        DeployPick.Where =>
        [
            .. Targets.Where(t => DeployWords.Check(Kind, t, Profile, RunOf).CanRun).Select(t => new DeployRow(
                t.Key, t.Target.App, $"runs {DeployWords.Runs(t)}", EnvironmentName.Of(Profile, t.Target.Environment), t == Target)),
        ],
        DeployPick.Mode => [.. Modes.Select(m => new DeployRow(m.Name, m.Name, EnvironmentsOf(m), null, m == ChosenMode))],
        DeployPick.Version => [.. WholeFirst(Versions.Where(v => v.Name.Contains(_find, StringComparison.OrdinalIgnoreCase)), v => v.Name).Select(v => new DeployRow(v.Name, v.Name, NoteOf(v), null, !IsOfBranch && v.Name == _version))],
        DeployPick.Branch => ChosenMode is not { } mode || _branches is not { } branches ? []
            : [.. WholeFirst(DeployBranches.Offered(branches.All.Where(b => b.Name.Contains(_find, StringComparison.OrdinalIgnoreCase)), mode), b => b.Name)
                .Select(b => new DeployRow(b.Name, b.Name, DeployWords.NoteOf(b, _time.GetUtcNow()), null, b.Name == BranchName))],
        DeployPick.Source => [.. RowsOf(DeployPick.Branch), .. RowsOf(DeployPick.Version)],
        DeployPick.Run when Kind == DeployKind.RollBack => Target is not { } target ? []
            : [.. DeploymentActionRules.RollbackRuns(target).Select(d => new DeployRow(DeploymentPlan.Number(d.RunId), d.Label, NoteOf(d), null, d.RunId == _run,
                DeploymentActionRules.CannotRetry(d.RunId, RunOf(d.RunId), target.Target.Stage)))],
        DeployPick.Run => Target is not { } target ? []
            : [.. DeploymentActionRules.Sources(target).Select(s => new DeployRow(
                DeploymentPlan.Number(s.RunId), s.Deployment.Label, $"run {DeploymentPlan.Number(s.RunId)}, {DeploymentActionRules.SourceNote(s, target)}", null, s.RunId == _run))],
    };

    /// <summary>That the choice does not hold all there is, or why it holds nothing yet; or null.</summary>
    public string? CutOf(DeployPick pick) => pick switch
    {
        DeployPick.Version => _team.Releases switch
        {
            { Versions.Trouble: not null } => $"The versions could not be read. {LookText}",
            { Versions: { Value: null, IsReading: true } } => "The versions are being read.",
            { Versions.Value: not null } when _find.Length > 0 && RowsOf(pick).Count == 0 && Versions.Count > 0 => "None of these versions has that in its name.",
            var releases => releases?.Cut,
        },
        DeployPick.Branch when _branches is { } branches => branches.NotRead
            ?? (branches.IsFinding ? $"Looking for {_find}."
                : branches.NoteOn(_find)
                ?? (branches.IsCut ? "There are more branches than the list holds. Type the whole name of one that is not in it."
                    : _find.Length > 0 && RowsOf(pick).Count == 0 ? "None of these branches has that in its name." : null)),
        DeployPick.Where or DeployPick.Mode or DeployPick.Branch or DeployPick.Source or DeployPick.Run => null,
    };

    /// <summary>Which branches there are to choose from; null where none is.</summary>
    public string? AllowedText => WhatPick is DeployPick.Branch or DeployPick.Source ? $"Only branches that the team profile allows for {ChosenMode!.Name}." : null;

    /// <summary>Looks for a branch, or a version, by a part of its name. A whole name that a cut list does not hold is read by itself.</summary>
    public void Find(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _find = text.Trim();
        _ = _branches?.FindAsync(_find, _starts.IsOn && ChosenMode?.AllowsBranch(_find) == true);
        Tell();
    }

    /// <summary>Chooses a line of a choice.</summary>
    public void Choose(DeployPick pick, string key)
    {
        // A check on its way is of what was chosen before.
        _starts.Drop(this);
        switch (pick)
        {
            case DeployPick.Where when !string.Equals(_target, key, StringComparison.OrdinalIgnoreCase):
                (_target, _mode, _run, _isRunChosen) = (key, null, null, false);

                // A branch starts again at the mode's own there; a version that was chosen stays.
                (_branch, _isBranchPicked) = (null, _isBranchPicked == true ? null : _isBranchPicked);
                _ticks.Clear();
                break;
            case DeployPick.Mode:
                _mode = key;
                break;
            case DeployPick.Version:
                (_version, _isVersionChosen, _isBranchPicked) = (key, true, false);
                break;
            case DeployPick.Branch:
                (_branch, _isBranchPicked) = (key, true);
                break;
            case DeployPick.Run:
                (_run, _isRunChosen) = (int.TryParse(key, out var run) ? run : null, true);
                break;
            case DeployPick.Where or DeployPick.Source:
                break;
        }

        _starts.Forget();
        Work();
        _ = ReadNewsAsync();
        _ = ReadSourcesAsync();
    }

    /// <summary>Whether a part is deployed.</summary>
    public void Turn(string parameter, bool isOn)
    {
        _starts.Drop(this);
        _ticks[parameter] = isOn;
        _starts.Forget();
        Work();
    }

    /// <summary>Reads what it needs, when it is due or only what the phone kept.</summary>
    public Task OpenAsync() => ReadAsync(pulled: false);

    /// <summary>Reads it again (pulled down).</summary>
    public Task RefreshAsync() => ReadAsync(pulled: true);

    /// <summary>The person tapped Check it, or Go on for a roll back.</summary>
    public async Task CheckAsync()
    {
        if (WhyNot is not null)
        {
            return;
        }

        if (Plan is RollBackPlan back)
        {
            _starts.Ask(back, this);
        }

        // A branch goes at the commit that is shown or not at all, so it is read again first; one that moved is for another tap.
        var branch = (Plan as DeployPlan)?.Branch;
        if (Plan is not QueuedRunPlan plan || What is not { } what || branch?.Name != BranchName)
        {
            return;
        }

        _isAsking = true;
        try
        {
            await _starts.CheckAsync(plan, Targets, branch is null ? what : DeployWords.Called(branch, Versions, Profile), Parts, this, branch is null ? null : () => _branches!.LookAgainAsync(branch));
        }
        finally
        {
            _isAsking = false;
        }
    }

    internal void Close()
    {
        _isClosed = true;
        _deployments.Changed -= Work;
        _team.Releases?.Changed -= Work;
        _starts.Changed -= OnStarts;
        _branches?.Stop();
        News.Stop();
        _starts.Drop(this);
        _starts.Forget();
    }

    // One whose whole name was typed is not lost among those that only hold it.
    private IEnumerable<T> WholeFirst<T>(IEnumerable<T> rows, Func<T, string> nameOf) =>
        rows.OrderByDescending(r => nameOf(r) == _find).ThenByDescending(r => string.Equals(nameOf(r), _find, StringComparison.OrdinalIgnoreCase));

    private IReadOnlyList<DeployMode> Modes => Target is { } target ? DeployWords.ModesOf(target, Profile) : [];

    private DeployMode? ChosenMode => Modes.FirstOrDefault(m => m.Name == _mode) ?? (Modes is [var first, ..] ? first : null);

    // Only tags that were read, with the commit each names: that is looked at again before one is sent.
    private IReadOnlyList<DeployVersion> Versions =>
    [
        .. (_team.Releases?.Versions.Value?.Tags ?? []).Where(t => t.CommitId is { Length: > 0 })
            .OrderByDescending(t => t.Version).Select(t => new DeployVersion(t.Name, t.Version, t.CommitId)),
    ];

    // A branch that was not sent after all may have moved: it is shown as it is now, for the person to look at and to check.
    private void OnStarts()
    {
        var problem = Problem;
        if (!_isClosed && !_isAsking && _starts.IsOn && problem is not null && problem != _told && Plan is DeployPlan { Branch: { } shown })
        {
            _ = _branches!.LookAgainAsync(shown);
        }

        _told = problem;
        Tell();
    }

    private void Tell()
    {
        if (!_isClosed)
        {
            Changed?.Invoke();
        }
    }

    private void Work()
    {
        if (_isClosed)
        {
            return;
        }

        if (!_isVersionChosen && _version is null && _team.Releases?.Versions is { IsStored: false } && Versions is [var newest, ..])
        {
            _version = newest.Name;
        }

        // What to go back to is the person's to choose, as on the desktop.
        if (Kind == DeployKind.Redeploy && !_isRunChosen && _run is null && _deployments.Runs is { IsStored: false } && Target is { } on)
        {
            _run = DeploymentActionRules.FirstSource(on)?.RunId;
        }

        (Plan, Parts, What, WhatNote, Mode) = Target is not { } target || !DeployWords.Check(Kind, target, Profile, RunOf).CanRun ? (null, [], null, null, null)
            : Kind switch
            {
                DeployKind.Deploy => New(target),
                DeployKind.Redeploy => Again(target),
                DeployKind.RollBack => Back(target),
            };
        Facts = Plan switch
        {
            QueuedRunPlan plan => FactsOf(plan),
            RollBackPlan back => FactsOf(back),
            _ => [],
        };
        Goes = Plan is DeployPlan going ? DeployWords.Goes(going) : [];
        Warnings = Plan switch
        {
            QueuedRunPlan { Body: not null } warned => DeployWords.Warnings(warned, warned.OtherTargets(Targets)),
            RollBackPlan { Run: not null } back => back.Warnings,
            _ => [],
        };
        Changed?.Invoke();
    }

    private (DeploymentPlan, IReadOnlyList<DeployPartChoice>, string?, string?, string?) New(TargetDeployments target)
    {
        var versions = Versions;
        var mode = ChosenMode;
        var name = BranchName;
        var branch = name is null ? null : _branches!.Of(name);
        var version = IsOfBranch ? null : versions.FirstOrDefault(v => v.Name == _version);
        DeployChoice choice = (version, branch) switch
        {
            ({ } tagged, _) => new DeployChoice.OfVersion(tagged),
            (_, { } own) when mode?.OwnBranch is not null => new DeployChoice.OfModesBranch(own),
            (_, { } picked) => new DeployChoice.OfBranch(picked, null, null),
            _ => new DeployChoice.None(),
        };
        var parts = DeploymentActionRules.PartsOf(Profile.Deployments!.Deploy!, mode, target.Target, _ticks);
        var plan = new DeployPlan(
            _team.Connection, target, Targets, versions, mode, choice, parts);

        // One that the mode sets itself is not the person's to choose.
        var free = parts.Where(p => mode?.Parameters?.ContainsKey(p.Part.Parameter) != true);
        var note = version is not null ? NoteOf(version)
            : branch is not null && DeployWords.CommitOf(branch, _time.GetUtcNow()) is var commit ? $"{commit.Text}\n{commit.Note}" : null;
        return (plan, ChoicesOf(free), version?.Name ?? name, note, Modes.Count > 1 ? mode?.Name : null);
    }

    private (DeploymentPlan, IReadOnlyList<DeployPartChoice>, string?, string?, string?) Again(TargetDeployments target)
    {
        var source = DeploymentActionRules.Sources(target).FirstOrDefault(s => s.RunId == _run);
        var redeploy = DeploymentActionRules.RedeployOf(target.Target, Profile)!;
        IReadOnlyList<(DeployPart Part, bool IsOn)> parts = [.. (redeploy.Parts ?? []).Select(p => (p, _ticks.TryGetValue(p.Parameter, out var isOn) ? isOn : p.Default ?? true))];
        var plan = new RedeployPlan(_team.Connection, target, RunOf, source, parts);
        return (plan, ChoicesOf(parts), source?.Deployment.Label, source is null ? null : $"run {DeploymentPlan.Number(source.RunId)}, {DeploymentActionRules.SourceNote(source, target)}", null);
    }

    private (DeploymentPlan, IReadOnlyList<DeployPartChoice>, string?, string?, string?) Back(TargetDeployments target)
    {
        var run = DeploymentActionRules.RollbackRuns(target).FirstOrDefault(d => d.RunId == _run);
        return (new RollBackPlan(_team.Connection, target, Targets, RunOf, run), [], run?.Label, run is null ? null : NoteOf(run), null);
    }

    private DeployRunSnapshot? RunOf(int id) => _deployments.Runs.Value?.List.Runs.FirstOrDefault(r => r.Id == id);

    private static string NoteOf(Deployment deployment) => $"run {DeploymentPlan.Number(deployment.RunId)}, {DeploymentPresenter.DeploymentNote(deployment)}";

    private static IReadOnlyList<DeployPartChoice> ChoicesOf(IEnumerable<(DeployPart Part, bool IsOn)> parts) =>
        [.. parts.Select(p => new DeployPartChoice(p.Part.Parameter, p.Part.Label ?? p.Part.Parameter, p.IsOn))];

    private List<DeployFact> FactsOf(QueuedRunPlan plan)
    {
        List<DeployFact> facts = [NowOf(plan)];
        if (PairOf(plan) is { } pair)
        {
            facts.Add(new("New in it", News.Value is { } news && news.Running == pair.Running && news.Coming == pair.Coming ? NewsText(news)
                : News.Trouble is not null ? "Not known: it could not be read"
                : NotRead is null || IsReading ? "Reading" : "Not known yet"));
        }

        facts.Add(new("Also deploys", plan.Body is null ? "Not known yet" : DeployWords.Also(plan, plan.OtherTargets(Targets)) ?? "nothing else"));
        if (plan is DeployPlan { Branch: not null } branch)
        {
            facts.Add(new("Order", branch.RunsThereAlready(plan.OtherTargets(Targets)) ? DeployWords.SameCommit : DeployWords.NotCompared));
            facts.Add(new("Pipeline file", DeployWords.OwnFile));
        }

        if ((plan as DeployPlan)?.ParametersText is { } parameters)
        {
            facts.Add(new("Parameters", parameters));
        }

        facts.Add(Approval);
        return facts;
    }

    private static IReadOnlyList<DeployFact> FactsOf(RollBackPlan plan) =>
        [NowOf(plan), .. DeployWords.RollBackFacts(plan), new("Also takes back", plan.Run is null ? "Not known yet" : DeployWords.Also(plan)), Approval];

    private static DeployFact Approval => new("Approval", "asked in Azure DevOps if needed");

    private static DeployFact NowOf(DeploymentPlan plan) =>
        new("Runs there now", plan.Target.Current is null ? WordText.Capital(DeploymentPresenter.NotKnownText(plan.Target)) : DeployWords.Runs(plan.Target));

    private static string NewsText(ApprovalContents news)
    {
        if (!news.Read)
        {
            return news.Problem ?? "Not known";
        }

        var commits = (news.MayHaveMoreCommits ? "at least " : string.Empty) + WordText.Count(news.Commits, "commit");
        return news.Items.Count(i => i.IsNew) is > 0 and var items ? $"{WordText.Count(items, "work item")}, {commits}" : commits;
    }

    // The versions to compare: only a newer one over an older one has something new in it.
    private static (string Running, string Coming)? PairOf(QueuedRunPlan plan) =>
        plan is DeployPlan { Version: { Version: { } coming, Name: var name } } && plan.Target.Current is { Version: { } running, Label: var label } && coming > running ? (label, name) : null;

    private string EnvironmentsOf(DeployMode mode) =>
        Target is { } target ? $"to {WordText.Join([.. DeploymentActionRules.EnvironmentsOf(mode, target.Target.App, Targets, Profile).Select(e => e.Environment)])}" : string.Empty;

    private string? NoteOf(DeployVersion version)
    {
        var day = _team.Releases?.Versions.Value?.Tags.FirstOrDefault(t => t.Name == version.Name)?.Day;
        var on = App is { } app ? DeploymentActionRules.VersionNote(version, app, Targets) : null;
        return string.Join(", ", new[] { day is { } tagged ? $"tagged {ReleaseGroups.Day(tagged)}" : null, on }.OfType<string>()) is { Length: > 0 } note ? note : null;
    }

    private async Task ReadAsync(bool pulled)
    {
        if (_isClosed)
        {
            return;
        }

        List<Task> reads = [pulled || _deployments.Runs.IsStored ? _deployments.RefreshAsync() : _deployments.OpenAsync()];
        if (WantsVersions && _team.Releases is { } releases)
        {
            reads.Add(pulled || releases.Versions.IsStored ? releases.RefreshVersionsAsync() : releases.OpenAsync());
        }

        var isBegun = _branches is { HasBegun: true } || Target is not null;
        if (isBegun)
        {
            reads.Add(ReadBranchesAsync(pulled));
        }

        await Task.WhenAll(reads);
        if (!isBegun)
        {
            // Which mode it is, and so whether there are branches to read, was not known before.
            await ReadBranchesAsync(pulled: false);
        }

        await ReadNewsAsync();
    }

    // Not where every mode deploys a branch.
    private bool WantsVersions => Kind == DeployKind.Deploy && (Target is null || Modes.Any(m => DeployWords.TakesVersions(m, Profile)));

    // Something else was chosen: what it needs and was not read yet.
    private async Task ReadSourcesAsync()
    {
        if (_isClosed)
        {
            return;
        }

        var branches = _branches is { HasBegun: true } ? KnowBranchAsync() : ReadBranchesAsync(pulled: false);
        if (WantsVersions && _team.Releases is { Versions: { Trouble: null, IsReading: false } versions } releases && (versions.Value is null || versions.IsStored || versions.IsOutdated))
        {
            await releases.RefreshVersionsAsync();
            await ReadNewsAsync();
        }

        await branches;
    }

    // Only for a mode that deploys one, and never while nothing can be started anyway.
    private async Task ReadBranchesAsync(bool pulled)
    {
        if (!_isClosed && _branches is { } branches && _starts.IsOn && ChosenMode is { } mode && DeployWords.TakesBranches(mode))
        {
            await branches.ReadAsync(pulled);
            await KnowBranchAsync();
        }
    }

    private Task KnowBranchAsync() => !_isClosed && _starts.IsOn && BranchName is { } name ? _branches!.KnowAsync(name) : Task.CompletedTask;

    // Nothing of it is needed to deploy: a failure is a word in its line.
    private async Task ReadNewsAsync()
    {
        if (_isClosed || _contents is not { } contents || _team.Releases is not { } releases || NotRead is not null || Plan is not QueuedRunPlan plan)
        {
            return;
        }

        if (PairOf(plan) is not var (running, coming))
        {
            News.Clear();
            return;
        }

        if (News.Value is { } known && known.Running == running && known.Coming == coming)
        {
            return;
        }

        News.Clear();
        await News.RunAsync(async ct =>
        {
            await releases.KnowLevelsAsync(ct);
            try
            {
                return await contents.RunAsync(releases.Versions.Value, running, coming, again: false, readsWorkItems: true, ct);
            }
            catch (AdoApiException ex) when (ex.Kind is AdoErrorKind.Forbidden or AdoErrorKind.Unauthorized)
            {
                // A token or a person without the work items still has the commits.
                return await contents.RunAsync(releases.Versions.Value, running, coming, again: false, readsWorkItems: false, ct);
            }
        });
        Work();
    }
}
