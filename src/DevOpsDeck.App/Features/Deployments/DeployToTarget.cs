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
        var modes = DeploymentActionRules.Modes(_deploy, target.Target.Environment)
            .Select(m => new FormChoice(m.Name, DeploymentActionRules.ModeNote(m), m))
            .ToList();
        Mode = new FormChoiceGroup("mode", "Mode", modes, modes.FirstOrDefault(), Changed);
        var options = versions.Select(v => new FormChoice(v.Name, DeploymentActionRules.VersionNote(v, target.Target.App, targets), v)).ToList();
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

    /// <inheritdoc />
    public override DeployPlan Plan => new(Connection, Target, _targets, _versions, ChosenMode, Choice, [.. Parts.Select(p => (p.Part, p.IsOn))]);

    private DeployChoice Choice =>
        ChosenVersion is { } version ? new DeployChoice.OfVersion(version)
        : ChosenBranch is { } branch ? new DeployChoice.OfBranch(branch, branch.At is { } at ? Source.Ago(at) : null, Source.MovedFrom)
        : new DeployChoice.None();

    /// <inheritdoc />
    protected override string MissingText => "(pick the choices above)";

    /// <inheritdoc />
    public override string? Problem => (ChosenMode is null ? null : Source.Problem) ?? base.Problem;

    /// <summary>That the run as chosen would not count for the target (<see cref="DeployPlan.NotCountedNote"/>), or null.</summary>
    public string? NotCountedNote => Plan.NotCountedNote;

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
    protected override async Task<LastLook> LookAtSourceAsync(RunPipelineParameters body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        var self = body.Resources?.Repositories?.GetValueOrDefault(PipelinesClient.SelfRepository);
        if (ChosenMode is not { OffersBranches: true } mode || self?.RefName?.StartsWith(GitRefs.TagsPrefix, StringComparison.Ordinal) == true)
        {
            return new NothingChanged();
        }

        if (self?.RefName?.StartsWith(GitRefs.HeadsPrefix, StringComparison.Ordinal) != true || self.Version is not { } commit)
        {
            return SomethingChanged.Because("the request names no branch and commit.");
        }

        var branch = GitRefs.Branch(self.RefName)!;
        if (!mode.AllowsBranch(branch))
        {
            return SomethingChanged.Because(DeploymentActionRules.NotAllowed(mode, branch));
        }

        string? latest;
        try
        {
            latest = await Source.CommitNowAsync(branch, cancellationToken);
        }
        catch (AdoApiException ex)
        {
            return SomethingChanged.Because($"{branch} could not be read again just before the send. {ex.Message}");
        }
        catch (OperationCanceledException)
        {
            return SomethingChanged.Because("it was cancelled first.");
        }

        if (latest is null)
        {
            return SomethingChanged.Because($"there is no branch {branch} any more.");
        }

        if (!string.Equals(latest, commit, StringComparison.OrdinalIgnoreCase))
        {
            return SomethingChanged.Because($"{branch} has moved since the dry run, from {DeployBranch.ShortId(commit)} to {DeployBranch.ShortId(latest)}. Start Deploy again to see the new commit and check it.");
        }

        return new NothingChanged();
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
        Parts = [.. DeploymentActionRules.PartsOf(_deploy, mode, Target.Target, _ticks).Select(p =>
        {
            FormPart? made = null;
            made = new FormPart(p.Part, p.IsOn, () => Ticked(made!));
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
    }

    /// <inheritdoc />
    public override AppDeployPlan Plan => new(Connection, Target, _app, _targets);

    /// <inheritdoc />
    protected override string MissingText => string.Empty;
}
