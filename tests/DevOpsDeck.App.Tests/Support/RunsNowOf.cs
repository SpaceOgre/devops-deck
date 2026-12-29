using DevOpsDeck.App.Features.Deployments;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>What a target runs now, for a target made in a test.</summary>
internal static class RunsNowOf
{
    /// <summary>It runs <paramref name="current"/>; null: no run read succeeded.</summary>
    public static RunsNow Known(Deployment? current) => current is null ? new NoSuccessRead() : new RunsThere(current);
}
