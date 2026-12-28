using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>
/// Whether Azure DevOps is slowing the signed-in user down: it holds requests back (<c>X-RateLimit-Delay</c>) before it
/// refuses any (429). The transport tells it of every answer about the rate limit (<see cref="Record"/>, any thread); it
/// writes the log's lines and keeps <see cref="IsSlowed"/>, which the footer shows. It asks Azure DevOps nothing and
/// changes no request.
/// </summary>
/// <remarks>
/// The log: a line when requests begin to be held back, at most one a minute while that goes on, and one when none has been
/// for <see cref="Quiet"/>; and one for each refusal. No path, no name: the <c>X-RateLimit-Resource</c> header is free
/// text of the service, so it is left out.
/// </remarks>
public sealed class Slowdown : ObservableObject, IDisposable
{
    /// <summary>How long after the last held back or refused request it is over.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromMinutes(5);

    /// <summary>A request held back less than this is logged, and not said in the window.</summary>
    public static readonly TimeSpan Noticeable = TimeSpan.FromSeconds(1);

    // A header's wait is another's number: far ahead it would overflow the date, or be more than a timer takes.
    private static readonly TimeSpan _longestShown = TimeSpan.FromHours(1);

    private static readonly TimeSpan _betweenLines = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _time;
    private readonly IAppLog _log;
    private readonly Action<Action> _post;
    private readonly ITimer _timer;
    private readonly Lock _gate = new();

    // Held back requests: all of them since it began, and those since the last line. Null: none are.
    private Episode? _episode;
    private DateTimeOffset _shownUntil = DateTimeOffset.MinValue;
    private bool _isSlowed;

    /// <param name="time">The clock it goes by.</param>
    /// <param name="log">Where its lines go.</param>
    /// <param name="post">Runs <see cref="IsSlowed"/>'s change on the UI thread; left out, at once.</param>
    public Slowdown(TimeProvider time, IAppLog log, Action<Action>? post = null)
    {
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _post = post ?? (action => action());
        Sent = new AdoRequestCount(time);
        _timer = time.CreateTimer(_ => _post(Check), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Requests were held back by a second or more, or one was refused, in the last <see cref="Quiet"/>.</summary>
    public bool IsSlowed
    {
        get => _isSlowed;
        private set => SetProperty(ref _isSlowed, value);
    }

    /// <summary>
    /// The app's own requests, for the lines: the limit counts everything done with the person's account, so without the
    /// number the log cannot tell the app from another tool. The transports count into it (<see cref="AdoHttpOptions.Sent"/>).
    /// </summary>
    public AdoRequestCount Sent { get; }

    /// <summary>An answer about the rate limit, as <see cref="AdoHttpOptions.OnRateLimit"/> gives it.</summary>
    public void Record(AdoRateLimitStatus status, HttpStatusCode code)
    {
        ArgumentNullException.ThrowIfNull(status);
        var refused = code == HttpStatusCode.TooManyRequests || (code == HttpStatusCode.ServiceUnavailable && status.RetryAfter is not null);
        var held = status.Delay is { } delay && delay > TimeSpan.Zero ? delay : (TimeSpan?)null;
        if (!refused && held is null)
        {
            return;
        }

        lock (_gate)
        {
            var now = _time.GetUtcNow();
            EndIfQuiet(now);
            if (refused)
            {
                var wait = status.RetryAfter is { } asked ? $"asks to wait {Seconds(asked)}" : "does not say how long";
                _log.Warning("ratelimit", $"Azure DevOps refused a request for now (HTTP {(int)code}) and {wait}; {SentWords()}.");
                var shown = status.RetryAfter is { } longer && longer > Quiet ? longer : Quiet;
                Show(now + (shown < _longestShown ? shown : _longestShown));
            }

            if (held is { } time)
            {
                Count(now, time, status);
                if (time >= Noticeable)
                {
                    Show(now + Quiet);
                }
            }
        }

        _post(Check);
    }

    public void Dispose() => _timer.Dispose();

    private void Show(DateTimeOffset until) => _shownUntil = until > _shownUntil ? until : _shownUntil;

    private void Count(DateTimeOffset now, TimeSpan held, AdoRateLimitStatus status)
    {
        if (_episode is not { } episode)
        {
            _episode = new Episode { LineAt = now, Last = now };
            _episode.All.Add(held);
            _log.Warning("ratelimit", $"Azure DevOps is holding requests back: this one {Seconds(held)}{Usage(status)}; {SentWords()}.");
            return;
        }

        episode.Last = now;
        episode.All.Add(held);
        episode.Since.Add(held);
        if (now - episode.LineAt >= _betweenLines)
        {
            _log.Warning("ratelimit", $"Azure DevOps still holds requests back: {episode.Since.Words()} since the line before{Usage(status)}; {SentWords()}.");
            episode.LineAt = now;
            episode.Since = new Tally();
        }
    }

    private void EndIfQuiet(DateTimeOffset now)
    {
        if (_episode is { } episode && now - episode.Last >= Quiet)
        {
            _log.Info("ratelimit", $"Azure DevOps no longer holds requests back: {episode.All.Words()} in all.");
            _episode = null;
        }
    }

    // What is due now, and when to look again.
    private void Check()
    {
        bool slowed;
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            EndIfQuiet(now);
            slowed = now < _shownUntil;
            DateTimeOffset? next = slowed ? _shownUntil : null;
            if (_episode is { } episode && (next is null || episode.Last + Quiet < next))
            {
                next = episode.Last + Quiet;
            }

            _timer.Change(next is { } at ? at - now : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        IsSlowed = slowed;
    }

    private string SentWords() => $"the app sent {Sent.Lately} requests in the last 5 minutes";

    private static string Usage(AdoRateLimitStatus status)
    {
        var parts = new List<string>(2);
        if (status.Limit is { } limit)
        {
            parts.Add($"limit {Number(limit)}");
        }

        if (status.Remaining is { } remaining)
        {
            parts.Add($"remaining {Number(remaining)}");
        }

        return parts.Count == 0 ? string.Empty : $" ({string.Join(", ", parts)})";
    }

    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Seconds(TimeSpan time) => $"{Number(time.TotalSeconds)} s";

    private sealed class Episode
    {
        public Tally All { get; } = new();

        public Tally Since { get; set; } = new();

        public DateTimeOffset LineAt { get; set; }

        public DateTimeOffset Last { get; set; }
    }

    private sealed class Tally
    {
        private int _count;
        private TimeSpan _longest;
        private TimeSpan _total;

        public void Add(TimeSpan held)
        {
            _count++;
            _total += held;
            _longest = held > _longest ? held : _longest;
        }

        public string Words() => $"{_count} held back, longest {Seconds(_longest)}, {Seconds(_total)} together";
    }
}
