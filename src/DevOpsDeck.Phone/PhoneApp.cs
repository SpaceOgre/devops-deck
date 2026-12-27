using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.About;
using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Links;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Updates;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone;

/// <summary>What the phone gives the app.</summary>
/// <param name="Folder">A private folder that no backup takes: the settings and the lists.</param>
/// <param name="Secrets">Where the token is: the phone's own encrypted store.</param>
/// <param name="Time">The clock.</param>
/// <param name="Network">What sends the requests: <see cref="PhoneSession.Network"/>, or the invented answers of a fixture build.</param>
/// <param name="Version">The app's version.</param>
public sealed record PhoneEnvironment(string Folder, ISecretStore Secrets, TimeProvider Time, Func<HttpMessageHandler> Network, string Version)
{
    /// <summary>A fixture build: what it is connected to on its first start. Everything shown is invented, and the screens say so.</summary>
    public (PhoneConnection Connection, string Token)? Invented { get; init; }

    public bool IsInvented => Invented is not null;

    /// <summary>The commit the app was built from, in seven characters; null when the build does not say.</summary>
    public string? Commit { get; init; }

    /// <summary>The system and its version ("Android 16 (API 36)").</summary>
    public string SystemName { get; init; } = "Android";

    /// <summary>The phone's maker and model; null when it does not say.</summary>
    public string? Device { get; init; }

    public AboutVersion Build => new(Version, Commit);

    /// <summary>Whether release.yml built this app: only such a one looks for new versions.</summary>
    public bool IsRelease { get; init; }

    /// <summary>What sends the requests to GitHub in a test; null: a client of its own, or none in a fixture build.</summary>
    internal Func<HttpMessageHandler>? GitHub { get; init; }

    /// <summary>The key of a test; null: the one built into the app.</summary>
    internal Func<UpdateKey>? SigningKey { get; init; }

    /// <summary>What "Copy version details" copies: the build, the system and the phone, nothing else.</summary>
    public string VersionDetails => App.Shared.About.VersionDetails.Text($"{AboutWords.Name} for Android", Build, SystemName, Device);

    /// <summary>What encrypts the comments that are not sent; null: they are in memory only.</summary>
    public ITokenKeys? Keys { get; init; }

    /// <summary>What the phone says now, for the lock; null when it does not say, and then the app asks.</summary>
    public Func<PhoneMoment?> Moment { get; init; } = static () => null;

    /// <summary>How the phone makes a photo smaller; without one it adds only images that need not be.</summary>
    public Writing.MakeSmaller MakeSmaller { get; init; } = static (_, _, _) => new Writing.PhotoNotOpened();

    /// <summary>Whether the phone has a screen lock to ask for: without one no approval is answered in the app.</summary>
    public Func<bool> HasScreenLock { get; init; } = static () => false;
}

/// <summary>What is on screen.</summary>
public enum PhoneFront
{
    Lock,
    Connecting,
    Screens,
}

/// <summary>
/// The app without its screens: one for the process, so a screen Android makes anew shows what was there. What is on
/// screen is the first of these that is there (<see cref="Front"/>): the lock (<see cref="IsLocked"/>), connecting
/// (<see cref="Connecting"/>), the screens of <see cref="Navigation"/>.
/// </summary>
public sealed partial class PhoneApp : IDisposable
{
    private readonly SettingsFile _file;
    private readonly ProfileFile _profileFile;
    private KeptProfile? _kept;

    // A file that was chosen while the app was locked: its check reads the token, which waits for the lock.
    private (string Name, byte[] Content)? _chosen;
    private SettingsState _state;
    private bool _isStarted;
    private string? _goOnWith;

    // About a comment or a change that has ended, until a screen shows it; and what to do once it is taken.
    private (string Text, Action? Said)? _words;

    // Asking for a token because the stored one could not be read just then: it is tried again.
    private ConnectFlow? _waitsForToken;

    // Not on screen, and what the phone said when it left; null when that alone is enough to ask.
    private bool _isAway;
    private PhoneMoment? _left;
    private readonly AnswerSheets _answers;
    private readonly PullRequestSheets<VoteQuestion, PullRequestVote> _votes;
    private readonly PullRequestSheets<AutoCompleteQuestion, AutoCompleteChange> _autoComplete;
    private readonly PullRequestSheets<PublishQuestion, DraftChange> _publishing;

