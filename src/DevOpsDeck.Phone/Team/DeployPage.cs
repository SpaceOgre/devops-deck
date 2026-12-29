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
public sealed record DeployFact(string Label, string Text);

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
    private readonly Dictionary<string, bool> _ticks = new(StringComparer.Ordinal);

    private string? _target;
    private string? _mode;
    private string? _version;
    private int? _run;

    // What was chosen for the person is chosen once: a read that finds a newer version does not change it under them.
    private bool _isVersionChosen;
    private bool _isRunChosen;
    private bool _isClosed;

    internal DeployPage(DeployKind kind, string? target, TeamPages team, DeploymentsPage deployments, DeploymentStarts starts, ISnapshotStore store, TimeProvider time)
    {
        (Kind, _target, _team, _deployments, _starts) = (kind, target, team, deployments, starts);
        _contents = team.Releases is null ? null : new LoadApprovalContents(team.Connection, store, time);
        News = new(ReadSubject.VersionContents, time);
        News.Changed += Tell;
        _deployments.Changed += Work;
        _team.Releases?.Changed += Work;
        _starts.Changed += Tell;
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

    /// <summary>The version, or that of the run to deploy again or to go back to.</summary>
    public string? What { get; private set; }

    public string? WhatNote { get; private set; }

    public IReadOnlyList<DeployPartChoice> Parts { get; private set; } = [];

    public IReadOnlyList<DeployFact> Facts { get; private set; } = [];

    public IReadOnlyList<string> Warnings { get; private set; } = [];

    /// <summary>What is new in the version against the one that runs there.</summary>
    internal Load<ApprovalContents> News { get; }

    /// <summary>Something it needs is being read.</summary>
    public bool IsReading => _deployments.Runs.IsReading || Kind == DeployKind.Deploy && _team.Releases?.Versions.IsReading == true;

    /// <summary>What could not be read of what it needs, or null.</summary>
    public Trouble? Trouble => _deployments.Runs.Trouble ?? (Kind == DeployKind.Deploy ? _team.Releases?.Versions.Trouble : null);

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
        DeployPick.Version => [.. Versions.Select(v => new DeployRow(v.Name, v.Name, NoteOf(v), null, v.Name == _version))],
        DeployPick.Run when Kind == DeployKind.RollBack => Target is not { } target ? []
            : [.. DeploymentActionRules.RollbackRuns(target).Select(d => new DeployRow(DeploymentPlan.Number(d.RunId), d.Label, NoteOf(d), null, d.RunId == _run,
                DeploymentActionRules.CannotRetry(d.RunId, RunOf(d.RunId), target.Target.Stage)))],
        DeployPick.Run => Target is not { } target ? []
            : [.. DeploymentActionRules.Sources(target).Select(s => new DeployRow(
                DeploymentPlan.Number(s.RunId), s.Deployment.Label, $"run {DeploymentPlan.Number(s.RunId)}, {DeploymentActionRules.SourceNote(s, target)}", null, s.RunId == _run))],
    };

    /// <summary>That the choice does not hold all there is, or null.</summary>
    public string? CutOf(DeployPick pick) => pick == DeployPick.Version ? _team.Releases?.Cut : null;

    /// <summary>Chooses a line of a choice.</summary>
    public void Choose(DeployPick pick, string key)
    {
        // A check on its way is of what was chosen before.
        _starts.Drop(this);
        switch (pick)
        {
            case DeployPick.Where when !string.Equals(_target, key, StringComparison.OrdinalIgnoreCase):
                (_target, _mode, _run, _isRunChosen) = (key, null, null, false);
                _ticks.Clear();
                break;
            case DeployPick.Mode:
                _mode = key;
                break;
            case DeployPick.Version:
                (_version, _isVersionChosen) = (key, true);
                break;
            case DeployPick.Run:
                (_run, _isRunChosen) = (int.TryParse(key, out var run) ? run : null, true);
                break;
            case DeployPick.Where:
                break;
        }

        _starts.Forget();
        Work();
        _ = ReadNewsAsync();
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
    public Task CheckAsync()
    {
        if (WhyNot is not null)
        {
            return Task.CompletedTask;
        }

        if (Plan is RollBackPlan back)
        {
            _starts.Ask(back, this);
        }

        return Plan is QueuedRunPlan plan && What is { } what ? _starts.CheckAsync(plan, Targets, what, Parts, this) : Task.CompletedTask;
    }

    internal void Close()
    {
        _isClosed = true;
        _deployments.Changed -= Work;
        _team.Releases?.Changed -= Work;
        _starts.Changed -= Tell;
        News.Stop();
        _starts.Drop(this);
        _starts.Forget();
    }

    private IReadOnlyList<DeployMode> Modes => Target is { } target ? DeployWords.ModesOf(target, Profile) : [];

    private DeployMode? ChosenMode => Modes.FirstOrDefault(m => m.Name == _mode) ?? (Modes is [var first, ..] ? first : null);

    // Only tags that were read, with the commit each names: that is looked at again before one is sent.
    private IReadOnlyList<DeployVersion> Versions =>
    [
        .. (_team.Releases?.Versions.Value?.Tags ?? []).Where(t => t.CommitId is { Length: > 0 })
            .OrderByDescending(t => t.Version).Select(t => new DeployVersion(t.Name, t.Version, t.CommitId)),
    ];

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
        var version = versions.FirstOrDefault(v => v.Name == _version);
        var mode = ChosenMode;
        var parts = DeploymentActionRules.PartsOf(Profile.Deployments!.Deploy!, mode, target.Target, _ticks);
        var plan = new DeployPlan(
            _team.Connection, target, Targets, versions, mode, version is null ? new DeployChoice.None() : new DeployChoice.OfVersion(version), parts);

        // One that the mode sets itself is not the person's to choose.
        var free = parts.Where(p => mode?.Parameters?.ContainsKey(p.Part.Parameter) != true);
        return (plan, ChoicesOf(free), version?.Name, version is null ? null : NoteOf(version), Modes.Count > 1 ? mode?.Name : null);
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
                : News.Trouble is null ? "Reading" : "Not known: it could not be read"));
        }

        facts.Add(new("Also deploys", plan.Body is null ? "Not known yet" : DeployWords.Also(plan, plan.OtherTargets(Targets)) ?? "nothing else"));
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
        if (Kind == DeployKind.Deploy && _team.Releases is { } releases)
        {
            reads.Add(pulled || releases.Versions.IsStored ? releases.RefreshVersionsAsync() : releases.OpenAsync());
        }

        await Task.WhenAll(reads);
        await ReadNewsAsync();
    }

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
