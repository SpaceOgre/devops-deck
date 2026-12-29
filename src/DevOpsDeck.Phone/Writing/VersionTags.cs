using System.Globalization;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.Storage;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// Creating the tag of a new version: read and shown (<see cref="TagPlan"/>), confirmed, then sent once (<see cref="ConfirmAsync"/>), for a
/// tap and nothing else. It cannot be taken back, and it may start a deployment.
/// <para>Between Android's yes and the send all of it is read again and has to be the same. No tag is ever sent again by itself. After one
/// without an answer nothing that was read before it is sent, and what is said of it stays until the tag is seen, or
/// <see cref="DeploymentStarts.MayTurnUpFor"/>.</para>
/// </summary>
public sealed class VersionTags
{
    internal const string ClosedWords = "Nothing was created: it was closed before it was sent.";

    private const string NothingCreated = "Nothing was created";

    private readonly SendStep _send;
    private readonly UnsureChanges _unsure;
    private readonly ChangeFor _key;
    private readonly Func<IDeploymentReads> _reads;
    private readonly TimeProvider _time;
    private readonly Action _outdate;

    // The tags that may have been created, the oldest first.
    private List<Unheard> _mayBe = [];

    // From the tap that confirms until the end: no second one goes beside it.
    private TagQuestion? _confirmed;
    private TagPermission? _permission;

    // Noted before it is sent and until its answer: whatever is stored meanwhile has it too.
    private Unheard? _out;

    // Gives up the reads of the last look, while there are any.
    private Func<Task>? _giveUp;
    private Task _givingUp = Task.CompletedTask;
    private bool _isClosed;

    // How often the app was left or locked, or the screen closed: a yes to what was asked before does not count.
    private int _left;

    /// <param name="send">What sends.</param>
    /// <param name="unsure">Where it is stored that one may have been created.</param>
    /// <param name="key">Whose tags those are.</param>
    /// <param name="reads">The connection of now, and what runs where.</param>
    /// <param name="time">The clock.</param>
    /// <param name="outdate">Tells every page that a tag was created, or may have been.</param>
    internal VersionTags(SendStep send, UnsureChanges unsure, ChangeFor key, Func<IDeploymentReads> reads, TimeProvider time, Action outdate) =>
        (_send, _unsure, _key, _reads, _time, _outdate) = (send, unsure, key, reads, time, outdate);

    public event Action? Changed;

    /// <summary>One has ended, whether its screen is still shown or not.</summary>
    internal event Action<TagQuestion, SendResult>? Ended;

    /// <summary>What became known of a tag without an answer, as a sentence.</summary>
    internal event Action<string>? Found;

    /// <summary>Whether the phone has a screen lock to ask for. Without a word from the phone it has none.</summary>
    public Func<bool> HasScreenLock { get; set; } = static () => false;

    /// <summary>Whether the last tag with this token was refused. Without a word from the app it was not.</summary>
    internal Func<bool> WasRefused { get; set; } = static () => false;

    /// <summary>Start deployments is on, and this is the connection there is.</summary>
    public bool IsOn => _send.MayStartDeployments();

    /// <summary>Android's question is there now, or a tag is on its way.</summary>
    public bool IsBusy => _confirmed is not null;

    /// <summary>How many have ended without being known. What was read before the last one says nothing about it.</summary>
    internal int Moment { get; private set; }

    /// <summary>A tag is on its way: looked at once more, or sent.</summary>
    internal bool IsAnySending => _permission is not null;

    /// <summary>One has gone out and nothing was heard of it yet: it may be there.</summary>
    internal bool IsAnyOut => _permission is { WasUsed: true };

    /// <summary>The tag that has not ended, or null.</summary>
    internal OnItsWay? OnItsWay => !IsAnySending || _confirmed is not { } confirmed ? null
        : new(confirmed, $"The tag {confirmed.Name} is being created.", IsAnyOut ? NotKnown(confirmed.Name) : $"{NothingCreated}: the tag {confirmed.Name} was not sent.");

    /// <summary>The question that was confirmed, until it has ended.</summary>
    internal TagQuestion? Open => _confirmed;

    /// <summary>This one is on its way.</summary>
    public bool IsSending(TagQuestion question) => _confirmed == question && IsAnySending;

    /// <summary>This one has gone out: closing its screen does not take it back.</summary>
    public bool IsOut(TagQuestion question) => IsSending(question) && IsAnyOut;

