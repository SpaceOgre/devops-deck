using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// Run new: opens the dialog that queues a new run of a pipeline (<see cref="RunPipelineForm"/>), from a run (its pipeline
/// at its branch) or from the palette (a pipeline the page knows, at its default branch). Opening it reads the pipeline
/// once (Definitions - Get: its variables, default branch and whether it can be queued); nothing is sent before Confirm,
/// and Confirm enables only for a request whose dry run passed. A confirmed write, never direct; no key, since it starts
/// a build. The profile's deploy pipelines are refused (<see cref="RunPipelineRules.Check"/>).
/// </summary>
public static class RunPipeline
{
    /// <summary>Whether Run new applies to <paramref name="run"/>'s pipeline.</summary>
    public static ActionAvailability Check(PipelineRunSnapshot run, ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(run);
        return RunPipelineRules.Check(run.PipelineId, profile);
    }

    /// <summary>
    /// The dialog for pipeline <paramref name="pipelineId"/>, starting at <paramref name="branch"/> (else its default
    /// branch). Null, with the reason in the toast, for a pipeline <see cref="RunPipelineRules.Check"/> refuses or while
    /// another action is open (before or after the read: "Finish the open action first"); null and silent when
    /// <paramref name="cancellationToken"/> stops the read (a second start, the page left).
    /// </summary>
    public static async Task<ActionRequest?> CreateAsync(
        RunNewContext context,
        int pipelineId,
        string pipelineName,
        string? branch,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var connection = context.Connection;
        if (RunPipelineRules.Check(pipelineId, connection.Profile) is { CanRun: false, Reason: var reason })
        {
            context.Actions.ReportFailure(reason ?? RunPipelineRules.DeployPipelineReason);
            return null;
        }

        if (context.Actions.IsBusy)
        {
            context.Actions.ReportFailure(BusyText);
            return null;
        }

        BuildDefinition? definition = null;
        string? failure = null;
        try
        {
            definition = await connection.Builds.GetDefinitionAsync(connection.Project, pipelineId, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (AdoApiException ex)
        {
            failure = ex.Message;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        // Another dialog opened while the pipeline was read: say so rather than drop this one silently.
        if (context.Actions.IsBusy)
        {
            context.Actions.ReportFailure(BusyText);
            return null;
        }

        var known = RunPipelineRules.KnownBranches(connection, pipelineId, definition?.Repository?.DefaultBranch, context.Runs?.Invoke());
        var form = new RunPipelineForm(connection, pipelineId, pipelineName, branch, definition, failure, known, context.Launcher, context.Current);
        return ActionRequest.ForForm(
            $"Run {form.PipelineName}?",
            "Queues a new run of the pipeline at the branch or tag you choose; its stages' checks and approvals still apply.",
            form,
            "Run") with
        {
            SendingMessage = "Queuing the run…",
            Refresh = () =>
            {
                context.Refresh?.Invoke();
                if (form.StartedRun is { } id)
                {
                    // Its project by id: another may have become the first since.
                    context.Opener()?.OpenBeside(PipelineRunItemTab.RefOf(id, connection.ProjectId));
                }
            },
        };
    }

    /// <summary>What the toast says when Run new would open while another action's dialog is open or sending.</summary>
    public const string BusyText = "Finish the open action first, then start Run new again.";
}

/// <summary>What Run new needs from where it is started.</summary>
/// <param name="Connection">The connection the pipeline is read and run with.</param>
/// <param name="Actions">The action pipeline: busy or not, and the toast for a refusal.</param>
/// <param name="Launcher">Opens the pipeline's page (template parameters).</param>
/// <param name="Opener">Opens the new run beside; null: nothing opens.</param>
/// <param name="Current">The connection as it is now (a profile applied meanwhile replaces it).</param>
/// <param name="Refresh">Reads the run lists again once sent.</param>
/// <param name="Runs">
/// Runs the pane has read itself, for the branches offered beside those of the run lists the app holds (the Pipelines
/// view's recent runs, read while the run lists are let go); null: none.
/// </param>
public sealed record RunNewContext(
    ActiveConnection Connection,
    ActionPipeline Actions,
    IUrlLauncher Launcher,
    Func<IItemOpener?> Opener,
    Func<ActiveConnection?> Current,
    Action? Refresh,
    Func<IEnumerable<PipelineRunSnapshot>>? Runs = null);

/// <summary>
/// Starts Run new from a pane: reads the pipeline (saying so in <see cref="Preparing"/>), then gives the dialog's request.
/// A second start stops the first's read, as does <see cref="Stop"/> (the page left), so no dialog opens late.
/// </summary>
/// <param name="context">What Run new needs, read at each start (its refresh is replaced by the start's).</param>
public sealed partial class RunNewStarter(Func<RunNewContext> context) : ObservableObject, IDisposable
{
    private CancellationTokenSource? _reading;

    /// <summary>While the pipeline is read: "Reading orders-api CI for Run new…"; else null.</summary>
    [ObservableProperty]
    public partial string? Preparing { get; private set; }

    /// <summary>Reads <paramref name="pipelineId"/> and gives the request (null when refused, busy or stopped).</summary>
    public Task<ActionRequest?> Prepare(int pipelineId, string pipelineName, string? branch, Action? refresh)
    {
        _reading?.Cancel();
        _reading?.Dispose();
        var stop = _reading = new CancellationTokenSource();
        Preparing = $"Reading {pipelineName} for Run new…";
        var start = context() with { Refresh = refresh };
        return PrepareAsync();

        async Task<ActionRequest?> PrepareAsync()
        {
            try
            {
                return await RunPipeline.CreateAsync(start, pipelineId, pipelineName, branch, stop.Token);
            }
            finally
            {
                if (ReferenceEquals(_reading, stop))
                {
                    Preparing = null;
                }
            }
        }
    }

    /// <summary>Stops a read under way: no dialog opens from it.</summary>
    public void Stop()
    {
        _reading?.Cancel();
        Preparing = null;
    }

    public void Dispose()
    {
        Stop();
        _reading?.Dispose();
        _reading = null;
    }
}
