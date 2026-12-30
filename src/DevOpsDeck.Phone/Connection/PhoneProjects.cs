using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.Phone.Connection;

/// <summary>One of the phone's projects as a list shows it.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Letters">What its button has.</param>
/// <param name="Name">Its name.</param>
/// <param name="Team">The team whose sprints are read.</param>
/// <param name="IsShown">It is the one on screen.</param>
/// <param name="Profile">Its team profile in words.</param>
public sealed record ProjectRow(Guid Id, string Letters, string Name, string Team, bool IsShown, string Profile);

/// <summary>
/// The phone's projects: at most <see cref="ProjectLimit.Most"/> of one organisation, with one token. One is shown, and has the only
/// session: nothing is read of another. Going to another one opens a session of its own and ends the one there was, so what either
/// reads, keeps or sends is bound to its project from the start.
/// </summary>
public sealed class PhoneProjects
{
    /// <summary>A list that was read this short a time ago is not read again by going to its project.</summary>
    internal static readonly TimeSpan JustRead = TimeSpan.FromMinutes(1);

    private readonly PhoneApp _app;

    // When the app last wrote something to a project: a list of before is old, however new it is.
    private readonly Dictionary<Guid, DateTimeOffset> _wrote = [];

    // The write that the person waits for before they can go, and since when: that one, not the next that says the same.
    private (PhoneSession Session, object Write, long Since)? _waited;

    internal PhoneProjects(PhoneApp app) => _app = app;

    /// <summary>All of them, in the order they were added.</summary>
    public IReadOnlyList<ProjectRow> All
    {
        get
        {
            var shown = _app.Settings.Connection?.ProjectId;
            return [.. _app.Settings.Projects.Select(p => new ProjectRow(
                p.Connection.ProjectId, p.Letters, p.Connection.Project, p.Connection.Team, p.Connection.ProjectId == shown,
                _app.Profiles.Of(p.Connection.ProjectId) is { } profile ? $"Team profile: {profile.Name}{(profile.Problem is null ? null : ", not used")}" : "No team profile"))];
        }
    }

    public ProjectRow? Shown => All.FirstOrDefault(p => p.IsShown);

    /// <summary>There is something to choose between.</summary>
    public bool HasSeveral => _app.Settings.Projects.Count > 1;

    public bool CanAdd => _app.Settings.Projects.Count is > 0 and < ProjectLimit.Most;

    /// <summary>Another project is being opened.</summary>
    public bool IsSwitching { get; private set; }

    /// <summary>Why the last tap on a project did not go there, or null.</summary>
    public string? Problem { get; private set; }

    /// <summary>
    /// Shows another project: the same place of it, with what the phone kept, and nothing above it. The one there was stays on screen
    /// until the other is ready, and when it cannot be opened (<see cref="Problem"/>).
    /// </summary>
    public async Task<bool> SwitchAsync(Guid project)
    {
        if (IsSwitching || _app.Session is not { } before || _app.Settings.Find(project) is not { Connection: var next } || _app.Front != PhoneFront.Screens)
        {
            return false;
        }

        if (project == before.Saved.ProjectId)
        {
            return true;
        }

        if (WaitsFor(before) is { } write)
        {
            return Stay(WaitWords(write));
        }

        var (token, problem, _) = _app.StoredToken(next);
        if (token is null)
        {
            return Stay(problem);
        }

        (IsSwitching, Problem) = (true, null);
        var session = _app.Make(next, token);
        try
        {
            _app.RaiseChanged();
            await _app.ShowStoredAsync(session);
        }
        finally
        {
            IsSwitching = false;
        }

        // Meanwhile the app was disconnected, or connected anew, or something is being sent since.
        var isGone = !ReferenceEquals(_app.Session, before) || _app.Connecting is not null || _app.Settings.Find(project)?.Connection != next;
        var begun = isGone ? null : WaitsFor(before);
        if (isGone || begun is not null)
        {
            session.Dispose();
            return Stay(begun is null ? null : WaitWords(begun));
        }

        // First, and all of it at once: when the phone cannot keep it nothing has changed.
        if (!PhoneApp.Try(() => _app.SetQuietly(s => Leaving(s, before) with { ShownProject = project })))
        {
            session.Dispose();
            return Stay("The phone could not keep which project is shown, so it stays. Its storage may be full.");
        }

        Left(before);
        session.ComeFrom(before, _app.Environment.Time.GetUtcNow() - JustRead, _wrote.TryGetValue(project, out var wrote) ? wrote : null);
        _app.Show(session, before);
        return true;
    }

