using System.Net;

namespace DevOpsDeck.AzureDevOps;

/// <summary>Settings for <see cref="AdoHttp"/>. The defaults suit the app; tests replace <see cref="Delay"/>.</summary>
public sealed class AdoHttpOptions
{
    /// <summary>The <c>api-version</c> sent when a call does not name one. Default <see cref="AdoApiVersion.Default"/>.</summary>
    public string ApiVersion { get; init; } = AdoApiVersion.Default;

    /// <summary>How many times a throttled request (429, or 503 with <c>Retry-After</c>) is retried before giving up. Default 3.</summary>
    public int MaxRateLimitRetries { get; init; } = 3;

    /// <summary>
    /// The longest wait the client accepts before a retry. When Azure DevOps asks for more, the call fails at
    /// once with <see cref="AdoErrorKind.RateLimited"/> (and <see cref="AdoApiException.RetryAfter"/>) rather
    /// than hang the UI. Default 30 seconds.
    /// </summary>
    public TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The wait before the first retry when a throttled response has no <c>Retry-After</c>; doubles on each retry. Default 2 seconds.</summary>
    public TimeSpan DefaultRetryDelay { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The longest wait for the next bytes of an answer once its headers are there; a body that sends nothing for so long
    /// fails as a time-out. Not a limit on the whole answer. Default 60 seconds, as the client's own for the headers.
    /// </summary>
    public TimeSpan AnswerPatience { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Waits before a retry. Tests pass one that records the delay and returns at once.</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    /// <summary>
    /// Called with every <see cref="AdoApiException"/> a request ends in, before it is thrown (the app logs it: method,
    /// path, status and kind). The exception's message is safe to show, but a server message can quote what was sent,
    /// so a log keeps only those facts. Whatever this throws is ignored. Null: nothing is called.
    /// </summary>
    public Action<AdoApiException>? OnFailure { get; init; }

    /// <summary>
    /// Called with every answer that carries a rate-limit header (<c>X-RateLimit-Delay</c> alone too) or is a 429, with the
    /// answer's status; also for one that is then retried. Called on whatever thread reads the answer. Whatever this throws
    /// is ignored. Null: nothing is called.
    /// </summary>
    public Action<AdoRateLimitStatus, HttpStatusCode>? OnRateLimit { get; init; }

    /// <summary>Counts every request sent to Azure DevOps, each retry too. Null: none are counted.</summary>
    public AdoRequestCount? Sent { get; init; }

    /// <summary>These settings with no retry of a throttled request.</summary>
    internal AdoHttpOptions WithoutRetries() => new()
    {
        ApiVersion = ApiVersion,
        MaxRateLimitRetries = 0,
        MaxRetryDelay = MaxRetryDelay,
        DefaultRetryDelay = DefaultRetryDelay,
        AnswerPatience = AnswerPatience,
        Delay = Delay,
        OnFailure = OnFailure,
        OnRateLimit = OnRateLimit,
        Sent = Sent,
        TimeProvider = TimeProvider,
    };

    /// <summary>
    /// The clock used to timestamp <see cref="AdoRateLimitStatus"/>, to read an HTTP-date <c>Retry-After</c> and to measure
    /// <see cref="AnswerPatience"/>.
    /// </summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
}
