using System.Globalization;
using System.Net;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using DevOpsDeck.Phone.Code;
using DevOpsDeck.Phone.Links;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.Phone.Pipelines;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Requests;
using DevOpsDeck.Phone.Search;
using DevOpsDeck.Phone.Sprints;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Wiki;
using DevOpsDeck.Phone.WorkItems;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Connection;

/// <summary>
/// The phone while it is connected: the lists and the pages that are open. Its transport is the only one, and every
/// request in it passes <see cref="RequestGuard"/>.
/// </summary>
public sealed class PhoneSession : IDisposable
{
    private readonly HttpClient _client;
    private readonly ActiveConnection _connection;
    private readonly Dictionary<int, PullRequestPage> _pullRequests = [];
    private readonly Dictionary<int, WorkItemPage> _workItems = [];
    private readonly Dictionary<CodeFolderScreen, FolderPage> _folders = [];
    private readonly Dictionary<CodeFileScreen, CodeFilePage> _files = [];
    private readonly Dictionary<Guid, BranchesPage> _branches = [];
    private readonly Dictionary<WikiPageScreen, WikiReadPage> _wikiPages = [];
    private readonly Dictionary<int, RunPage> _runs = [];
    private readonly Dictionary<Guid, ApprovalPage> _approvals = [];
    private readonly AnsweredApprovals _answered;
    private readonly Dictionary<LogScreen, LogPage> _logs = [];
    private readonly Dictionary<CommentScreen, CommentPage> _comments = [];
    private readonly KeptTexts _texts;
    private readonly UnsureChanges _unsure;
    private readonly SendStep _send;
    private readonly TapQueue _taps = new();
    private ConnectionProfile? _profile;
    private readonly ListStore _store;
    private readonly Dictionary<SearchScreen, SearchPage> _searches = [];

    private WikiSearchPage? _wikiSearch;

    // The search that was last in sight: a file opened from a hit looks for its words.
    private SearchPage? _searching;

    private PhoneSession(PhoneConnection saved, AdoOrganization organisation, string token, HttpMessageHandler network, ListStore store, KeptTexts texts, UnsureChanges unsure, TimeProvider time, PullChoices choices, IViewedFileStore marks)
    {
        Saved = saved;
        _marks = new ViewedMarkWrites(marks);
        Time = time;
        _store = store;
        (_texts, _unsure) = (texts, unsure);
        var permit = new WritePermit();
        _client = ClientFor(organisation, saved.Project, network, permit, () => _send?.MayStartDeployments() == true ? Team?.Connection.Profile : null);
        var http = new AdoHttp(_client, organisation, new PatCredential(token), Options(time));
        _send = new SendStep(http, permit, saved.Project, saved.ProjectId, time);
        _connection = new ActiveConnection(http, saved.Project, saved.ProjectId, saved.Team, saved.TeamId, saved.UserId, userName: saved.UserName);
        _answered = AnsweredApprovals.For(_connection);
        Lists = new PhoneLists(_connection, store, time, choices);
        Sprints = new SprintsPage(_connection, Lists, store, time);
        Code = new RepositoriesPage(_connection, Lists, store, time);
        Wiki = new WikiTreePage(_connection, store, time);
        CodePlace = new CodePlace(Code, Wiki);
        Pipelines = new PipelinesPage(_connection, store, time);
        MyRuns = new MyRuns(_connection, Lists, Pipelines, _answered, store, time);
        Images = new OrganisationImages(http);
        Pictures = new PersonPictures(_connection);
        States = new StateChanges(_send, unsure, id => new ChangeFor(saved.Organisation, saved.UserId, saved.ProjectId, id), Outdate, ReadItemAgainAsync);
        var turn = new PullRequestTurn();
        Votes = new PullRequestVotes(
            _send, unsure, id => new ChangeFor(saved.Organisation, saved.UserId, saved.ProjectId, id, IsPullRequest: true), _connection, time, Lists.OutdatePullRequests, turn);
        AutoComplete = new PullRequestAutoComplete(
            _send, unsure, id => new ChangeFor(saved.Organisation, saved.UserId, saved.ProjectId, id, IsPullRequest: true, IsAutoComplete: true), _connection, () => _profile, time, Lists.OutdatePullRequests, turn);
        Publishing = new PullRequestPublish(
            _send, unsure, id => new ChangeFor(saved.Organisation, saved.UserId, saved.ProjectId, id, IsPullRequest: true, IsPublish: true), _connection, time, Lists.OutdatePullRequests, turn);
        PullRequestWrites = [Votes, AutoComplete, Publishing];
        Likes = new CommentLikes(_send, _connection, _taps);
        Reactions = new ReactionTaps(_send, _taps);
        OwnComments = new OwnComments(_connection, texts, KeptFor, () => _send.MayChangePullRequests());
        Answers = new ApprovalAnswers(
            _send, unsure, texts, id => new ChangeFor(saved.Organisation, saved.UserId, saved.ProjectId, 0, id),
            (id, approves) => new KeptFor(saved.Organisation, saved.UserId, saved.ProjectId, approves ? CommentOn.Approving : CommentOn.Rejecting, 0, id), _answered, time, OutdateApproval);
        Starts = new DeploymentStarts(
            _send, unsure, pipeline => new ChangeFor(saved.Organisation, saved.UserId, saved.ProjectId, pipeline, IsDeployment: true),
            () => new DeploymentReads(() => _send.MayStartDeployments() ? Team : null, _answered, time), time, OutdateRuns);
        Tags = new VersionTags(
            _send, unsure, new ChangeFor(saved.Organisation, saved.UserId, saved.ProjectId, 0, IsTag: true),
            () => new DeploymentReads(() => _send.MayStartDeployments() ? Team : null, _answered, time), time, OutdateVersions);
    }