    /// <summary>Forgets why the last tap did not go there: the choice was closed.</summary>
    public void Forget() => Problem = null;

    /// <summary>Chooses a project that the phone does not have yet, with the token it has.</summary>
    public void Add()
    {
        if (CanAdd && _app.Settings.Connection is { } shown)
        {
            _app.Choose(shown, ProjectChoice.Add);
        }
    }

    /// <summary>Chooses another team of a project, which stays as it is on screen or not.</summary>
    public void ChangeTeam(Guid project)
    {
        if (_app.Settings.Find(project) is { Connection: var connection })
        {
            _app.Choose(connection, ProjectChoice.Team);
        }
    }

    /// <summary>The words of the question before a project is removed, a paragraph each.</summary>
    public IReadOnlyList<string> RemovingWords(Guid project)
    {
        var name = _app.Settings.Find(project)?.Connection.Project;
        var texts = _app.Texts.CountIn(project);
        return
        [
            "Its lists and its team profile are removed from this phone. Nothing changes in Azure DevOps.",
            .. texts == 0 ? Array.Empty<string>() :
            [
                $"{(texts == 1 ? "1 comment or text that is not sent stays" : $"{texts} comments and texts that are not sent stay")} on this phone, encrypted. "
                    + $"{(texts == 1 ? "It is" : "They are")} there again when you add {name} again. Disconnect deletes {(texts == 1 ? "it" : "them")}.",
            ],
        ];
    }

    /// <summary>
    /// Removes a project from the phone, with its lists, its profile and what was chosen for it. The comments that are not sent stay. The
    /// last one is not removed: that is <see cref="PhoneApp.Disconnect"/>. When it is on screen another one is shown first.
    /// </summary>
    public async Task<bool> RemoveAsync(Guid project)
    {
        if (!HasSeveral || _app.Settings.Find(project) is null)
        {
            return false;
        }

        if (_app.Session?.Saved.ProjectId == project && !await SwitchAsync(_app.Settings.Projects.First(p => p.Connection.ProjectId != project).Connection.ProjectId))
        {
            return false;
        }

        var hidden = _app.Settings.Find(project) is { Connection: var gone } && KeyOf(gone) is { } key
            ? new PipelineRunSettings(Hidden: _app.Settings.HiddenPipelines).WithHidden(key, []).Hidden
            : _app.Settings.HiddenPipelines;
        if (!PhoneApp.Try(() => _app.Set(s => s with
        {
            Projects = [.. s.Projects.Where(p => p.Connection.ProjectId != project)],
            HiddenPipelines = hidden,
            LetGo = [.. s.LetGo.Where(l => l.ProjectId != project)],
        })))
        {
            return Stay("The phone could not remove the project. Its storage may be full. Try again.");
        }

        // What is not deleted now is at the next start (PhoneApp.FollowProjects).
        _ = PhoneApp.Try(() => _app.Lists.Delete(project));
        _app.Marks.KeepOnly(_app.MarkKeys());
        _ = _app.Profiles.Forget(project);
        _wrote.Remove(project);
        while (_app.Navigation.Top is RemoveProjectSheet { Project: var asked } && asked == project || _app.Navigation.Top is ProjectScreen { Project: var open } && open == project)
        {
            _ = _app.Navigation.Back();
        }

        _app.RaiseChanged();
        return true;
    }

    /// <summary>
    /// What the person waits for before they can go to another project, as a sentence, or null: something is on its way to Azure DevOps
    /// from this one. One that has not ended <see cref="PhoneApp.WaitsAtMost"/> after they first wanted to go is waited for no longer.
    /// </summary>
    internal string? WaitsFor(PhoneSession session)
    {
        if (session.OnItsWay is not { Write: var write, Now: var words })
        {
            _waited = null;
            return null;
        }

        var time = _app.Environment.Time;
        if (_waited is not var (waited, sent, since) || waited != session || sent != write)
        {
            _waited = (session, write, time.GetTimestamp());
            _ = GoOnAsync(_waited.Value);
        }
        else if (time.GetElapsedTime(since) >= _app.WaitsAtMost)
        {
            return null;
        }

        return words;
    }

