using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shared.Claude;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Diagrams;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shared.Updates;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The app's services, composed by hand in <c>App</c> (no reflection-based container). Feature slices get
/// them through <see cref="FeatureContext"/>; tests build one with in-memory parts.
/// </summary>
public sealed class AppServices
{
    public required AppPaths Paths { get; init; }

    /// <summary>The settings; setting it also makes <see cref="Actions"/> follow "Show technical details".</summary>
    public required SettingsStore Settings
    {
        get;
        init
        {
            field = value;
            Actions.ShowTechnicalDetails = value.Current.ShowTechnicalDetails;
            value.Changed += (_, settings) => Actions.ShowTechnicalDetails = settings.ShowTechnicalDetails;
        }
    }

    public required IThemeController Theme { get; init; }

    public required ISecretStore Secrets { get; init; }

    public required ConnectionService Connection
    {
        get;
        init
        {
            field = value;
            Actions.Pressed = () => value.CliSignIn?.PersonAsks();
            Actions.TrackWrite = (name, connection) =>
            {
                // The dialog may have been open for long, and its Send is a press too.
                value.CliSignIn?.PersonAsks();
                return value.TokenAccess.Track(name, connection);
            };
            Actions.HasSeveralProjects = () => value.Projects.Count > 1;
            Actions.Pages.Find = page => LinkedProjects.Of(page);
        }
    }

    public required SyncEngine Sync { get; init; }

    public required IFileDialogs Dialogs
    {
        get;
        init
        {
            field = value;
            Actions.Imaging.Pick = () => value.PickFileAsync("Add an image", "Images", ImageFile.Patterns);
        }
    }

    /// <summary>Opens links in the browser (prints them in fixture mode).</summary>
    public required IUrlLauncher Launcher { get; init; }

    /// <summary>Puts text on the clipboard (copy id, copy link); fixture mode only prints it.</summary>
    public required ITextClipboard Clipboard
    {
        get;
        init
        {
            field = value;
            Actions.Editing.Copy = value.SetTextAsync;
        }
    }

    /// <summary>
    /// The client for images on hosts other than the organisation (<see cref="ImageHttp"/>): no credential, no
    /// cookies; offline in fixture mode. Images the organisation hosts go through the connection's <c>AdoHttp</c>.
    /// </summary>
    public required HttpClient AnonymousHttp { get; init; }

    /// <summary>
    /// People's profile pictures for the connection in use (<see cref="AvatarSource"/>); the window gives it to every
    /// <c>Avatar</c>. Slices never read pictures themselves.
    /// </summary>
    public required IAvatarSource Avatars { get; init; }

    /// <summary>Opens a folder in the file manager (the log folder); fixture mode only prints it.</summary>
    public required IFolderLauncher Folders { get; init; }

    /// <summary>Planned work not yet sent (the Plan view's draft): asked about before it would be lost.</summary>
    public List<IUnsentDraft> Drafts { get; } = [];

    /// <summary>
    /// Local clones, the editor and the "Link a folder" dialog. Without one given (tests): no files at all, never the
    /// disk's, and an editor that starts nothing.
    /// </summary>
    public LocalCheckouts Checkouts
    {
        get => field ??= new LocalCheckouts(
            new CheckoutService(Settings, new MemoryCheckoutFiles(), Time, Log), new ConsoleEditorLauncher(), Dialogs);
        init;
    }

    /// <summary>Switching project or team, and applying a profile file: one place for Settings and Connect.</summary>
    public ConnectionSwitcher Switcher => field ??= new ConnectionSwitcher(Connection, Actions, Drafts, KeptProfile);

    /// <summary>Adding a project beside the first (Settings, or the notice of a link that opened in the browser) and removing it.</summary>
    public AddLinkedProject LinkedProjects => field ??= new AddLinkedProject(Connection, Actions, Drafts, KeptProfile);

