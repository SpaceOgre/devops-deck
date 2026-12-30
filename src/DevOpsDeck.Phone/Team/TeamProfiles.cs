using DevOpsDeck.Phone.Connection;

namespace DevOpsDeck.Phone.Team;

/// <summary>A profile that is kept for a project the phone does not have.</summary>
/// <param name="Name">The profile's name.</param>
/// <param name="Project">The project it is for.</param>
public sealed record WaitingProfile(string Name, string Project);

/// <summary>
/// The team profiles, at most one for each of the phone's projects, each in a file of its own. A chosen file is checked against the
/// project it was chosen for before anything is replaced, and stays on the phone: it is not sent anywhere.
/// </summary>
public sealed class TeamProfiles
{
    private string NotRemoved => $"{_app.Environment.Os.Name} could not remove the file. Try again.";

    private readonly PhoneApp _app;
    private readonly string _folder;

    // The one of a version with one project. It stays there while it is for a project that the phone does not have.
    private readonly ProfileFile _old;
    private readonly Dictionary<Guid, (KeptProfile Kept, TeamProfile Profile)> _all = [];

    // Whose it is while it cannot be moved: it is used from there.
    private Guid? _oldIsOf;

    // A file that was chosen while the app was locked: its check reads the token, which waits for the lock.
    private (Guid? For, string Name, byte[] Content)? _chosen;
    private (Guid For, string Words)? _refusal;
    private (Guid For, KeptProfile Kept)? _offered;

    internal TeamProfiles(PhoneApp app, string folder)
    {
        (_app, _folder) = (app, Path.Combine(folder, "profiles"));
        _old = new ProfileFile(Path.Combine(folder, "team-profile.json"));
        app.Navigation.Changed += WithdrawOffer;
    }

    /// <summary>A project's profile, or null.</summary>
    public TeamProfile? Of(Guid project) => _all.TryGetValue(project, out var one) ? one.Profile : null;

    /// <summary>Why the last file that was chosen for a project was refused, in words, or null. The profile from before is still there.</summary>
    public string? RefusalOf(Guid project) => _refusal is var (refused, words) && refused == project ? words : null;

    /// <summary>One from a version with one project, which is used when its project is added; null when there is none.</summary>
    public WaitingProfile? Waiting { get; private set; }

    /// <summary>The project a file is being chosen for, in Android's own list. Android may stop the app under that, and keeps this for it.</summary>
    public Guid? ChoosingFor { get; set; }

    /// <summary>A file was chosen. While the app is locked it waits.</summary>
    /// <param name="fileName">What Android calls it.</param>
    /// <param name="content">The file, or its first <see cref="TeamProfile.MaxBytes"/> and one more; null when it could not be opened.</param>
    public void Choose(string? fileName, byte[]? content)
    {
        _refusal = null;
        if (content is not null)
        {
            _chosen = (ChoosingFor, TeamProfile.Plain(fileName), content);
        }
        else if (AskedFor(ChoosingFor) is { ProjectId: var project })
        {
            (_chosen, _refusal) = (null, (project, TeamProfile.NotReadable(_app.Environment.Os)));
        }
        else
        {
            _chosen = null;
            _app.Say(TeamProfile.NotReadable(_app.Environment.Os));
        }

        ChoosingFor = null;
        _app.RaiseChanged();
    }

    /// <summary>The person says that the file is for the project it names (<see cref="ProfileForSheet"/>).</summary>
    public void UseOffered(Guid project)
    {
        if (_offered is var (named, kept) && named == project)
        {
            _offered = null;
            Keep(project, kept);
        }

        if (_app.Navigation.Top is ProfileForSheet)
        {
            _ = _app.Navigation.Back();
        }

        _app.RaiseChanged();
    }

    /// <summary>Removes a project's profile from the phone.</summary>
    public void Remove(Guid project)
    {
        _refusal = Forget(project) ? null : (project, NotRemoved);
        _app.ProfileChanged(project);
        _app.RaiseChanged();
    }

    /// <summary>Removes the one that waits for its project.</summary>
    public void RemoveWaiting()
    {
        if (Waiting is not null && PhoneApp.Try(_old.Delete))
        {
            Waiting = null;
        }
        else
        {
            _app.Say(NotRemoved);
        }

        _app.RaiseChanged();
    }

    /// <summary>Removes a project's profile without a word; false when Android did not.</summary>
    internal bool Forget(Guid project)
    {
        _all.Remove(project);
        var isOldGone = _oldIsOf != project || PhoneApp.Try(_old.Delete);
        _oldIsOf = isOldGone && _oldIsOf == project ? null : _oldIsOf;
        return isOldGone & PhoneApp.Try(FileOf(project).Delete);
    }