    /// <summary>Why nothing can be tagged now; null when it can.</summary>
    internal string? WhyNot =>
        !IsOn ? $"{WriteScopes.StartDeployments} is off in Settings."
        : !HasScreenLock() ? "This phone has no screen lock, and the app asks who you are before each tag. Set one in Android's settings, or use the desktop app."
        : _confirmed is { } confirmed ? IsAnyOut ? $"The tag {confirmed.Name} is being created. Closing the screen did not stop it." : "Another tag is on its way."
        : null;

    /// <summary>
    /// What to know of each tag without an answer that was not seen since, for as long as it may still turn up; else null.
    /// </summary>
    internal string? MayTurnUp =>
        _mayBe.Where(u => !IsOld(u)).Select(u => u.Name is { } name
            ? $"It is not known whether {name} was created at {Trouble.Clock(u.At, _time)}. The tags were read again and do not show it. It may still turn up."
            : $"It is not known whether a tag was created at {Trouble.Clock(u.At, _time)}, before the app was closed. Look at Releases first.").ToList()
            is { Count: > 0 } lines ? string.Join('\n', lines) : null;

    /// <summary>
    /// The person tapped the button of the question. Every name has to be typed, and then Android asks who they are: only its yes, while the
    /// app stays in front with this question open, lets this one tag go. A second tap does nothing.
    /// </summary>
    /// <param name="asked">The question whose button it was.</param>
    /// <param name="ask">Android's own question; false when nobody was known.</param>
    internal async Task ConfirmAsync(TagQuestion asked, Func<TagQuestion, Task<bool>> ask)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(ask);
        if (IsBusy || !asked.IsReady)
        {
            return;
        }

        // What was read before the last one without an answer does not say whether that one is there.
        if ((WhyNot ?? (asked.Moment < Moment ? $"{NothingCreated}: the tags have to be read again first. Tap Read again." : null)) is { } why)
        {
            asked.Problem = why;
            Changed?.Invoke();
            return;
        }

        _confirmed = asked;
        asked.Problem = null;
        Changed?.Invoke();
        var left = _left;
        var isKnown = false;
        try
        {
            isKnown = await ask(asked);
        }
#pragma warning disable CA1031 // Whatever goes wrong with the question, it was not answered with yes.
        catch (Exception)
#pragma warning restore CA1031
        {
        }

        // The box may have been written in while Android asked.
        if (!isKnown || left != _left || !asked.IsReady)
        {
            var isClosed = _isClosed;
            (_confirmed, _isClosed) = (null, false);
            if (isClosed)
            {
                // Its screen is gone, so it is said where the person is.
                Changed?.Invoke();
                Ended?.Invoke(asked, NotSent(ClosedWords));
                return;
            }

            asked.Problem = !isKnown ? $"{NothingCreated}: the phone did not say who you are."
                : left != _left ? $"{NothingCreated}: the app was left while it asked who you are."
                : $"{NothingCreated}: the name was changed meanwhile.";
            Changed?.Invoke();
            return;
        }

