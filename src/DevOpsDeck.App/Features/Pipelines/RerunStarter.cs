using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// Starts a rerun from a pane: for a run that deploys (<see cref="RerunFailedJobs.Deploys"/>) it first reads what its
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

    /// <summary>Gives the request for <paramref name="run"/> (null when busy or stopped).</summary>
    public async Task<ActionRequest?> Prepare(PipelineRunSnapshot run, Action? refresh)
    {
        ArgumentNullException.ThrowIfNull(run);
        _reading?.Cancel();
        _reading?.Dispose();
        _reading = null;
        var active = connection();
        if (!RerunFailedJobs.Deploys(active, run) || targets() is not { } source)
        {
            Preparing = null;
            return RerunFailedJobs.Create(active, run, refresh);
        }

        var stop = _reading = new CancellationTokenSource();
        var token = stop.Token;
        Preparing = $"Reading what runs now where {run.Name} deploys…";
        try
        {
            var deploys = await source.DeploysOfAsync(active, run, readNow: false, token);
            if (token.IsCancellationRequested)
            {
                return null;
            }

            if (actions.IsBusy)
            {
                actions.ReportFailure(BusyText);
                return null;
            }

            return RerunFailedJobs.Create(active, run, refresh, deploys, ct => source.DeploysOfAsync(active, run, readNow: deploys is RunDeploys.Read { Targets: var targets } && targets.Any(t => t.IsProduction), ct));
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
