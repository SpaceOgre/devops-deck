using System.Globalization;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// Deploy: queues a run of the profile's deploy pipeline (<c>POST {project}/_apis/pipelines/{deploy}/runs</c>)
/// at the version tag or the branch chosen (or the mode's one ref) with the mode's parameters and the parts ticked. The run
/// deploys every environment the mode lists, stage by stage, each with its own checks. A branch is only one the mode allows
/// (<c>branches</c>), and its latest commit is named in the request, so what the dialog shows is what is deployed. A dry run
/// of exactly that body (<c>"previewRun": true</c>) must pass before Confirm enables. Never by one keypress: the
/// palette, the button and <c>--action deploy</c> only open the dialog.
/// </summary>
public static class DeployToTarget
{
    public static ActionAvailability Check(TargetDeployments target, ConnectionProfile profile) => DeploymentActionRules.DeployCheck(target, profile);

    /// <summary>Whether Deploy queues <paramref name="target"/>'s app's own pipeline as it is (no mode, version or parts to choose).</summary>
    public static bool QueuesOwnPipeline(TargetDeployments target, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Deployments?.AppDeployOf(target.Target) is not null;
    }

    /// <summary>The dialog for <paramref name="target"/>, offering <paramref name="versions"/> to a mode that deploys them.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="target">The target Deploy was started on.</param>
    /// <param name="targets">Every target, for what each environment runs now.</param>
    /// <param name="versions">The versions offered.</param>
    /// <param name="opener">Opens the run started beside.</param>
    /// <param name="refresh">Reads the lists again after a send.</param>
    /// <param name="current">
    /// The connection as it is now (a profile applied meanwhile replaces it): a run is sent only while it still is
    /// <paramref name="connection"/> with its profile; null: <paramref name="connection"/>.
    /// </param>
    /// <param name="time">The clock a commit's age is told by; null: the real one.</param>
    public static ActionRequest Create(
        ActiveConnection connection,
        TargetDeployments target,
        IReadOnlyList<TargetDeployments> targets,
        IReadOnlyList<DeployVersion> versions,
        Func<IItemOpener?> opener,
        Action? refresh,
        Func<ActiveConnection?>? current = null,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(target);
        if (connection.Profile.Deployments?.AppDeployOf(target.Target) is { } app)
        {
            var own = new AppDeployForm(connection, target, app, targets, opener, current);
            return ActionRequest.ForForm(
                $"Deploy {target.Target.App}?",
                $"Queues a run of {own.PipelineText} as it is: no ref and no parameters, so the pipeline decides what it deploys and where (its default branch); each stage's checks and approvals still apply.",
                own,
                "Deploy") with
            {
                Refresh = refresh,
                SendingMessage = "Queuing the run…",
            };
        }

        var form = new DeployForm(connection, target, targets, versions, opener, current, time);
        return ActionRequest.ForForm(
            $"Deploy {target.Target.App}?",
            $"Queues a run of {form.PipelineText} that deploys the {form.Offered} you pick to every environment its mode lists, stage by stage; each stage's checks and approvals still apply.",
            form,
            "Deploy") with
        {
            Refresh = refresh,
            SendingMessage = "Queuing the run…",
        };
    }
}

/// <summary>The Deploy dialog's choices: the mode, the version or the branch (what the mode offers) and the parts.</summary>
public sealed class DeployForm : QueuedRunForm, IDisposable
{
    private readonly DeploySettings _deploy;
    private readonly IReadOnlyList<TargetDeployments> _targets;
    private readonly IReadOnlyList<DeployVersion> _versions;

