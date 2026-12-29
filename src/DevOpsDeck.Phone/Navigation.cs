using System.Text.Json;
using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.Phone;

/// <summary>The places at the bottom (<see cref="Navigation.Places"/> has their order). A saved stack holds the number, so none changes.</summary>
public enum Place
{
    MyWork = 0,
    Sprints = 1,
    PullRequests = 2,
    Code = 3,
    Pipelines = 4,
}

public enum PullRequestTab
{
    Overview,
    Comments,
    Files,
}

public enum WorkItemTab
{
    Overview,
    Discussion,
}

/// <summary>What a comment is on.</summary>
public enum CommentOn
{
    WorkItem,
    PullRequest,

    /// <summary>The approval of a deployment, which has a box on its own sheet and no screen (<see cref="ApprovalAskSheet"/>).</summary>
    Approving,

    /// <summary>Its rejection: another text, so that what was written against a deployment never goes with a yes.</summary>
    Rejecting,
}

/// <summary>
/// A screen on the back stack, by what it shows: enough to show it again after Android stopped the app, and nothing of
/// what was read (<see cref="Navigation.Save"/>).
/// </summary>
[JsonDerivedType(typeof(PlaceScreen), "place")]
[JsonDerivedType(typeof(PullRequestScreen), "pullRequest")]
[JsonDerivedType(typeof(FileScreen), "file")]
[JsonDerivedType(typeof(WorkItemScreen), "workItem")]
[JsonDerivedType(typeof(SearchScreen), "search")]
[JsonDerivedType(typeof(SprintSheet), "sprints")]
[JsonDerivedType(typeof(SprintFilterSheet), "sprintFilter")]
[JsonDerivedType(typeof(PullFilterSheet), "pullFilter")]
[JsonDerivedType(typeof(CodeFolderScreen), "codeFolder")]
[JsonDerivedType(typeof(CodeFileScreen), "codeFile")]
[JsonDerivedType(typeof(BranchSheet), "branches")]
[JsonDerivedType(typeof(WikiPageScreen), "wikiPage")]
[JsonDerivedType(typeof(WikiSheet), "wikis")]
[JsonDerivedType(typeof(WikiSearchScreen), "wikiSearch")]
[JsonDerivedType(typeof(SettingsScreen), "settings")]
[JsonDerivedType(typeof(ProjectSheet), "projects")]
[JsonDerivedType(typeof(ProjectScreen), "project")]
[JsonDerivedType(typeof(TokenCheckScreen), "tokenCheck")]
[JsonDerivedType(typeof(AboutScreen), "about")]
[JsonDerivedType(typeof(LicencesScreen), "licences")]
[JsonDerivedType(typeof(LicenceScreen), "licence")]
[JsonDerivedType(typeof(RunScreen), "run")]
[JsonDerivedType(typeof(LogScreen), "log")]
[JsonDerivedType(typeof(TestsScreen), "tests")]
[JsonDerivedType(typeof(FailedTestScreen), "failedTest")]
[JsonDerivedType(typeof(ReleaseScreen), "release")]
[JsonDerivedType(typeof(RunScopeSheet), "runScope")]
[JsonDerivedType(typeof(ReactionSheet), "reaction")]
[JsonDerivedType(typeof(RunPipelineSheet), "runPipeline")]
[JsonDerivedType(typeof(MyListScreen), "myList")]
[JsonDerivedType(typeof(CommentScreen), "comment")]
[JsonDerivedType(typeof(WriteRefusedSheet), "writeRefused")]
[JsonDerivedType(typeof(ApprovalScreen), "approval")]
public closed record Screen
{
    /// <summary>It comes up from the bottom over the screen under it, which stays in sight.</summary>
    [JsonIgnore]
    public virtual bool IsSheet => false;
}

public sealed record PlaceScreen(Place Place) : Screen;

/// <param name="Id">The pull request's number.</param>
/// <param name="Tab">The tab shown.</param>
/// <param name="AllThreads">Comments: every thread, not only the open ones; null until chosen.</param>
public sealed record PullRequestScreen(int Id, PullRequestTab Tab = PullRequestTab.Overview, bool? AllThreads = null) : Screen;