    private readonly ViewedMarkWrites _marks;

    /// <summary>Starting a deployment.</summary>
    public DeploymentStarts Starts { get; }

    /// <summary>Tagging a version.</summary>
    public VersionTags Tags { get; }

    /// <summary>A comment that was on its way has ended, whether its screen is still there or not.</summary>
    internal event Action<CommentPage, SendResult>? CommentEnded;

    public PhoneConnection Saved { get; }

    public string OrganisationName => _connection.Organization.Name;

    /// <summary>What sends the writes.</summary>
    internal SendStep Send => _send;

    /// <summary>
    /// Something is being written, asked about, or can still be undone: the session is not opened anew under it, as its button
    /// would go dead.
    /// </summary>
    internal bool IsWriting => _send.IsBusy || States.IsPending || Answers.Asking is not null || Answers.IsAnySending || Starts.Asking is not null || Starts.IsChecking || Starts.IsAnySending || Tags.IsAnySending || _taps.OnItsWay is not null || PullRequestWrites.Any(w => w.IsWriting) || _comments.Values.Any(c => c.IsBusy);

    /// <summary>The write that is on its way, or null: the person does not go to another project under it.</summary>
    internal OnItsWay? OnItsWay => _comments.Values.Select(c => c.OnItsWay).FirstOrDefault(o => o is not null) ?? States.OnItsWay ?? Answers.OnItsWay ?? Starts.OnItsWay ?? Tags.OnItsWay ?? _taps.OnItsWay
        ?? PullRequestWrites.Select(w => w.OnItsWay).FirstOrDefault(o => o is not null);

    // What a write can change of the lists.
    private IEnumerable<ILoad> Written => new ILoad?[] { Lists.ToReview, Lists.Created, Lists.AllActive, Lists.WorkItems, MyRuns.Approvals, MyRuns.Failed, Sprints.Now, Pipelines.Runs, Team?.Deployments?.Runs, Team?.Releases?.Versions }.OfType<ILoad>();

    private IEnumerable<ILoad> Places => [.. Written, Code.All, Wiki.Wikis];

    // Any place knows how long to wait. Only My work can tell a refused token from a scope that is missing: it asks for several.
    private Trouble? Stops => Places.Select(l => l.Trouble).Where(t => t?.Kind == TroubleKind.AskedToWait).Append(Lists.TroubleOf(Place.MyWork)).FirstOrDefault(t => t?.StopsReading(Time) == true);

    /// <summary>
    /// The person comes here from another project, and what is stored is shown already. What Azure DevOps said to
    /// <paramref name="before"/> about waiting or the token holds here too, and what is stored counts as read when it is new enough.
    /// </summary>
    /// <param name="before">The session of the other project.</param>
    /// <param name="since">From when on a stored list is not read again by the switch.</param>
    /// <param name="wrote">When the app last wrote something to this project, or null.</param>
    internal void ComeFrom(PhoneSession before, DateTimeOffset since, DateTimeOffset? wrote)
    {
        foreach (var load in Written)
        {
            load.Settle(since, wrote);
        }

        if (before.Stops is { } stops)
        {
            foreach (var load in Places)
            {
                load.Hold(stops);
            }
        }
    }