    public PhoneApp(PhoneEnvironment environment)
    {
        Environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _file = new SettingsFile(Path.Combine(environment.Folder, "settings.json"));
        (Settings, _state) = _file.Read();
        _profileFile = new ProfileFile(Path.Combine(environment.Folder, "team-profile.json"));
        _kept = _profileFile.Read();
        Follow();
        Lists = new ListStore(Path.Combine(environment.Folder, "lists"), Settings.RememberLists);
        Texts = new KeptTexts(Path.Combine(environment.Folder, "comments"), environment.Keys, environment.Time, Settings.RememberLists);
        Unsure = new UnsureChanges(Path.Combine(environment.Folder, "changes"), environment.Keys, Settings.RememberLists);
        IsLocked = Settings.AskFingerprint;
        Updates = new PhoneUpdates(environment);
        Links = new PhoneLinks(this);
        Navigation.Changed += WithdrawQuestion;
        Checking = new TokenCheckPage(this);
        Navigation.Changed += Checking.FollowStack;
        _answers = new AnswerSheets(this);
        _votes = new(this, s => s.Votes, q => new VoteAskSheet(q), s => (s as VoteAskSheet)?.Question);
        _autoComplete = new(this, s => s.AutoComplete, q => new AutoCompleteAskSheet(q), s => (s as AutoCompleteAskSheet)?.Question);
        _publishing = new(this, s => s.Publishing, q => new PublishAskSheet(q), s => (s as PublishAskSheet)?.Question);
    }

    /// <summary>Raised when another of the lock, connecting and the screens is there, or connecting or a setting changed.</summary>
    public event Action? Changed;

    public PhoneEnvironment Environment { get; }

    /// <summary>Whether there is a new version.</summary>
    public PhoneUpdates Updates { get; }

    public PhoneSettings Settings { get; private set; }

    public Navigation Navigation { get; } = new();

    /// <summary>The check of the stored token.</summary>
    public TokenCheckPage Checking { get; }

    /// <summary>Links from other apps.</summary>
    public PhoneLinks Links { get; }

    /// <summary>What the phone keeps of the lists.</summary>
    public ListStore Lists { get; }

    /// <summary>The comments that were begun and not sent.</summary>
    public KeptTexts Texts { get; }

    /// <summary>The changes of a state whose answer is not known.</summary>
    public UnsureChanges Unsure { get; }

    /// <summary>The connection, or null while there is none.</summary>
    public PhoneSession? Session { get; private set; }

    /// <summary>The team profile that was chosen, or null.</summary>
    public TeamProfile? Profile { get; private set; }

    /// <summary>Why the last chosen file was refused, in words, or null. The profile from before is still there.</summary>
    public string? ProfileRefusal { get; private set; }

    /// <summary>The steps of connecting while the person is in them, else null.</summary>
    public ConnectFlow? Connecting { get; private set; }

    /// <summary>Android has to say who it is first: nothing is shown, and the token is not read.</summary>
    public bool IsLocked { get; private set; }

    /// <summary>The lock is in front of everything.</summary>
    public PhoneFront Front => IsLocked ? PhoneFront.Lock : Connecting is not null ? PhoneFront.Connecting : PhoneFront.Screens;

    /// <summary>
    /// Left, and with the fingerprint on not decided yet whether it asks: nothing of it may be seen, and the token is not
    /// read. What is hidden from recent apps is covered too: they show the app itself for as long as Android has not stopped it.
    /// </summary>
    public bool IsCovered => _isAway && (Settings.AskFingerprint || BlocksScreenshots);

    /// <summary>It has left the screen: nothing new is shown or read until <see cref="Returned"/>.</summary>
    public bool IsAway => _isAway;

    /// <summary>It was opened in this process, so there is a place in it to go back to.</summary>
    internal bool WasOpened => _isStarted;

    /// <summary>What it is connected to, also before its first start has read the token; null while there is nothing.</summary>
    internal PhoneConnection? ConnectedTo => Settings.Connection ?? (_state == SettingsState.None ? Environment.Invented?.Connection : null);

    internal bool CouldNotReadSettings => _state == SettingsState.Unreadable;

    /// <summary>The page where the token can be revoked, for the browser.</summary>
    public Uri? TokenPage => Connecting?.TokenPage ?? ConnectFlow.TokenPageOf(Settings.Connection?.Organisation);

    /// <summary>There is a step back in the app; else Android's back leaves it.</summary>
    public bool CanGoBack => !IsLocked && !IsCovered && (Connecting?.CanGoBack ?? Navigation.CanGoBack);

