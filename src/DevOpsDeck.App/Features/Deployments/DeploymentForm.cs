using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>One option of a <see cref="FormChoiceGroup"/>: a mode, a version, a run.</summary>
/// <param name="Label">What it is: <c>v2.8.0</c>, <c>Release</c>, <c>v2.7.0 · run 9109</c>.</param>
/// <param name="Note">What to know about it (<c>now on Prod</c>), or null.</param>
/// <param name="Value">The value it stands for (a <see cref="DeployMode"/>, a <see cref="DeployVersion"/>, a run).</param>
/// <param name="Key">What <c>--action</c> names it by besides its label (a run's id), or null.</param>
public sealed record FormChoice(string Label, string? Note, object Value, string? Key = null)
{
    /// <summary>The option as the list shows it.</summary>
    public string Text => Note is null ? Label : $"{Label}  ·  {Note}";

    /// <summary>The same: a control that names an option by this (its accessible name) reads it, never the value it stands for.</summary>
    public override string ToString() => Text;

    /// <summary>Whether <paramref name="name"/> names it: its label or its key, ignoring case.</summary>
    public bool Is(string name) =>
        string.Equals(Label, name, StringComparison.OrdinalIgnoreCase) || string.Equals(Key, name, StringComparison.OrdinalIgnoreCase);
}

/// <summary>A choice of one option in a deployment form (a short list: a <c>ComboBox</c>).</summary>
public sealed partial class FormChoiceGroup : ObservableObject
{
    private readonly Action _changed;

    /// <param name="name">Its name for <c>--action</c> (<c>version</c>: <c>version:v2.7.0</c>).</param>
    /// <param name="label">Its label in the dialog.</param>
    /// <param name="options">The options, in the order shown.</param>
    /// <param name="selected">The option chosen at first, or null for none (Roll back has no default).</param>
    /// <param name="changed">Called after the choice changed.</param>
    public FormChoiceGroup(string name, string label, IReadOnlyList<FormChoice> options, FormChoice? selected, Action changed)
    {
        Name = name;
        Label = label;
        Options = options;
        _changed = changed;
        Selected = selected;
        _started = true;
    }

    private readonly bool _started;

    public string Name { get; }

    public string Label { get; }

    public IReadOnlyList<FormChoice> Options { get; }

    /// <summary>Shown only when it applies (the version, for a mode that deploys a tag).</summary>
    [ObservableProperty]
    public partial bool IsVisible { get; set; } = true;

    [ObservableProperty]
    public partial FormChoice? Selected { get; set; }

    /// <summary>The placeholder while nothing is chosen.</summary>
    public string Placeholder => $"Pick {Label.ToLowerInvariant()}";

    partial void OnSelectedChanged(FormChoice? value)
    {
        if (_started)
        {
            _changed();
        }
    }
}

/// <summary>A part of a deploy that can be switched on or off (a checkbox): a boolean parameter of the profile.</summary>
public sealed partial class FormPart : ObservableObject
{
    private readonly Action _changed;

    public FormPart(DeployPart part, bool isOn, Action changed)
    {
        Part = part;
        _changed = changed;
        IsOn = isOn;
        _started = true;
    }

    private readonly bool _started;

    public DeployPart Part { get; }

    /// <summary>The part in words, with its parameter: <c>API (deployApi)</c>.</summary>
    public string Label => Part.Label is { } label ? $"{label} ({Part.Parameter})" : Part.Parameter;

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    partial void OnIsOnChanged(bool value)
    {
        if (_started)
        {
            _changed();
        }
    }
}

/// <summary>
/// What the three deployment forms share (Deploy, Redeploy, Roll back): their choices (<see cref="Groups"/>, <see cref="Parts"/>),
/// the lines that say what happens (<see cref="Facts"/>), filling them by name for <c>--action</c>, and the toast's "open the run
/// beside" once sent. The view (<c>DeploymentFormView</c>) draws any of them.
/// </summary>
public abstract class DeploymentForm : ActionForm
{
    protected DeploymentForm(ActiveConnection connection, TargetDeployments target, Func<IItemOpener?> opener)
    {
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        Target = target ?? throw new ArgumentNullException(nameof(target));
        Opener = opener ?? throw new ArgumentNullException(nameof(opener));
    }

    protected ActiveConnection Connection { get; }

    /// <summary>The target the dialog was started from.</summary>
    public TargetDeployments Target { get; }

    protected Func<IItemOpener?> Opener { get; }

    /// <summary>The choices, in the order shown.</summary>
    public IReadOnlyList<FormChoiceGroup> Groups { get; protected init; } = [];

    /// <summary>Deploy's branch field, or null for the forms without one.</summary>
    public virtual DeploySourceField? SourceField => null;

