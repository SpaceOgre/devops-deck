using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// Starts a rerun from a pane: for one that deploys (<see cref="RerunGuards.Deploys"/>) it first reads what its
/// targets run now, saying so in <see cref="Preparing"/>, then gives the dialog's request; any other run's comes at once.
/// A second start stops the first's read, as does <see cref="Stop"/> (the page left), so no dialog opens late.
/// </summary>
/// <param name="connection">The connection the run belongs to.</param>
/// <param name="actions">The action pipeline: busy or not.</param>
/// <param name="targets">Reads the deploy targets; null: the dialog says that they were not read.</param>
public sealed partial class RerunStarter(Func<ActiveConnection> connection, ActionPipeline actions, Func<IDeployTargetSource?> targets) : ObservableObject, IDisposable
{
    private CancellationTokenSource? _reading;

    /// <summary>What the toast says when the dialog would open while another action's is open or sending.</summary>
    public const string BusyText = "Finish the open action first, then start the rerun again.";

    /// <summary>While the targets are read: "Reading what runs now where orders-api Deploy 20261214.1 deploys…"; else null.</summary>
    [ObservableProperty]
    public partial string? Preparing { get; private set; }

    /// <summary>Gives the request that reruns the failed jobs of <paramref name="run"/> (null when busy or stopped).</summary>
    public Task<ActionRequest?> Prepare(PipelineRunSnapshot run, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(run);
        var active = connection();
        return Prepare(active, run, StagesRunAgain.OfFailed(run.Stages ?? []), (_, deploys, readAgain) => RerunFailedJobs.Create(active, run, refresh, deploys, readAgain));
    }

    /// <summary>Gives the request that runs one stage of <paramref name="run"/> again (null when busy or stopped).</summary>
    /// <param name="stages">The stage, and what may run after it.</param>
    /// <param name="kind">What the stage is asked.</param>
    public Task<ActionRequest?> Prepare(PipelineRunSnapshot run, StagesRunAgain stages, StageRerunKind kind, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(stages);
        var active = connection();
        return Prepare(active, run, stages, (source, deploys, readAgain) => RerunStage.Create(
            active,
            run,
            stages,
            kind,
            refresh,
            deploys,
            readAgain,
            source is null || deploys is null ? null : ct => source.RequireSameRunAsync(active, run, stages.Again[0], deploys, ct)));
    }

    private async Task<ActionRequest?> Prepare(
        ActiveConnection active,
        PipelineRunSnapshot run,
        StagesRunAgain stages,
        Func<IDeployTargetSource?, RunDeploys?, Func<CancellationToken, Task<RunDeploys>>?, ActionRequest> create)
    {
        _reading?.Cancel();
        _reading?.Dispose();
        _reading = null;
        if (!RerunGuards.Deploys(active, run, stages) || targets() is not { } source)
        {
            Preparing = null;
            return create(null, null, null);
        }

        var stop = _reading = new CancellationTokenSource();
        var token = stop.Token;
        Preparing = $"Reading what runs now where {run.Name} deploys…";
        try
        {
            var deploys = await source.DeploysOfAsync(active, run, stages, readNow: false, token);
            if (token.IsCancellationRequested)
            {
                return null;
            }

            if (actions.IsBusy)
            {
                actions.ReportFailure(BusyText);
                return null;
            }

            var isProduction = deploys is RunDeploys.Read { Targets: var read } && read.Any(t => t.IsProduction);
            return create(source, deploys, ct => source.DeploysOfAsync(active, run, stages, readNow: isProduction, ct));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            if (ReferenceEquals(_reading, stop))
            {
                Preparing = null;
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