    /// <summary>
    /// The organisation's address while a token is asked for, else null: people go to the browser there, and Android may
    /// stop the app meanwhile. Set before <see cref="StartAsync"/>, connecting begins at the token.
    /// </summary>
    public string? AddressToGoOnWith
    {
        get => Connecting is { Step: not ConnectStep.Address, IsFirst: true } flow ? flow.Address : null;
        set => _goOnWith = value;
    }

    // Not under a new token that the person has already given.
    private bool TriesAgain => _waitsForToken is { Step: ConnectStep.Token, IsChecking: false } && ReferenceEquals(_waitsForToken, Connecting);

    /// <summary>
    /// Connects with what was saved, or starts connecting. Asked at the start and at every return to the app: it does
    /// nothing while it is locked, or when it did, unless the stored token could not be read and may be readable now.
    /// </summary>
    public async Task StartAsync()
    {
        if (IsLocked || IsCovered)
        {
            return;
        }

        // The app is opened and in the person's hands: it may look, at most once a day.
        _ = Updates.LookIfDueAsync();
        if (_isStarted && !TriesAgain)
        {
            return;
        }

        _isStarted = true;
        if (_state == SettingsState.Unreadable)
        {
            // It may work now.
            (Settings, _state) = _file.Read();
            Lists.Turn(Settings.RememberLists);
            _ = Try(() => Texts.Turn(Settings.RememberLists));
            _ = Try(() => Unsure.Turn(Settings.RememberLists));
            Follow();
        }

        if (Settings is { Connection: not null, LeftUnheard: true })
        {
            // Android stopped the app while it waited to remove everything.
            EndDisconnect(NotHeard);
            return;
        }

        if (Settings.Connection is not { } saved)
        {
            if (_state == SettingsState.None && Environment.Invented is { } invented)
            {
                await SaveAsync(invented.Connection, invented.Token);
            }
            else
            {
                var flow = ConnectFlow.New(this, _state switch
                {
                    // It says that there is no connection: what is left of one has no other way to be removed.
                    SettingsState.Read => Joined(LeftWords(Try(() => Environment.Secrets.Delete(KeyOf(null))), Try(Lists.DeleteAll) & Try(Texts.DeleteAll) & Try(Unsure.DeleteAll) & ForgetProfile()), Settings.LeftUnheard ? NotHeard : null),
                    SettingsState.Unreadable => "The app could not read its settings, so it does not know what it was connected to. "
                        + "Close it and open it again. If that does not help, connect again, or remove everything from this phone.",
                    SettingsState.None => null,
                });
                if (_goOnWith is { } address)
                {
                    flow.UseAddress(address);
                }

                Begin(flow);
            }

            return;
        }

        var (token, problem, mayPass) = StoredToken(saved);
        if (token is not null)
        {
            _waitsForToken = null;
            await OpenAsync(saved, token);
        }
        else if (!TriesAgain || !mayPass)
        {
            AskForToken(saved, problem, mayPass);
        }
    }

    /// <summary>Opens the app when Android says who it is.</summary>
    /// <param name="ask">Android's own question; false when nobody was known.</param>
    public async Task UnlockAsync(Func<Task<bool>> ask)
    {
        if (await IsKnownAsync(ask))
        {
            IsLocked = false;
            await StartAsync();
            RaiseChanged();
        }
    }

    /// <summary>
    /// Turns the lock on when Android says who it is: a phone whose question does not work would close the app for good.
    /// </summary>
    /// <param name="ask">Android's own question; false when nobody was known.</param>
    public async Task TurnLockOnAsync(Func<Task<bool>> ask)
    {
        if (await IsKnownAsync(ask))
        {
            Set(s => s with { AskFingerprint = true });
        }
    }

    /// <summary>
    /// The app is leaving the screen, or something else is in front of it. Said again when it has left: the first time
    /// counts, but a screen that went off meanwhile makes it ask.
    /// </summary>
    public void Left()
    {
        Session?.Answers.Leave();
        LeavePullRequestWrites();
        var now = Environment.Moment();
        if (!_isAway)
        {
            (_isAway, _left) = (true, now);
        }
        else if (now is not { IsClosed: false })
        {
            _left = null;
        }

        RaiseChanged();

        // Android may stop the app from here on without another word.
        _ = Texts.Flush();
    }