    /// <summary>The parts, as checkboxes; empty for none. Deploy's follow the mode chosen (a mode may have its own).</summary>
    public IReadOnlyList<FormPart> Parts
    {
        get;
        protected set
        {
            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasParts));
        }
    } = [];

    public bool HasParts => Parts.Count > 0;

    /// <summary>The parts' heading.</summary>
    public virtual string PartsLabel => "Parts";

    /// <summary>What the choices do, line by line: what each environment runs now and gets, approvals, who requests it.</summary>
    public abstract IReadOnlyList<string> Facts { get; }

    /// <summary>Whether the target's environment is production.</summary>
    public bool IsProduction => Connection.Profile.IsProduction(Target.Target.Environment);

    /// <summary>Who Azure DevOps records as requesting it: the token's user.</summary>
    protected string RequesterLine =>
        $"Azure DevOps records it as requested by {Connection.UserName ?? "the token's user"} (the token's user).";

    /// <inheritdoc />
    public override bool Fill(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var colon = name.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0)
        {
            return false;
        }

        var (what, value) = (name[..colon].Trim(), name[(colon + 1)..].Trim());
        if (string.Equals(what, "part", StringComparison.OrdinalIgnoreCase))
        {
            var equals = value.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                return false;
            }

            var part = Parts.FirstOrDefault(p => string.Equals(p.Part.Parameter, value[..equals].Trim(), StringComparison.OrdinalIgnoreCase));
            var on = value[(equals + 1)..].Trim().ToUpperInvariant() switch
            {
                "ON" or "TRUE" => true,
                "OFF" or "FALSE" => (bool?)false,
                _ => null,
            };
            if (part is null || on is null)
            {
                return false;
            }

            part.IsOn = on.Value;
            return true;
        }

        var group = Groups.FirstOrDefault(g => g.IsVisible && string.Equals(g.Name, what, StringComparison.OrdinalIgnoreCase));
        var option = group?.Options.FirstOrDefault(o => o.Is(value));
        if (group is null || option is null)
        {
            return false;
        }

        group.Selected = option;
        return true;
    }

    /// <summary>After a send that started or reran a run: the toast's button opens it beside.</summary>
    protected void OfferRun(int runId) =>
        FollowUp = new ActionFollowUp($"Open run {Number(runId)} beside", () => Opener()?.OpenBeside(PipelineRunItemTab.RefOf(runId, Connection.ProjectId)));

    /// <summary>
    /// Sends the form's one write. When Azure DevOps refused it or asked to sign in, nothing was started, and that is said.
    /// Any other failure (no answer, a timeout, a 5xx, an answer that could not be read, a cancel) may have started it: the
    /// toast says so and to look before sending again, a passed dry run no longer counts, and the lists are read again at
    /// once. Nothing is shown as queued then: nothing is known.
    /// </summary>
    /// <param name="send">The write.</param>
    /// <param name="unknown">What is not known, up to the reason: <c>It is not known whether orders-api Deploy started a run</c>.</param>
    /// <param name="look">Where to look before sending again.</param>
    protected async Task SendWriteAsync(Func<Task> send, string unknown, string look)
    {
        ArgumentNullException.ThrowIfNull(send);
        try
        {
            await send();
        }
        catch (AdoApiException ex) when (!ex.WriteMayHaveArrived)
        {
            throw new ActionFailedException($"Nothing was started. {ex.Message}", ex);
        }
        catch (AdoApiException ex)
        {
            throw MayHaveStarted(unknown, RunPipelineRules.WhyNotKnown(ex), look, ex);
        }
        catch (OperationCanceledException ex)
        {
            throw MayHaveStarted(unknown, "the answer was not read to its end", look, ex);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw MayHaveStarted(unknown, $"the request failed unexpectedly ({ex.GetType().Name})", look, ex);
        }
    }

    /// <summary>A failure after which it may have started: the dry run counts no more, and the lists are read again.</summary>
    protected ActionFailedException MayHaveStarted(string unknown, string why, string look, Exception? inner)
    {
        RequireDryRunAgain();
        var message = $"{unknown}: {why}. It may have started. {look}";
        return inner is null ? new ActionFailedException(message) { ReadAgain = true } : new ActionFailedException(message, inner) { ReadAgain = true };
    }

    /// <summary>
    /// Just before the send: what each of <paramref name="shown"/> runs, what is on its way there, and the runs whose stages
    /// could not be read, are still what the dialog said, by targets read now for production (<paramref name="isProduction"/>), else at most a minute ago. Else
    /// nothing is sent, and it is said what changed.
    /// </summary>
    protected async Task RequireSameRunningAsync(IEnumerable<TargetDeployments?> shown, bool isProduction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(shown);
        var lists = DeploymentLists.Peek(Connection);
        var problem = lists is null ? "The deploy targets are not shown any more." : await lists.ReadLatelyAsync(isProduction, cancellationToken);
        var changed = problem is null
            ? shown.OfType<TargetDeployments>()
                .SelectMany(t => Changes(t, lists!.Target(t.Key)))
                .ToList()
            : [];
        if (problem is null && changed.Count == 0)
        {
            return;
        }

        RequireDryRunAgain();
        throw new ActionNotSentException(problem is null
            ? $"Nothing was sent: {string.Join("; ", changed)}. Start it again to check it against that."
            : $"Nothing was sent: what runs there now could not be compared again: {problem}");
    }

    /// <summary>The pipeline's name as the runs read name it, else <c>pipeline 51</c>.</summary>
    protected static string PipelineName(int pipeline, IEnumerable<TargetDeployments> targets) =>
        targets.SelectMany(t => t.Deployments).FirstOrDefault(d => d.PipelineId == pipeline)?.PipelineName
            ?? $"pipeline {Number(pipeline)}";

    // What a target runs, and the runs on their way to it, against what the dialog said.
    internal static IEnumerable<string> Changes(TargetDeployments before, TargetDeployments? now)
    {
        var target = DeploymentPresenter.KeyText(before.Key);
        if (before.Current?.RunId != now?.Current?.RunId)
        {
            yield return now?.Current is null ? $"what {target} runs now is {Now(now)}, and was {Now(before)}"
                : before.Current is null ? $"{target} runs {Now(now)} now, which was {Now(before)}"
                : $"{target} runs {Now(now)} now, not {Now(before)}";
        }
        else if (now?.Current is null && Now(now) != Now(before))
        {
            yield return $"what {target} runs now is still not known, but for another reason: it is {Now(now)}, and was {Now(before)}";
        }

        var incoming = now?.Incoming ?? [];
        foreach (var added in incoming.Where(d => before.Incoming.All(b => b.RunId != d.RunId)))
        {
            yield return added.MayGoTo is null
                ? $"{target} has {InFlight(added)} since"
                : $"{added.Label} (run {Number(added.RunId)}) may go to {target} since";
        }

        // One that cannot be read may have deployed something newer: what was compared does not hold any more.
        var unread = now?.UnknownRuns ?? [];
        foreach (var run in unread.Where(r => before.UnknownRuns.All(b => b.RunId != r.RunId)))
        {
            yield return $"whether run {Number(run.RunId)} {(run.IsFinished ? "deployed" : "deploys")} {target} is not known, its stages could not be read";
        }

        foreach (var gone in before.Incoming.Where(b =>
            b.RunId != now?.Current?.RunId && incoming.All(d => d.RunId != b.RunId) && unread.All(r => r.RunId != b.RunId)))
        {
            yield return gone.MayGoTo is null
                ? $"{gone.Label} (run {Number(gone.RunId)}) is not on its way to {target} any more"
                : $"{gone.Label} (run {Number(gone.RunId)}) does not go to {target} any more";
        }
    }

    /// <summary>
    /// What an environment's target runs now: <c>v2.7.1 (run 9119)</c>, or <c>not known</c> (no success among the runs read),
    /// with what it ran before runs were missed.
    /// </summary>
    internal static string Now(TargetDeployments? target) =>
        DeploymentPresenter.NowText(target);

    /// <summary>
    /// What waits or runs on an environment already, in a sentence's start: <c>Test has v2.8.0 waiting for approval (run
    /// 9131) already</c>, or for a run that only may go there <c>v2.8.0 (run 9131) may go to Test</c>; null for nothing.
    /// </summary>
    protected static string? InFlight(DeployEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var incoming = environment.Target?.Incoming ?? [];
        return incoming.FirstOrDefault(d => d.MayGoTo is null) is { } sure
            ? $"{environment.Environment} has {InFlight(sure)} already"
            : incoming is [var unsure, ..] ? $"{unsure.Label} (run {Number(unsure.RunId)}) {DeploymentPresenter.InFlightText(unsure)}" : null;
    }

    /// <summary>A deployment on its way: <c>v2.8.0 waiting for approval (run 9131)</c>.</summary>
    internal static string InFlight(Deployment deployment) => DeploymentPresenter.InFlightRun(deployment);

    /// <summary>
    /// The runs of an environment's target whose stages could not be read: <c>Whether run 9131 deploys Test is not known (its
    /// stages could not be read)</c>, and <c>deployed</c> for those that have finished; null for none.
    /// </summary>
    protected static string? NotKnown(DeployEnvironment environment, bool finished)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var runs = (environment.Target?.UnknownRuns ?? []).Where(r => r.IsFinished == finished).ToList();
        return runs.Count > 0
            ? $"Whether {(runs.Count == 1 ? "run" : "runs")} {WordText.Join([.. runs.Select(r => Number(r.RunId))])} {(finished ? "deployed" : runs.Count == 1 ? "deploys" : "deploy")} {environment.Environment} is not known ({(runs.Count == 1 ? "its" : "their")} stages could not be read)"
            : null;
    }

    protected static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);
}
