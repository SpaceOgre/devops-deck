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
    private readonly Func<ActiveConnection?> _current;

    /// <param name="connection">The connection the dialog was opened with.</param>
    /// <param name="target">The target it was opened on.</param>
    /// <param name="opener">Opens the run beside.</param>
    /// <param name="current">The connection as it is now (a profile applied meanwhile replaces it): it is sent only while it
    /// still is <paramref name="connection"/>. Null: it never changes.</param>
    protected DeploymentForm(ActiveConnection connection, TargetDeployments target, Func<IItemOpener?> opener, Func<ActiveConnection?>? current)
    {
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        Target = target ?? throw new ArgumentNullException(nameof(target));
        Opener = opener ?? throw new ArgumentNullException(nameof(opener));
        _current = current ?? (() => connection);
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

    /// <summary>The deployment as chosen now, worked out anew each time: everything the dialog says and checks of it.</summary>
    public abstract DeploymentPlan Plan { get; }

    /// <summary>What the choices do, line by line: what each environment runs now and gets, approvals, who requests it.</summary>
    public IReadOnlyList<string> Facts => Plan.Facts;

    /// <inheritdoc />
    public sealed override string Subject => Plan.Subject;

    /// <inheritdoc />
    public override string? Problem => Plan.Problem;

    /// <inheritdoc />
    public sealed override string? Warning => Plan.Warning;

    /// <inheritdoc />
    public sealed override bool IsDestructive => Plan.IsDestructive;

    /// <summary>Enter never sends what deploys production, or may.</summary>
    public sealed override bool ConfirmsOnEnter => !Plan.IsOnProduction;

    /// <inheritdoc />
    public sealed override string? RequiredName => Plan.Names?.Text;

    /// <inheritdoc />
    public sealed override string RequiredNameOf => Plan.Names?.Of ?? base.RequiredNameOf;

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
    /// Sends the form's one write. A failure is told by what it means (<see cref="SendFailure"/>): nothing was started, or it
    /// may have.
    /// </summary>
    /// <param name="plan">What is sent.</param>
    /// <param name="send">The write.</param>
    protected async Task SendWriteAsync(DeploymentPlan plan, Func<Task> send)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(send);
        try
        {
            await send();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw SendFailure.Of(ex, plan) switch
            {
                NothingStarted nothing => new ActionFailedException(nothing.Message, ex),
                MayHaveStarted unclear => Unclear(unclear, ex),
            };
        }
    }

    /// <summary>A failure after which it may have started: the dry run counts no more, and the lists are read again at once.</summary>
    protected ActionFailedException Unclear(MayHaveStarted unclear, Exception? inner)
    {
        ArgumentNullException.ThrowIfNull(unclear);
        RequireDryRunAgain();
        return inner is null ? new ActionFailedException(unclear.Message) { ReadAgain = true } : new ActionFailedException(unclear.Message, inner) { ReadAgain = true };
    }

    /// <summary>The last look before the send (<see cref="DeployLastLook"/>): when it finds anything, nothing is sent, and it is said what changed.</summary>
    /// <param name="plan">What was shown.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    protected async Task LookAgainAsync(DeploymentPlan plan, CancellationToken cancellationToken)
    {
        var changed = await DeployLastLook.RunAsync(plan, new Reads(this), cancellationToken) switch
        {
            NothingChanged => null,
            SomethingChanged something => something.Message,
        };
        if (changed is not null)
        {
            RequireDryRunAgain();
            throw new ActionNotSentException(changed);
        }
    }

    /// <summary>A branch's latest commit now, for a form that deploys one.</summary>
    protected virtual Task<BranchAgain> ReadBranchAsync(string branch, CancellationToken cancellationToken) =>
        Task.FromResult<BranchAgain>(new BranchNotRead("This dialog reads no branch."));

    private sealed class Reads(DeploymentForm form) : IDeploymentReads
    {
        public ActiveConnection? Connection => form._current();

        public Task<TargetsAgain> TargetsAsync(bool readNow, CancellationToken cancellationToken) => form.ReadTargetsAsync(readNow, cancellationToken);

        public Task<BranchAgain> BranchAsync(string branch, CancellationToken cancellationToken) => form.ReadBranchAsync(branch, cancellationToken);

        // The dialog gives its versions no commit, so it is not asked.
        public Task<TagAgain> TagAsync(string tag, CancellationToken cancellationToken) =>
            Task.FromResult<TagAgain>(new TagNotRead("This dialog reads no tag."));

        public async Task<RunAgain> RunAsync(int run, CancellationToken cancellationToken)
        {
            try
            {
                return await LoadDeployments.RunAgainAsync(form.Connection, run, cancellationToken) is { } read ? new RunAt(read) : new RunGone();
            }
            catch (AdoApiException ex)
            {
                return new RunNotRead(ex.Message);
            }
        }
    }

    private async Task<TargetsAgain> ReadTargetsAsync(bool readNow, CancellationToken cancellationToken) =>
        DeploymentLists.Peek(Connection) is not { } lists ? new TargetsNotRead("The deploy targets are not shown any more.")
        : await lists.ReadLatelyAsync(readNow, cancellationToken) is { } problem ? new TargetsNotRead(problem)
        : new TargetsRead(lists.Targets);

    protected static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);
}
