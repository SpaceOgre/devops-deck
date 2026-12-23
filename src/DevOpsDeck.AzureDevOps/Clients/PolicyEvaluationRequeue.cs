namespace DevOpsDeck.AzureDevOps;

/// <summary>A Requeue Policy Evaluation call: <c>PATCH {Path}?api-version={ApiVersion}</c> with no body.</summary>
/// <param name="Path">The evaluation's path, relative to the organisation.</param>
/// <param name="ApiVersion">The preview version the resource needs.</param>
public sealed record PolicyEvaluationRequeue(string Path, string ApiVersion)
{
    /// <summary>The method, as the confirm shows it.</summary>
    public const string Method = "PATCH";
}
