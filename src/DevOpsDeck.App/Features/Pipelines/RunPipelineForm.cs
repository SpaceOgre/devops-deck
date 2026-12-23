using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The branch of a Run new dialog (a <see cref="ComboField"/> in the view): the text is the branch or tag (typed, or put
/// there by a pick), the list offers the refs the app already knows and filters by what is typed, and a ref the list does
/// not hold is a warning, never a block (the dry run says whether it exists).
/// </summary>
public sealed partial class RunBranchField : ObservableObject
{
    private readonly IReadOnlyList<string> _known;
    private readonly Action _changed;

    public RunBranchField(string start, IReadOnlyList<string> known, Action changed)
    {
        _known = known ?? throw new ArgumentNullException(nameof(known));
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        Text = start ?? string.Empty;
        Refilter();
    }

    /// <summary>The branch or tag: <c>main</c>, <c>release/2.8</c>, <c>refs/tags/v2.8.0</c>.</summary>
    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    /// <summary>What is typed while the list is open (empty: every option); the control sets it.</summary>
    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsDropDownOpen { get; set; }

    /// <summary>The known refs that match <see cref="Query"/>.</summary>
    public ObservableCollection<PickOption> Matches { get; } = [];

    /// <summary>The refs offered, in order.</summary>
    public IReadOnlyList<string> Known => _known;

    /// <summary>
    /// Said under the field: a tag's name typed without <c>refs/tags/</c> (as typed it is a branch of that name), or a ref
    /// the app has not seen (the dry run checks it); never a block.
    /// </summary>
    public string? Warning
    {
        get
        {
            var text = Text.Trim();
            if (RunPipelineRules.RefName(text) is not { } typed)
            {
                return null;
            }

            if (!text.StartsWith("refs/", StringComparison.Ordinal)
                && _known.Any(k => string.Equals(k, GitRefs.TagsPrefix + text, StringComparison.Ordinal)))
            {
                return $"{text} is a tag: type {GitRefs.TagsPrefix}{text} to run at it. As typed it is the branch {typed}.";
            }

            return _known.Count > 0 && !_known.Any(k => string.Equals(RunPipelineRules.RefName(k), typed, StringComparison.Ordinal))
                ? "Not a branch or tag seen in the runs the app holds; the dry run checks that it exists."
                : null;
        }
    }

    /// <summary>The field's quiet line: where its refs come from, and how to give a tag.</summary>
    public string Note => (_known.Count == 0
        ? "Type a branch or tag: the app holds no runs to suggest one from."
        : "Suggested: the pipeline's default branch and the branches of the runs the app holds.")
        + $" A name is a branch; for a tag type {GitRefs.TagsPrefix}<name>.";

    partial void OnTextChanged(string value)
    {
        OnPropertyChanged(nameof(Warning));
        _changed();
    }

    partial void OnQueryChanged(string value) => Refilter();

    private void Refilter()
    {
        Matches.Clear();
        foreach (var branch in _known.Where(k => Query.Length == 0 || k.Contains(Query.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            Matches.Add(new PickOption(branch, branch));
        }
    }
}

/// <summary>A variable that may be set at queue time: its name, the pipeline's value, and the value typed.</summary>
public sealed partial class RunVariableField : ObservableObject
{
    private readonly Action _changed;
    private readonly bool _started;

    public RunVariableField(string name, string defaultValue, Action changed)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Default = defaultValue ?? string.Empty;
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        Value = Default;
        _started = true;
    }

    public string Name { get; }

    /// <summary>The pipeline's value, as Definitions - Get gave it.</summary>
    public string Default { get; }

    /// <summary>The value typed; sent only when it differs from <see cref="Default"/>.</summary>
    [ObservableProperty]
    public partial string Value { get; set; } = string.Empty;

    /// <summary>Whether it is sent: the value differs from the pipeline's.</summary>
    public bool IsChanged => !string.Equals(Value, Default, StringComparison.Ordinal);

    /// <summary>The field's quiet line: the pipeline's value while changed.</summary>
    public string? ChangedNote => IsChanged ? $"Sent: the pipeline's value is \"{Default}\"." : null;

    partial void OnValueChanged(string value)
    {
        OnPropertyChanged(nameof(IsChanged));
        OnPropertyChanged(nameof(ChangedNote));
        if (_started)
        {
            _changed();
        }
    }
}

/// <summary>
/// Run new: queues a run of one pipeline (Runs - Run Pipeline, <c>POST {project}/_apis/pipelines/{id}/runs</c>) at the
/// branch or tag typed, with the queue-time variables changed (and only those). Template parameters keep their defaults
/// (no documented read gives them), which the dialog says beside Open in browser. A dry run of exactly the body shown
/// (<c>"previewRun": true</c>) must pass before Confirm enables; never by one keypress.
/// </summary>
public sealed partial class RunPipelineForm : ActionForm
{
    private readonly ActiveConnection _connection;
    private readonly Func<ActiveConnection?> _current;
    private readonly BuildDefinition? _definition;
    private readonly IUrlLauncher _launcher;

    /// <param name="connection">The connection.</param>
    /// <param name="pipelineId">The pipeline (definition) id.</param>
    /// <param name="pipelineName">Its name.</param>
    /// <param name="runBranch">The run's branch (Run new from a run), or null.</param>
    /// <param name="definition">Definitions - Get's answer, or null when it could not be read.</param>
    /// <param name="readFailure">Why it could not be read (a safe message), or null.</param>
    /// <param name="known">The refs the app already knows (<see cref="RunPipelineRules.KnownBranches(ActiveConnection, int, string?)"/>).</param>
    /// <param name="launcher">Opens the pipeline's page for template parameters.</param>
    /// <param name="current">
    /// The connection as it is now (a profile applied meanwhile replaces it): its profile is checked again before the dry run
    /// and the send; null: <paramref name="connection"/>'s.
    /// </param>
    public RunPipelineForm(
        ActiveConnection connection,
        int pipelineId,
        string pipelineName,
        string? runBranch,
        BuildDefinition? definition,
        string? readFailure,
        IReadOnlyList<string> known,
        IUrlLauncher launcher,
        Func<ActiveConnection?>? current = null)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _current = current ?? (() => connection);
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        PipelineId = pipelineId;
        PipelineName = definition?.Name is { Length: > 0 } name ? name : pipelineName;
        _definition = definition;
        ReadFailure = readFailure;
        Branch = new RunBranchField(RunPipelineRules.StartBranch(runBranch, definition?.Repository?.DefaultBranch), known, Changed);
        var variables = definition?.Variables ?? new Dictionary<string, BuildDefinitionVariable>();
        // Offered only when the answer says both, explicitly: settable at queue time and not secret.
        Variables = [.. variables
            .Where(v => v.Value is { AllowOverride: true, IsSecret: false })
            .OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase)
            .Select(v => new RunVariableField(v.Key, v.Value.Value ?? string.Empty, Changed))];
        HiddenCount = variables.Count - Variables.Count;
        OpenInBrowserCommand = new AsyncRelayCommand(() => _launcher.OpenAsync(RunPipelineRules.PipelinePage(_connection, PipelineId)));
    }

    public int PipelineId { get; }

    public string PipelineName { get; }

    /// <summary>Why Definitions - Get failed (the variables and default branch are then unknown), or null.</summary>
    public string? ReadFailure { get; }

    public RunBranchField Branch { get; }

    /// <summary>The variables the answer marks settable at queue time and not secret, by name; no other is offered.</summary>
    public IReadOnlyList<RunVariableField> Variables { get; }

    public bool HasVariables => Variables.Count > 0;

    /// <summary>How many of the pipeline's variables are not offered: secret, not settable at queue time, or not said to be either.</summary>
    public int HiddenCount { get; }

    /// <summary>What the variables section says: none settable, secrets left out, or the read that failed.</summary>
    public string VariablesNote
    {
        get
        {
            if (ReadFailure is { } failure)
            {
                return $"Could not read the pipeline's variables, so none can be set; the run uses their values. {failure}";
            }

            var settable = HasVariables
                ? "Only the variables you change are sent."
                : "The pipeline has no variables that can be set at queue time.";
            return HiddenCount switch
            {
                0 => settable,
                1 => $"{settable} 1 other variable is not shown: a secret one, or one not settable at queue time.",
                var n => $"{settable} {n.ToString(CultureInfo.InvariantCulture)} other variables are not shown: secret ones, and those not settable at queue time.",
            };
        }
    }

    /// <summary>What the dialog says about template parameters, beside Open in browser.</summary>
    public static string ParametersNote => "Template parameters keep their defaults; use the browser to change them.";

    /// <summary>Opens the pipeline's page in the browser (its Run pipeline panel sets parameters); sends nothing.</summary>
    public IAsyncRelayCommand OpenInBrowserCommand { get; }

    /// <summary>The run queued once sent (its id), else null.</summary>
    public int? StartedRun { get; private set; }

    private string? RefName => RunPipelineRules.RefName(Branch.Text);

    private IReadOnlyList<KeyValuePair<string, string>> ChangedVariables =>
        [.. Variables.Where(v => v.IsChanged).Select(v => new KeyValuePair<string, string>(v.Name, v.Value))];

    /// <summary>The body sent: <see cref="PipelinesClient.RunBody"/> of the ref and the changed variables; null without a ref.</summary>
    public RunPipelineParameters? Body => RefName is { } refName ? PipelinesClient.RunBody(refName, null, ChangedVariables) : null;

    /// <inheritdoc />
    public override IReadOnlyList<WriteRequest> Requests => [RunPipelineRules.Request(_connection, PipelineId, Body, "(type the branch above)")];

    /// <inheritdoc />
    public override string Subject => $"{PipelineName} · {(RefName is { } refName ? RunPipelineRules.ShortName(refName) : "?")}";

    /// <inheritdoc />
    public override string? Problem =>
        ConnectionProblem
        ?? (_definition?.QueueStatus == DefinitionQueueStatus.Disabled
            ? $"{PipelineName} is disabled, so Azure DevOps queues no run of it; enable it in its settings first."
            : Branch.Text.Trim().Length == 0 ? "Type the branch or tag to run."
            : RefName is null ? $"\"{Branch.Text.Trim()}\" is not a branch or tag name."
            : null);

    /// <summary>
    /// Why the connection as it is now refuses the run: it changed or closed since the dialog opened, or a profile applied
    /// meanwhile names this pipeline for deploying. Read again by the dry run and the send.
    /// </summary>
    private string? ConnectionProblem =>
        _current() is not { } now || !ReferenceEquals(now.Http, _connection.Http) || now.ProjectId != _connection.ProjectId
            ? "The connection changed since this dialog opened: nothing can be sent from it. Close it and start Run new again."
            : RunPipelineRules.Check(PipelineId, now.Profile).Reason;

    /// <inheritdoc />
    public override string? Warning => _definition?.QueueStatus == DefinitionQueueStatus.Paused
        ? $"{PipelineName} is paused: the run is queued but does not start until the pipeline is resumed."
        : null;

    /// <inheritdoc />
    public override string DryRunText => "Check (dry run)";

    /// <summary>What the run does, line by line.</summary>
    public IReadOnlyList<string> Facts =>
    [
        $"Runs {PipelineName} at {(RefName is { } refName ? RunPipelineRules.ShortName(refName) : "the branch typed")}"
            + ChangedVariables.Count switch
            {
                0 => " with its variables as they are.",
                1 => $" with {ChangedVariables[0].Key} changed.",
                var n => $" with {n.ToString(CultureInfo.InvariantCulture)} variables changed.",
            },
        .. Variables.Where(v => v.IsChanged).Select(v => $"{v.Name} = \"{v.Value}\" (the pipeline's value: \"{v.Default}\")"),
        $"Azure DevOps records it as requested by {_connection.UserName ?? "the token's user"} (the token's user).",
    ];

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
        if (string.Equals(what, "branch", StringComparison.OrdinalIgnoreCase))
        {
            Branch.Text = value;
            return true;
        }

        if (string.Equals(what, "variable", StringComparison.OrdinalIgnoreCase) && value.IndexOf('=', StringComparison.Ordinal) is > 0 and var equals)
        {
            var variable = Variables.FirstOrDefault(v => string.Equals(v.Name, value[..equals].Trim(), StringComparison.OrdinalIgnoreCase));
            if (variable is null)
            {
                return false;
            }

            variable.Value = value[(equals + 1)..];
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    protected override async Task DryRunAsync(CancellationToken cancellationToken)
    {
        var refName = RefName;
        try
        {
            await _connection.Pipelines.PreviewRunAsync(_connection.Project, PipelineId, Body!, cancellationToken);
        }
        catch (AdoApiException ex) when (RunPipelineRules.IsStatedRefusal(ex))
        {
            throw new AdoApiException(ex.Kind, RunPipelineRules.RefusalText(ex, PipelineName, refName, _definition?.QueueStatus), ex.StatusCode, ex.RequestPath, ex.ServerMessage, ex.TypeKey, ex.RetryAfter, ex);
        }
    }

    /// <inheritdoc />
    protected override async Task SendCoreAsync(CancellationToken cancellationToken)
    {
        // A profile applied since the dry run may name this pipeline for deploying: nothing is sent then.
        if (ConnectionProblem is { } problem)
        {
            RequireDryRunAgain();
            throw new ActionFailedException($"Nothing was sent: {problem}");
        }

        var refName = RefName!;
        PipelineRun run;
        try
        {
            run = await _connection.Pipelines.RunAsync(_connection.Project, PipelineId, Body!, cancellationToken);
        }
        catch (AdoApiException ex) when (RunPipelineRules.IsStatedRefusal(ex))
        {
            // Azure DevOps said no (a 4xx): nothing was queued, and the same request would be refused again.
            throw new ActionFailedException($"Nothing was queued. {RunPipelineRules.RefusalText(ex, PipelineName, refName, _definition?.QueueStatus)}", ex);
        }
        catch (AdoApiException ex) when (!ex.WriteMayHaveArrived)
        {
            // The sign-in page: the request never reached Azure DevOps.
            throw new ActionFailedException($"Nothing was queued. {ex.Message}", ex);
        }
        catch (AdoApiException ex)
        {
            // No answer, a server error, or a success that could not be read: the run may exist.
            RequireDryRunAgain();
            throw new ActionFailedException(RunPipelineRules.MayHaveStartedText(PipelineName, RunPipelineRules.WhyNotKnown(ex)), ex);
        }
        catch (OperationCanceledException)
        {
            RequireDryRunAgain();
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            throw new ActionFailedException(RunPipelineRules.MayHaveStartedText(PipelineName, "the answer was not read to its end"));
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or ActionFailedException))
        {
            RequireDryRunAgain();
            throw new ActionFailedException(RunPipelineRules.MayHaveStartedText(PipelineName, $"the request failed unexpectedly ({ex.GetType().Name})"));
        }

        if (run.Id < 1)
        {
            // Accepted, but with no run to name: nothing opens beside.
            RequireDryRunAgain();
            throw new ActionFailedException(RunPipelineRules.MayHaveStartedText(PipelineName, "Azure DevOps accepted it but named no run"));
        }

        StartedRun = run.Id;
        var number = run.Id.ToString(CultureInfo.InvariantCulture);
        SuccessMessage = $"Started {run.Pipeline?.Name ?? PipelineName} run {run.Name ?? number} (run {number}) at {RunPipelineRules.ShortName(refName)}.";
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(Body));
        OnPropertyChanged(nameof(Subject));
        OnPropertyChanged(nameof(Facts));
        ChoicesChanged();
    }
}