    /// <summary>The one that was waited for has ended: the next one is waited for from its own beginning.</summary>
    internal void ForgetEnded()
    {
        if (_waited is var (session, write, _) && session.OnItsWay?.Write != write)
        {
            _waited = null;
        }
    }

    internal static string WaitWords(string write) => $"{write} You can go to another project when that is done.";

    /// <summary>
    /// The settings when the person leaves this session's project: what is still on its way in it is noted, to be said once, also after a
    /// restart. Written together with where they go, and then comes <see cref="Left"/>.
    /// </summary>
    internal static PhoneSettings Leaving(PhoneSettings settings, PhoneSession session) => session.OnItsWay is not { IfLeft: var words } ? settings
        : settings with { LetGo = [.. settings.LetGo, new LetGoWrite(session.Saved.ProjectId, $"{session.Saved.Project}: {words}")] };

    /// <summary>This session's project was left: what was to be said of it is said with its name.</summary>
    internal void Left(PhoneSession session)
    {
        _waited = null;
        _app.NameWords(session.Saved.Project);
        if (session.OnItsWay is not null)
        {
            Wrote(session.Saved.ProjectId);
        }
    }

    /// <summary>What there is to say of writes that were let go, one at a time; null when there is nothing.</summary>
    internal string? TakeLetGo()
    {
        if (_app.Settings.LetGo is not [var first, ..])
        {
            return null;
        }

        _app.SetAnyway(s => s with { LetGo = [.. s.LetGo.Skip(1)] });
        _app.Unsure.SaidIn(first.ProjectId);
        _app.Unsure.FlushLater();
        return first.Words;
    }

    /// <summary>A write of a session that is over has ended. Whether it arrived was not known when its project was left: now it may be.</summary>
    /// <param name="session">The session.</param>
    /// <param name="outcome">How it ended.</param>
    /// <param name="words">What there is to say of it.</param>
    internal void Heard(PhoneSession session, SendOutcome outcome, string words)
    {
        var project = session.Saved.ProjectId;
        if (!IsOfOther(session) || _app.Settings.Find(project) is null || outcome == SendOutcome.MayHaveBeenSent)
        {
            return;
        }

        _app.SetAnyway(s => s with { LetGo = [.. s.LetGo.Where(l => l.ProjectId != project)] });
        _app.Say($"{session.Saved.Project}: {words}");
        _app.RaiseChanged();
    }

    /// <summary>Something of a project that was left, which was never sent, is said with the project's name.</summary>
    internal void Unsent(PhoneSession session, string words)
    {
        if (!IsOfOther(session) || _app.Settings.Find(session.Saved.ProjectId) is null)
        {
            return;
        }

        _app.Say($"{session.Saved.Project}: {words}");
        _app.RaiseChanged();
    }

    /// <summary>The app is connected, and to another project than this session was.</summary>
    internal bool IsOfOther(PhoneSession session) => _app.Session is { } now && now.Saved.ProjectId != session.Saved.ProjectId;

    /// <summary>Something was written to a project, or may have been.</summary>
    internal void Wrote(Guid project) => _wrote[project] = _app.Environment.Time.GetUtcNow();

    private static string? KeyOf(PhoneConnection connection) =>
        AdoOrganization.TryParse(connection.Organisation, out var organisation, out _) ? new ProjectKey(organisation.BaseUri.AbsoluteUri, connection.ProjectId).ToString() : null;

    private bool Stay(string? why)
    {
        Problem = why;
        _app.RaiseChanged();
        return false;
    }

    // A link that waits for the same is looked at again then.
    private async Task GoOnAsync((PhoneSession Session, object Write, long Since) waited)
    {
        await Task.Delay(_app.WaitsAtMost, _app.Environment.Time);
        if (_waited == waited)
        {
            _app.RaiseChanged();
        }
    }
}