    public TimeProvider Time { get; }

    public PhoneLists Lists { get; }

    /// <summary>The Sprints place.</summary>
    public SprintsPage Sprints { get; }

    /// <summary>The Code place's tab with the code.</summary>
    public RepositoriesPage Code { get; }

    /// <summary>Its tab with the wiki.</summary>
    public WikiTreePage Wiki { get; }

    /// <summary>The Code place: which of the two tabs there are, and which is shown.</summary>
    public CodePlace CodePlace { get; }

    /// <summary>The Pipelines place.</summary>
    public PipelinesPage Pipelines { get; }

    /// <summary>What My work has of the pipelines.</summary>
    public MyRuns MyRuns { get; }

    /// <summary>What a team profile adds; null while none is used.</summary>
    public TeamPages? Team { get; private set; }

    /// <summary>A team profile is used, whether or not it gives the Pipelines place more tabs.</summary>
    public bool HasProfile => _profile is not null;

    /// <summary>Changing the state of a work item.</summary>
    public StateChanges States { get; }

    /// <summary>My vote on a pull request.</summary>
    public PullRequestVotes Votes { get; }

    /// <summary>Setting and cancelling auto-complete.</summary>
    public PullRequestAutoComplete AutoComplete { get; }

    /// <summary>Publishing a draft of mine.</summary>
    public PullRequestPublish Publishing { get; }

    /// <summary>Liking comments of pull requests.</summary>
    public CommentLikes Likes { get; }

    /// <summary>Reacting to a comment on a work item.</summary>
    public ReactionTaps Reactions { get; }

    /// <summary>All of them, one at a time.</summary>
    internal IReadOnlyList<IPullRequestWrite> PullRequestWrites { get; }

    /// <summary>The own comments of an item, and the way to change them.</summary>
    public OwnComments OwnComments { get; }

    /// <summary>Answering an approval that waits for me.</summary>
    public ApprovalAnswers Answers { get; }

    /// <summary>The pictures of descriptions and comments.</summary>
    public IMarkdownImages Images { get; }

    /// <summary>People's pictures.</summary>
    public PersonPictures Pictures { get; }

    /// <param name="saved">What to connect to.</param>
    /// <param name="token">The token; kept in memory by the transport only.</param>
    /// <param name="network">What sends the requests: <see cref="Network"/>, or the invented answers.</param>
    /// <param name="store">What the phone keeps.</param>
    /// <param name="time">The clock.</param>
    /// <param name="texts">The comments that are not sent; null: in memory only.</param>
    /// <param name="unsure">The changes without an answer; null: in memory only.</param>
    /// <param name="choices">Each project's pull request tab and filter; null: this session's own.</param>
    public static PhoneSession Open(PhoneConnection saved, string token, HttpMessageHandler network, ListStore store, TimeProvider time, KeptTexts? texts = null, UnsureChanges? unsure = null, PullChoices? choices = null, IViewedFileStore? marks = null)
    {
        ArgumentNullException.ThrowIfNull(saved);
        return AdoOrganization.TryParse(saved.Organisation, out var organisation, out var error)
            ? new PhoneSession(saved, organisation, token, network, store, texts ?? new KeptTexts(null, null, time, isOn: false), unsure ?? new UnsureChanges(null, null, isOn: false), time, choices ?? new PullChoices(), marks ?? new InMemoryViewedFileStore())
            : throw new ArgumentException(error, nameof(saved));
    }