        _permission = new TagPermission(asked.Repository, asked.Name, asked.Commit.Id, _time);
        await CreateAsync(asked, _permission);
    }

    /// <summary>The screen is closed: Cancel, back, a link. One that is only looked at once more does not go; one that has gone out is not taken back.</summary>
    internal void Withdraw()
    {
        if (_confirmed is null || _permission is { IsOver: true })
        {
            return;
        }

        _isClosed = true;
        Leave();
    }

    /// <summary>The app was left, or is locked, or the switch is off: who was there a moment ago may not be there now. What has gone out already goes on.</summary>
    internal void Leave()
    {
        _left++;
        _permission?.End();
        if (_giveUp is { } giveUp)
        {
            // Not from here: whatever waits for the reads would go on inside the tap that closed the screen.
            _giveUp = null;
            _givingUp = giveUp();
        }
    }

    /// <summary>
    /// The repository's tags were read, begun at <paramref name="moment"/>. A tag without an answer from before that is over with when it is
    /// there, on whatever commit, or has had the time to be.
    /// </summary>
    /// <param name="moment">The <see cref="Moment"/> when the read began.</param>
    /// <param name="tags">The names that were read, each with its commit.</param>
    internal void Seen(int moment, IEnumerable<(string Name, string Commit)> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        if (_mayBe.Count == 0 || _mayBe.Any(u => moment < u.Since))
        {
            return;
        }

        var there = tags.ToList();
        List<string> words = [];
        List<Unheard> left = [];
        foreach (var one in _mayBe.Where(u => !IsOld(u)))
        {
            if (one.Name is { } name && there.FirstOrDefault(t => t.Name == name) is { Commit: { } commit })
            {
                words.Add(commit == one.Commit
                    ? $"The tag {name} is there, on {TagCommit.Shorten(commit)}."
                    : $"The tag {name} is there, but on {TagCommit.Shorten(commit)}, not on {TagCommit.Shorten(one.Commit!)} as you confirmed: somebody else may have created it.");
            }
            else
            {
                left.Add(one);
            }
        }

        _mayBe = left;
        Store();
        _ = Task.Run(_unsure.Flush);
        Changed?.Invoke();
        if (words.Count > 0)
        {
            Found?.Invoke(string.Join(' ', words));
        }
    }

    /// <summary>Takes what was stored before the app was stopped, of tags without a word.</summary>
    internal void Take(IReadOnlyList<(ChangeFor Item, UnsureState Created)> stored)
    {
        var now = _time.GetUtcNow();
        _mayBe =
        [
            .. stored.SelectMany(s => s.Created.State.Split(';').Select(one =>
                // A time that is still to come is of a clock that was set back since.
                new Unheard(DateTimeOffset.TryParseExact(one, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var then) && then < now ? then : now, 0, null, null) { IsSaid = s.Created.IsSaid })),
        ];
    }

    /// <summary>What the person was not told yet of tags without a word, once; or null.</summary>
    internal string? TakeUnsaid()
    {
        List<string> unsaid = [.. _mayBe.Where(u => !u.IsSaid).Select(u => u.Name is { } name ? NotKnown(name)
            : $"It is not known whether a tag was created at {Trouble.Clock(u.At, _time)}: the app did not hear from Azure DevOps. Look at Releases.")];
        Said();
        return unsaid.Count == 0 ? null : string.Join(' ', unsaid);
    }

    /// <summary>The person was told that it is not known whether a tag was created.</summary>
    internal void Said()
    {
        if (_mayBe.Any(u => !u.IsSaid))
        {
            _mayBe = [.. _mayBe.Select(u => u with { IsSaid = true })];
            Store();
            _ = Task.Run(_unsure.Flush);
        }
    }

    /// <summary>The words for a tag whose answer did not come.</summary>
    internal static string NotKnown(string name) => $"It is not known whether the tag {name} was created: the app did not hear from Azure DevOps. Look at Releases before you try again.";

    private bool IsOld(Unheard last) => _time.GetUtcNow() - last.At >= DeploymentStarts.MayTurnUpFor;

    // As they are now, with the one that is out, and whether the person was told of all of them.
    private void Store()
    {
        List<Unheard> all = _out is { } sent ? [.. _mayBe, sent] : _mayBe;
        _unsure.Note(_key, all.Count == 0 ? null : Stored(all));
        if (all.All(u => u.IsSaid))
        {
            _unsure.Said(_key);
        }
    }

    // Times only: no name, no commit.
    private static string Stored(List<Unheard> all) => string.Join(';', all.Select(u => u.At.ToString("O", CultureInfo.InvariantCulture)));

    private async Task CreateAsync(TagQuestion question, TagPermission permission)
    {
        Changed?.Invoke();
        var sent = NotSent($"{NothingCreated}: the app could not make it ready to send.");
        var sentAt = _time.GetUtcNow();
        using var look = new CancellationTokenSource();
        _giveUp = look.CancelAsync;
        try
        {
            var change = await LookAsync(question, permission, look.Token);
            sentAt = _time.GetUtcNow();
            sent = change ?? await SendAsync(question, permission, sentAt, look.Token);
        }
#pragma warning disable CA1031 // The send step tells whatever happens once it has begun. Should it not, the tag may be there.
        catch (Exception)
#pragma warning restore CA1031
        {
            sent = permission.WasUsed ? new SendResult(SendOutcome.MayHaveBeenSent) : sent;
        }
        finally
        {
            permission.End();
            (_permission, _confirmed, _out, _isClosed) = (null, null, null, false);
            _giveUp = null;
            await _givingUp;
        }

        if (sent.Outcome == SendOutcome.MayHaveBeenSent)
        {
            // Beside those before it, which may still turn up too.
            _mayBe = [.. _mayBe, new Unheard(sentAt, ++Moment, question.Name, question.Commit.Id)];
        }
        else
        {
            question.Problem = sent.Outcome == SendOutcome.Sent ? null : sent.Text;
        }

        Store();
        if (sent.Outcome is SendOutcome.Sent or SendOutcome.MayHaveBeenSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected)
        {
            _outdate();
        }

        Changed?.Invoke();
        Ended?.Invoke(question, sent);

        // Not a moment later: an app that is stopped now would say at its next start that this may have been created.
        await Task.Run(_unsure.Flush);
    }

    // Whether all that was shown still holds. Null: it does, and the person is still there.
    private async Task<SendResult?> LookAsync(TagQuestion question, TagPermission permission, CancellationToken cancellationToken)
    {
        if (!ReferenceEquals(_reads().Connection, question.Plan.Connection))
        {
            return OtherConnection;
        }

        return await LookedAsync(permission, async () => await ReadAsync(question.Plan.Wanted, question.Plan.Connection, cancellationToken) switch
        {
            TagLook.Not not => not.Why,
            TagLook.Found found => question.Plan.ChangeTo(found.Plan, _time) is { } changed ? $"{changed} It is read again: look at it once more." : null,
        });
    }

    // What a read found to be different, or why it could not be read; null when neither, and the person is still there.
    private async Task<SendResult?> LookedAsync(TagPermission permission, Func<Task<string?>> read)
    {
        SendResult? change;
        try
        {
            change = await read() is { } why ? new(SendOutcome.ChangedMeanwhile, $"{NothingCreated}: {why}") : null;
        }
        catch (OperationCanceledException) when (permission.IsOver)
        {
            return Gone();
        }
        catch (AdoApiException ex)
        {
            change = NotSent($"{NothingCreated}: what was shown could not be read again. {Trouble.Of(ex, ReadSubject.Versions, _time).Text}");
        }

        // Left or closed: that is the reason, whatever the reads that were given up say.
        return permission.IsOver ? Gone() : change;
    }

    /// <summary>Reads what there is to create. The tags it finds tell of one without an answer too.</summary>
    internal Task<TagLook> ReadAsync(TagWanted wanted, ActiveConnection connection, CancellationToken cancellationToken) =>
        TagPlan.ReadAsync(connection, wanted, ct => _reads().TargetsAsync(true, ct), _time, cancellationToken);

    /// <summary>The question for what was read, begun at <paramref name="moment"/>.</summary>
    internal TagQuestion Ask(TagPlan plan, int moment) => new(plan, moment, MayTurnUp, _time);

    private async Task<SendResult> SendAsync(TagQuestion question, TagPermission permission, DateTimeOffset at, CancellationToken cancellationToken)
    {
        // First on the phone: when Android stops the app before the answer, the next start says that it may have been created.
        _out = new Unheard(at, 0, null, null);
        Store();
        if (!await Task.Run(_unsure.Flush))
        {
            return NotSent($"{NothingCreated}: the phone could not store that a tag may be created, and it does that before it sends one. Try again.");
        }

        // The look before it took a while, and the branch and the tags were its first reads.
        if (permission.IsOver)
        {
            return Gone();
        }

        if (await LookedAsync(permission, () => question.Plan.LastChangeAsync(cancellationToken)) is { } change)
        {
            return change;
        }

        // Another project or profile meanwhile: this version is not of it.
        if (!ReferenceEquals(_reads().Connection, question.Plan.Connection))
        {
            return OtherConnection;
        }

        // From here on it is out, and the screen says that closing it takes nothing back.
        var sending = _send.CreateTagAsync(permission, question.Plan);
        Changed?.Invoke();
        return await sending switch
        {
            SendResult sent => sent,
            SendIsBusy => NotSent($"{NothingCreated}: a comment or a change is on its way. Try again when it is sent."),
        };
    }

    private static SendResult OtherConnection => NotSent($"{NothingCreated}: the connection or its team profile changed, or {WriteScopes.StartDeployments} was turned off.");

    private SendResult Gone() => NotSent(_isClosed ? ClosedWords : TagPermission.GoneWords);

    private static SendResult NotSent(string why) => new(SendOutcome.NotSent, why);

    /// <summary>A tag that was sent and not heard of.</summary>
    /// <param name="At">When it was sent.</param>
    /// <param name="Since">A read of the tags begun at this moment or later is from after it.</param>
    /// <param name="Name">Its name; null after a restart, as the phone stores none.</param>
    /// <param name="Commit">Its commit; null after a restart.</param>
    private sealed record Unheard(DateTimeOffset At, int Since, string? Name, string? Commit)
    {
        /// <summary>The person was told.</summary>
        public bool IsSaid { get; init; }
    }
}