    /// <summary>The app is on screen again: from here on it is locked, or shows what it did (<see cref="LockRule"/>).</summary>
    public void Returned()
    {
        if (_isAway)
        {
            LockWhen(LockRule.Asks(_left, Environment.Moment()));
            (_isAway, _left) = (false, null);
            RaiseChanged();

            // A start that came while it was covered did nothing.
            _ = StartAsync();
        }
    }

    /// <summary>The app is opened anew, though its process was still there.</summary>
    public void OpenedAnew()
    {
        LockWhen(true);

        // The line that offered it is gone with the screens.
        Session?.States.DropUndo();
        RaiseChanged();
    }

    // The line that offers Undo lies over every screen, so over the lock as well: nobody goes back on a change from there.
    private void LockWhen(bool asks)
    {
        IsLocked |= Settings.AskFingerprint && asks;
        if (IsLocked)
        {
            Session?.States.DropUndo();
            Session?.Answers.Leave();
            LeavePullRequestWrites();
        }
    }

    public void Back()
    {
        if (!IsLocked)
        {
            if (Connecting is { } connecting)
            {
                connecting.Back();
            }
            else if (Navigation.Top is CommentScreen comment && Session?.Comment(comment).Suggestions is { IsShown: true } list)
            {
                list.Dismiss();
            }
            else if (Navigation.Top is CommentScreen looked && Session?.Comment(looked) is { LooksAtTheirs: true } page)
            {
                page.LookAtTheirs(looks: false);
            }
            else
            {
                Navigation.Back();
            }
        }
    }

    // Some phones ask with a screen of their own, which the app is left for, and the answer can come before the app is back:
    // that answer is no reason to ask again. The app stays away and covered, and its time away counts from the answer.
    private async Task<bool> IsKnownAsync(Func<Task<bool>> ask)
    {
        var isKnown = await ask();
        if (isKnown && _isAway)
        {
            _left = Environment.Moment();
        }

        return isKnown;
    }

    /// <summary>A new token for the same connection.</summary>
    public void PasteNewToken()
    {
        if (Settings.Connection is { } saved)
        {
            StayConnected();
            Begin(ConnectFlow.NewToken(this, saved));
        }
    }

    /// <summary>Another project or team, with the token the phone has.</summary>
    public void ChooseProject()
    {
        if (Settings.Connection is { } saved)
        {
            StayConnected();
            var (token, problem, mayPass) = StoredToken(saved);
            if (token is null)
            {
                AskForToken(saved, problem, mayPass);
            }
            else
            {
                Begin(ConnectFlow.AnotherProject(this, saved, token));
            }
        }
    }

    /// <summary>Opens the screen of the stored token's check, and checks: the tap on its row in Settings.</summary>
    public Task CheckTokenAsync()
    {
        Navigation.Push(new TokenCheckScreen());
        return Checking.CheckAsync();
    }

    /// <summary>Changes the settings, and what depends on them.</summary>
    public void Set(Func<PhoneSettings, PhoneSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        Settings = change(Settings);

        // The file that could not be read may still say more than is known here: only a new connection replaces it.
        if (_state != SettingsState.Unreadable)
        {
            Write(Settings);
        }

        if (Lists.IsOn != Settings.RememberLists)
        {
            Lists.Turn(Settings.RememberLists);
        }

        _ = Try(() => Texts.Turn(Settings.RememberLists));
        _ = Try(() => Unsure.Turn(Settings.RememberLists));
        RaiseChanged();
    }

    /// <summary>
    /// A file was chosen as the team profile. It is checked before anything is replaced, and stays on the phone: it is not
    /// sent anywhere. While the app is locked it waits.
    /// </summary>
    /// <param name="fileName">What Android calls it.</param>
    /// <param name="content">The file, or its first <see cref="TeamProfile.MaxBytes"/> and one more; null when it could not be opened.</param>
    public void ChooseProfile(string? fileName, byte[]? content)
    {
        _chosen = content is null ? null : (TeamProfile.Plain(fileName), content);
        ProfileRefusal = content is null ? TeamProfile.NotReadable : null;
        RaiseChanged();
    }

    /// <summary>Removes the team profile from the phone.</summary>
    public void RemoveProfile()
    {
        ProfileRefusal = ForgetProfile() ? null : "Android could not remove the file. Try again.";
        Session?.Use(null);
        RaiseChanged();
    }

