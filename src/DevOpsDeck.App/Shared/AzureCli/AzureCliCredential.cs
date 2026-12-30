using System.Net.Http.Headers;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.App.Shared.AzureCli;

/// <summary>
/// The sign-in of one organisation's connection with the Azure CLI. It holds the token in memory only, and everybody who needs
/// one gets the same: while a new one is asked for, all wait for that one question.
/// </summary>
/// <remarks>
/// <para>Every new token is first shown to the organisation (who am I): only one it accepts, of the person the connection is
/// for, is ever handed out. A person who signs in to the Azure CLI as somebody else would otherwise go on here in the other's
/// name, with the first one's lists on the screen.</para>
/// <para>Some minutes before a token ends a new one is asked for while the old one is still used. A token the organisation
/// refuses is looked at again; when it is no longer accepted a new one is asked for, once. What fails is not asked again before
/// a pause that grows; without an answer from anybody (no network) the pause is short, and a token that could not be shown to
/// the organisation is kept to be shown again. <see cref="PersonAsks"/> and <see cref="TryAgainAsync"/> are the person's own
/// presses, which do not wait for it.</para>
/// </remarks>
public sealed class AzureCliCredential : IAdoCredential, IDisposable
{
    // The Azure CLI hands out its kept token until five minutes before its end: asked later than that, it gets a new one.
    private static readonly TimeSpan _renewBefore = TimeSpan.FromMinutes(4);