    public DeployForm(
        ActiveConnection connection,
        TargetDeployments target,
        IReadOnlyList<TargetDeployments> targets,
        IReadOnlyList<DeployVersion> versions,
        Func<IItemOpener?> opener,
        Func<ActiveConnection?>? current = null,
        TimeProvider? time = null)
        : base(connection, target, opener, current)
    {
        _deploy = connection.Profile.Deployments?.Deploy ?? throw new InvalidOperationException("The profile has no deployments.deploy section.");
        _targets = targets ?? throw new ArgumentNullException(nameof(targets));
        _versions = versions ?? throw new ArgumentNullException(nameof(versions));
        PipelineText = PipelineName(_deploy.Pipeline, targets);
        var modes = DeploymentActionRules.Modes(_deploy, target.Target.Environment)
            .Select(m => new FormChoice(m.Name, ModeNote(m), m))
            .ToList();
        Mode = new FormChoiceGroup("mode", "Mode", modes, modes.FirstOrDefault(), Changed);
        var options = versions.Select(v => new FormChoice(v.Name, VersionNote(v), v)).ToList();
        Version = new FormChoiceGroup("version", "Version", options, options.FirstOrDefault(), Changed);
        Groups = [Mode, Version];

        // Every mode's patterns: the branches are read once, whichever of the modes is chosen.
        var offering = modes.Select(m => (DeployMode)m.Value).Where(m => m.OffersBranches).ToList();
        Source = new DeploySourceField(
            new DeployBranches(connection, _deploy.Pipeline),
            [.. offering.SelectMany(m => m.Branches ?? []).Distinct(StringComparer.Ordinal)],
            options,
            time ?? TimeProvider.System,
            Changed);
        Offered = offering.Count == 0 ? "version" : offering.Count == modes.Count && offering.All(m => !m.OffersVersions) ? "branch" : "version or branch";
        Changed();
    }

    /// <inheritdoc />
    public override int Pipeline => _deploy.Pipeline;

    /// <inheritdoc />
    public override string PipelineText { get; }

    public FormChoiceGroup Mode { get; }

    public FormChoiceGroup Version { get; }

    /// <summary>The branch, or the version or branch, of a mode that offers branches; hidden for the others.</summary>
    public DeploySourceField Source { get; }

    /// <inheritdoc />
    public override DeploySourceField? SourceField => Source;

    /// <summary>What the dialog's modes let the user pick, together: <c>version</c>, <c>branch</c> or <c>version or branch</c>.</summary>
    public string Offered { get; }

    private DeployMode? ChosenMode => Mode.Selected?.Value as DeployMode;

    private DeployVersion? ChosenVersion => ChosenMode switch
    {
        { OffersBranches: true } => Source.Version,
        { OffersVersions: true } => Version.Selected?.Value as DeployVersion,
        _ => null,
    };

    /// <summary>The branch chosen with its latest commit as last read, or null (a version, the mode's own ref, or not read yet).</summary>
    public DeployBranch? ChosenBranch => ChosenMode is { OffersBranches: true } ? Source.Branch : null;

    /// <summary>The environments the chosen mode deploys, with what each runs now.</summary>
    public override IReadOnlyList<DeployEnvironment> Environments => ChosenMode is { } mode
        ? DeploymentActionRules.EnvironmentsOf(mode, Target.Target.App, _targets, Connection.Profile)
        : [];

    private (string? RefName, IReadOnlyList<KeyValuePair<string, string>> Parameters, string? Problem) Run =>
        ChosenMode is { } mode
            ? DeploymentActionRules.DeployRun(mode, ChosenVersion, [.. Parts.Select(p => (p.Part, p.IsOn))], ChosenBranch?.Name)
            : (null, [], "Pick the mode.");

    /// <summary>
    /// The body sent: <see cref="PipelinesClient.RunBody"/> of the chosen ref and parameters, with the commit shown for a chosen
    /// branch; null while a choice is missing.
    /// </summary>
    public override RunPipelineParameters? Body => Run is { RefName: { } refName } run
        ? PipelinesClient.RunBody(refName, run.Parameters, version: ChosenBranch?.Commit)
        : null;

    /// <inheritdoc />
    protected override string MissingText => "(pick the choices above)";

    /// <inheritdoc />
    public override string Subject => $"{Target.Target.App} · {What} · {string.Join(", ", Environments.Select(e => e.Environment))}";

