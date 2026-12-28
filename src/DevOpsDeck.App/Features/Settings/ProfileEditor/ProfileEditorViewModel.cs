using System.ComponentModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>What Settings › Team profile shows.</summary>
public enum ProfileEditorMode
{
    /// <summary>One block per section (or, with no profile, what one adds and how to start).</summary>
    Summary,

    /// <summary>One section's form.</summary>
    Form,

    /// <summary>The whole profile as JSON.</summary>
    Json,
}

/// <summary>
/// Settings › Team profile, for one of the app's projects (<see cref="EditedProject"/>): the profile kept for it
/// (<see cref="KeptProfile.TextOf(ActiveConnection)"/>), edited as a draft
/// (<see cref="ProfileDraft"/>) through forms or as JSON, applied as an import applies it
/// (<see cref="ConnectionService.ApplyProfile"/>), and exported to a file. A profile is local configuration: nothing here is
/// sent to Azure DevOps, so none of it goes through the action pipeline's confirmation (the toasts are its only part used).
/// Nothing of the profile's content is logged. No Avalonia types.
/// </summary>
public sealed partial class ProfileEditorViewModel : ObservableObject, IDisposable
{
    /// <summary>The file dialog's filter, as Import's.</summary>
    public static IReadOnlyList<string> Patterns => ImportProfile.Patterns;

    private readonly AppServices _services;
    private readonly INavigator _navigator;
    private ProfileDraft? _draft;
    private bool _applying;
    private bool _askedAboutDraft;
    private readonly PaneFocus? _panes;
    private readonly EditedProject _project;
    private ProfileLookups? _lookups;
    private ProfileSectionForm? _opened;
    private bool _isLeft;

    /// <param name="services">The app's services.</param>
    /// <param name="navigator">Connect, and a help topic opened beside.</param>
    /// <param name="panes">Whose footer says why another project is not shown; null where there is none (tests).</param>
    public ProfileEditorViewModel(AppServices services, INavigator navigator, PaneFocus? panes = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(navigator);
        _services = services;
        _navigator = navigator;
        _panes = panes;
        _project = new EditedProject(services);
        _project.Row.Chosen = (number, _) => Choose(number);
        services.Connection.Changed += OnConnectionChanged;
        services.Connection.ProjectsChanged += OnProjectsChanged;
        services.Connection.PropertyChanged += OnConnectionPropertyChanged;
        services.KeptProfile.Unapplied = Unapplied;
        Load(_project.Wanted);
    }

    /// <summary>The project whose profile is shown and edited, as it is now; null without a connection.</summary>
    public ActiveConnection? Project => _project.Now;

    /// <summary>The tab's own row of projects: which one's profile it shows, whatever project the other pages show.</summary>
    public ProjectSwitch Projects => _project.Row;

    /// <summary>
    /// Shows the profile of the project with choice <paramref name="number"/> in the row, and stays with it. Not while the one
    /// shown has changes that are not applied: the footer says why, and it returns false, as for a number without a project.
    /// </summary>
    public bool Choose(int number)
    {
        if (_project.At(number) is not { } project)
        {
            _panes?.Notice = Projects.Count > 0
                ? $"Settings › Team profile shows one project at a time: Alt+{ProjectSwitch.FirstProject} to Alt+{Projects.Count} choose which."
                : null;
            return false;
        }

        if (project.Key != _project.Key)
        {
            if (IsDirty)
            {
                _panes?.Notice = _project.Locked;
                return false;
            }

            Load(project);
        }

        _project.Keep();
        return true;
    }