    // A token this near its end may be refused on the way.
    private static readonly TimeSpan _leastLeft = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan[] _pauses =
        [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10)];

    // Nobody could be asked: that ends without anybody being told, as when a VPN connects.
    private static readonly TimeSpan _pauseUnasked = TimeSpan.FromSeconds(10);

    // Presses that come faster than this ask once.
    private static readonly TimeSpan _pressesApart = TimeSpan.FromSeconds(5);

    // Refusals further apart than this have nothing to do with each other.
    private static readonly TimeSpan _calm = TimeSpan.FromMinutes(5);

    private readonly IAzureCli _cli;
    private readonly AdoOrganization _organization;
    private readonly Func<IAdoCredential, CancellationToken, Task<Guid>> _whoAmI;
    private readonly TimeProvider _time;
    private readonly IAppLog _log;
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _ended = new();
    private Held? _held;
    private Held? _unchecked;
    private BearerCredential? _before;
    private Task? _asking;
    private AzureCliProblem? _problem;
    private DateTimeOffset _notBefore;
    private DateTimeOffset _noDoubtBefore;
    private DateTimeOffset _noPressBefore;
    private DateTimeOffset _lastRefusal;
    private bool _askAgain;
    private int _failures;
    private int _doubts;
    private Guid? _person;

    /// <summary>Creates it; nothing is asked before the first request, or <see cref="TryAgainAsync"/>.</summary>
    /// <param name="cli">The Azure CLI.</param>
    /// <param name="organization">The organisation it signs in to.</param>
    /// <param name="tenant">The organisation's tenant, when it is known.</param>
    /// <param name="person">The identity id the connection is for; null: whoever the first token is of.</param>
    /// <param name="whoAmI">Asks the organisation whose a credential is: its identity id.</param>
    /// <param name="time">The clock.</param>
    /// <param name="log">Gets how each question ended, in a fixed word.</param>
    public AzureCliCredential(
        IAzureCli cli, AdoOrganization organization, Guid? tenant, Guid? person,
        Func<IAdoCredential, CancellationToken, Task<Guid>> whoAmI, TimeProvider time, IAppLog log)
    {
        _cli = cli ?? throw new ArgumentNullException(nameof(cli));
        _organization = organization ?? throw new ArgumentNullException(nameof(organization));
        _whoAmI = whoAmI ?? throw new ArgumentNullException(nameof(whoAmI));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        Tenant = tenant;
        _person = person;
    }

    /// <inheritdoc />
    public AdoSignIn SignIn => AdoSignIn.AzureCli;

    /// <summary>The tenant tokens are asked for; null: whichever the Azure CLI is signed in to.</summary>
    public Guid? Tenant { get; }

    /// <summary>Why requests cannot be signed in now; null while they can be, or nothing was asked yet.</summary>
    public AzureCliProblem? Problem
    {
        get
        {
            lock (_gate)
            {
                return _problem;
            }
        }
    }

    /// <summary>Raised when <see cref="Problem"/> changed, on whatever thread found out.</summary>
    public event EventHandler? ProblemChanged;

    /// <inheritdoc />
    public async ValueTask<AuthenticationHeaderValue> GetAuthorizationAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task asking;
            lock (_gate)
            {
                ThrowIfEnded();
                var now = _time.GetUtcNow();
                if (_held is { IsDoubted: false } held && now < held.Expires - _leastLeft)
                {
                    if (_asking is null && now >= held.RenewAt && now >= _notBefore)
                    {
                        Ask();
                    }

                    return held.Header;
                }

                if (_asking is null)
                {
                    if (_problem is { } known && now < _notBefore)
                    {
                        throw new AdoSignInException(known.Kind, known.Text);
                    }

                    Ask();
                }

                asking = _asking!;
            }

            await asking.WaitAsync(cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                ThrowIfEnded();
                if (_asking is null && _problem is { } problem)
                {
                    throw new AdoSignInException(problem.Kind, problem.Text);
                }
            }
        }
    }

    /// <inheritdoc />
    public bool Refused(AuthenticationHeaderValue sent)
    {
        ArgumentNullException.ThrowIfNull(sent);
        lock (_gate)
        {
            if (_ended.IsCancellationRequested)
            {
                return false;
            }

            if (_held is not { } held || held.Header.Parameter != sent.Parameter)
            {
                // Another is there since, or was asked for and is not to be had: then the next request says why.
                return true;
            }

            var now = _time.GetUtcNow();
            if (now >= _lastRefusal + _calm)
            {
                (_doubts, _noDoubtBefore) = (0, default);
            }

            _lastRefusal = now;
            if (held.IsDoubted)
            {
                return true;
            }

            if (now < _noDoubtBefore)
            {
                // Looked at a moment ago, and accepted: it is this one request that is refused.
                return false;
            }

            _noDoubtBefore = now + Pause(_doubts++);
            held.IsDoubted = true;
            if (_asking is null)
            {
                Ask();
            }

            return true;
        }
    }

    /// <summary>
    /// The person pressed something that needs the sign-in (F5, a write): the next request asks although it failed a moment ago,
    /// as they may just have repaired it. Presses in quick succession ask once.
    /// </summary>
    public void PersonAsks()
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            if (_ended.IsCancellationRequested || now < _noPressBefore)
            {
                return;
            }

            _noPressBefore = now + _pressesApart;
            DoNotWait();
        }
    }

    /// <summary>
    /// Asks at once, whatever was asked before: the person pressed Check it or Try again. Returns what is wrong, or null when
    /// requests are signed in. A token that is still good is kept and nothing is asked. A question already on its way began before
    /// the press, so when it fails it is asked once more.
    /// </summary>
    public async Task<AzureCliProblem?> TryAgainAsync(CancellationToken cancellationToken = default)
    {
        Task? asking;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_ended.IsCancellationRequested, this);
            (_failures, _doubts) = (0, 0);
            DoNotWait();
            if (_asking is null && (_held is not { IsDoubted: false } held || _time.GetUtcNow() >= held.Expires - _leastLeft))
            {
                Ask();
            }

            asking = _asking;
        }

        while (asking is not null)
        {
            await asking.WaitAsync(cancellationToken);
            lock (_gate)
            {
                // Asked once more meanwhile.
                asking = _asking;
            }
        }

        return Problem;
    }

    // Under the gate.
    private void DoNotWait()
    {
        (_notBefore, _noDoubtBefore) = (default, default);
        _askAgain = _asking is not null;
    }

    /// <summary>Whether <paramref name="text"/> holds the token, so that it is not written or sent anywhere.</summary>
    public bool IsIn(string text) => !_ended.IsCancellationRequested && Redact(text) != text;

    /// <inheritdoc />
    public string Redact(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_gate)
        {
            if (_ended.IsCancellationRequested)
            {
                // The token is forgotten, and the answer to a request still under way could repeat it.
                return "***";
            }

            // The one before it too: an answer to a request sent with it may still come.
            var shown = _held?.Credential.Redact(text) ?? text;
            shown = _unchecked?.Credential.Redact(shown) ?? shown;
            return _before?.Redact(shown) ?? shown;
        }
    }

    /// <summary>The connection is over: a question on its way is ended, and the token is forgotten.</summary>
    public void Dispose()
    {
        // First, so that Redact never finds the token gone and the connection not yet over. Not disposed: a question on its way
        // still looks at its token.
        _ended.Cancel();
        lock (_gate)
        {
            (_held, _unchecked, _before) = (null, null, null);
        }
    }

    /// <summary>Never shows the token.</summary>
    public override string ToString() => "AzureCliCredential(***)";

    private static TimeSpan Pause(int before) => _pauses[Math.Min(before, _pauses.Length - 1)];

    private void ThrowIfEnded()
    {
        if (_ended.IsCancellationRequested)
        {
            throw new AdoSignInException(AdoErrorKind.SignInRequired, "This connection has ended.");
        }
    }

    // Under the gate. The question works on the thread pool, whoever asks first.
    private void Ask()
    {
        var doubted = _held is { IsDoubted: true } held ? held : null;
        _asking = Task.Run(() => AskAsync(doubted));
    }

    // Never faults: what goes wrong is an outcome like the others.
    private async Task AskAsync(Held? doubted)
    {
        var from = _time.GetTimestamp();
        Outcome outcome;
        try
        {
            outcome = await FindOutAsync(doubted).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_ended.IsCancellationRequested)
        {
            lock (_gate)
            {
                _asking = null;
            }

            return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Its type only: a message could quote what was read.
            _log.Error("connection", $"Asking the Azure CLI failed: {ex.GetType().Name}.");
            outcome = new AzureCliProblem.NotUnderstood();
        }

        var word = outcome switch
        {
            Held held => ReferenceEquals(held, doubted) ? "the token is still good" : "a new token",
            AzureCliProblem problem => problem.GetType().Name,
        };
        _log.Info("connection", $"Azure CLI sign-in: {word}, {(long)_time.GetElapsedTime(from).TotalMilliseconds} ms.");
        bool isChanged;
        lock (_gate)
        {
            _asking = null;
            if (_ended.IsCancellationRequested)
            {
                return;
            }

            var before = _problem;
            switch (outcome)
            {
                case Held held:
                    if (!ReferenceEquals(held, _held))
                    {
                        _before = _held?.Credential;
                        _held = held;
                        (_doubts, _noDoubtBefore) = (0, default);
                    }

                    held.IsDoubted = false;
                    (_problem, _failures, _notBefore, _askAgain) = (null, 0, default, false);
                    break;
                case AzureCliProblem when _askAgain || (_held is { IsDoubted: true } refused && !ReferenceEquals(refused, doubted)):
                    // The person pressed, or the token in use was refused, after this question began: it answers neither.
                    _askAgain = false;
                    Ask();
                    return;
                case AzureCliProblem problem:
                    _notBefore = _time.GetUtcNow() + (problem is AzureCliProblem.NotAsked ? _pauseUnasked : Pause(_failures++));

                    // An early question that fails leaves the token that is still good, and says nothing yet.
                    if (_held is not { IsDoubted: false } still || _time.GetUtcNow() >= still.Expires - _leastLeft)
                    {
                        _before = _held?.Credential ?? _before;
                        _held = null;
                        _problem = problem;
                    }

                    break;
                default:
                    throw new System.Diagnostics.UnreachableException();
            }

            isChanged = _problem != before;
        }

        if (isChanged)
        {
            ProblemChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task<Outcome> FindOutAsync(Held? doubted)
    {
        if (doubted is not null)
        {
            // One request may be refused for its own sake, so the organisation is asked before the Azure CLI is. No answer
            // says nothing against it.
            switch (await CheckAsync(doubted.Credential).ConfigureAwait(false))
            {
                case null or AzureCliProblem.NotAsked:
                    return doubted;
                case AzureCliProblem.AnotherPerson other:
                    return other;
                default:
                    break;
            }
        }

        if (TakeUnchecked() is { } kept)
        {
            switch (await CheckAsync(kept.Credential).ConfigureAwait(false))
            {
                case null:
                    return kept;
                case AzureCliProblem.NotAsked still:
                    KeepUnchecked(kept);
                    return still;
                default:
                    // The Azure CLI may be signed in otherwise since.
                    break;
            }
        }

        switch (await _cli.AskAsync(_organization, Tenant, _ended.Token).ConfigureAwait(false))
        {
            case AzureCliToken token:
                var held = new Held(token, _time.GetUtcNow());
                if (_time.GetUtcNow() >= held.Expires - _leastLeft)
                {
                    return new AzureCliProblem.NotUnderstood();
                }

                // The one just refused, handed out again: there is no better one.
                if (doubted?.Header.Parameter == held.Header.Parameter)
                {
                    return HasWorked ? new AzureCliProblem.Expired(Tenant) : NotAccepted();
                }

                var problemOfNew = await CheckAsync(held.Credential).ConfigureAwait(false);
                if (problemOfNew is AzureCliProblem.NotAsked)
                {
                    KeepUnchecked(held);
                }

                return problemOfNew is null ? held : problemOfNew;
            case AzureCliProblem.NotSignedIn { Tenant: var tenant } when HasWorked:
                return new AzureCliProblem.Expired(tenant);
            case AzureCliProblem problem:
                return problem;
            default:
                throw new System.Diagnostics.UnreachableException();
        }
    }

    // The token that the Azure CLI gave and nobody could be shown, while it has some time left.
    private Held? TakeUnchecked()
    {
        lock (_gate)
        {
            var kept = _unchecked;
            _unchecked = null;
            return kept is not null && _time.GetUtcNow() < kept.RenewAt ? kept : null;
        }
    }

    private void KeepUnchecked(Held held)
    {
        lock (_gate)
        {
            _unchecked = _ended.IsCancellationRequested ? null : held;
        }
    }

    private bool HasWorked
    {
        get
        {
            lock (_gate)
            {
                return _person is not null;
            }
        }
    }

    private AzureCliProblem NotAccepted() =>
        HasWorked ? new AzureCliProblem.NoLongerLetIn(_organization.Name) : new AzureCliProblem.NotLetIn(_organization.Name);

    // Whether the organisation lets it in, and as whom. Null: as the person the connection is for.
    private async Task<AzureCliProblem?> CheckAsync(BearerCredential credential)
    {
        Guid person;
        try
        {
            person = await _whoAmI(credential, _ended.Token).ConfigureAwait(false);
        }
        catch (AdoApiException ex)
        {
            return ex.Kind is AdoErrorKind.Unauthorized or AdoErrorKind.SignInRequired or AdoErrorKind.Forbidden ? NotAccepted()
                : ex.Kind == AdoErrorKind.NotFound ? new AzureCliProblem.NoOrganization()
                : new AzureCliProblem.NotAsked(ex.Kind);
        }

        lock (_gate)
        {
            _person ??= person;
            return _person == person ? null : new AzureCliProblem.AnotherPerson(_organization.Name, Tenant);
        }
    }

    private union Outcome(Held, AzureCliProblem);

    // A token in use.
    private sealed class Held
    {
        public Held(AzureCliToken token, DateTimeOffset now)
        {
            Credential = new BearerCredential(token.Value);
            Header = new AuthenticationHeaderValue("Bearer", token.Value);
            Expires = token.Expires;

            // One that comes with little left is not asked about at every request.
            var renewAt = token.Expires - _renewBefore;
            RenewAt = renewAt > now + _pauses[0] ? renewAt : now + _pauses[0];
        }

        public BearerCredential Credential { get; }

        public AuthenticationHeaderValue Header { get; }

        public DateTimeOffset Expires { get; }

        public DateTimeOffset RenewAt { get; }

        // The organisation refused it, and it is being looked at.
        public bool IsDoubted { get; set; }
    }
}