    /// <summary>Removes the files of every project but these.</summary>
    internal void KeepOnly(IReadOnlySet<Guid> projects)
    {
        foreach (var file in Directory.Exists(_folder) ? Directory.GetFiles(_folder, "*.json") : [])
        {
            if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var project) && !projects.Contains(project))
            {
                FileOf(project).Delete();
            }
        }
    }

    internal bool ForgetAll()
    {
        (ChoosingFor, _chosen, _refusal, _offered, _oldIsOf, Waiting) = (null, null, null, null, null, null);
        _all.Clear();
        return PhoneApp.Try(_old.Delete) & PhoneApp.Try(() =>
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, recursive: true);
            }
        });
    }

    /// <summary>The phone's projects are these now: what is kept is read for each, and whether it fits what the project is called.</summary>
    internal void Follow()
    {
        IReadOnlyList<PhoneConnection> projects = [.. _app.Settings.Projects.Select(p => p.Connection)];
        TakeOld(projects);
        var kept = _all.ToDictionary(p => p.Key, p => p.Value.Kept);
        _all.Clear();
        foreach (var project in projects)
        {
            if ((kept.GetValueOrDefault(project.ProjectId) ?? FileOf(project.ProjectId).Read() ?? (_oldIsOf == project.ProjectId ? _old.Read() : null)) is { } one)
            {
                _all[project.ProjectId] = (one, TeamProfile.Of(one, project));
            }
        }
    }

    /// <summary>Checks a file that was chosen, once the app may read the token.</summary>
    internal void Take()
    {
        if (_app.IsLocked || _app.IsAway || _chosen is not var (asked, name, content))
        {
            return;
        }

        _chosen = null;
        if (AskedFor(asked) is not { } project)
        {
            _app.Say($"{name} was not used: {_app.Environment.Os.Name} closed the app meanwhile, and it does not know which project the file is for. Open the project in Settings and choose it again.");
            return;
        }

        IReadOnlyList<PhoneConnection> projects = [.. _app.Settings.Projects.Select(p => p.Connection)];
        var named = content.Length > TeamProfile.MaxBytes ? null : TeamProfile.NamedIn(TeamProfile.TextOf(content), name, projects);

        // One that names another of the phone's projects is checked for that one, and asked about.
        var checkedFor = named ?? project;
        if (!TeamProfile.TryAccept(name, content, checkedFor, text => _app.StoredToken(checkedFor).Token is { Length: >= 4 } token && text.Contains(token, StringComparison.Ordinal), out var text, out var error))
        {
            _refusal = (project.ProjectId, error);
            return;
        }

        var kept = new KeptProfile(name, _app.Environment.Time.GetUtcNow(), text);
        if (checkedFor.ProjectId == project.ProjectId)
        {
            Keep(project.ProjectId, kept);
        }
        else
        {
            _offered = (checkedFor.ProjectId, kept);
            _app.Navigation.Push(new ProfileForSheet(checkedFor.ProjectId));
        }
    }

    private void Keep(Guid project, KeptProfile kept)
    {
        if (_app.Settings.Find(project) is not { Connection: var connection })
        {
            return;
        }

        if (!PhoneApp.Try(() => FileOf(project).Write(kept)))
        {
            _refusal = (project, $"{_app.Environment.Os.Name} could not keep the file. The phone may be full.");
            return;
        }

        _all[project] = (kept, TeamProfile.Of(kept, connection));
        _app.ProfileChanged(project);
    }

    // Which project a file was chosen for. It is not guessed: only where there is one project it is that one without being known.
    private PhoneConnection? AskedFor(Guid? project) => project is not null ? _app.Settings.Find(project)?.Connection
        : _app.Settings.Projects is [{ Connection: var only }] ? only : null;

    // To the project it names. One that names none, or that says nothing the app can read, is for the one project there was. What is in the
    // new place already is newer: the app was stopped between the two steps.
    private void TakeOld(IReadOnlyList<PhoneConnection> projects)
    {
        (Waiting, _oldIsOf) = (null, null);
        if (projects.Count == 0 || _old.Read() is not { } kept)
        {
            return;
        }

        var named = TeamProfile.NamedIn(kept.Text, kept.FileName, projects);
        if (named is null && TeamProfile.WaitingIn(kept.Text, kept.FileName, projects) is { } waiting)
        {
            Waiting = waiting;
            return;
        }

        // Where it cannot be moved, or not be deleted after that, it is this project's from where it is; the next start tries again.
        var (project, isMoved) = ((named ?? projects[0]).ProjectId, false);
        var file = FileOf(project);
        if (file.Read() is not null || PhoneApp.Try(() => file.Write(kept)))
        {
            isMoved = PhoneApp.Try(_old.Delete);
        }

        _oldIsOf = isMoved ? null : project;
    }

    // A question that is closed is not asked any more, however it was closed.
    private void WithdrawOffer()
    {
        if (_offered is var (project, _) && !_app.Navigation.Stack.Contains(new ProfileForSheet(project)))
        {
            _offered = null;
        }
    }

    private ProfileFile FileOf(Guid project) => new(Path.Combine(_folder, $"{project:N}.json"));
}