/// <param name="PullRequestId">The pull request's number.</param>
/// <param name="Path">The file's path in it.</param>
/// <param name="ThreadId">The thread to show, when it was opened from one.</param>
public sealed record FileScreen(int PullRequestId, string Path, int? ThreadId = null) : Screen;

/// <param name="Id">The work item's number.</param>
/// <param name="Tab">The tab shown.</param>
public sealed record WorkItemScreen(int Id, WorkItemTab Tab = WorkItemTab.Overview) : Screen;

/// <summary>
/// Writing a comment, changing an own one, or changing a long text of a work item or the description of a pull request. The text is not part of it: it is kept encrypted, apart (<see cref="Storage.KeptTexts"/>). Only a tap on
/// the item's own screen opens it, never a link.
/// </summary>
/// <param name="On">What it is on.</param>
/// <param name="Id">Its number.</param>
/// <param name="Edit">The comment that is changed; null to write a new one.</param>
/// <param name="Field">The long text of the work item that is changed, by its field's reference name, or <see cref="Writing.PullRequestDescription.Field"/>; null for a comment.</param>
public sealed record CommentScreen(CommentOn On, int Id, OwnComment? Edit = null, string? Field = null) : Screen;

/// <summary>A comment that the signed-in person wrote.</summary>
/// <param name="Id">Its number; on a pull request that is its number in its thread.</param>
/// <param name="Thread">Its thread on a pull request; 0 on a work item, which has none.</param>
public sealed record OwnComment(int Id, int Thread = 0);

/// <summary>What the dots over a file or a log offer. Never saved: it is what is on the screen under it.</summary>
public sealed record FileMenuSheet(PullRequests.FileMenu Menu) : Screen
{
    public override bool IsSheet => true;
}

/// <summary>Azure DevOps refused a write: what the token needs for one.</summary>
/// <param name="NeedsCode">It was one of those that need Change pull requests, and Code: Read &amp; write.</param>
public sealed record WriteRefusedSheet(bool NeedsCode = false) : Screen
{
    public override bool IsSheet => true;
}

/// <summary>Azure DevOps refused the answer to an approval: what the token needs for one, and the browser for this one.</summary>
/// <param name="Id">The approval's id.</param>
public sealed record ApprovalRefusedSheet(Guid Id) : Screen
{
    public override bool IsSheet => true;
}

/// <summary>The choice of another state for a work item. Never saved: a tap opens it.</summary>
public sealed record StateSheet(int Id) : Screen
{
    public override bool IsSheet => true;
}

/// <summary>
/// The question before a state is changed: of this change and no other. It is asked for as long as this is open
/// (<see cref="Writing.StateChanges.Asking"/>). Never saved: after a restart nobody has just tapped anything.
/// </summary>
public sealed record StateAskSheet(Writing.StateMove Move) : Screen
{
    public override bool IsSheet => true;
}

/// <summary>An approval that waits, or waited, with what is known of it. Whether it can be answered is read each time it is shown.</summary>
/// <param name="Id">The approval's id.</param>
public sealed record ApprovalScreen(Guid Id) : Screen;

/// <summary>
/// The question before an approval is answered: of this answer and no other. It is asked for as long as this is open
/// (<see cref="Writing.ApprovalAnswers.Asking"/>). Never saved: after a restart nobody has just tapped anything.
/// </summary>
public sealed record ApprovalAskSheet(Writing.AnswerQuestion Question) : Screen
{
    public override bool IsSheet => true;
}

/// <summary>The dots of a deploy target: what can be started there. Never saved: a tap opens it.</summary>
/// <param name="Target">The target's key.</param>
public sealed record DeployMenuSheet(string Target) : Screen
{
    public override bool IsSheet => true;
}

/// <summary>What to deploy, and where (<see cref="Team.DeployPage"/>). Never saved, as nothing of a deployment is: after a restart nobody has just chosen anything.</summary>
/// <param name="Kind">Deploy or Redeploy.</param>
/// <param name="Target">The target it was started on; null for none yet.</param>
public sealed record DeployScreen(Team.DeployKind Kind, string? Target) : Screen;

