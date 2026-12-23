namespace DevOpsDeck.AzureDevOps;

/// <summary>
/// The rate-limit headers of the latest response that carried any. Azure DevOps sends them once a caller
/// is being delayed or is close to its limit, so most responses have none.
/// </summary>
/// <param name="Resource">The <c>X-RateLimit-Resource</c> header: which limit applies.</param>
/// <param name="Limit">The <c>X-RateLimit-Limit</c> header: the total for the window, in TSTUs.</param>
/// <param name="Remaining">The <c>X-RateLimit-Remaining</c> header: what is left before requests are delayed or blocked.</param>
/// <param name="Reset">The <c>X-RateLimit-Reset</c> header: when the usage window resets.</param>
/// <param name="RetryAfter">The <c>Retry-After</c> header, as a delay.</param>
/// <param name="ObservedAt">When the response was received.</param>
public sealed record AdoRateLimitStatus(
    string? Resource,
    double? Limit,
    double? Remaining,
    DateTimeOffset? Reset,
    TimeSpan? RetryAfter,
    DateTimeOffset ObservedAt);