    private string What => ChosenVersion?.Name ?? ChosenBranch?.Label
        ?? (ChosenMode is { OffersBranches: false, OffersVersions: false } mode ? mode.Ref : "?");

    /// <inheritdoc />
    public override string? Problem => (ChosenMode is null ? null : Source.Problem)
        ?? Run.Problem
        ?? (Environments.Count == 0 ? "The chosen mode deploys no environment the profile lists." : null)
        ?? (ChosenMode is { } mode && DeploymentActionRules.DeploysNoPart(mode, [.. Parts.Select(p => (p.Part, p.IsOn))])
            ? "Tick at least one part to deploy: with none, the run would deploy nothing but still tag itself and may write work item fields."
            : null);

    // What is chosen against what an environment runs now, by the rule every way to production has; null for a mode's own ref,
    // which the profile chose.
    private RunDeployAge? AgeOn(DeployEnvironment environment) =>
        ChosenVersion is { } version ? DeployGuards.AgeOf(new RunSource(version.Name, version.Version, null), environment.Target)
        : ChosenBranch is { } branch ? DeployGuards.AgeOf(new RunSource(branch.Label, null, null, GitRefs.HeadsPrefix + branch.Name, branch.Commit), environment.Target)
        : null;

    /// <summary>The environments the chosen version is older than what they run now.</summary>
    private IReadOnlyList<DeployEnvironment> OlderOn => [.. Environments.Where(e => AgeOn(e) == RunDeployAge.Older)];

    /// <summary>
    /// The production environments a chosen branch goes to: whatever runs there, also the same commit, the environment's name
    /// is typed.
    /// </summary>
    private IReadOnlyList<DeployEnvironment> BranchToProduction =>
        ChosenBranch is null ? [] : [.. Environments.Where(e => e.IsProduction)];

    /// <summary>
    /// The production environments a chosen version cannot be compared on, and those where what runs is not known whatever is
    /// chosen, also a mode's own ref (<see cref="DeployGuards.AgeOf(RunSource, TargetDeployments, int?)"/>):
    /// whether that takes them back cannot be told, so the environment's name is typed there too.
    /// </summary>
    private IReadOnlyList<DeployEnvironment> NotComparedOn =>
        ChosenBranch is not null ? []
        : ChosenVersion is null ? [.. NotKnownOn]
        : [.. Environments.Where(e => e.IsProduction && AgeOn(e) == RunDeployAge.Unknown)];

    /// <inheritdoc />
    public override bool IsDestructive => OlderOn.Count > 0 || BranchToProduction.Count > 0 || NotComparedOn.Count > 0;

    // Every production environment it may take back, in the mode's order.
    private TypedNames? Production => TypedNames.For(Environments
        .Where(e => e.IsProduction && (ChosenBranch is not null || e.Target?.Current is null || AgeOn(e) is RunDeployAge.Older or RunDeployAge.Unknown))
        .Select(e => e.Environment));

    /// <inheritdoc />
    public override string? RequiredName => Production?.Text;

    /// <inheritdoc />
    public override string RequiredNameOf => Production?.Of ?? base.RequiredNameOf;

    /// <inheritdoc />
    public override string? Warning
    {
        get
        {
            var lines = new List<string>();
            foreach (var env in OlderOn)
            {
                lines.Add($"{What} is older than what {env.Environment} runs now ({env.Target!.Current!.Label}): this takes {env.Environment} back.");
            }

            foreach (var env in BranchToProduction)
            {
                lines.Add(AgeOn(env) == RunDeployAge.NotOlder
                    ? $"{env.Environment} is production. It runs this same commit of {ChosenBranch!.Name} already: {Now(env.Target)}."
                    : NotCompared(env, $"the branch {ChosenBranch!.Name}", "a branch has no version"));
            }

            foreach (var env in NotComparedOn)
            {
                lines.Add(NotCompared(env, What == "?" ? "what you pick" : What, env.Target?.Current?.Version is null ? "what runs there has no version"
                    : ChosenVersion!.Version is null ? $"{What} has no version number the profile's versioning reads"
                    : "the stages of another run there could not be read"));
            }

            lines.AddRange(QueuedAsWell);

            if (ChosenVersion?.Version is { } chosen
                && _versions.FirstOrDefault(v => v.Version is { } other && other.Line == chosen.Line && other > chosen) is { } newer)
            {
                lines.Add($"{What} is not the newest patch of {chosen.Line}: {newer.Name} is.");
            }

            return lines.Count == 0 ? null : string.Join("\n", lines);
        }
    }