    /// <summary>The "Replace the token" dialog.</summary>
    public ReplaceTokenPrompt ReplaceToken => field ??= new ReplaceTokenPrompt(Connection, Actions, Launcher.OpenAsync, Avatars.ClearAsync, Drafts, Log);

    /// <summary>Fixture mode's Azure CLI, whose states <c>--action</c> sets; null in the real app.</summary>
    public Fixtures.FixtureAzureCli? InventedAzureCli { get; init; }

    /// <summary>The line at the top of the window while the Azure CLI's sign-in does not work.</summary>
    public SignInLine SignInLine => field ??= new SignInLine(Connection, Sync, Actions, Launcher.OpenAsync);

    /// <summary>The team profile kept with the connection, and its export.</summary>
    public KeptProfile KeptProfile => field ??= new KeptProfile(Connection, Dialogs.SaveFileAsync, Actions, Log);

    /// <summary>The "Change the project or team" dialog, which also adds one.</summary>
    public ChangeProjectPrompt ChangeProject => field ??= new ChangeProjectPrompt(Connection, Switcher, KeptProfile, LinkedProjects);

    /// <summary>A diagram of a text shown large.</summary>
    public DiagramLarge Diagram => field ??= new DiagramLarge(Actions, Clipboard.SetTextAsync);

    /// <summary>Which project the pages of one project show.</summary>
    public ShownProject Shown => field ??= new ShownProject(Connection, Settings);

    /// <summary>What the signed-in person may not see, which the app leaves out.</summary>
    public AccessKeeper Access => field ??= new AccessKeeper(Settings, Connection, Sync, Time, Log);

    /// <summary>Whether a dialog that is not the actions' own is open: it is modal, as the confirm dialog is.</summary>
    public bool IsDialogOpen => Checkouts.Prompt.IsOpen || Claude.IsOpen || ReplaceToken.IsOpen || ChangeProject.IsOpen || Diagram.IsOpen;

    /// <summary>Closes those dialogs, changing nothing: what they ask belongs to the connection they were opened in.</summary>
    public void CloseDialogs()
    {
        Checkouts.Prompt.Close();
        ReplaceToken.Close();
        ChangeProject.Close();
        Claude.Close();
        Diagram.Close();
    }

    /// <summary>A dialog that is on its way: done once it is open. <c>--action</c> fills it only then.</summary>
    public Task DialogOpening { get; set; } = Task.CompletedTask;

    /// <summary>
    /// Completes once the one on its way is open, and the open one has read what it shows, an action's form its dry run too
    /// (screenshots wait for it).
    /// </summary>
    public async Task WhenDialogsIdleAsync()
    {
        await DialogOpening;
        await Actions.Editing.Reading;
        await Actions.WhenFormIdleAsync();
        await (Checkouts.Prompt.Current?.WhenIdleAsync() ?? Task.CompletedTask);
        await (Claude.Current?.Ready ?? Task.CompletedTask);
        await (InventedAzureCli?.Started ?? Task.CompletedTask);
        await (ReplaceToken.Current?.WhenIdleAsync() ?? Task.CompletedTask);
        await (ChangeProject.Current?.WhenIdleAsync() ?? Task.CompletedTask);
    }

    /// <summary>"Send to Claude": the dialog and the overflow files under <c>handoff/</c> in the data folder.</summary>
    public ClaudeHandoff Claude =>
        field ??= new ClaudeHandoff(Settings, Checkouts, new HandoffFiles(Paths.DataDirectory, Time), Clipboard, Log);

    /// <summary>The comments written and not published, per connection (<c>drafts/</c> in the data folder).</summary>
    public CommentDraftStore CommentDrafts => field ??= new CommentDraftStore(Paths.DraftsDirectory, Time, Log);

    /// <summary>The wiki pages written and not saved, per connection, in the same folder.</summary>
    public WikiDraftStore WikiDrafts => field ??= new WikiDraftStore(Paths.DraftsDirectory, Time, Log);