    /// <summary>Nothing of the app may be in a screenshot: as chosen in Settings, and while a token is typed or pasted.</summary>
    public bool BlocksScreenshots => Settings.HideContent || Connecting is { Step: ConnectStep.Token };

    public void Dispose()
    {
        _isDisposed = true;
        IsDisconnecting = false;
        Checking.Leave();
        Connecting?.Dispose();
        Session?.Dispose();
        Updates.Dispose();
    }

    // How often a session that waits to be opened anew looks whether the writing has ended.
    private static readonly TimeSpan _looksAgainAfter = TimeSpan.FromMilliseconds(500);

    private bool _isDisposed;

    /// <summary>Keeps a checked token and what it is for, and opens the app with them.</summary>
    internal async Task SaveAsync(PhoneConnection connection, string token)
    {
        StayConnected();
        var before = Settings.Connection;
        var wasUnknown = _state == SettingsState.Unreadable;
        if (_state == SettingsState.None)
        {
            // From here on a start finds settings, and without a connection in them it removes a token that was left.
            Write(Settings);
        }

        // What was found out about the token goes with it, so the one there was is read before it is replaced.
        var notes = NotesFor(connection, token);
        Checking.Leave();

        // The token first: a connection without one asks for it. The phone's store has room for one and keeps the one it has
        // until the new one is in its place, so nothing is deleted here, also not for another organisation.
        Environment.Secrets.Write(KeyOf(connection.Organisation), token);

        // Another person, project or team: other lists, and what was open is of the one before.
        if (wasUnknown || before is not null && before with { UserName = null } != connection with { UserName = null })
        {
            Lists.DeleteAll();
            ForgetImage();
            Navigation.Go(Place.MyWork);
        }

        // What was begun stays with a new token and in another project, but only for the person who wrote it.
        Texts.KeepOnlyOf(connection.Organisation, connection.UserId);
        Unsure.KeepOnlyOf(connection.Organisation, connection.UserId);

        var settings = Settings with { Connection = connection, LeftUnheard = false, AboutToken = notes, ChangePullRequests = Settings.ChangePullRequests && IsForTheSame(before, connection) };
        Write(settings);
        Settings = settings;
        Follow();
        await OpenAsync(connection, token);
    }

    // What was turned on was turned on for one person in one project. A new token or another team is still that.
    private static bool IsForTheSame(PhoneConnection? before, PhoneConnection now) =>
        before is not null && KeyOf(before.Organisation) == KeyOf(now.Organisation) && before.UserId == now.UserId && before.ProjectId == now.ProjectId;

    // The same token in the same organisation keeps what its writes showed; what it reads was asked of one project and team.
    private TokenNotes? NotesFor(PhoneConnection next, string token)
    {
        if (Settings.Connection is not { } before || Settings.AboutToken is not { } notes
            || KeyOf(before.Organisation) != KeyOf(next.Organisation) || StoredToken(before).Token != token)
        {
            return null;
        }

        return before.ProjectId == next.ProjectId && before.TeamId == next.TeamId ? notes : notes with { Check = null };
    }

    /// <summary>
    /// Opens the session anew after a check, as a start does, so that what was refused, or waited for, is asked again when it
    /// is shown. While something is being written it waits until that has ended. Not while the person is connecting.
    /// </summary>
    internal async Task AskAgainAsync(PhoneSession session, string token)
    {
        while (!_isDisposed && ReferenceEquals(Session, session) && session.IsWriting)
        {
            await Task.Delay(_looksAgainAfter, Environment.Time);
        }

        if (!_isDisposed && ReferenceEquals(Session, session) && Connecting is null && Settings.Connection is { } saved)
        {
            await OpenAsync(saved, token);
        }
    }

    /// <summary>Back from connecting to the connection there is.</summary>
    internal void LeaveConnecting() => Begin(null);

    /// <summary>The stored token of a fixture build, which looks for it in the phone's files; null in any other build.</summary>
    public string? InventedToken => Environment.IsInvented && Settings.Connection is { } saved ? StoredToken(saved).Token : null;

    // The organisation is part of the key, and the store binds the token to its key: a token cannot be read for another.
    private static string KeyOf(string? organisation) =>
        AdoOrganization.TryParse(organisation, out var parsed, out _) ? "token " + parsed.BaseUri.AbsoluteUri.ToUpperInvariant() : "token";