    private static string NotCompared(DeployEnvironment environment, string what, string why) => environment.Target?.Current is null
        ? NotKnownLine(environment, what)
        : $"{environment.Environment} is production. It runs {Now(environment.Target)}, which {what} replaces. Whether that is older or newer cannot be told: {why}.";

    /// <inheritdoc />
    public override IReadOnlyList<string> Facts
    {
        get
        {
            var facts = new List<string>();
            foreach (var env in Environments)
            {
                var production = env.IsProduction ? " (production)" : string.Empty;
                facts.Add($"{env.Environment}{production}: {Now(env.Target)} → {What}");
            }

            if (ChosenBranch is { } branch)
            {
                facts.AddRange(BranchFacts(branch));
            }

            if (ParametersLine is { } parameters)
            {
                facts.Add(parameters);
            }

            var waiting = Environments.Where(e => e.Target?.Waiting.Count > 0).Select(e => e.Environment).ToList();
            facts.Add(waiting.Count > 0
                ? $"Approvals: {string.Join(" and ", waiting)} {(waiting.Count == 1 ? "asks" : "ask")} for one now on an earlier run; expect each stage's checks to ask again. Any approval shows on the Deployments page, under Waiting for you or Waiting for others."
                : "Approvals: each environment's checks decide whether its stage waits for one; the app cannot know in advance. Any approval shows on the Deployments page, under Waiting for you or Waiting for others.");
            facts.Add(RequesterLine);
            if (NotCountedNote is { } note)
            {
                facts.Insert(0, note);
            }

            return facts;
        }
    }

    // The commit in plain words: the title and author are Azure DevOps's text, shown as they are.
    private IEnumerable<string> BranchFacts(DeployBranch branch)
    {
        var by = branch.Author is { Length: > 0 } author ? $" by {author}" : string.Empty;
        var at = branch.At is { } time ? $", {PipelineRunRules.At(time)} ({Source.Ago(time)})" : string.Empty;
        yield return $"Latest commit of {branch.Name}: {branch.Title ?? "(its title could not be read)"} ({branch.ShortCommit}){by}{at}. This commit is what is deployed.";
        // The environments shown are the profile's: the branch's own YAML can have other stages.
        yield return "The run uses this branch's own pipeline file: its stages decide where it deploys.";
        if (Source.MovedFrom is { } before)
        {
            yield return $"{branch.Name} has moved since this dialog first read it, from {DeployBranch.ShortId(before)} to {branch.ShortCommit}.";
        }

        if (BranchToProduction.Count == 0 && Environments.Any(e => e.Target?.Current is not null && AgeOn(e) == RunDeployAge.Unknown))
        {
            yield return "Whether the branch is older or newer than what runs now cannot be told: a branch has no version.";
        }
    }