/// <summary>One of its choices.</summary>
public sealed record DeployPickSheet(DeployScreen Of, Team.DeployPick Pick) : Screen
{
    public override bool IsSheet => true;
}

/// <summary>The question before a deployment: of this one and no other. It is asked for as long as this is open (<see cref="Writing.DeploymentStarts.Asking"/>).</summary>
public sealed record DeployAskScreen(Writing.DeployQuestion Question) : Screen;

/// <summary>The question before a new version is tagged, with everything it says (<see cref="Team.TagPage"/>). Never saved: after a restart nobody has just asked for one.</summary>
/// <param name="Version">The key of the version in Releases, <c>next:2.8.1</c>.</param>
public sealed record TagScreen(string Version) : Screen;

/// <summary>The six reactions for a comment on a work item. Never saved: a tap opens it.</summary>
/// <param name="Id">The work item's number.</param>
/// <param name="Comment">The comment's id.</param>
public sealed record ReactionSheet(int Id, int Comment) : Screen
{
    public override bool IsSheet => true;
}

/// <summary>The choice of a vote on a pull request. Never saved: a tap opens it.</summary>
public sealed record VoteSheet(int Id) : Screen
{
    public override bool IsSheet => true;
}

/// <summary>
/// The question before a vote is sent: of this vote and no other. It is asked for as long as this is open
/// (<see cref="Writing.PullRequestVotes.Asking"/>). Never saved: after a restart nobody has just tapped anything.
/// </summary>
public sealed record VoteAskSheet(Writing.VoteQuestion Question) : Screen
{
    public override bool IsSheet => true;
}

/// <summary>The question before auto-complete is set or cancelled, as <see cref="VoteAskSheet"/> is for a vote. Never saved.</summary>
public sealed record AutoCompleteAskSheet(Writing.AutoCompleteQuestion Question) : Screen
{
    public override bool IsSheet => true;
}

/// <summary>The question before a draft is published, as <see cref="VoteAskSheet"/> is for a vote. Never saved.</summary>
public sealed record PublishAskSheet(Writing.PublishQuestion Question) : Screen
{
    public override bool IsSheet => true;
}

/// <summary>A vote, a change of auto-complete or a publishing that was not sent, as the pull request is not as it was shown. Never saved.</summary>
public sealed record StoppedWriteSheet(Writing.StoppedWrite Stop) : Screen
{
    public override bool IsSheet => true;
}

/// <summary>
/// Search. What was searched for is not part of it: that is never written anywhere.
/// </summary>
/// <param name="Repository">The one repository whose code is searched, by its id; null for the search of everything.</param>
/// <param name="Branch">The branch the person was looking at there, or null.</param>
/// <param name="Everywhere">It was widened to all repositories; the other two only say which search it is.</param>
public sealed record SearchScreen(Guid? Repository = null, string? Branch = null, bool Everywhere = false, int Number = 0) : Screen
{
    /// <summary>
    /// A repository's search to open on top of <paramref name="stack"/>: its number is how many searches are under it, so
    /// it is never one of them, with their text.
    /// </summary>
    public static SearchScreen Above(IEnumerable<Screen> stack, Guid repository, string branch) =>
        new(repository, branch, Number: stack.OfType<SearchScreen>().Count());
}

/// <summary>The choice of a sprint, or the backlog.</summary>
public sealed record SprintSheet : Screen
{
    public override bool IsSheet => true;
}

/// <summary>The filter of the Pull requests place.</summary>
public sealed record PullFilterSheet : Screen
{
    public override bool IsSheet => true;
}

/// <summary>The filter of the Sprints place.</summary>
public sealed record SprintFilterSheet : Screen
{
    public override bool IsSheet => true;
}

/// <param name="Repository">The repository's id.</param>
/// <param name="Branch">The branch (<c>main</c>); empty when the repository has none.</param>
/// <param name="Path">The folder's path; <c>/</c> is the root.</param>
public sealed record CodeFolderScreen(Guid Repository, string Branch, string Path) : Screen;

