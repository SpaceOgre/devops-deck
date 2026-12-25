using System.ComponentModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Logging;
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
/// Settings › Team profile, for the active connection: the profile the connection keeps (<see cref="ConnectionService.ProfileDocument"/>,
/// or one written from its sections when it was imported before the text was kept), edited as a draft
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
    private (string Project, string Team)? _loadedFor;
    private ProfileLookups? _lookups;
    private ProfileSectionForm? _opened;
    private bool _isLeft;

    public ProfileEditorViewModel(AppServices services, INavigator navigator)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(navigator);
        _services = services;
        _navigator = navigator;
        services.Connection.Changed += OnConnectionChanged;
        services.Connection.PropertyChanged += OnConnectionPropertyChanged;
        services.KeptProfile.Unapplied = HasUnapplied;
        Load();
    }

    /// <summary>The draft, or null while the connection has no profile and none was started.</summary>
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
                var lookups = _lookups = _services.Connection.Primary is { } now ? ProfileLookups.For(now, _services.Sync, _services.Time, _lookups) : null;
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

    /// <summary>Whether the connection has no profile: the tab explains what one adds and how to start.</summary>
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

    /// <summary>Whether Export is on: the connection has an applied profile.</summary>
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

    /// <summary>Starts a profile with only the connection's organisation, project and team, as a draft to apply.</summary>
    [RelayCommand]
    public void StartEmpty()
    {
        if (_services.Connection.Primary is not { } connection || _draft is not null)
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
    /// Picks a profile file. For this organisation it is applied, asking first when it replaces one (<see cref="ConnectionSwitcher.ApplyAsync"/>);
    /// for another one Connect opens, filled in with it, and nothing changes until that connection is saved.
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
            await _services.Switcher.ApplyAsync(profile!, text, profile!.Name ?? Path.GetFileName(path));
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
    /// with the connection where an import saves it (its sections and its text), and in effect at once (pages appear or
    /// go, the pages tied to the connection load again), with no restart. A toast says what changed.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    public void Apply()
    {
        if (_draft is not { CanApply: true, Profile: { } profile } draft)
        {
            return;
        }

        var text = draft.Text;
        var changes = ProfileChanges.Describe(draft.IsApplied ? draft.AppliedText : null, text, draft.Renames.Pairs);
        _applying = true;
        bool applied;
        try
        {
            applied = _services.Connection.ApplyProfile(profile.ConnectionProfile, text);
        }
        finally
        {
            _applying = false;
        }

        if (!applied)
        {
            _services.Actions.ReportFailure("The profile was not applied: there is no connection.");
            return;
        }

        draft.Reset(text);
        _askedAboutDraft = false;
        _services.Log.Info("profile", $"Applied a profile in Settings: {changes.Count} change(s).");
        _services.Actions.ReportSuccess(changes.Count == 0 ? "Profile applied." : $"Profile applied. {string.Join(". ", changes)}.");
    }

    /// <summary>Drops the draft's changes: back to the applied profile, or to none when it was never applied.</summary>
    [RelayCommand]
    public void Discard()
    {
        if (_draft is not { } draft)
        {
            return;
        }

        if (!draft.IsApplied)
        {
            Draft = null;
            Mode = ProfileEditorMode.Summary;
            return;
        }

        draft.Reset(draft.AppliedText);
        _askedAboutDraft = false;
    }

    /// <summary>Writes the applied profile to a file the user picks (<see cref="KeptProfile.ExportAsync"/>), never the draft's changes.</summary>
    [RelayCommand]
    public Task ExportAsync() => _services.KeptProfile.ExportAsync();

    /// <summary>The tab is shown, also again.</summary>
    public void OnShown()
    {
        _isLeft = false;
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

        _askedAboutDraft = true;
        _services.Actions.ReportSuccess(
            "Your profile changes are kept as a draft and are not applied: apply them in Settings › Team profile.",
            new ActionFollowUp("Discard", Discard));
    }

    /// <summary>What the draft would change, for the question before exiting; null when there is nothing unsaved.</summary>
    public string? UnsavedChanges => IsDirty ? ChangesText : null;

    /// <summary>
    /// The <c>--action</c> names on Settings › Team profile: <c>profile:edit:&lt;section&gt;</c> (<c>environments</c>,
    /// <c>versioning</c>, <c>merge-queue</c>, <c>pull-requests</c>; another section opens the JSON view there),
    /// <c>profile:json</c>, <c>profile:back</c>, <c>profile:start-empty</c>, <c>profile:apply</c>, <c>profile:discard</c>,
    /// <c>profile:export</c>, <c>profile:leave</c> (as leaving the tab), <c>profile:set:&lt;path&gt;=&lt;value&gt;</c> and
    /// <c>profile:remove:&lt;path&gt;</c> (change the draft, for screenshots: <c>profile:set:environments[0].name=</c>),
    /// <c>profile:rename-environment:&lt;from&gt;=&lt;to&gt;</c> (as typed in the Environments form: what names it follows),
    /// <c>profile:deployments:targets|deploy|redeploy|app:&lt;name&gt;|mode:&lt;name&gt;</c> and <c>profile:pick:&lt;field&gt;</c> (see <see cref="Pick"/>).
    /// </summary>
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
            return "There is no team profile yet: import one, or start an empty one, in Settings › Team profile.";
        }

        return Mode == ProfileEditorMode.Json && _draft.IsUnreadable
            && ProfileSections.Parse(name["profile:edit:".Length..]) is { } section && ProfileSections.WithForms.Contains(section)
            ? "Edit as JSON stays open: its text does not read as JSON, so the form could not show it. Fix the JSON first."
            : null;
    }

    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (string.Equals(name, ImportActionName, StringComparison.OrdinalIgnoreCase))
        {
            if (!CanImport)
            {
                return false;
            }

            ImportCommand.Execute(null);
            return true;
        }

        const string prefix = "profile:";
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rest = name[prefix.Length..];
        if (rest.StartsWith("edit:", StringComparison.OrdinalIgnoreCase))
        {
            if (_draft is null || ProfileSections.Parse(rest["edit:".Length..]) is not { } section)
            {
                return false;
            }

            Edit(section);
            return true;
        }

        if (rest.StartsWith("deployments:", StringComparison.OrdinalIgnoreCase))
        {
            return DeploymentsAction(rest["deployments:".Length..]);
        }

        if (rest.StartsWith("pick:", StringComparison.OrdinalIgnoreCase))
        {
            return Pick(rest["pick:".Length..]);
        }

        if (rest.StartsWith("rename-environment:", StringComparison.OrdinalIgnoreCase))
        {
            return RenameEnvironment(rest["rename-environment:".Length..]);
        }

        if (rest.StartsWith("set:", StringComparison.OrdinalIgnoreCase))
        {
            var assignment = rest["set:".Length..];
            var equals = assignment.IndexOf('=', StringComparison.Ordinal);
            return equals > 0 && _draft is { } draft
                && draft.Edit(null, root => ProfileNodes.SetPath(root, assignment[..equals], assignment[(equals + 1)..]));
        }

        if (rest.StartsWith("remove:", StringComparison.OrdinalIgnoreCase))
        {
            var path = rest["remove:".Length..];
            return _draft is { } draft && draft.Edit(null, root => ProfileNodes.RemovePath(root, path));
        }

        switch (rest.ToUpperInvariant())
        {
            case "JSON":
                EditJson();
                return _draft is not null;
            case "BACK":
                Back();
                return true;
            case "START-EMPTY":
                StartEmpty();
                return _draft is not null;
            case "APPLY":
                Apply();
                return true;
            case "DISCARD":
                Discard();
                return true;
            case "EXPORT":
                _ = ExportAsync();
                return true;
            case "LEAVE":
                Left();
                return true;
            default:
                return false;
        }
    }

    // profile:rename-environment:<from>=<to>: renames an environment as typing in the Environments form would, so the
    // targets and deploy modes that name it follow (profile:set changes only the path it names).
    private bool RenameEnvironment(string assignment)
    {
        var equals = assignment.IndexOf('=', StringComparison.Ordinal);
        if (equals <= 0 || _draft is null)
        {
            return false;
        }

        Edit(ProfileSection.Environments);
        var row = Environments?.Rows.FirstOrDefault(r => string.Equals(r.Name, assignment[..equals], StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            return false;
        }

        row.Name = assignment[(equals + 1)..];
        return true;
    }

    // profile:deployments:targets|deploy|redeploy|app:<name>|mode:<name>: the Deployments form at that page, app or mode.
    private bool DeploymentsAction(string what)
    {
        if (_draft is null || Deployments is not { } form)
        {
            return false;
        }

        Edit(ProfileSection.Deployments);
        if (what.StartsWith("app:", StringComparison.OrdinalIgnoreCase))
        {
            return form.SelectApp(what["app:".Length..]);
        }

        if (what.StartsWith("mode:", StringComparison.OrdinalIgnoreCase))
        {
            return form.Deploy.SelectMode(what["mode:".Length..]);
        }

        switch (what.ToUpperInvariant())
        {
            case "TARGETS":
                form.Page = DeploymentsPage.Targets;
                return true;
            case "DEPLOY":
                form.Page = DeploymentsPage.Deploy;
                return true;
            case "REDEPLOY":
                form.Page = DeploymentsPage.Redeploy;
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// <c>profile:pick:&lt;field&gt;</c>: opens a pick list's drop-down for a screenshot, on the form that shows it (opened
    /// when another is shown): <c>repository</c> (Versioning), <c>check</c> (Merge queue), <c>field</c> (the first environment's work item field),
    /// <c>pipeline</c> (the chosen app's first target's first pipeline), <c>stage</c> (its stage), <c>deploy-pipeline</c>
    /// and <c>redeploy-pipeline</c>.
    /// </summary>
    private bool Pick(string field)
    {
        if (_draft is null)
        {
            return false;
        }

        PickField? picker;
        switch (field.ToUpperInvariant())
        {
            case "REPOSITORY":
                Edit(ProfileSection.Versioning);
                picker = Versioning?.RepositoryField;
                break;
            case "CHECK":
                Edit(ProfileSection.MergeQueue);
                picker = MergeQueue?.StatusContextField;
                break;
            case "FIELD":
                Edit(ProfileSection.Environments);
                picker = Environments?.Rows.FirstOrDefault()?.Field;
                break;
            case "PIPELINE" or "STAGE":
                if (!IsDeploymentsForm)
                {
                    Edit(ProfileSection.Deployments);
                }

                Deployments!.Page = DeploymentsPage.Targets;
                var target = Deployments.Slots.Select(s => s.Target).FirstOrDefault(t => t is not null);
                picker = field.Equals("stage", StringComparison.OrdinalIgnoreCase) ? target?.Stage : target?.Pipelines.FirstOrDefault()?.Field;
                break;
            case "DEPLOY-PIPELINE":
                Edit(ProfileSection.Deployments);
                Deployments!.Page = DeploymentsPage.Deploy;
                picker = Deployments.Deploy.Pipeline;
                break;
            case "REDEPLOY-PIPELINE":
                Edit(ProfileSection.Deployments);
                Deployments!.Page = DeploymentsPage.Redeploy;
                picker = Deployments.Redeploy.Pipeline;
                break;
            default:
                return false;
        }

        picker?.Open();
        return picker is not null;
    }

    public void Dispose()
    {
        if (_services.KeptProfile.Unapplied == HasUnapplied)
        {
            _services.KeptProfile.Unapplied = null;
        }

        _services.Connection.Changed -= OnConnectionChanged;
        _services.Connection.PropertyChanged -= OnConnectionPropertyChanged;
        if (_draft is not null)
        {
            _draft.Changed -= OnDraftChanged;
        }

        DisposeForms();
    }

    private bool HasUnapplied() => IsDirty;

    // --- Loading -------------------------------------------------------------------------------------------------

    // The connection's profile as text: what it kept, else written from its sections; none without either. The
    // organisation, project and team are the connection's (a project switched on Settings › Connection is written in).
    private void Load()
    {
        if (_services.Connection.Primary is not { } connection)
        {
            _loadedFor = null;
            Draft = null;
            _lookups = null;
            return;
        }

        _loadedFor = (connection.Project, connection.Team);
        var text = _services.KeptProfile.Text;
        Draft = text is null ? null : new ProfileDraft(text, Context(connection));
        if (_draft is null)
        {
            Mode = ProfileEditorMode.Summary;
        }
    }

    private ProfileDraftContext Context(ActiveConnection connection) =>
        new(connection.Organization, connection.Project, connection.Team, _services.Connection.ContainsSavedToken);

    private static string OrganizationUrl(ActiveConnection connection) => connection.Organization.BaseUri.AbsoluteUri.TrimEnd('/');

    private void OnConnectionChanged(object? sender, EventArgs e)
    {
        if (_applying)
        {
            return;
        }

        // Another connection, or the same one put in place again (Clear stored lists, another project): read its profile
        // again, keeping a draft with changes when it is still the same organisation. The draft follows the project and team,
        // so it can still be applied; changes to a profile that was removed with its project go with it.
        var previous = _draft;
        var before = _loadedFor;
        var keep = previous is { IsDirty: true } && _services.Connection.Primary is { } now
            && ProfileDocument.TryParse(previous.Text) is { } root
            && AzureDevOps.AdoOrganization.TryParse(ProfileNodes.Text(root, ProfileDocument.OrganizationUrlKey), out var organization, out _)
            && ConnectionService.IsSameOrganization(organization, now.Organization)
                ? previous.Text
                : null;
        Load();
        if (_draft is null && previous is { IsApplied: true })
        {
            keep = null;
        }

        if (keep is not null)
        {
            keep = Follow(keep, before);
            if (_draft is null && _services.Connection.Primary is { } connection)
            {
                Draft = new ProfileDraft(keep, Context(connection), isApplied: false);
            }
            else
            {
                _draft?.SetText(keep);
            }
        }

        if (_draft is null)
        {
            Back();
        }

        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(HasNoProfile));
    }

    // The project and team the draft still has from before become the connection's; what was typed instead stays.
    private string Follow(string text, (string Project, string Team)? before)
    {
        if (before is not { } old || _loadedFor is not { } now || ProfileDocument.TryParse(text) is not { } root)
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
        Summary = _draft is { } draft && _services.Connection.Primary is { } connection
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
        OnPropertyChanged(nameof(UnsavedChanges));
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