    /// <summary>
    /// The parameters sent besides the parts (which have their own boxes): each one whose value is not the pipeline's
    /// default as far as the profile knows it, compared exactly, and how many more are sent with the profile's default
    /// value; null when nothing but parts is sent.
    /// </summary>
    private string? ParametersLine
    {
        get
        {
            var defaults = Connection.Profile.Deployments?.DefaultsFor(_deploy.Pipeline);
            var sent = Run.Parameters
                .Where(p => !Parts.Any(part => string.Equals(part.Part.Parameter, p.Key, StringComparison.Ordinal)))
                .ToList();
            var named = sent
                .Where(p => defaults is null || !defaults.TryGetValue(p.Key, out var value) || !string.Equals(value, p.Value, StringComparison.Ordinal))
                .Select(p => $"{p.Key} = {(p.Value.Length == 0 ? "(empty)" : p.Value)}")
                .ToList();
            var same = sent.Count - named.Count;
            var count = same.ToString(CultureInfo.InvariantCulture);
            return (named.Count, same) switch
            {
                (0, 0) => null,
                (0, _) => $"Parameters sent: {count} with the profile's default {(same == 1 ? "value" : "values")}",
                (_, 0) => $"Parameters sent: {string.Join(", ", named)}",
                _ => $"Parameters sent: {string.Join(", ", named)}, and {count} more with the profile's default {(same == 1 ? "value" : "values")}",
            };
        }
    }

    /// <summary>
    /// Said first when the run as chosen would not count for the target the dialog was opened on (it meets none of its
    /// <c>when</c> alternatives, the deploy pipeline's defaults filling what it leaves out): the page would not show it
    /// there. Null when it counts, or before a run can be built.
    /// </summary>
    public string? NotCountedNote
    {
        get
        {
            var target = Target.Target;
            if (target.When is null || Run is not { RefName: not null } run)
            {
                return null;
            }

            var sent = run.Parameters.GroupBy(p => p.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);
            return DeploymentRules.MeetsWhen(target.When, sent, Connection.Profile.Deployments?.DefaultsFor(_deploy.Pipeline))
                ? null
                : $"This run would not count for {target.App} on {target.Environment}: it meets none of the target's conditions, so the Deployments page would not show it there.";
        }
    }

    /// <inheritdoc />
    protected override QueuedRun Queued
    {
        get
        {
            var (refName, parameters, _) = Run;
            return new QueuedRun(refName!, parameters, $"{What} to {string.Join(", ", Environments.Select(e => e.Environment))}", ChosenBranch?.Commit);
        }
    }

    /// <summary>
    /// A branch is read again just before its dry run, so what is checked and then deployed is its latest commit; a newer one
    /// than the list had is shown, with where the branch was before.
    /// </summary>
    protected override Task PrepareDryRunAsync(CancellationToken cancellationToken) => Source.RefreshAsync(cancellationToken);

    /// <summary>
    /// Before a branch is deployed, once more and from the body itself: the mode allows the branch, and the branch still is at
    /// the commit checked. Else nothing is sent. The request names the commit too; this read is what tells the user the branch
    /// moved.
    /// </summary>
    protected override async Task BeforeSendAsync(RunPipelineParameters body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        var self = body.Resources?.Repositories?.GetValueOrDefault(PipelinesClient.SelfRepository);
        if (ChosenMode is not { OffersBranches: true } mode || self?.RefName?.StartsWith(GitRefs.TagsPrefix, StringComparison.Ordinal) == true)
        {
            return;
        }

        if (self?.RefName?.StartsWith(GitRefs.HeadsPrefix, StringComparison.Ordinal) != true || self.Version is not { } commit)
        {
            throw NotSent("the request names no branch and commit.");
        }

        var branch = GitRefs.Branch(self.RefName)!;
        if (!mode.AllowsBranch(branch))
        {
            throw NotSent(DeploymentActionRules.NotAllowed(mode, branch));
        }

        string? latest;
        try
        {
            latest = await Source.CommitNowAsync(branch, cancellationToken);
        }
        catch (AdoApiException ex)
        {
            throw NotSent($"{branch} could not be read again just before the send. {ex.Message}");
        }
        catch (OperationCanceledException)
        {
            throw NotSent("it was cancelled first.");
        }

        if (latest is null)
        {
            throw NotSent($"there is no branch {branch} any more.");
        }

        if (!string.Equals(latest, commit, StringComparison.OrdinalIgnoreCase))
        {
            throw NotSent($"{branch} has moved since the dry run, from {DeployBranch.ShortId(commit)} to {DeployBranch.ShortId(latest)}. Start Deploy again to see the new commit and check it.");
        }
    }