    /// <summary>The draft, or null while the project has no profile and none was started.</summary>
    public ProfileDraft? Draft
    {
        get => _draft;
        private set
        {
            if (ReferenceEquals(_draft, value))
            {
                return;
            }

            if (_draft is not null)
            {
                _draft.Changed -= OnDraftChanged;
            }

            DisposeForms();
            _draft = value;
            if (value is not null)
            {
                value.Changed += OnDraftChanged;
                var lookups = _lookups = _project.Now is { } now ? ProfileLookups.For(now, _services.Sync, _services.Time, _lookups) : null;
                Environments = new EnvironmentsForm(value, lookups);
                Versioning = new VersioningForm(value, lookups);
                Deployments = new DeploymentsForm(value, lookups);
                MergeQueue = new MergeQueueForm(value, lookups);
                PullRequests = new PullRequestsForm(value);
            }

            _askedAboutDraft = false;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasProfile));
            OnPropertyChanged(nameof(HasNoProfile));
            OnPropertyChanged(nameof(IsSummaryShown));
            OnPropertyChanged(nameof(Environments));
            OnPropertyChanged(nameof(Versioning));
            OnPropertyChanged(nameof(MergeQueue));
            OnPropertyChanged(nameof(PullRequests));
            OnPropertyChanged(nameof(Deployments));
            ShowForm();
            Refresh();
        }
    }

    /// <summary>Whether there is a connection (the tab needs one).</summary>
    public bool IsConnected => _services.Connection.Primary is not null;

    /// <summary>Whether there is a profile to show (applied, or started and not yet applied).</summary>
    public bool HasProfile => _draft is not null;

    /// <summary>Whether the project has no profile: the tab explains what one adds and how to start.</summary>
    public bool HasNoProfile => IsConnected && _draft is null;

    /// <summary>What the tab shows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSummary), nameof(IsSummaryShown), nameof(IsForm), nameof(IsJson), nameof(Form), nameof(IsEnvironmentsForm), nameof(IsVersioningForm), nameof(IsMergeQueueForm), nameof(IsPullRequestsForm), nameof(IsDeploymentsForm), nameof(IsWide))]
    public partial ProfileEditorMode Mode { get; private set; }

    public bool IsSummary => Mode == ProfileEditorMode.Summary;

    /// <summary>Whether the section blocks show: a profile, in the summary.</summary>
    public bool IsSummaryShown => IsSummary && _draft is not null;

    public bool IsForm => Mode == ProfileEditorMode.Form && Form is not null;

    public bool IsJson => Mode == ProfileEditorMode.Json && _draft is not null;

    /// <summary>The section whose form is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Form), nameof(IsForm), nameof(IsEnvironmentsForm), nameof(IsVersioningForm), nameof(IsMergeQueueForm), nameof(IsPullRequestsForm), nameof(IsDeploymentsForm), nameof(IsWide), nameof(FormHelpToolTip))]
    public partial ProfileSection? FormSection { get; private set; }

    /// <summary>The open form's "?" tooltip.</summary>
    public string? FormHelpToolTip => FormSection is { } section ? ProfileSections.HelpToolTipOf(section) : null;

    /// <summary>The open form, or null.</summary>
    public ProfileSectionForm? Form => Mode != ProfileEditorMode.Form ? null : FormSection switch
    {
        ProfileSection.Environments => Environments,
        ProfileSection.Versioning => Versioning,
        ProfileSection.MergeQueue => MergeQueue,
        ProfileSection.PullRequests => PullRequests,
        ProfileSection.Deployments => Deployments,
        ProfileSection.General or ProfileSection.Release or ProfileSection.Repositories or ProfileSection.Pipelines or ProfileSection.Other or null => null,
    };

    public bool IsEnvironmentsForm => IsForm && FormSection == ProfileSection.Environments;

    public bool IsVersioningForm => IsForm && FormSection == ProfileSection.Versioning;

    public bool IsMergeQueueForm => IsForm && FormSection == ProfileSection.MergeQueue;

    public bool IsPullRequestsForm => IsForm && FormSection == ProfileSection.PullRequests;

    public bool IsDeploymentsForm => IsForm && FormSection == ProfileSection.Deployments;

    public EnvironmentsForm? Environments { get; private set; }

    public DeploymentsForm? Deployments { get; private set; }

    /// <summary>The pick lists of the active connection, or null without one (<see cref="ProfileLookups.For"/>).</summary>
    public ProfileLookups? PickLists => _lookups;

    /// <summary>Completes once every pick list being read is in.</summary>
    public Task WhenPickListsLoadedAsync() => _lookups?.WhenLoadedAsync() ?? Task.CompletedTask;

    public VersioningForm? Versioning { get; private set; }

    public MergeQueueForm? MergeQueue { get; private set; }

    public PullRequestsForm? PullRequests { get; private set; }

    /// <summary>What the draft sets, section by section; null without a profile.</summary>
    [ObservableProperty]
    public partial ProfileSummary? Summary { get; private set; }

    /// <summary>The JSON view's text: the draft's, set as typed.</summary>
    public string JsonText
    {
        get => _draft?.Text ?? string.Empty;
        set => _draft?.SetText(value ?? string.Empty);
    }

    /// <summary>The line the JSON view's first problem is on, for its gutter mark; null without one.</summary>
    public int? ErrorLine => _draft?.FirstProblem?.Line;

    /// <summary>The first problem in words ("Profile, line 14: …"), or null when the draft reads cleanly.</summary>
    public string? ErrorText => _draft?.FirstProblem?.Message;

    /// <summary>How many problems the draft has beyond the first, in words, or null.</summary>
    public string? MoreProblems => _draft?.Problems.Count is > 1 and var count
        ? count == 2 ? "1 more problem after it." : $"{count - 1} more problems after it."
        : null;

    /// <summary>The line the JSON view puts the caret on when it opens (a section's), or null.</summary>
    [ObservableProperty]
    public partial int? CaretLine { get; private set; }

    /// <summary>Whether the draft differs from the applied profile: the unsaved-changes bar shows.</summary>
    public bool IsDirty => _draft?.IsDirty == true;

    /// <summary>The unsaved-changes bar's title, which names the project when there are several.</summary>
    public string UnsavedTitle => $"Unsaved changes{_project.Named(" for ")}";

    /// <summary>What Import does with a file, while the project has no profile.</summary>
    public string ImportNote => _project.IsOneOfSeveral
        ? "From a colleague. One for this project is applied at once. One for another of your projects asks, and goes to that one."
        : "From a colleague. One for this organisation is applied at once, one for another opens Connect.";

    /// <summary>What applying would change, in plain words ("Deployments page appears · 2 environments changed").</summary>
    public string ChangesText => _draft is { IsDirty: true } draft
        ? string.Join(" · ", ProfileChanges.Describe(draft.IsApplied ? draft.AppliedText : null, draft.Text, draft.Renames.Pairs))
        : string.Empty;

    /// <summary>Whether Apply is on: the draft differs, reads cleanly and fits the connection.</summary>
    public bool CanApply => _draft?.CanApply == true;

    /// <summary>Why Apply is off while there are changes, or null.</summary>
    public string? ApplyBlockedText => _draft is { IsDirty: true, CanApply: false } draft
        ? draft.Problems.Count == 1 ? "Fix 1 problem before applying." : $"Fix {draft.Problems.Count} problems before applying: the summary shows which sections have them."
        : null;

    /// <summary>Whether Export is on: the project has an applied profile.</summary>
    public bool CanExport => _draft is { IsApplied: true };

    /// <summary>Why Import waits, and what Export leaves out, while there are changes; or null.</summary>
    public string? FileNote => _draft switch
    {
        { IsApplied: false } => "Apply this profile, or discard it, before you import or export a file.",
        { IsDirty: true } => "Import waits until you apply or discard your changes. Export writes the profile without them.",
        _ => null,
    };

    /// <summary>The comments rule, said under the JSON view.</summary>
    public const string CommentsNote =
        "Comments and spacing are kept while you edit here. A change made in a form writes the profile again: properties keep their order, new ones go last, nothing the forms do not know is lost, and comments are dropped.";

    /// <summary>What a profile adds, said when there is none.</summary>
    public const string NoProfileNote =
        "A team profile says how your team works, which Azure DevOps cannot tell: environments, deployments, versions and the merge queue. Without one there are no Deployments, Releases and Merge queue pages, a sprint shows its days left but no phase, and Set auto-complete asks how to merge when nothing else decides it.";

    // --- Commands ------------------------------------------------------------------------------------------------

    /// <summary>Starts a profile with only the organisation, project and team, as a draft to apply.</summary>
    [RelayCommand]
    public void StartEmpty()
    {
        if (_project.Now is not { } connection || _draft is not null)
        {
            return;
        }

        var text = ProfileDocument.Write(ProfileDocument.Empty(OrganizationUrl(connection), connection.Project, connection.Team));
        Draft = new ProfileDraft(text, Context(connection), isApplied: false);
        Mode = ProfileEditorMode.Summary;
    }

    /// <summary>The <c>--action</c> that presses Import.</summary>
    public const string ImportActionName = "import-profile";

    /// <summary>
    /// Picks a profile file. For this organisation it is applied to the project it is for, asking first when it replaces a profile
    /// or is for another project than the one shown, which then shows (<see cref="ConnectionSwitcher.ImportAsync"/>);
    /// for another organisation Connect opens, filled in with it, and nothing changes until that connection is saved.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanImport))]
    public async Task ImportAsync()
    {
        if (await _services.Dialogs.PickFileAsync(ImportProfile.DialogTitle, ImportProfile.FilterName, Patterns) is { } path)
        {
            await ImportAsync(path);
        }
    }

    internal async Task ImportAsync(string path)
    {
        if (!ImportProfile.TryRead(path, out var profile, out var text, out var error))
        {
            _services.Actions.ReportFailure(error!);
            return;
        }

        if (_services.Switcher.IsForCurrent(profile!))
        {
            var applied = await _services.Switcher.ImportAsync(profile!, text, profile!.Name ?? Path.GetFileName(path), _project.Now);
            if (applied is not null && applied != _project.Key && !IsDirty && _services.Connection.Projects.FirstOrDefault(p => p.Key == applied) is { } other)
            {
                Load(other);
                _project.Keep();
            }

            return;
        }

        _services.Switcher.Start = new ConnectStart(path);
        _navigator.NavigateTo(MainWindowViewModel.ConnectPage);
    }

    /// <summary>Not while there are unsaved changes: they would hide what was imported.</summary>
    public bool CanImport => IsConnected && !IsDirty;

    /// <summary>Whether the page needs the window's width: Edit as JSON, the Deployments and the Merge queue form.</summary>
    public bool IsWide => IsJson || IsDeploymentsForm || IsMergeQueueForm;

    /// <summary>The "?" of a section: opens its help topic (<see cref="ProfileSections.HelpTopicOf"/>) beside Settings. Nothing changes in the draft.</summary>
    [RelayCommand]
    public void OpenHelp(ProfileSection section) => HelpFeature.Show(_navigator, ProfileSections.HelpTopicOf(section));

    /// <summary>The "?" of the open form's section (see <see cref="OpenHelp"/>).</summary>
    [RelayCommand]
    public void OpenFormHelp()
    {
        if (FormSection is { } section)
        {
            OpenHelp(section);
        }
    }

    /// <summary>Opens a section: its form when it has one, else the JSON view with the caret on its line.</summary>
    [RelayCommand]
    public void Edit(ProfileSection section)
    {
        if (_draft is null)
        {
            return;
        }

        if (ProfileSections.WithForms.Contains(section))
        {
            _opened = null;
            FormSection = section;
            Mode = ProfileEditorMode.Form;
            Form?.Reload();
            ShowForm();
            return;
        }

        EditJson(section);
    }

    /// <summary>Opens the JSON view, with the caret on <paramref name="section"/>'s line when given, else on the first problem's.</summary>
    [RelayCommand]
    public void EditJson(ProfileSection? section = null)
    {
        if (_draft is null)
        {
            return;
        }

        CaretLine = section is { } s ? ProfileSections.LineOf(_draft.Text, s) : _draft.FirstProblem?.Line;
        FormSection = null;
        Mode = ProfileEditorMode.Json;
    }

    /// <summary>Back to the summary.</summary>
    [RelayCommand]
    public void Back()
    {
        FormSection = null;
        Mode = ProfileEditorMode.Summary;
    }

    /// <summary>
    /// Applies the draft, as an import for the same organisation applies a profile: checked once more as a whole, saved
    /// with the draft's own project where an import saves it (its sections and its text), and in effect at once (pages appear or
    /// go, that project's pages load again), with no restart. A toast says what changed. When the app no longer works with that
    /// project, or something else changed its profile since the draft was made, nothing is applied and the toast says so.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    public void Apply()
    {
        if (_draft is not { CanApply: true, Profile: { } profile } draft)
        {
            return;
        }

        if (_project.Now is not { } project)
        {
            _services.Actions.ReportFailure(IsConnected
                ? $"The profile was not applied: {_project.Read?.Project} is no longer one of your projects here."
                : "The profile was not applied: there is no connection.");
            return;
        }

        if (IsChangedMeanwhile(draft, project))
        {
            _services.Actions.ReportFailure($"Nothing was applied: the profile{_project.Of} was changed meanwhile, by an import for example. Discard shows it as it is now.");
            return;
        }

        var text = draft.Text;
        var changes = ProfileChanges.Describe(draft.IsApplied ? draft.AppliedText : null, text, draft.Renames.Pairs);
        _applying = true;
        bool applied;
        try
        {
            applied = _services.Connection.ApplyProfile(project.Key, profile.ConnectionProfile, text);
        }
        finally
        {
            _applying = false;
        }

        if (!applied)
        {
            _services.Actions.ReportFailure($"The profile{_project.Of} was not applied: your projects changed meanwhile.");
            return;
        }

        draft.Reset(text);
        ShowProjects();
        _askedAboutDraft = false;
        _services.Log.Info("profile", $"Applied a profile in Settings: {changes.Count} change(s).");
        _services.Actions.ReportSuccess($"Profile{_project.Of} applied.{(changes.Count == 0 ? string.Empty : $" {string.Join(". ", changes)}.")}");
    }

    /// <summary>Drops the draft's changes: back to the project's profile as it is now, or to none when it has none.</summary>
    [RelayCommand]
    public void Discard()
    {
        if (_draft is not { } draft)
        {
            return;
        }

        if (!draft.IsApplied || (_project.Now is { } project && IsChangedMeanwhile(draft, project)))
        {
            Load(_project.Now);
            return;
        }

        draft.Reset(draft.AppliedText);
        _askedAboutDraft = false;
    }

    /// <summary>Writes the applied profile to a file the user picks (<see cref="KeptProfile.ExportAsync(ActiveConnection)"/>), never the draft's changes.</summary>
    [RelayCommand]
    public Task ExportAsync() => _project.Now is { } project ? _services.KeptProfile.ExportAsync(project) : _services.KeptProfile.ExportAsync();

    /// <summary>The tab is shown, also again: with the project the other pages show, until one is chosen here or has a draft.</summary>
    public void OnShown()
    {
        _isLeft = false;
        if (!IsDirty && _project.Wanted is { } project && project.Key != _project.Key)
        {
            Load(project);
        }

        ShowForm();
    }

    /// <summary>
    /// The tab or the Settings page was left. A draft with changes stays (it is there when the tab is shown again), and the
    /// first time a draft is left a toast says so, with Discard on it; asked once per draft.
    /// </summary>
    public void Left()
    {
        _isLeft = true;
        ShowForm();
        if (_draft is not { IsDirty: true } || _askedAboutDraft)
        {
            return;
        }

        // The toast may still be there when another project's profile is being changed: its Discard is for this one's.
        var of = _project.Key;
        _askedAboutDraft = true;
        _services.Actions.ReportSuccess(
            $"Your profile changes{_project.Named(" for ")} are kept as a draft and are not applied: apply them in Settings › Team profile.",
            new ActionFollowUp("Discard", () =>
            {
                if (of == _project.Key)
                {
                    Discard();
                }
            }));
    }

    /// <summary>What the draft would change, for the question before exiting; null when there is nothing unsaved.</summary>
    public string? UnsavedChanges => IsDirty ? _project.IsOneOfSeveral ? $"{_project.Read?.Project}: {ChangesText}" : ChangesText : null;

    /// <summary>
    /// Why <c>profile:edit:&lt;section&gt;</c> would not open its form now, for a link that leads here (a help topic's):
    /// no connection, no profile yet, or Edit as JSON open with text that does not read (a form could not show it, and
    /// the editor's rule keeps the JSON view for fixing it); null when it would, and for every other action.
    /// </summary>
    public string? WhyNot(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!name.StartsWith("profile:edit:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!IsConnected)
        {
            return "Settings › Team profile needs a connection to Azure DevOps first: connect, then import or start a profile.";
        }

        if (_draft is null)
        {
            return $"{(_project.IsOneOfSeveral ? $"{_project.Read?.Project} has" : "There is")} no team profile yet: import one, or start an empty one, in Settings › Team profile.";
        }

        return Mode == ProfileEditorMode.Json && _draft.IsUnreadable
            && ProfileSections.Parse(name["profile:edit:".Length..]) is { } section && ProfileSections.WithForms.Contains(section)
            ? "Edit as JSON stays open: its text does not read as JSON, so the form could not show it. Fix the JSON first."
            : null;
    }

    /// <summary>The tab's <c>--action</c> names (<see cref="ProfileEditorActions"/>).</summary>
    public bool StartAction(string name) => ProfileEditorActions.Start(this, name);

    public void Dispose()
    {
        if (_services.KeptProfile.Unapplied == Unapplied)
        {
            _services.KeptProfile.Unapplied = null;
        }

        _services.Connection.Changed -= OnConnectionChanged;
        _services.Connection.ProjectsChanged -= OnProjectsChanged;
        _services.Connection.PropertyChanged -= OnConnectionPropertyChanged;
        if (_draft is not null)
        {
            _draft.Changed -= OnDraftChanged;
        }

        DisposeForms();
    }

    private ProjectKey? Unapplied() => IsDirty ? _project.Key : null;

    // --- Loading -------------------------------------------------------------------------------------------------

    // The profile of project as text: what was kept of it, else written from its sections; none without either. The
    // organisation, project and team are the project's (one switched on Settings › Connection is written in).
    private void Load(ActiveConnection? project)
    {
        _project.Use(project);
        CaretLine = null;
        var text = project is null ? null : _services.KeptProfile.TextOf(project);
        Draft = text is null ? null : new ProfileDraft(text, Context(project!));
        if (project is null)
        {
            _lookups = null;
        }

        if (_draft is null)
        {
            Back();
        }

        ShowProjects();
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(HasNoProfile));
    }

    private ProfileDraftContext Context(ActiveConnection connection) =>
        new(connection.Organization, connection.Project, connection.Team, _services.Connection.ContainsSavedToken);

    private static string OrganizationUrl(ActiveConnection connection) => connection.Organization.BaseUri.AbsoluteUri.TrimEnd('/');

    // Whether the project's profile is another than the one the draft was made from: something else than this tab changed it.
    private bool IsChangedMeanwhile(ProfileDraft draft, ActiveConnection project) =>
        _services.KeptProfile.TextOf(project) is { } kept
            ? !draft.IsApplied || !ProfileDocument.SameContent(kept, draft.AppliedText)
            : draft.IsApplied;

    // The row of projects, and what names the project.
    private void ShowProjects()
    {
        var count = Projects.Count;
        _project.ShowRow(IsDirty);
        if (Projects.Count != count)
        {
            OnPropertyChanged(nameof(Projects));
        }

        OnPropertyChanged(nameof(UnsavedTitle));
        OnPropertyChanged(nameof(ImportNote));
        OnPropertyChanged(nameof(UnsavedChanges));
    }

    private void OnConnectionChanged(object? sender, EventArgs e)
    {
        if (!_applying)
        {
            FollowProject();
        }
    }

    private void OnProjectsChanged(object? sender, ProjectsChange change)
    {
        var concerns = change switch
        {
            ProjectsChange.Removed(var removed) => removed.Key == _project.Key,
            ProjectsChange.Replaced(_, var now) => !_applying && now.Key == _project.Key,
            ProjectsChange.Added or ProjectsChange.FollowChanged => false,
        };
        if (concerns)
        {
            FollowProject();
            return;
        }

        _project.CountProjects();
        ShowProjects();
    }

    // The project is on another connection (Clear stored lists, another team, an import), or gone: its profile is read again. A
    // draft with changes stays with its project, found by its id whatever place it has now, and goes with it. Only when the
    // app works with one project, before and after, does it follow to another one of the organisation, so it can still be
    // applied; changes to a profile that was removed with that project go with it.
    private void FollowProject()
    {
        var previous = _draft is { IsDirty: true } dirty ? dirty : null;
        var before = _project.Read;
        var again = _project.Again;
        var next = again is null && _project.WasOnlyOne && previous is not null && before is not null
            && _services.Connection.Projects is [var only] && ConnectionService.IsSameOrganization(only.Organization, before.Organization)
                ? only
                : null;
        Load(again ?? next ?? _services.Shown.Connection);
        if (previous is null || before is null || (again ?? next) is not { } project || (next is not null && _draft is null && previous.IsApplied))
        {
            return;
        }

        // What it was made from stays its base: when that is not the project's profile any more, Apply says so.
        var text = Follow(previous.Text, before, project);
        if (!previous.IsApplied)
        {
            Draft = new ProfileDraft(text, Context(project), isApplied: false);
            return;
        }

        var applied = Follow(previous.AppliedText, before, project);
        if (_draft is null || IsChangedMeanwhile(new ProfileDraft(applied, Context(project)), project))
        {
            Draft = new ProfileDraft(applied, Context(project));
        }

        _draft!.SetText(text);
    }

    // The project and team the draft still has from before become the connection's; what was typed instead stays.
    private static string Follow(string text, ActiveConnection old, ActiveConnection now)
    {
        if (ProfileDocument.TryParse(text) is not { } root)
        {
            return text;
        }

        var changed = KeptProfile.Align(root, ProfileDocument.ProjectKey, now.Project, only: old.Project);
        changed |= KeptProfile.Align(root, ProfileDocument.TeamKey, now.Team, only: old.Team);
        return changed ? ProfileDocument.Write(root) : text;
    }

    private void OnConnectionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ConnectionService.Primary))
        {
            OnPropertyChanged(nameof(IsConnected));
            OnPropertyChanged(nameof(HasNoProfile));
        }
    }

    private void OnDraftChanged(object? sender, ProfileDraftChange change)
    {
        if (_draft is { IsDirty: false })
        {
            _askedAboutDraft = false;
        }

        Refresh();
    }

    private void Refresh()
    {
        Summary = _draft is { } draft && _project.Now is { } connection
            ? ProfileSections.Describe(draft, connection.Organization.Name, connection.Project, connection.Team)
            : null;
        OnPropertyChanged(nameof(JsonText));
        OnPropertyChanged(nameof(ErrorLine));
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(MoreProblems));
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(ChangesText));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(ApplyBlockedText));
        OnPropertyChanged(nameof(CanExport));
        OnPropertyChanged(nameof(FileNote));
        OnPropertyChanged(nameof(IsJson));
        ShowProjects();
        ImportCommand.NotifyCanExecuteChanged();
        ApplyCommand.NotifyCanExecuteChanged();
    }

    partial void OnModeChanged(ProfileEditorMode value) => ShowForm();

    // The open form, also one made anew under it (another connection), starts its lists; only while it shows does it listen.
    private void ShowForm()
    {
        MergeQueue?.IsShown = !_isLeft && IsMergeQueueForm;
        if (!_isLeft && Form is { } form && !ReferenceEquals(form, _opened))
        {
            _opened = form;
            form.Opened();
        }
    }

    private void DisposeForms()
    {
        Environments?.Dispose();
        Versioning?.Dispose();
        MergeQueue?.Dispose();
        PullRequests?.Dispose();
        Deployments?.Dispose();
        Deployments = null;
        Environments = null;
        Versioning = null;
        MergeQueue = null;
        PullRequests = null;
    }
}