/// <param name="Repository">The repository's id.</param>
/// <param name="Branch">The branch.</param>
/// <param name="Path">The file's path.</param>
/// <param name="Line">The line to begin at, from 1, when a search named one.</param>
/// <param name="Offset">Where a search found it, in characters from the start of the file.</param>
public sealed record CodeFileScreen(Guid Repository, string Branch, string Path, int? Line = null, int? Offset = null) : Screen;

/// <summary>
/// Code that a link names, until its repository is known by its id (<see cref="Code.CodeLinkPage"/>). Never saved.
/// </summary>
/// <param name="Repository">The repository's name, as the link has it.</param>
/// <param name="Branch">The branch, or null: the default one.</param>
/// <param name="Path">The path of a file or a folder.</param>
public sealed record CodeLinkScreen(string Repository, string? Branch, string Path) : Screen;

/// <summary>The choice of another branch for the folder under it.</summary>
public sealed record BranchSheet(Guid Repository, string Branch) : Screen
{
    public override bool IsSheet => true;
}

/// <summary>A page of a wiki.</summary>
/// <param name="Wiki">The wiki's id.</param>
/// <param name="Branch">The branch it is published from; null when Azure DevOps names none.</param>
/// <param name="Path">The page's path: <c>/How we work/On call</c>.</param>
/// <param name="Anchor">The heading a link led to, or null.</param>
public sealed record WikiPageScreen(Guid Wiki, string? Branch, string Path, string? Anchor = null) : Screen
{
    /// <summary>Whether <paramref name="other"/> is the same page, at whatever heading.</summary>
    public bool IsPageOf(Screen other) => other is WikiPageScreen page && page with { Anchor = Anchor } == this;
}

/// <summary>
/// A wiki page that a link names, until it is known which it is (<see cref="Phone.Wiki.WikiLinkPage"/>). Never saved.
/// </summary>
/// <param name="Wiki">The wiki's name or id, as the link has it.</param>
/// <param name="Path">The page's path, or null.</param>
/// <param name="PageId">The page's number, or null; without both it is the wiki alone.</param>
/// <param name="Branch">The branch, or null: the wiki's first one.</param>
/// <param name="Anchor">The heading it leads to, or null.</param>
public sealed record WikiLinkScreen(string Wiki, string? Path, int? PageId, string? Branch, string? Anchor) : Screen
{
    internal WikiLink Link => new(Wiki, Path, PageId, Branch, Anchor);

    // The root has no page of its own.
    internal static WikiLinkScreen Of(WikiLink link) => new(link.Wiki, link.Path == "/" ? null : link.Path, link.PageId, link.Branch, link.Anchor);
}

/// <summary>
/// A diagram of a text, opened large. Never saved: it is what was read, or what somebody is writing. After a restart the screen
/// it is on is shown.
/// </summary>
/// <param name="Written">The diagram's text.</param>
/// <param name="Address">The page it is on in the browser, or null.</param>
public sealed record DiagramScreen(string Written, Uri? Address) : Screen;

/// <summary>The choice of another wiki.</summary>
public sealed record WikiSheet : Screen
{
    public override bool IsSheet => true;
}

/// <summary>The search in the wiki. What was searched for is not part of it: that is never written anywhere.</summary>
public sealed record WikiSearchScreen : Screen;

/// <param name="AtSwitch">It begins at the switch "Change pull requests".</param>
public sealed record SettingsScreen(bool AtSwitch = false) : Screen;

/// <summary>The choice of another of the phone's projects.</summary>
public sealed record ProjectSheet : Screen
{
    public override bool IsSheet => true;
}

/// <summary>What Settings has of one of the phone's projects, shown or not.</summary>
/// <param name="Project">Its id.</param>
public sealed record ProjectScreen(Guid Project) : Screen;

/// <summary>The question before a project is removed from the phone. Never saved: after a restart nobody has just tapped anything.</summary>
/// <param name="Project">Its id.</param>
public sealed record RemoveProjectSheet(Guid Project) : Screen
{
    public override bool IsSheet => true;
}