    /// <summary>
    /// The network of a real build. It follows no redirect, unlike the desktop app's: every address is checked before it is
    /// sent to, and a 307 would send a question's body once more to wherever it names.
    /// </summary>
    public static HttpMessageHandler Network() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        EnableMultipleHttp2Connections = true,
    };

    /// <summary>Another team profile, or none, took the place of the one there was: what was chosen with that one is over.</summary>
    internal event Action? TeamReplaced;

    /// <summary>
    /// Uses a team profile, or none. The deployments and the releases have a connection of their own with it: every other
    /// screen reads and says the same with a profile as without one.
    /// </summary>
    internal void Use(ConnectionProfile? profile, DateTimeOffset since = default)
    {
        var wasThere = Team is not null;
        // What is asked was worked out with the profile before.
        Starts.Withdraw();
        Starts.Leave();
        Tags.Withdraw();
        Tags.Leave();
        _profile = profile;
        Team?.Stop();
        Team = profile is { HasDeployments: true } or { HasVersioning: true }
            ? new TeamPages(new ActiveConnection(_connection.Session, Saved.Project, Saved.ProjectId, Saved.Team, Saved.TeamId, profile), _connection, Starts, Tags, _store, Time, since)
            : null;
        foreach (var page in _approvals.Values)
        {
            page.Follow();
        }

        if (wasThere)
        {
            TeamReplaced?.Invoke();
        }
    }

    internal Task ShowStoredTeamAsync() => Team?.ShowStoredAsync() ?? Task.CompletedTask;

    /// <summary>The page of a pull request: the same one while it is open.</summary>
    public PullRequestPage PullRequest(int id)
    {
        if (!_pullRequests.TryGetValue(id, out var page))
        {
            _pullRequests[id] = page = new PullRequestPage(id, _connection, Lists, Time)
            {
                Moment = () => Votes.Moment,
                Marks = new PullRequestMarks(_marks, PhoneViewedMarks.ConnectionKey(Saved.Organisation, Saved.ProjectId), Time),
            };
            foreach (var write in PullRequestWrites)
            {
                page.WasRead += write.Seen;
            }
        }

        return page;
    }

    /// <summary>The page of a work item: the same one while it is open.</summary>
    public WorkItemPage WorkItem(int id)
    {
        if (!_workItems.TryGetValue(id, out var page))
        {
            _workItems[id] = page = new WorkItemPage(id, _connection, Lists, Sprints, Time);
            page.WasRead += state => States.Seen(id, state);
            page.WasRefused += () => States.Gone(id);
        }

        return page;
    }

    /// <summary>Reads what the phone stored of changes whose answer it did not hear.</summary>
    internal async Task ReadUnsureAsync()
    {
        await _unsure.LoadAsync();
        States.Take(_unsure.Of(Saved.Organisation, Saved.UserId, Saved.ProjectId));
        Answers.Take(_unsure.ApprovalsOf(Saved.Organisation, Saved.UserId, Saved.ProjectId));
        Starts.Take(_unsure.DeploymentsOf(Saved.Organisation, Saved.UserId, Saved.ProjectId));
        Tags.Take(_unsure.TagsOf(Saved.Organisation, Saved.UserId, Saved.ProjectId));
        Votes.Take(_unsure.VotesOf(Saved.Organisation, Saved.UserId, Saved.ProjectId));
        AutoComplete.Take(_unsure.AutoCompletesOf(Saved.Organisation, Saved.UserId, Saved.ProjectId));
        Publishing.Take(_unsure.PublishedOf(Saved.Organisation, Saved.UserId, Saved.ProjectId));
    }

    private Task ReadItemAgainAsync(int id) => _workItems.TryGetValue(id, out var page) ? page.ReadItemAgainAsync() : Task.CompletedTask;

    // Whatever shows the work item: with the new state at once when it is known, and read again when it is shown next.
    private void Outdate(int id, ChangedState? now)
    {
        Lists.Outdate(now);
        Sprints.Outdate(now);
        Team?.Outdate(now);
        foreach (var page in _workItems.Values)
        {
            page.Outdate(id, now);
        }

        foreach (var page in _pullRequests.Values)
        {
            page.Outdate(now);
        }

        if (now is not null)
        {
            foreach (var page in _searches.Values)
            {
                page.Follow(now);
            }
        }
    }

    /// <summary>The page of an approval: the same one while it is open, or its answer is on its way.</summary>
    public ApprovalPage Approval(Guid id)
    {
        if (!_approvals.TryGetValue(id, out var page))
        {
            _approvals[id] = page = new ApprovalPage(id, _connection, () => Team, MyRuns, Answers, _answered, _store, Time);
        }

        return page;
    }

    // Whatever shows the approval or its run: read again when it is shown next, and once it is answered not as one of mine.
    private void OutdateApproval(ApprovalSnapshot approval, bool isAnswered)
    {
        MyRuns.Outdate(isAnswered ? approval.Id : null);
        Pipelines.Runs.Outdate(null);
        Team?.Deployments?.Outdate();
        if (approval.RunId is { } run && _runs.TryGetValue(run, out var page))
        {
            page.Outdate();
        }
    }

    // Whatever shows a run: with the one that was started at once, and read again when it is shown next.
    private void OutdateRuns()
    {
        Pipelines.Runs.Outdate(null);
        Team?.Deployments?.Outdate();
        Team?.Deployments?.Tell();
    }

    // A new tag: what it starts is not in the runs yet either.
    private void OutdateVersions()
    {
        Team?.Releases?.Versions.Outdate(null);
        OutdateRuns();
    }

    /// <summary>The comment being written on an item: the same one while its screen is open or it is on its way.</summary>
    public CommentPage Comment(CommentScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (!_comments.TryGetValue(screen, out var page))
        {
            var isOnPullRequest = screen.On == CommentOn.PullRequest;
            _comments[screen] = page = new CommentPage(
                screen, isOnPullRequest ? null : WorkItem(screen.Id), isOnPullRequest ? PullRequest(screen.Id) : null, _texts, KeptFor(screen), _send, Suggested(screen), Held(screen), Images,
                (ended, result) => CommentEnded?.Invoke(ended, result),
                screen.Field is { } field ? isOnPullRequest ? new PullRequestDescription(_connection, _send, PullRequest(screen.Id), Time) : new LongText(_connection, _send, screen.Id, field, Time)
                    : screen.Edit is null ? null
                    : new OwnCommentText(_connection, _send, screen, isOnPullRequest ? PullRequest(screen.Id) : null, Time));
        }

        return page;
    }

    // Who and what a comment suggests. The people are asked for when @ is first typed; the item may still be read then.
    private MentionLookup Suggested(CommentScreen screen)
    {
        var (item, pullRequest) = screen.On == CommentOn.WorkItem ? (WorkItem(screen.Id), (PullRequestPage?)null) : (null, PullRequest(screen.Id));
        return MentionSources.For(_connection, async () =>
        {
            if (item is not null)
            {
                await (item.Discussion.Value is null ? item.OpenAsync() : Task.CompletedTask);
                return Read(item.Discussion.Value is not null, WorkItemMentionSources.People(item.Read.Value?.Item, item.Discussion.Value?.Comments, _connection.Descriptors));
            }

            await (pullRequest!.Details.Value is null ? pullRequest.OpenAsync() : Task.CompletedTask);
            return Read(pullRequest.Details.Value is not null, PullRequestMentionSources.People(pullRequest.Shown, pullRequest.Threads, _connection.Descriptors));
        }, NullAppLog.Instance);

        static MentionSourceResult Read(bool isWhole, IReadOnlyList<MentionPerson> people) => isWhole ? new MentionPeopleRead(people) : new MentionPeopleMissing(people, null);
    }

    private HeldItems Held(CommentScreen screen)
    {
        var isOnPullRequest = screen.On == CommentOn.PullRequest;
        return new HeldItems(isOnPullRequest ? null : WorkItem(screen.Id), isOnPullRequest ? PullRequest(screen.Id) : null, Lists, Sprints, () => (_workItems.Values, _pullRequests.Values),
            () => new SearchPage(new SearchScreen(), _connection, Lists, Sprints, Code, ScreenFor, Time), () => _connection.UserId);
    }

    /// <summary>
    /// The field under an item's comments, or null. It is where one can be written, and wherever the item is when a text was
    /// begun on it, also where nothing can be sent any more: no text is out of reach.
    /// </summary>
    /// <param name="screen">What the comment is on; its page is open.</param>
    /// <param name="isOnComments">The comments are what is shown of it.</param>
    public CommentEntry? CommentEntry(CommentScreen screen, bool isOnComments)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var kept = _texts.Find(KeptFor(screen));
        bool isRead, takesComments, hasFailed, isReading;
        if (screen.On == CommentOn.PullRequest)
        {
            var page = PullRequest(screen.Id);
            isRead = page.Details.Value is not null;
            takesComments = page.Details.Value is { Snapshot: var pr } && PullRequestRules.Closed(pr) is null;
            hasFailed = page.Details.Trouble is not null;
            isReading = page.IsReadingComments;
        }
        else
        {
            var page = WorkItem(screen.Id);
            isRead = page.Read.Value is not null;
            takesComments = isRead && page.OtherProject is null;
            hasFailed = page.Read.Trouble is not null || page.Discussion.Trouble is not null;
            isReading = page.IsReadingComments;
        }

        // One that cannot be read has no tabs.
        var isShown = isRead ? isOnComments && (takesComments || kept is not null) : hasFailed && kept is not null;
        return isShown ? new CommentEntry(kept, isReading, hasFailed) : null;
    }

    private KeptFor KeptFor(CommentScreen screen) => new(Saved.Organisation, Saved.UserId, Saved.ProjectId, screen.On, screen.Id, Edit: screen.Edit, Field: screen.Field);

    /// <summary>The page of a run: the same one while it, a log or the tests of it are open.</summary>
    public RunPage Run(int id)
    {
        if (!_runs.TryGetValue(id, out var page))
        {
            _runs[id] = page = new RunPage(id, _connection, Pipelines, MyRuns, _answered, Time);
        }

        return page;
    }

    /// <summary>The log of a step: the same page while it is open.</summary>
    public LogPage Log(LogScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (!_logs.TryGetValue(screen, out var page))
        {
            _logs[screen] = page = new LogPage(screen, Run(screen.RunId), _connection, Time);
        }

        return page;
    }

    /// <summary>Reads what <paramref name="place"/>, My work or Pull requests, shows.</summary>
    public async Task RefreshAsync(Place place, bool pulled)
    {
        // The pull requests first: they say which failed runs are of one that is open, without a request.
        var lists = Lists.RefreshAsync(place, pulled);
        if (place == Place.MyWork)
        {
            await Task.WhenAll(lists, MyRuns.RefreshAsync(pulled, lists));
        }

        await lists;
    }

    /// <summary>The screen would only say that the token does not read it, as far as is known: the browser shows it.</summary>
    internal bool IsRefused(Screen screen) => screen switch
    {
        RunScreen => Pipelines.IsRefused || MyRuns.IsRefused,
        WikiPageScreen => Wiki.IsRefused,
        WikiLinkScreen link => Wiki.IsRefused || Wiki.IsElsewhere(link),
        _ => false,
    };

    /// <summary>What a place is called: Code by what is in it.</summary>
    public string NameOf(Place place) => place == Place.Code ? CodePlace.Name : Navigation.NameOf(place);

    /// <summary>The page in the browser with what a list of My work shows, or null when there is no page that does.</summary>
    public Uri? MyListAddress(MyList list) => list switch
    {
        MyList.WorkItems => new Uri($"{_connection.ProjectUrl}_workitems/assignedtome/"),
        MyList.FailedRuns => new Uri($"{_connection.ProjectUrl}_build"),
        MyList.ToReview or MyList.Mine or MyList.Approvals => null,
    };

    /// <summary>A run's page in the browser.</summary>
    public Uri RunAddress(int id) => PipelineRunAddress.Url(_connection, id);

    /// <summary>The search of everything.</summary>
    public SearchPage Search() => Search(new SearchScreen());

    /// <summary>The search of a screen: the same one, with its text, while the screen is open.</summary>
    public SearchPage Search(SearchScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var key = screen with { Everywhere = false };
        if (!_searches.TryGetValue(key, out var page))
        {
            _searches[key] = page = new SearchPage(screen, _connection, Lists, Sprints, Code, ScreenFor, Time);
        }

        return _searching = page;
    }

    public FilePage File(int pullRequest, string path) => new(PullRequest(pullRequest), path, _connection, Time);

    /// <summary>A folder of a repository: the same page while it is open.</summary>
    public FolderPage Folder(CodeFolderScreen screen)
    {
        if (!_folders.TryGetValue(screen, out var page))
        {
            _folders[screen] = page = new FolderPage(screen, _connection, Code);
        }

        return page;
    }

    /// <summary>A file of a repository: the same page while it is open.</summary>
    public CodeFilePage CodeFile(CodeFileScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (!_files.TryGetValue(screen, out var page))
        {
            _files[screen] = page = new CodeFilePage(screen, screen is { Line: null, Offset: null } ? null : _searching?.Text, _connection, Code);
        }

        return page;
    }

    /// <summary>The branches of a repository: the same page while something of it is open.</summary>
    public BranchesPage Branches(Guid repository)
    {
        if (!_branches.TryGetValue(repository, out var page))
        {
            _branches[repository] = page = new BranchesPage(repository, _connection, Code);
        }

        return page;
    }

    /// <summary>A page of a wiki: the same one while it is open, at whatever heading.</summary>
    public WikiReadPage WikiPage(WikiPageScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var key = screen with { Anchor = null };
        if (!_wikiPages.TryGetValue(key, out var page))
        {
            _wikiPages[key] = page = new WikiReadPage(key, _connection, Wiki, Lists, Images, Time);
        }

        return page;
    }

    /// <summary>A wiki page that a link names, which is not known yet.</summary>
    public WikiLinkPage WikiLink(WikiLinkScreen screen) => new(screen, _connection, Wiki);

    /// <summary>The search in the wiki: the same one, with its text, while its screen is open.</summary>
    public WikiSearchPage WikiSearch() => _wikiSearch ??= new WikiSearchPage(_connection, Wiki, Time);

    /// <summary>Forgets the pull requests, the work items, the code and the search that are on no screen of <paramref name="stack"/>.</summary>
    public void Keep(IEnumerable<Screen> stack)
    {
        var screens = stack.ToList();
        var searches = screens.OfType<SearchScreen>().Select(s => s with { Everywhere = false }).ToHashSet();
        foreach (var (screen, page) in _searches.Where(p => !searches.Contains(p.Key)).ToList())
        {
            page.Close();
            _searches.Remove(screen);
            _searching = _searching == page ? null : _searching;
        }

        foreach (var (screen, page) in _folders.Where(p => !screens.Contains(p.Key)).ToList())
        {
            page.Close();
            _folders.Remove(screen);
        }

        foreach (var (screen, page) in _files.Where(p => !screens.Contains(p.Key)).ToList())
        {
            page.Close();
            _files.Remove(screen);
        }

        var wikiPages = screens.OfType<WikiPageScreen>().Select(s => s with { Anchor = null }).ToHashSet();
        foreach (var (screen, page) in _wikiPages.Where(p => !wikiPages.Contains(p.Key)).ToList())
        {
            page.Close();
            _wikiPages.Remove(screen);
        }

        if (!screens.Exists(s => s is WikiSearchScreen))
        {
            _wikiSearch?.Close();
            _wikiSearch = null;
        }

        foreach (var (screen, page) in _logs.Where(p => !screens.Contains(p.Key)).ToList())
        {
            page.Close();
            _logs.Remove(screen);
        }

        var runs = screens.Select(s => s switch
        {
            RunScreen run => run.Id,
            LogScreen log => log.RunId,
            TestsScreen tests => tests.RunId,
            FailedTestScreen test => test.RunId,
            _ => 0,
        }).ToHashSet();
        foreach (var (id, page) in _runs.Where(p => !runs.Contains(p.Key)).ToList())
        {
            page.Close();
            _runs.Remove(id);
        }

        Team?.Keep(screens);
        foreach (var (id, page) in _approvals.Where(p => !Answers.IsSending(p.Key) && !screens.Exists(s => s is ApprovalScreen a && a.Id == p.Key)).ToList())
        {
            page.Close();
            _approvals.Remove(id);
            Answers.Forget(id);
        }

        foreach (var (id, page) in _branches.Where(p => !screens.Exists(s => s is CodeFolderScreen f && f.Repository == p.Key)).ToList())
        {
            page.Close();
            _branches.Remove(id);
        }

        // One that is on its way needs its item: its comments are read when it is there. One that gets an image is written to yet.
        foreach (var (screen, page) in _comments.Where(p => !screens.Contains(p.Key)).ToList())
        {
            if (page.IsBusy)
            {
                page.Leave();
                continue;
            }

            page.Close();
            _comments.Remove(screen);
        }

        screens.AddRange(_comments.Keys);
        var items = screens.Select(s => s switch
        {
            WorkItemScreen item => item.Id,
            CommentScreen comment => comment.On switch
            {
                CommentOn.WorkItem => comment.Id,
                CommentOn.PullRequest or CommentOn.Approving or CommentOn.Rejecting => 0,
            },
            _ => 0,
        }).ToHashSet();
        foreach (var (id, page) in _workItems.Where(p => !items.Contains(p.Key)).ToList())
        {
            page.Close();
            _workItems.Remove(id);
            States.Forget(id);
        }

        var open = screens.Select(s => s switch
        {
            PullRequestScreen pr => pr.Id,
            FileScreen file => file.PullRequestId,
            CommentScreen comment => comment.On switch
            {
                CommentOn.PullRequest => comment.Id,
                CommentOn.WorkItem or CommentOn.Approving or CommentOn.Rejecting => 0,
            },
            _ => 0,
        }).ToHashSet();
        foreach (var (id, page) in _pullRequests.Where(p => !open.Contains(p.Key) && !PullRequestWrites.Any(w => w.IsOnItsWay(p.Key))).ToList())
        {
            page.Close();
            _pullRequests.Remove(id);
            foreach (var write in PullRequestWrites)
            {
                write.Forget(id);
            }
        }
    }

    /// <summary>
    /// The screen for a link in a text: a pull request, a work item, a pipeline run, a wiki page, or a file or folder on a branch of this project, or null
    /// for the browser. Whether a path is a file's is not in its address: the folder's screen finds out.
    /// </summary>
    public Screen? ScreenFor(Uri link) => LinkScreens.For(link, Saved, Team?.Connection.Profile.Versioning) switch
    {
        CodeLinkScreen code => Find(code),
        WikiLinkScreen wiki => IsRefused(wiki) ? null : (Screen?)Wiki.Find(wiki) ?? wiki,
        { } screen when IsRefused(screen) => null,
        var screen => screen,
    };

    /// <summary>What a link leads to that names it by a name, as far as it is known without a request; else null.</summary>
    internal Screen? Find(Screen link) => link switch
    {
        CodeLinkScreen code => Find(code),
        WikiLinkScreen wiki => Wiki.Find(wiki),
        _ => null,
    };

    /// <summary>The folder's screen for code that a link names; null while its repository is not known, or has no branch.</summary>
    internal CodeFolderScreen? Find(CodeLinkScreen link) =>
        Code.IdOf(link.Repository) is { } repository && (link.Branch ?? Code.DefaultBranchOf(repository)) is { Length: > 0 } branch
            ? new CodeFolderScreen(repository, branch, CodePaths.Folder(link.Path))
            : null;

    /// <summary>Code that a link names, whose repository is not known yet.</summary>
    public CodeLinkPage CodeLink(CodeLinkScreen screen) => new(screen, _connection, Code, Find);

    /// <summary>A work item's page in the browser, in <paramref name="project"/> when it is not the connected one.</summary>
    public Uri WorkItemAddress(int id, string? project = null) =>
        new($"{_connection.Organization.BaseUri.AbsoluteUri}{AdoPath.Segment(project ?? _connection.Project)}/_workitems/edit/{id.ToString(CultureInfo.InvariantCulture)}");

    public void Dispose()
    {
        _send.Stop();
        Lists.Stop();
        Sprints.Stop();
        Code.Stop();
        Wiki.Stop();
        _wikiSearch?.Close();
        Pipelines.Stop();
        MyRuns.Stop();
        Team?.Stop();
        Answers.Leave();
        Starts.Leave();
        foreach (var write in PullRequestWrites)
        {
            write.Leave();
        }

        foreach (var page in _approvals.Values)
        {
            page.Close();
        }

        foreach (var page in _logs.Values)
        {
            page.Close();
        }

        foreach (var page in _runs.Values)
        {
            page.Close();
        }

        foreach (var page in _folders.Values)
        {
            page.Close();
        }

        foreach (var page in _files.Values)
        {
            page.Close();
        }

        foreach (var page in _wikiPages.Values)
        {
            page.Close();
        }

        foreach (var page in _branches.Values)
        {
            page.Close();
        }

        foreach (var page in _searches.Values)
        {
            page.Close();
        }

        foreach (var page in _comments.Values)
        {
            page.Close();
        }

        foreach (var page in _workItems.Values)
        {
            page.Close();
        }

        foreach (var page in _pullRequests.Values)
        {
            page.Close();
        }

        Pictures.Dispose();
        _client.Dispose();
    }

    /// <summary>
    /// A client that sends only what is in <see cref="PhoneRequests.All"/>, and what <paramref name="permit"/> allows of
    /// <see cref="PhoneWrites.All"/>; without one it only reads.
    /// </summary>
    internal static HttpClient ClientFor(AdoOrganization organisation, string? project, HttpMessageHandler network, WritePermit? permit = null, Func<ConnectionProfile?>? deploysWith = null) =>
        new(new RequestGuard(organisation, project, permit, network, deploysWith))
        {
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            Timeout = TimeSpan.FromSeconds(60),
        };

    // A person waits at the screen: one short second try, else the screen says until when Azure DevOps asks to wait.
    internal static AdoHttpOptions Options(TimeProvider time) =>
        new() { MaxRateLimitRetries = 1, MaxRetryDelay = TimeSpan.FromSeconds(5), TimeProvider = time };
}