    /// <summary>
    /// What the profile's deploy targets run now, for the Pipelines slice's guards (an approval opened beside, a rerun of a
    /// deploy run): that slice cannot read them itself.
    /// </summary>
    public IDeployTargetSource DeployTargets
    {
        get => field ??= new DeployTargetSource(Sync, Settings);
        init;
    }

    /// <summary>What a version waiting for approval has that the one running lacks, for the Pipelines slice's approval pane: the Releases slice reads it.</summary>
    public IApprovalContents ApprovalContents
    {
        get => field ??= new ApprovalContentsSource(Sync, Settings);
        init;
    }

    /// <summary>Whether the Deployments page's "Waiting for others" group was opened: it stays open until the app closes.</summary>
    public bool OtherApprovalsOpen { get; set; }

    /// <summary>The confirm-then-send pipeline every write goes through; the window draws its dialog.</summary>
    public ActionPipeline Actions { get; } = new();

    /// <summary>Whether Azure DevOps is holding the user's requests back; the transport tells it, the footer says it.</summary>
    public Slowdown Slowdown { get => field ??= new Slowdown(Time, Log); init; }

    /// <summary>
    /// The app's log (<see cref="FileAppLog"/>, <c>logs/devopsdeck.log</c> in the data folder); setting it also gives it to
    /// <see cref="Actions"/>. Nothing is kept by default (tests).
    /// </summary>
    public IAppLog Log
    {
        get;
        init
        {
            field = value ?? NullAppLog.Instance;
            Actions.Log = field;
        }
    } = NullAppLog.Instance;

    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>
    /// Shows notifications: <see cref="WindowsToastNotifier"/> on Windows, <see cref="LogNotifier"/> elsewhere and in
    /// fixture mode (the log, and stderr there), a recording one in tests.
    /// </summary>
    public INotifier Notifier { get; init; } = new LogNotifier(NullAppLog.Instance);

    /// <summary>
    /// The registration with the operating system that toasts and their clicks need (Windows only; nothing in fixture mode
    /// or tests unless a test gives a fake).
    /// </summary>
    public INotificationRegistrar NotificationRegistrar { get; init; } = NoNotificationRegistrar.Instance;

    /// <summary>What was already notified, per connection (<c>snapshots.db</c> in the app); in memory by default (tests).</summary>
    public INotificationMemory NotificationMemory { get; init; } = new InMemoryNotificationMemory();

    /// <summary>The files marked viewed in pull requests (in <c>snapshots.db</c> in the app; in memory by default).</summary>
    public IViewedFileStore ViewedFiles { get; init; } = new InMemoryViewedFileStore();

    /// <summary>New versions of the app. Without one given (tests) it is a copy built from the source, which never looks.</summary>
    internal UpdateService Updates
    {
        get => field ??= CreateUpdates(Settings, Paths, UpdateClient.Offline(Time), isRelease: false, start: null, Time, Log);
        init;
    }

    /// <summary>
    /// The updates of this copy of the app. <paramref name="start"/>: this process's start; one that takes no part in updates (fixture
    /// mode, a probe, a build from the source) never touches the program's folder.
    /// </summary>
    internal static UpdateService CreateUpdates(SettingsStore settings, AppPaths paths, UpdateClient client, bool isRelease, AppStart? start, TimeProvider time, IAppLog log) =>
        new(settings, new UpdateFolder(paths.UpdatesDirectory), client, UpdateKey.OfApp, AppVersion.Current, isRelease, UpdatePlatform.Current, time, log)
        {
            Swap = start?.Update is null ? null : new UpdateSwap(paths.UpdatesDirectory, start.Exe, AppVersion.Current) { IsOnly = start.Instance is not null },
        };

    /// <summary>
    /// Fixture mode (<c>--fixtures</c>): answers come from files, the token lives in memory and the data folder
    /// is temporary.
    /// </summary>
    public bool IsFixtureMode { get; init; }
}