/// <summary>A chosen team profile names another of the phone's projects than the one it was chosen for. Never saved.</summary>
/// <param name="Project">The one it names.</param>
public sealed record ProfileForSheet(Guid Project) : Screen
{
    public override bool IsSheet => true;
}

/// <summary>What the app is, opened from the last row of Settings.</summary>
public sealed record AboutScreen : Screen;

/// <summary>The licences the app holds, one row a part.</summary>
public sealed record LicencesScreen : Screen;

/// <summary>One part's licence texts.</summary>
/// <param name="Title">Its heading in the notices.</param>
public sealed record LicenceScreen(string Title) : Screen;

/// <summary>The check of the stored token. It holds nothing: what was found is in the settings.</summary>
public sealed record TokenCheckScreen : Screen;

/// <summary>One whole list of My work, on a page of its own.</summary>
/// <param name="List">Which.</param>
/// <param name="Work">Work items: which of them are shown.</param>
public sealed record MyListScreen(Lists.MyList List, Lists.WorkFilter Work = Lists.WorkFilter.All) : Screen;

/// <param name="Id">The pipeline run's id (not its number, which is a name).</param>
public sealed record RunScreen(int Id) : Screen;

/// <summary>The log of one step, or of a job without steps.</summary>
/// <param name="RunId">The run's id.</param>
/// <param name="LogId">The log's number in the run.</param>
public sealed record LogScreen(int RunId, int LogId) : Screen;

/// <summary>The test results of a run.</summary>
/// <param name="RunId">The pipeline run's id.</param>
public sealed record TestsScreen(int RunId) : Screen;

/// <summary>One failed test, by ids alone: its name and texts are never saved.</summary>
/// <param name="RunId">The pipeline run's id.</param>
/// <param name="TestRunId">The id of the test run it is in.</param>
/// <param name="ResultId">Its result's id in that test run.</param>
public sealed record FailedTestScreen(int RunId, int TestRunId, int ResultId) : Screen;

/// <param name="Version">A version of the team profile's repository: its tag (<c>v2.8.0</c>), or <c>next:2.8.1</c> before it is tagged.</param>
public sealed record ReleaseScreen(string Version) : Screen;

/// <summary>The choice between my runs and everyone's.</summary>
public sealed record RunScopeSheet : Screen
{
    public override bool IsSheet => true;
}

/// <summary>The choice of one pipeline, or all.</summary>
public sealed record RunPipelineSheet : Screen
{
    public override bool IsSheet => true;
}

/// <summary>
/// The one back stack: a place at its bottom, what was opened from it above. Another place starts a new stack; back from
/// a place goes to My work, and from My work out of the app.
/// </summary>
public sealed class Navigation
{
    private readonly List<Screen> _stack = [new PlaceScreen(Place.MyWork)];

    // A link started the app with the screen on My work, which nobody has seen: back leaves the app, to where the link was.
    private bool _isEntry;

    /// <summary>Raised when the screen on top is another one, or changed.</summary>
    public event Action? Changed;

    /// <summary>The places in the order of the bar.</summary>
    public static IReadOnlyList<Place> Places { get; } = [Place.MyWork, Place.Sprints, Place.PullRequests, Place.Pipelines, Place.Code];

    public IReadOnlyList<Screen> Stack => _stack;

    public Screen Top => _stack[^1];

    public Place Place => ((PlaceScreen)_stack[0]).Place;

    public bool CanGoBack => !IsAtEntry && (_stack.Count > 1 || Place != Place.MyWork);

    private bool IsAtEntry => _isEntry && _stack.Count == 2;

    /// <summary>What a place is called: in the bar, over its screen and for a screen reader.</summary>
    public static string NameOf(Place place) => place switch
    {
        Place.MyWork => "My work",
        Place.Sprints => "Sprints",
        Place.PullRequests => "Pull requests",
        Place.Pipelines => "Pipelines",
        Place.Code => "Code",
    };

    public void Go(Place place)
    {
        _isEntry = false;
        _stack.Clear();
        _stack.Add(new PlaceScreen(place));
        Changed?.Invoke();
    }

