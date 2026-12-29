using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>What it means that the write of a deployment failed.</summary>
public union SendFailure(NothingStarted, MayHaveStarted)
{
    /// <summary>
    /// A refusal or a sign-in page started nothing. Any other failure (no answer, a timeout, a 5xx, an answer that could not be
    /// read, a cancel) may have: then nothing is known, nothing is shown as queued, and it is never sent again by itself.
    /// </summary>
    /// <param name="error">The failure.</param>
    /// <param name="plan">What was sent.</param>
    public static SendFailure Of(Exception error, DeploymentPlan plan)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(plan);
        return error switch
        {
            AdoApiException { WriteMayHaveArrived: false } refused => new NothingStarted($"Nothing was started. {refused.Message}"),
            AdoApiException unclear => MayHaveStarted.Because(plan, UnclearWrite.WhyNotKnown(unclear)),
            OperationCanceledException => MayHaveStarted.Because(plan, "the answer was not read to its end"),
            _ => MayHaveStarted.Because(plan, $"the request failed unexpectedly ({error.GetType().Name})"),
        };
    }
}

/// <summary>Azure DevOps started nothing.</summary>
/// <param name="Message">That, and why.</param>
public sealed record NothingStarted(string Message);

/// <summary>It is not known whether it started.</summary>
/// <param name="Message">What is not known, why, and where to look before sending it again.</param>
public sealed record MayHaveStarted(string Message)
{
    /// <summary>The words for <paramref name="plan"/>, and <paramref name="why"/> it is not known.</summary>
    public static MayHaveStarted Because(DeploymentPlan plan, string why)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new($"{plan.NotKnownText}: {why}. It may have started. {plan.LookText}");
    }
}

/// <summary>What Azure DevOps's answer to a run queued means, when it did not fail.</summary>
public union RunAnswer(RunStarted, MayHaveStarted)
{
    /// <summary>An answer that names no run may have started one too.</summary>
    /// <param name="answer">Azure DevOps's answer.</param>
    /// <param name="plan">What was sent.</param>
    public static RunAnswer Of(PipelineRun? answer, QueuedRunPlan plan) =>
        RunStarted.From(answer) is { } started ? started : MayHaveStarted.Because(plan, "Azure DevOps accepted it but named no run");
}

/// <summary>A run that was started. Only an answer that names one makes it, so nothing else is ever announced as started.</summary>
public sealed class RunStarted
{
    private RunStarted(PipelineRun run) => Run = run;

    /// <summary>The run, with its id.</summary>
    public PipelineRun Run { get; }

    internal static RunStarted? From(PipelineRun? answer) => answer is { Id: > 0 } ? new(answer) : null;
}