    /// <summary>The dialog was closed: the branches' reads under way stop.</summary>
    public void Dispose() => Source.Dispose();

    /// <inheritdoc />
    public override async Task WhenCheckedAsync()
    {
        await Source.WhenLoadedAsync();
        await base.WhenCheckedAsync();
    }

    /// <summary>
    /// As every deployment form's, and for a mode that offers branches <c>branch:&lt;name&gt;</c> (or <c>version:&lt;tag&gt;</c>)
    /// and <c>find-branch:&lt;text&gt;</c>, which opens the list with that text typed.
    /// </summary>
    public override bool Fill(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (ChosenMode is { OffersBranches: true } mode && name.IndexOf(':', StringComparison.Ordinal) is > 0 and var colon)
        {
            var value = name[(colon + 1)..].Trim();
            switch (name[..colon].Trim().ToUpperInvariant())
            {
                case "BRANCH":
                    Source.PutBranch(value);
                    return true;
                case "VERSION" when mode.OffersVersions:
                    Source.PutVersion(value);
                    return true;
                case "FIND-BRANCH":
                    Source.Text = value;
                    Source.IsDropDownOpen = true;
                    Source.Query = value;
                    return true;
            }
        }

        return base.Fill(name);
    }

    // The ticks the user set, by parameter: only these carry across changes of mode (also through a mode that does not
    // show the part). An untouched part always starts at the chosen mode's own default.
    private readonly Dictionary<string, bool> _ticks = new(StringComparer.Ordinal);
    private DeployMode? _partsOf;
    private bool _partsBuilt;

    // The chosen mode's parts (its own, else the deploy's), each at the user's tick or the mode's default.
    private void BuildParts()
    {
        var mode = ChosenMode;
        if (_partsBuilt && ReferenceEquals(mode, _partsOf))
        {
            return;
        }

        _partsOf = mode;
        _partsBuilt = true;
        var parts = mode is null ? _deploy.Parts ?? [] : _deploy.PartsOf(mode);
        Parts = [.. parts.Select(p =>
        {
            FormPart? made = null;
            made = new FormPart(
                p,
                _ticks.TryGetValue(p.Parameter, out var ticked) ? ticked : DeploymentActionRules.PartDefault(p, Target.Target, mode),
                () => Ticked(made!));
            return made;
        })];
    }

    // The user ticked or unticked a part: kept for the other modes, then everything that follows from it.
    private void Ticked(FormPart part)
    {
        _ticks[part.Part.Parameter] = part.IsOn;
        Changed();
    }

    private void Changed()
    {
        BuildParts();
        Version.IsVisible = ChosenMode is { OffersVersions: true, OffersBranches: false };
        Source.Show(ChosenMode);
        OnPropertyChanged(nameof(Environments));
        OnPropertyChanged(nameof(Facts));
        OnPropertyChanged(nameof(Body));
        OnPropertyChanged(nameof(Subject));
        ChoicesChanged();
    }

    private static string ModeNote(DeployMode mode)
    {
        var refText = (mode.OffersVersions, mode.OffersBranches) switch
        {
            (true, false) => "a version tag",
            (true, true) => "a version tag or a branch",
            (false, true) => "a branch",
            _ => mode.Ref,
        };
        var environments = mode.Environments is { } names ? string.Join(", ", names) : "every environment";
        return $"{refText} → {environments}";
    }

    private string? VersionNote(DeployVersion version)
    {
        var on = _targets.Where(t => string.Equals(t.Target.App, Target.Target.App, StringComparison.OrdinalIgnoreCase)
                && string.Equals(t.Current?.Label, version.Name, StringComparison.Ordinal))
            .Select(t => t.Target.Environment)
            .ToList();
        return on.Count > 0 ? $"now on {string.Join(", ", on)}" : null;
    }
}

