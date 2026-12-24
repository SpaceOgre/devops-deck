using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Gallery;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Secrets;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Shell.Fixtures;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App;

public partial class App : Application
{
    public override void Initialize()
    {
        StartupStages.Mark(StartupStages.Platform);
        AvaloniaXamlLoader.Load(this);
        StartupStages.Mark(StartupStages.Resources);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var shell = new ShellBuilder();
            Shell.Features.RegisterAll(shell);
            var pageKeys = shell.Registry.Pages.Select(p => p.Key).ToList();
            var arguments = AppArguments.Parse(desktop.Args, pageKeys);
            foreach (var error in arguments.Errors)
            {
                Console.Error.WriteLine(error);
            }

            var theme = new ThemeController(this);
            if (arguments.Gallery != GalleryPage.None)
            {
                theme.Apply(arguments.Theme ?? new SettingsStore(AppPaths.ForCurrentUser().SettingsFile).Current.Theme);
                var gallery = new MainWindow
                {
                    Title = AppVersion.AppName,
                    Content = arguments.Gallery switch
                    {
                        GalleryPage.Composite => new CompositeView { DataContext = new CompositeViewModel() },
                        GalleryPage.Rows => SliceGallery(),
                        GalleryPage.Details => new ScrollViewer { Content = new DetailPiecesView { Margin = new Thickness(24) } },
                        _ => FullGallery(),
                    },
                };
                Show(desktop, gallery, arguments, whenReady: null);
            }
            else
            {
                StartShell(desktop, arguments, theme, shell, this);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    // The full gallery, with the sections feature slices add (the gallery itself references no slice).
    private static GalleryView FullGallery()
    {
        var gallery = new GalleryView { DataContext = new GalleryViewModel() };
        AddSliceSections(gallery.AddSection);
        return gallery;
    }

    // Only the sections feature slices add (--gallery rows).
    private static GallerySectionsView SliceGallery()
    {
        var gallery = new GallerySectionsView { DataContext = new GalleryViewModel() };
        AddSliceSections(gallery.AddSection);
        return gallery;
    }

    private static void AddSliceSections(Action<string, string, Control> add)
    {
        add(
            "Pull request rows",
            "the shipped row with invented pull requests at the list pane's narrowest, default and a wide width; selected with focus, hovered, at rest",
            new PullRequestRowGalleryView { DataContext = new PullRequestRowGalleryViewModel() });
        add(
            "Work item rows",
            "the shipped row with invented work items (a story with its children, a story not mine, a task with only its state) at the same widths; selected with focus, hovered, at rest",
            new WorkItemRowGalleryView { DataContext = new WorkItemRowGalleryViewModel() });
    }

    private static void StartShell(IClassicDesktopStyleApplicationLifetime desktop, AppArguments arguments, ThemeController theme, ShellBuilder shell, Application application)
    {
        MainWindow? window = null;
        CloseToTray? closer = null;
        TrayController? tray = null;
        NotificationClicks? clicks = null;
        FixtureMode? fixtures = null;
        if (arguments.FixturesPath is { } fixtureFolder && !FixtureMode.TryLoad(fixtureFolder, out fixtures, out var fixtureError, arguments.Now))
        {
            Console.Error.WriteLine(fixtureError);
            Environment.Exit(2);
        }

        var paths = fixtures?.Paths ?? AppPaths.ForCurrentUser();
        var log = new FileAppLog(paths.LogDirectory);
        log.Info("app", $"{AppVersion.AppName} {AppVersion.Current}{(AppVersion.IsRelease ? AppVersion.ReleaseMark : string.Empty)} started{(fixtures is null ? string.Empty : " in fixture mode")} on {System.Runtime.InteropServices.RuntimeInformation.OSDescription}.");
        LogUnhandledExceptions(log, () => tray?.Dispose());
        var settings = new SettingsStore(paths.SettingsFile);
        ISecretStore secrets = fixtures is null ? SecretStores.ForCurrentOs() : new InMemorySecretStore();
        fixtures?.Seed(settings, secrets, arguments.Theme ?? ThemePreference.System, withProfile: !arguments.NoProfile, connected: !arguments.NoConnection);
        var snapshots = SqliteSnapshotStore.Open(paths.SnapshotDatabase);
        var httpClient = fixtures is null ? AdoHttp.CreateHttpClient() : new HttpClient(fixtures.Handler, disposeHandler: false);
        var anonymousHttp = fixtures is null ? ImageHttp.CreateAnonymousClient() : ImageHttp.CreateOfflineClient();
        // Battery saver doubles the interval of what notifications poll while the window cannot be seen.
        var visibility = new AppVisibility { BatterySaver = PowerStatus.IsBatterySaverOn };
        var time = fixtures?.Time ?? TimeProvider.System;
        var sync = new SyncEngine(snapshots, time, visibility) { Log = log };
        var connection = new ConnectionService(
            settings,
            secrets,
            sync,
            httpClient,
            new AdoHttpOptions { OnFailure = ex => log.Warning("ado", LogText.Failure(ex)) },
            log);
        // Toasts and their registration on Windows (not in fixture mode); a click arrives on a COM thread and is handed to
        // the UI thread, which brings the window forward and opens the item.
        NotificationPlatform.SetProcessIdentity(fixtures is not null, log);
        var (notifier, registrar) = NotificationPlatform.Create(
            fixtures is not null,
            paths,
            log,
            Console.Error,
            arguments => Dispatcher.UIThread.Post(() =>
            {
                if (window is not null)
                {
                    BringToFront(window);
                }

                clicks?.Receive(arguments);
            }));

        // The startup probe exits at the first laid-out window: it asks for no picture.
        var avatars = new AvatarSource(() => connection.Primary, snapshots, time, log: log, sendsRequests: StartupProbe.ReadOutputPath(desktop.Args) is null);
        IFileDialogs dialogs = fixtures is null
            ? new StorageFileDialogs(() => window)
            : new FixtureFileDialogs(new StorageFileDialogs(() => window), Path.Combine(paths.DataDirectory, "exports"));
        // Local clones and the editor. Nothing is read until a diff or Settings › Folders and editor asks. Fixture mode reads
        // invented clones only and starts nothing.
        ICheckoutFiles checkoutFiles = fixtures is null ? new DiskCheckoutFiles() : new DeferredCheckoutFiles(() => fixtures.Checkouts.Files(fixtures.Folder));
        IEditorLauncher editor = fixtures is null
            ? new EditorLauncher(checkoutFiles, new TopLevelUrlLauncher(() => window).OpenAsync, VsCodeScheme.IsRegistered)
            : new ConsoleEditorLauncher();
        var services = new AppServices
        {
            Paths = paths,
            Settings = settings,
            Theme = theme,
            Secrets = secrets,
            Connection = connection,
            Avatars = avatars,
            Sync = sync,
            Dialogs = dialogs,
            Checkouts = new LocalCheckouts(
                new CheckoutService(settings, checkoutFiles, time, log) { Seed = fixtures is null ? null : fixtures.CheckoutSettings }, editor, dialogs),
            Launcher = fixtures is null ? new TopLevelUrlLauncher(() => window) : new ConsoleUrlLauncher(),
            Clipboard = fixtures is null ? new TopLevelClipboard(() => window) : new ConsoleClipboard(),
            Folders = fixtures is null ? new TopLevelFolderLauncher(() => window) : new ConsoleFolderLauncher(),
            Log = log,
            AnonymousHttp = anonymousHttp,
            IsFixtureMode = fixtures is not null,
            Time = time,
            Notifier = notifier,
            NotificationRegistrar = registrar,
            NotificationMemory = snapshots,
            ViewedFiles = snapshots,
            Updates = AppServices.CreateUpdates(settings, paths, fixtures is null ? UpdateClient.Create(time) : UpdateClient.Offline(time), AppVersion.IsRelease, isOnly: Program.Start is { Update: not null } start ? start.Instance is not null : null, time, log),
        };
        StartupStages.Mark(StartupStages.Services);
        desktop.Exit += (_, _) =>
        {
            // The tray icon goes first, so nothing is left in the notification area however the rest goes.
            tray?.Dispose();
            services.Updates.Dispose();
            snapshots.Dispose();
            avatars.Dispose();
            httpClient.Dispose();
            anonymousHttp.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            (registrar as IDisposable)?.Dispose();
            if (closer?.UpdatesOnExit == true && services.Updates.Swap is { } swap)
            {
                Program.Start?.OnExit(() =>
                {
                    InstanceHandOver.LetOthersComeForward();
                    return swap.LetGo();
                });
            }
            else
            {
                services.Updates.Swap?.Cancel();
            }

            log.Info("app", "Exiting.");
            log.Dispose();
            fixtures?.Dispose();
        };

        // --theme overrides the saved theme for this run only.
        theme.Apply(arguments.Theme ?? settings.Current.Theme);
        if (settings.LoadError is { } settingsError)
        {
            Console.Error.WriteLine(settingsError);
        }

        // Screenshots and probes exit by themselves and never run in the tray; fixture mode never shows a real tray icon
        // (it prints what it would show) and its close button always exits (saying what it would have done).
        var runsInBackground = arguments.ScreenshotPath is null
            && StartupProbe.ReadOutputPath(desktop.Args) is null
            && TimingProbe.ReadOutputPath(desktop.Args) is null;
        closer = new CloseToTray(settings, log, allowed: fixtures is null && runsInBackground, fixtureConsole: fixtures is null ? null : Console.Error);
        var viewModel = new MainWindowViewModel(shell.Registry, services, new WindowExit(closer, () => window));
        closer.Notifications = viewModel.Notifications;
        window = new MainWindow(shell.Views) { DataContext = viewModel };
        StartupStages.Mark(StartupStages.Window);
        // A branch is usually switched in another program: read the local folders again on the way back.
        window.Activated += (_, _) => services.Checkouts.Refocus();
        // "Send to Claude" files older than a day go, off the UI thread and after the window is up.
        window.Opened += (_, _) => Dispatcher.UIThread.Post(() => _ = Task.Run(services.Claude.Files.DeleteOld), DispatcherPriority.Background);
        // What Azure DevOps refused is asked for once more, so access that came back shows; nothing refused: no request.
        window.Opened += (_, _) => Dispatcher.UIThread.Post(() => _ = services.Access.CheckAsync(), DispatcherPriority.Background);
        if (fixtures is null && runsInBackground)
        {
            // Looks for a new version some seconds later, and only in a copy release.yml built.
            window.Opened += (_, _) => Dispatcher.UIThread.Post(services.Updates.Start, DispatcherPriority.Background);
            services.Updates.Installing += (_, _) =>
            {
                viewModel.WaitAgain();
                closer.ExitToUpdate();
                window.Close();
            };
        }

        if (OperatingSystem.IsWindows() && Program.Start?.Update is { IsFirst: true } update)
        {
            ConfirmUpdate(window, update, log);
        }

        window.Closing += (_, e) =>
        {
            if (e.CloseReason != WindowCloseReason.WindowClosing)
            {
                closer.ForgetUpdate();
            }

            // The close button (or Alt+F4) with "keep running in the tray" chosen hides the window instead; Exit (the
            // palette's, the tray's), a programmatic close and Windows shutting down go through.
            if (e.CloseReason == WindowCloseReason.WindowClosing && !e.IsProgrammatic && closer.ShouldHide())
            {
                e.Cancel = true;
                window.Hide();
                closer.Hidden();
                return;
            }

            // A change still waiting to be sent goes first (screenshots and probes send nothing of their own).
            if (runsInBackground && e.CloseReason == WindowCloseReason.WindowClosing
                && viewModel.SendBeforeExit(() =>
                {
                    closer.Exit(goesOn: true);
                    window.Close();
                }))
            {
                // Hidden in the tray (its Exit): shown, so the wait and a failure are seen.
                e.Cancel = true;
                BringToFront(window);
                return;
            }

            // Exiting with profile changes not applied asks once (screenshots and probes never ask; nor does Windows
            // shutting down, whose close reason is another).
            if (runsInBackground && e.CloseReason == WindowCloseReason.WindowClosing
                && viewModel.AskBeforeExit(() =>
                {
                    closer.Exit(goesOn: true);
                    window.Close();
                }))
            {
                e.Cancel = true;
                BringToFront(window);
            }
        };
        if (runsInBackground)
        {
            ITrayIcon icon = fixtures is null ? new AvaloniaTrayIcon(application) : new ConsoleTrayIcon(Console.Error);
            tray = new TrayController(
                icon,
                settings,
                viewModel.Notifications,
                time,
                action => Dispatcher.UIThread.Post(action),
                () => BringToFront(window),
                () =>
                {
                    closer.Exit();
                    window.Close();
                });
        }

        // A second start of the app hands over to this one (Program.Main): it shows the window, and opens a toast's click.
        if (Program.Start?.Instance is { } instance)
        {
            instance.Log = log;
            instance.Attach(request => Dispatcher.UIThread.Post(() =>
            {
                BringToFront(window);
                if (request.ClickArguments is { } click)
                {
                    clicks?.Receive(click);
                }
            }));
        }
        Shared.Design.Controls.Avatar.SetSource(window, services.Avatars);
        Shared.Design.Controls.PersonCard.SetActions(window, new PersonCardCopy(services.Actions, services.Clipboard));
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.WindowStateProperty || e.Property == Visual.IsVisibleProperty)
            {
                visibility.IsWindowVisible = window.IsVisible && window.WindowState != WindowState.Minimized;
            }
        };

        if (services.Connection.LoadSaved())
        {
            _ = services.Connection.VerifyAsync();
        }

        var palette = string.Equals(arguments.View, AppArguments.PaletteView, StringComparison.Ordinal);
        if (arguments.View is { } view && !palette && shell.Registry.ViewProblem(view, services.Connection.Primary) is { } problem)
        {
            Console.Error.WriteLine(problem);
        }

        clicks = new NotificationClicks(viewModel.Notifications, log);
        viewModel.Start(palette ? MainWindowViewModel.HomePage : arguments.View);
        tray?.Start();
        StartupStages.Mark(StartupStages.FirstPage);
        if (arguments.ToastActivated && !settings.Current.NotificationOptions.Enabled)
        {
            // Started by a click on a toast shown before notifications were turned off: the activator must be registered for
            // COM to deliver the click (with notifications on, Start registered it).
            _ = registrar.Register();
        }

        // A click that started the app opens once the first page has loaded with the saved connection.
        window.Opened += async (_, _) =>
        {
            await viewModel.WhenIdleAsync();
            clicks.Ready();
        };
        if (palette)
        {
            viewModel.OpenPalette();
        }

        if (TimingProbe.ReadOutputPath(desktop.Args) is { } timingOutput)
        {
            // --timing-probe runs the actions itself, timing each, then measures refreshes and exits.
            desktop.MainWindow = window;
            TimingProbe.Attach(window, viewModel, timingOutput, arguments.Action, fixtureMode: fixtures is not null, () => desktop.Shutdown());
            return;
        }

        Func<Task> whenReady = viewModel.WhenIdleAsync;
        if (arguments.Action is { } action)
        {
            // Opens the action's confirm dialog once the page has loaded; nothing is sent unless confirmed (a direct action,
            // sent without a dialog, runs only in fixture mode: AppArguments.RefusedAction). Several
            // actions separated by commas run in order (select-work-item,next-state), each once what the one before it
            // loads is in (selecting a pull request loads its threads, which reply then acts on).
            whenReady = async () =>
            {
                await viewModel.WhenIdleAsync();
                foreach (var name in action.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (string.Equals(name, OpenDetailsAction, StringComparison.OrdinalIgnoreCase))
                    {
                        // A view action, not a page's: opens every <details> section shown, as clicks would.
                        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                        foreach (var details in window.GetVisualDescendants().OfType<Shared.Design.Controls.MarkdownDetails>())
                        {
                            details.IsExpanded = true;
                        }
                    }
                    else if (name.StartsWith(PersonCardAction, StringComparison.OrdinalIgnoreCase)
                        && (name.Length == PersonCardAction.Length || name[PersonCardAction.Length] == ':'))
                    {
                        // A view action: opens the card of the first person mention shown, or of the mention or avatar
                        // of that name, as a click would.
                        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                        var who = name.Length > PersonCardAction.Length ? name[(PersonCardAction.Length + 1)..] : null;
                        if (!await PersonCardArgument.OpenAsync(window, who))
                        {
                            Console.Error.WriteLine($"{AppArguments.ActionArgument}: no person mention or avatar '{who}' is shown to open a card for.");
                        }
                    }
                    else if (AppArguments.RefusedAction(name, fixtureMode: fixtures is not null) is { } refused)
                    {
                        Console.Error.WriteLine(refused);
                    }
                    else if (!viewModel.StartAction(name))
                    {
                        Console.Error.WriteLine($"{AppArguments.ActionArgument}: the page has no action '{name}' it can start now.");
                    }

                    // An action that loads (Connect's "connect", a selection) is waited for too.
                    await viewModel.WhenIdleAsync();
                }
            };
        }

        Show(desktop, window, arguments, whenReady, avatars.WhenIdleAsync);
    }