    public void Push(Screen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (Top != screen)
        {
            _stack.Add(screen);
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// A link from another app: its screen goes over what is open, so that back goes there. A choice that is open closes, a
    /// link's screen that started the app makes way for the next one, and an item that is on top already stays as it is.
    /// </summary>
    /// <param name="screen">What the link is of.</param>
    /// <param name="startsApp">The link started the app.</param>
    internal void Arrive(Screen screen, bool startsApp)
    {
        while (Top.IsSheet)
        {
            _stack.RemoveAt(_stack.Count - 1);
        }

        var isThere = (Top, screen) switch
        {
            (WorkItemScreen shown, WorkItemScreen next) => shown.Id == next.Id,
            (PullRequestScreen shown, PullRequestScreen { Tab: PullRequestTab.Overview } next) => shown.Id == next.Id,

            // An address does not say whether its path is a file's: the folder's screen finds out.
            (CodeFileScreen shown, CodeFolderScreen next) => (shown.Repository, shown.Branch, shown.Path) == (next.Repository, next.Branch, next.Path),
            (WikiPageScreen shown, WikiPageScreen next) => shown.IsPageOf(next) && next.Anchor is null,
            // Any other pair of screens is the same only when equal, whatever their tab.
            _ => Top == screen,
        };
        if (!isThere)
        {
            if (IsAtEntry || Top is PullRequestScreen open && screen is PullRequestScreen { Id: var id } && open.Id == id
                || Top is WikiPageScreen page && page.IsPageOf(screen))
            {
                _stack[^1] = screen;
            }
            else
            {
                _isEntry = startsApp && _stack is [PlaceScreen { Place: Place.MyWork }] || _isEntry;
                _stack.Add(screen);
            }
        }

        Changed?.Invoke();
    }

    /// <summary>What the link on top leads to is known: <paramref name="screen"/> takes its place, or what is under it when that is the same.</summary>
    public void Found(Screen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (Top is CodeLinkScreen or WikiLinkScreen)
        {
            _stack.RemoveAt(_stack.Count - 1);
            Arrive(screen, startsApp: false);
        }
    }

    /// <summary>The person opened the app by hand: back stays in it.</summary>
    internal void Stay()
    {
        if (_isEntry)
        {
            _isEntry = false;
            Changed?.Invoke();
        }
    }

    /// <summary>Changes what the top screen shows (its tab, its file) without a step on the stack.</summary>
    public void Replace(Screen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (_stack.Count > 1 && Top != screen)
        {
            _stack[^1] = screen;
            Changed?.Invoke();
        }
    }

    /// <summary>A deployment has ended: its screens close, all of them or the question alone, and <paramref name="next"/> is over what was under them.</summary>
    /// <param name="question">The question that has ended.</param>
    /// <param name="next">What is shown then; null for the choice before the question, which stays.</param>
    internal void EndDeployment(Writing.DeployQuestion question, Screen? next)
    {
        if (Top is not DeployAskScreen { Question: var shown } || shown != question)
        {
            return;
        }

        _stack.RemoveAt(_stack.Count - 1);
        if (next is not null)
        {
            _stack.RemoveAll(s => s is DeployScreen or DeployPickSheet or DeployMenuSheet);
            _stack.Add(next);
        }

        Changed?.Invoke();
    }

    /// <summary>Every screen of a deployment closes, and what is over one with it.</summary>
    /// <returns>Whether there was one.</returns>
    internal bool CloseDeployments()
    {
        var first = _stack.FindIndex(s => s is DeployScreen or DeployPickSheet or DeployMenuSheet or DeployAskScreen);
        if (first < 0)
        {
            return false;
        }

        _stack.RemoveAll(s => s is DeployScreen or DeployPickSheet or DeployMenuSheet or DeployAskScreen);
        Changed?.Invoke();
        return true;
    }

    /// <summary>The screen that tags a version closes, and what is over it with it.</summary>
    /// <returns>Whether there was one.</returns>
    internal bool CloseTag()
    {
        var first = _stack.FindIndex(s => s is TagScreen);
        if (first < 0)
        {
            return false;
        }

        _stack.RemoveRange(first, _stack.Count - first);
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Another branch was chosen: the choice closes, and the folder under it and those above that one are of the new branch, so
    /// that back goes up in the same branch.
    /// </summary>
    public void Switch(string branch)
    {
        ArgumentNullException.ThrowIfNull(branch);
        if (Top is not BranchSheet sheet)
        {
            return;
        }

        _stack.RemoveAt(_stack.Count - 1);
        for (var i = _stack.Count - 1; i > 0 && _stack[i] is CodeFolderScreen folder && folder.Repository == sheet.Repository; i--)
        {
            _stack[i] = folder with { Branch = branch };
        }

        Changed?.Invoke();
    }

    /// <summary>One step back; false when there is none and Android should leave the app.</summary>
    public bool Back()
    {
        if (IsAtEntry)
        {
            return false;
        }

        if (_stack.Count > 1)
        {
            _stack.RemoveAt(_stack.Count - 1);
            Changed?.Invoke();
            return true;
        }

        if (Place == Place.MyWork)
        {
            return false;
        }

        Go(Place.MyWork);
        return true;
    }

    /// <summary>The stack as text for Android's saved state. A repository's or a wiki's name is not in it, so a link that waits for its id is not, nor is a change that was begun, nor a diagram, which is its text.</summary>
    /// <param name="project">The project whose screens they are: the same number is another item in another one.</param>
    internal string Save(Guid? project) => JsonSerializer.Serialize(new SavedScreens(project, [.. _stack.Where(s => s is not (CodeLinkScreen or WikiLinkScreen or StateSheet or StateAskSheet or ApprovalAskSheet or ApprovalRefusedSheet or VoteSheet or VoteAskSheet or AutoCompleteAskSheet or PublishAskSheet or ReactionSheet or StoppedWriteSheet or RemoveProjectSheet or ProfileForSheet or DiagramScreen or FileMenuSheet or DeployMenuSheet or DeployScreen or DeployPickSheet or DeployAskScreen or TagScreen))]), NavigationJsonContext.Default.SavedScreens);

    /// <summary>
    /// Shows a saved stack again, or its place only when it is of another project than <paramref name="project"/>; a text it cannot read
    /// leaves things as they are.
    /// </summary>
    internal void Restore(string? saved, Guid? project)
    {
        if (string.IsNullOrEmpty(saved))
        {
            return;
        }

        try
        {
            // A version with one project (up to 0.9.4) saved the screens alone: they are of the one there is.
            var (of, screens) = saved.StartsWith('[')
                ? new SavedScreens(project, JsonSerializer.Deserialize(saved, NavigationJsonContext.Default.ListScreen) ?? [])
                : JsonSerializer.Deserialize(saved, NavigationJsonContext.Default.SavedScreens) ?? new SavedScreens(project, []);
            if (screens is [PlaceScreen first, .. var rest]
                && Enum.IsDefined(first.Place) && rest.TrueForAll(s => s is not (null or PlaceScreen)))
            {
                _isEntry = false;
                _stack.Clear();
                _stack.Add(first);
                _stack.AddRange(of == project ? rest : []);
                Changed?.Invoke();
            }
        }
        catch (JsonException)
        {
            // Of another version of the app: start at My work.
        }
    }
}

[JsonSourceGenerationOptions(RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true, Converters =
    [
        typeof(Storage.StoredNumber<Place>),
        typeof(Storage.StoredNumber<PullRequestTab>),
        typeof(Storage.StoredNumber<WorkItemTab>),
        typeof(Storage.StoredNumber<Lists.MyList>),
        typeof(Storage.StoredNumber<Lists.WorkFilter>),
        typeof(Storage.StoredNumber<CommentOn>),
    ])]
[JsonSerializable(typeof(List<Screen>))]
[JsonSerializable(typeof(SavedScreens))]
internal sealed partial class NavigationJsonContext : JsonSerializerContext;

/// <summary>The screens of one project, as Android keeps them.</summary>
/// <param name="Project">The project's id; null before the phone was connected.</param>
/// <param name="Screens">The stack.</param>
internal sealed record SavedScreens(Guid? Project, List<Screen> Screens);