    private static bool Try(Action remove)
    {
        try
        {
            remove();
            return true;
        }
        catch (Exception ex) when (ex is SecretStoreException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // What could not be removed, and what the person can do about it; null when all of it is gone.
    private static string? LeftWords(bool isTokenGone, bool isRestGone) => (isTokenGone, isRestGone) switch
    {
        (true, true) => null,
        (true, false) => "The token is removed, but Android could not remove everything else. Clear the storage of this app in Android's settings.",
        _ => "Android could not remove the token from this phone. Revoke it in Azure DevOps, and clear the storage of this app in Android's settings.",
    };

    private void Write(PhoneSettings settings)
    {
        _file.Write(settings);
        _state = SettingsState.Read;
    }

    private void AskForToken(PhoneConnection saved, string problem, bool mayPass)
    {
        var flow = ConnectFlow.NewToken(this, saved, problem);
        _waitsForToken = mayPass ? flow : null;
        Begin(flow);
    }

    internal (string? Token, string Problem, bool MayPass) StoredToken(PhoneConnection saved)
    {
        try
        {
            return (Environment.Secrets.Read(KeyOf(saved.Organisation)), "The phone has no token any more. Paste a new one: your settings are kept.", false);
        }
        catch (SecretStoreException ex) when (ex.MayPass)
        {
            return (null, $"{ex.Message} Unlock the phone, leave the app and come back: it tries again. If that does not help, paste a new token. Your settings are kept.", true);
        }
        catch (SecretStoreException ex)
        {
            return (null, $"{ex.Message} Paste a new token: your settings are kept.", false);
        }
    }

    private async Task OpenAsync(PhoneConnection connection, string token)
    {
        Session?.Dispose();
        var session = Session = PhoneSession.Open(connection, token, Environment.Network(), Lists, Environment.Time, Texts, Unsure);
        session.CommentEnded += (page, result) => Ended(session, page, result);
        session.Send.Ended = (write, outcome) =>
        {
            // One of a connection that is gone says nothing about the token of now.
            if (ReferenceEquals(Session, session))
            {
                Checking.Note(write, outcome);
            }
        };
        session.States.Asks += move => Ask(session, move);
        session.States.Changed += () => CloseQuestion(session);
        session.States.Ended += (move, result, now) => Ended(session, move, result, now);
        // Only of the connection there is, and of the switch as it is at that moment.
        session.Send.MayChangePullRequests = () => ReferenceEquals(Session, session) && !IsDisconnecting && Settings.ChangePullRequests;
        _answers.Follow(session);
        _votes.Follow(session);
        _autoComplete.Follow(session);
        _publishing.Follow(session);
        session.Use(Profile?.Used, Profile?.Added ?? default);
        await session.Lists.ShowStoredAsync();
        await session.Sprints.ShowStoredAsync();
        await session.Code.ShowStoredAsync();
        await session.Wiki.ShowStoredAsync();
        var project = session.Pipelines.Project;
        session.Pipelines.Follow(new PipelineRunSettings(Hidden: Settings.HiddenPipelines).HiddenIn(project), ids =>
        {
            if (ReferenceEquals(Session, session))
            {
                Set(s => s with { HiddenPipelines = new PipelineRunSettings(Hidden: s.HiddenPipelines).WithHidden(project, ids).Hidden });
            }
        });
        await session.Pipelines.ShowStoredAsync();
        await session.MyRuns.ShowStoredAsync();
        await session.ShowStoredTeamAsync();
        await Texts.LoadAsync();
        await session.ReadUnsureAsync();

        // Disconnected meanwhile: connecting is on screen, and stays.
        if (ReferenceEquals(Session, session))
        {
            Begin(null);
        }
    }

    /// <summary>
    /// From the screen of a comment that may have been sent to the comments of its item, all of them, which are read again: whether
    /// it is there is for the person to see.
    /// </summary>
    public Task LookAsync(CommentPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var reading = page.ReadCommentsAsync();
        Navigation.Back();
        if (Navigation.Top is WorkItemScreen item && page.Screen is { On: CommentOn.WorkItem } onItem && onItem.Id == item.Id)
        {
            Navigation.Replace(item with { Tab = WorkItemTab.Discussion });
        }
        else if (Navigation.Top is PullRequestScreen pr && page.Screen is { On: CommentOn.PullRequest } onPullRequest && onPullRequest.Id == pr.Id)
        {
            // Also in a thread that somebody has resolved since.
            Navigation.Replace(pr with { Tab = PullRequestTab.Comments, AllThreads = true });
        }

        return reading;
    }

    /// <summary>One line about a comment or a change that has ended, for a few seconds on the screen, once; null when there is none, or nothing may be seen.</summary>
    public string? TakeWords()
    {
        if (Front != PhoneFront.Screens || IsAway)
        {
            return null;
        }

        if (_words is not var (text, said))
        {
            // Not in place of a line that offers Undo: it waits.
            return Session?.States is { Undo: null } states ? states.TakeUnsaid() ?? Session.Answers.TakeUnsaid() ?? Session.PullRequestWrites.Select(w => w.TakeUnsaid()).FirstOrDefault(w => w is not null) : null;
        }

        _words = null;
        said?.Invoke();
        return text;
    }

    /// <summary>One line for the next <see cref="TakeWords"/>, in place of the one that waits.</summary>
    /// <param name="words">The line.</param>
    /// <param name="said">Called when it is taken: the person is told then, and not before.</param>
    internal void Say(string words, Action? said = null)
    {
        // The next result takes the place of the one that could be undone.
        Session?.States.DropUndo();
        _words = (words, said);
    }

    // The person may have gone on meanwhile. The screen under theirs is never changed: only words come.
    private void Ended(PhoneSession session, CommentPage page, SendResult result)
    {
        if (Session != session)
        {
            // Disconnected, or another project, meanwhile. A text that is still kept says how it stands.
            return;
        }

        // The next result takes the place of the one that could be undone.
        session.States.DropUndo();
        var isOnTop = Navigation.Top == page.Screen;
        var words = page.Edit is { Words: var edited } ? EndOfEdit(page, edited, result, isOnTop) : result.Outcome != SendOutcome.Sent && isOnTop ? null : result.Outcome switch
        {
            SendOutcome.Sent => $"Commented on {page.Name}.",
            SendOutcome.MayHaveBeenSent => $"The comment on {page.Name} may have been sent. Look in the discussion before you send it again.",
            SendOutcome.NotSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected or SendOutcome.Refused or SendOutcome.TokenRefused when page.MayHaveBeenSent is not null => $"The comment on {page.Name} was not sent this time, but the try before may have been. Look in the discussion before you send it again.",
            SendOutcome.Refused when page.NeedsCode => $"Azure DevOps refused an image of the comment on {page.Name}, so it was not sent: the token may lack {WriteScopes.Code}. The text is kept.",
            SendOutcome.Refused => $"Azure DevOps refused the comment on {page.Name}: the token may only read, or you may not comment there. The text is kept.",
            SendOutcome.TokenRefused => $"The comment on {page.Name} was not sent: Azure DevOps no longer accepts the token. The text is kept.",
            SendOutcome.NotSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected => $"The comment on {page.Name} was not sent. The text is kept.",
        };
        _words = words is null ? null : (words, null);
        if (isOnTop && result.Outcome == SendOutcome.Sent)
        {
            Navigation.Back();
        }
        else if (isOnTop && result.Outcome == SendOutcome.Refused)
        {
            Navigation.Push(new WriteRefusedSheet(page.NeedsCode));
        }

        RaiseChanged();
    }

    private static string? EndOfEdit(CommentPage page, EditWords edited, SendResult result, bool isOnTop) => isOnTop && result.Outcome != SendOutcome.Sent ? null : result.Outcome switch
    {
        SendOutcome.Sent => $"Saved {edited.Mine}.",
        SendOutcome.MayHaveBeenSent => $"It is not known whether y{edited.Change[1..]} was saved. The text is kept.",
        SendOutcome.ChangedMeanwhile => $"{edited.Change} was not saved: {edited.It} is not as you opened it any more. The text is kept.",
        SendOutcome.Refused when page is { NeedsCode: true, WasImageRefused: true } =>
            $"Azure DevOps refused an image of y{edited.Change[1..]}, so it was not saved: the token may lack {WriteScopes.Code}. The text is kept.",
        SendOutcome.Refused when page.NeedsCode => $"Azure DevOps refused y{edited.Change[1..]}: the token may lack {WriteScopes.Code}, or you may not change it. The text is kept.",
        SendOutcome.Refused => $"Azure DevOps refused y{edited.Change[1..]}: the token may only read, or you may not change it. The text is kept.",
        SendOutcome.TokenRefused => $"{edited.Change} was not saved: Azure DevOps no longer accepts the token. The text is kept.",
        SendOutcome.NotSent or SendOutcome.Rejected => $"{edited.Change} was not saved. The text is kept.",
    };

    private void Ask(PhoneSession session, StateMove move)
    {
        if (Session != session || Front != PhoneFront.Screens)
        {
            session.States.Withdraw();
        }
        else if (Navigation.Top is StateSheet or StateAskSheet)
        {
            // Undo was tapped while a choice or a question was open: one sheet, not two.
            Navigation.Replace(new StateAskSheet(move));
        }
        else
        {
            Navigation.Push(new StateAskSheet(move));
        }
    }

    // A question that is closed is not asked any more, however it was closed, and one that is not asked any more closes.
    private void WithdrawQuestion()
    {
        if (Session?.States is { Asking: { } move } states && !Navigation.Stack.Contains(new StateAskSheet(move)))
        {
            states.Withdraw();
        }
    }

    private void CloseQuestion(PhoneSession session)
    {
        if (Session == session && Navigation.Top is StateAskSheet { Move: var shown } && shown != session.States.Asking)
        {
            _ = Navigation.Back();
        }
    }

    // Said over whatever is on the screen: the item's own page says why too, but at its top, which may be out of sight.
    private void Ended(PhoneSession session, StateMove move, SendResult result, string? now)
    {
        if (Session != session)
        {
            return;
        }

        var isOnTop = Navigation.Top is WorkItemScreen shown && shown.Id == move.Id;
        var words = result.Outcome switch
        {
            SendOutcome.Sent when now is null => $"{move.Id} was changed. Azure DevOps did not say its new revision, so there is no Undo.",
            SendOutcome.Sent => $"{move.Id} is now {now}.",
            SendOutcome.MayHaveBeenSent => $"{move.Id} may have been changed to {move.Target.Name}: the app did not hear from Azure DevOps. {(isOnTop ? "It is read again." : "Open it to see its state.")}",
            SendOutcome.Refused when isOnTop => null,
            SendOutcome.Refused => $"Azure DevOps refused to change {move.Id}: the token may only read, or you may not change it.",
            SendOutcome.NotSent or SendOutcome.ChangedMeanwhile or SendOutcome.Rejected or SendOutcome.TokenRefused => $"{move.Id} is not changed to {move.Target.Name}. {result.Text}",
        };
        _words = words is null ? null : (words, result.Outcome == SendOutcome.MayHaveBeenSent ? () => session.States.Said(move.Id) : null);
        if (isOnTop && result.Outcome == SendOutcome.Refused)
        {
            Navigation.Push(new WriteRefusedSheet());
        }

        RaiseChanged();
    }

    // Whether the profile is for what the phone is connected to can change with each of them.
    private void Follow() =>
        Profile = _kept is { } kept && Settings.Connection is { } connection ? TeamProfile.Of(kept, connection) : null;

    private bool ForgetProfile()
    {
        (_kept, _chosen, Profile, ProfileRefusal) = (null, null, null, null);
        return Try(_profileFile.Delete);
    }

    private void TakeProfile()
    {
        if (IsLocked || _isAway || _chosen is not var (name, content))
        {
            return;
        }

        _chosen = null;
        if (Settings.Connection is not { } connection)
        {
            return;
        }

        if (!TeamProfile.TryAccept(name, content, connection, text => StoredToken(connection).Token is { Length: >= 4 } token && text.Contains(token, StringComparison.Ordinal), out var text, out var error))
        {
            ProfileRefusal = error;
            return;
        }

        var kept = new KeptProfile(name, Environment.Time.GetUtcNow(), text);
        if (!Try(() => _profileFile.Write(kept)))
        {
            ProfileRefusal = "Android could not keep the file. The phone may be full.";
            return;
        }

        _kept = kept;
        Follow();
        Session?.Use(Profile?.Used, Profile?.Added ?? default);
    }

    private void Begin(ConnectFlow? connecting)
    {
        if (Connecting is { } before)
        {
            before.Changed -= RaiseChanged;
            before.Dispose();
        }

        Connecting = connecting;
        if (connecting is not null)
        {
            connecting.Changed += RaiseChanged;
        }

        RaiseChanged();
    }

    // A link that waits first: the screen under it is not made, so nothing is read for it.
    internal void RaiseChanged()
    {
        TakeProfile();
        TakeImages(Session);
        Links.Open();
        Changed?.Invoke();
    }
}
