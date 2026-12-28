namespace DevOpsDeck.App.Features.Deployments;

/// <summary>What runs on a target now, as far as the runs read tell.</summary>
public union RunsNow(RunsThere, NotKnownSinceRerun, NotKnownRunUnread, NotKnownRunsMissed, NoSuccessRead);

/// <summary>The newest successful deployment: it runs there.</summary>
public sealed record RunsThere(Deployment Deployment);

/// <summary>
/// Not known since a stage was run again: the new attempt has not succeeded, and an earlier one, whose result is not known,
/// may have (<see cref="RerunRules"/>).
/// </summary>
/// <param name="Reruns">The deployments that were run again, newest queued first; at least one.</param>
/// <param name="Last">The newest success that is known, which may be gone; null for none.</param>
public sealed record NotKnownSinceRerun(IReadOnlyList<Deployment> Reruns, Deployment? Last)
{
    /// <summary>The one to name.</summary>
    public Deployment Rerun => Reruns[0];
}

/// <summary>Not known while a run that was known to have deployed there, or was run again, changed and cannot be read.</summary>
/// <param name="Unread">The deployment as it was last read.</param>
/// <param name="Last">The newest success that is known, which may be gone; null for none.</param>
public sealed record NotKnownRunUnread(Deployment Unread, Deployment? Last);

/// <summary>Not known since runs were missed (<see cref="DeploymentList.Missed"/>).</summary>
/// <param name="Last">The newest success that is known, which may be gone.</param>
public sealed record NotKnownRunsMissed(Deployment Last);

/// <summary>No run read deployed there with success: something may well run there.</summary>
public sealed record NoSuccessRead;

/// <summary>What the earlier attempts of a stage that was run again did.</summary>
public union BeforeRerun(EarlierNotKnown, EarlierDeployed, EarlierDeployedNothing);

/// <summary>Not read, or not all of them.</summary>
public sealed record EarlierNotKnown;

/// <summary>The newest success among them, as a deployment of its own.</summary>
public sealed record EarlierDeployed(Deployment Deployment);

/// <summary>None of them succeeded.</summary>
public sealed record EarlierDeployedNothing;