/// <summary>
/// The Deploy dialog of an app with its own pipeline (<c>deployments.appDeploys</c>): no mode, version or parts to choose.
/// It queues the pipeline as it is (<see cref="PipelinesClient.PlainRunBody"/>: no ref, no template parameters) and says
/// so; the dry run, the production rules (Enter never confirms when an environment it deploys is production) and the
/// request shown are those of every Deploy. There is no version to compare; what production runs not being known takes its name.
/// </summary>
public sealed class AppDeployForm : QueuedRunForm
{
    private readonly AppDeploySettings _app;
    private readonly IReadOnlyList<TargetDeployments> _targets;

    public AppDeployForm(
        ActiveConnection connection,
        TargetDeployments target,
        AppDeploySettings app,
        IReadOnlyList<TargetDeployments> targets,
        Func<IItemOpener?> opener,
        Func<ActiveConnection?>? current = null)
        : base(connection, target, opener, current)
    {
        _app = app ?? throw new ArgumentNullException(nameof(app));
        _targets = targets ?? throw new ArgumentNullException(nameof(targets));
        PipelineText = PipelineName(app.Pipeline, targets);
    }

    /// <inheritdoc />
    public override string PipelineText { get; }

    /// <inheritdoc />
    public override int Pipeline => _app.Pipeline;

    /// <summary>The environments a run of the app's pipeline deploys (the entry's, else every one), with what each runs now.</summary>
    public override IReadOnlyList<DeployEnvironment> Environments =>
        DeploymentActionRules.EnvironmentsOf(_app, _targets, Connection.Profile);

    /// <summary>The body sent: <c>{}</c> (<see cref="PipelinesClient.PlainRunBody"/>).</summary>
    public override RunPipelineParameters Body { get; } = PipelinesClient.PlainRunBody();

    /// <inheritdoc />
    protected override string MissingText => string.Empty;

    /// <inheritdoc />
    public override string Subject => $"{Target.Target.App} · {PipelineText} as it is · {string.Join(", ", Environments.Select(e => e.Environment))}";

    /// <inheritdoc />
    public override string? Problem => Environments.Count == 0 ? "The app's own pipeline deploys no environment the profile lists." : null;

    private TypedNames? Production => TypedNames.For(NotKnownOn.Select(e => e.Environment));

    /// <inheritdoc />
    public override bool IsDestructive => Production is not null;

    /// <inheritdoc />
    public override string? RequiredName => Production?.Text;

    /// <inheritdoc />
    public override string RequiredNameOf => Production?.Of ?? base.RequiredNameOf;

    /// <inheritdoc />
    public override string? Warning =>
        NotKnownOn.Select(e => NotKnownLine(e, "what the pipeline's default branch has")).Concat(QueuedAsWell).ToList() is { Count: > 0 } lines
            ? string.Join("\n", lines)
            : null;

    /// <inheritdoc />
    public override IReadOnlyList<string> Facts
    {
        get
        {
            var facts = new List<string>
            {
                $"Queues {PipelineText} as it is: no ref, so Azure DevOps runs the pipeline's default branch, and no parameters, so each takes its default. The pipeline decides what it builds and deploys; the app cannot say which version that is.",
            };
            foreach (var env in Environments)
            {
                var production = env.IsProduction ? " (production)" : string.Empty;
                facts.Add($"{env.Environment}{production}: {Now(env.Target)} → what the pipeline's default branch has now");
            }

            facts.Add("Approvals: each environment's checks decide whether its stage waits for one; the app cannot know in advance. Any approval shows on the Deployments page, under Waiting for you or Waiting for others.");
            facts.Add(RequesterLine);
            return facts;
        }
    }

    /// <summary>No ref is sent: the pipeline's default branch, whatever that is.</summary>
    protected override QueuedRun Queued =>
        new("default branch", [], $"{Target.Target.App} to {string.Join(", ", Environments.Select(e => e.Environment))}");
}