    // It works once the window has opened, for which the libraries are loaded and the first page is laid out, and the UI
    // thread has come to what waits behind that. Not a drawn frame: a locked or closed session draws none.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void ConfirmUpdate(Window window, UpdateStart update, IAppLog log) =>
        window.Opened += (_, _) => Dispatcher.UIThread.Post(
            () => Task.Run(() =>
            {
                try
                {
                    update.Confirm();
                    log.Info("updates", $"Installed {AppVersion.Current}.");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log.Warning("updates", $"The end of the update could not be noted: {ex.GetType().Name}.");
                }
            }),
            DispatcherPriority.Background);

    // A click on a toast: the window comes forward, restored if it was minimised (Windows lets the process that a toast
    // activated take the foreground).
    private static void BringToFront(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Show();
        window.Activate();
    }

    // Unhandled exceptions by type and message (cleaned: one line, no query strings or credentials); the app's own
    // handling of them is unchanged.
    private static void LogUnhandledExceptions(IAppLog log, Action removeTrayIcon)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                log.Error("app", $"Unhandled {ex.GetType().Name}: {ex.Message}");
            }

            // The process ends: take the tray icon away as far as this thread can (Windows drops a dead process's icon only
            // when the pointer passes over it).
            try
            {
                removeTrayIcon();
            }
            catch (Exception cleanup) when (cleanup is not OutOfMemoryException)
            {
                log.Warning("app", $"Removing the tray icon after the crash failed: {cleanup.GetType().Name}.");
            }

            // The process ends: write what is queued.
            (log as IDisposable)?.Dispose();
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
            log.Error("app", $"Unobserved task {e.Exception.InnerException?.GetType().Name ?? e.Exception.GetType().Name}: {e.Exception.InnerException?.Message ?? e.Exception.Message}");
        Dispatcher.UIThread.UnhandledException += (_, e) =>
            log.Error("app", $"Unhandled on the UI thread {e.Exception.GetType().Name}: {e.Exception.Message}");
    }

    /// <summary>The <c>--action</c> that opens every Markdown <c>&lt;details&gt;</c> section shown (for a screenshot).</summary>
    public const string OpenDetailsAction = "open-details";

    /// <summary>The <c>--action</c> that opens a person's card (<c>person-card</c>, <c>person-card:Noor Sample</c>), for a screenshot.</summary>
    public const string PersonCardAction = "person-card";

    private static void Show(
        IClassicDesktopStyleApplicationLifetime desktop,
        MainWindow window,
        AppArguments arguments,
        Func<Task>? whenReady,
        Func<Task>? whenPicturesLoaded = null)
    {
        desktop.MainWindow = window;
        StartupProbe.Attach(window, desktop.Args, () => desktop.Shutdown());
        Screenshot.Attach(window, arguments, desktop.Shutdown, whenReady, whenPicturesLoaded);
        StartupStages.Mark(StartupStages.Shown);
    }
}
