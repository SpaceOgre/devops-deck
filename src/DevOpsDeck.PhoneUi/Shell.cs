using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using DevOpsDeck.Phone;
using DevOpsDeck.PhoneUi.Controls;
using DevOpsDeck.PhoneUi.Screens;

namespace DevOpsDeck.PhoneUi;

/// <summary>
/// The screens of the back stack, the places at the bottom and the notice line. It follows <see cref="Navigation"/>:
/// a screen that is on the stack keeps its view, and so where it was scrolled to.
/// </summary>
internal sealed class Shell : Grid
{
    private static readonly Dictionary<Place, string> _icons = new()
    {
        [Place.MyWork] = "Icon.Home",
        [Place.Sprints] = "Icon.Sprint",
        [Place.PullRequests] = "Icon.PullRequest",
        [Place.Pipelines] = "Icon.Pipelines",
        [Place.Code] = "Icon.FileCode",
    };

    private readonly Phone.PhoneApp _app;
    private readonly Panel _screens = new() { ClipToBounds = true };

    // Over the places too: a choice that comes up from the bottom.
    private readonly Panel _sheets = new() { ClipToBounds = true };
    private readonly Panel _fronts = new() { ClipToBounds = true };
    private readonly Grid _places = new();
    private readonly Border _placesBar;
    private readonly TextBlock _notice = Ui.Text(string.Empty);
    private readonly Border _noticeBox;
    private readonly Button _noticeUndo;
    private readonly DispatcherTimer _noticeTimer = new();
    private readonly List<ScreenView?> _views = [];

    // Over the screens, which wait under it: the lock, or connecting.
    private ScreenView? _front;
    private Phone.Connection.PhoneSession? _shown;

    // What the Code place was called and showed: a wiki that is there, or not, changes both.
    private (string Name, Phone.Code.CodeTab Tab)? _codePlace;

    // The change that the line at the bottom offers to undo.
    private Phone.Writing.StateMove? _undo;

    // The finger that came down last.
    private Avalonia.Input.IPointer? _finger;

    internal Shell(Phone.PhoneApp app)
    {
        _app = app;
        this.Token(BackgroundProperty, "Surface.Panel");
        this.Token(TextElementFont, "Font.Ui");
        AddHandler(PointerPressedEvent, (_, e) => _finger = e.Pointer, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        RowDefinitions = new RowDefinitions("Auto,*,Auto");
        if (app.Environment.IsInvented)
        {
            var invented = Ui.Small("Invented data, no network", "Status.Waiting.Foreground");
            invented.HorizontalAlignment = HorizontalAlignment.Center;
            Children.Add(new Border { Child = invented, Padding = new Thickness(Sizes.Gap, 2) }.Token(Border.BackgroundProperty, "Status.Waiting.Background"));
        }

        _placesBar = new Border { Child = _places, BorderThickness = new Thickness(0, 1, 0, 0) }
            .Token(Border.BorderBrushProperty, "Border.Subtle").Token(Border.BackgroundProperty, "Surface.Raised");
        _notice.VerticalAlignment = VerticalAlignment.Center;
        _notice.Margin = new Thickness(0, Sizes.IconGap);
        _noticeUndo = Ui.Flat(Ui.Text("Undo", colour: "Text.Accent", bold: true), Undo, "Undo");
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { _notice, _noticeUndo.At(column: 1) } };
        _noticeBox = new Border
        {
            Child = line,
            Padding = new Thickness(Sizes.Edge, 0),
            Margin = new Thickness(Sizes.Edge),
            CornerRadius = new CornerRadius(Sizes.Radius),
            VerticalAlignment = VerticalAlignment.Bottom,
            IsVisible = false,
        }.Token(Border.BackgroundProperty, "Surface.Pressed");
        AutomationProperties.SetLiveSetting(_notice, AutomationLiveSetting.Polite);
        Children.Add(_screens.At(row: 1));
        Children.Add(_fronts.At(row: 1));
        Children.Add(_placesBar.At(row: 2));
        Children.Add(_sheets.At(row: 1));
        SetRowSpan(_sheets, 2);
        Children.Add(_noticeBox.At(row: 1));
        _noticeTimer.Tick += (_, _) =>
        {
            HideNotice();
            _app.Session?.States.DropUndo();
        };
    }

    internal static Shell? Current { get; private set; }

    /// <summary>A finger rests on something. One that scrolls does not: the scrolling has taken it over.</summary>
    internal bool IsTouched => _finger?.Captured is not null;

    internal Navigation Navigation => _app.Navigation;

    /// <summary>Changed files show all their lines.</summary>
    internal bool WholeFile => _app.Settings.WholeFile;

    internal void ShowWholeFiles(bool whole) => _app.ShowWholeFiles(whole);

    internal Phone.Updates.PhoneUpdates Updates => _app.Updates;

    internal bool ShowsSwitchLine(Phone.PullRequests.PullRequestPage page) => _app.ShowsSwitchLine(page);

    internal void HideSwitchLine() => _app.HideSwitchLine();

    internal bool ShowsProfileLine => _app.ShowsProfileLine;

    internal void HideProfileLine() => _app.HideProfileLine();

    internal void ShowPipelinesTab(Phone.Team.PipelinesTab tab) => _app.ShowPipelinesTab(tab);

    internal bool IsCalendarFolded(int environments) => _app.IsCalendarFolded(environments);

    internal void FoldCalendar(bool folded) => _app.FoldCalendar(folded);

    /// <summary>Something is there to see: the lock, connecting or a screen.</summary>
    internal bool HasContent => _front is not null || _views.Count > 0;

    private static AvaloniaProperty TextElementFont => Avalonia.Controls.Documents.TextElement.FontFamilyProperty;

    /// <summary>One line at the bottom for a few seconds, longer for more words.</summary>
    internal void Notice(string text)
    {
        // What it said before is gone, and the way back with it.
        _app.Session?.States.DropUndo();
        Notice(text, null);
    }

    // One with a way back stays longer: it is there to be tapped.
    private void Notice(string text, Phone.Writing.StateMove? undo)
    {
        _undo = undo;
        _noticeUndo.IsVisible = undo is not null;
        _noticeTimer.Interval = TimeSpan.FromSeconds(undo is not null ? 10 : text.Length > 40 ? 6 : 3);
        _notice.Text = text;
        _noticeBox.IsVisible = true;
        _noticeTimer.Stop();
        _noticeTimer.Start();
    }

    private void HideNotice()
    {
        _noticeTimer.Stop();
        _noticeBox.IsVisible = false;
        _undo = null;
    }

    private void Undo()
    {
        var undo = _undo;
        HideNotice();
        if (undo is not null && _app.Session?.States is { } states && states.Undo == undo)
        {
            _ = states.TapAsync(undo);
        }
    }

    // Another change was begun, or the connection is another: there is nothing to go back from.
    private void FollowUndo()
    {
        if (_undo is not null && _app.Session?.States.Undo != _undo)
        {
            HideNotice();
        }
    }

    internal void OpenInBrowser(Uri address)
    {
        if (MainActivity.Current?.OpenInBrowser(address) != true)
        {
            Notice(Phone.Links.LinkWords.NoBrowser);
        }
    }

    /// <summary>
    /// A file of GitHub's for the browser to fetch. By the browser's own name, so that no other app for GitHub takes it: only
    /// a browser saves it as a file that Android can then install.
    /// </summary>
    internal void DownloadInBrowser(Uri address)
    {
        if (MainActivity.Current is not { } activity || !Browser.Open(activity, address))
        {
            Notice(Phone.Links.LinkWords.NoBrowser);
        }
    }

    /// <summary>The arrow over an item, which does what Android's back does: over a link that started the app it leaves to where the link was.</summary>
    internal void Back()
    {
        if (!Navigation.Back())
        {
            MainActivity.Current?.OnBackPressedDispatcher.OnBackPressed();
        }
    }

    /// <summary>A link in a text: a pull request, a work item, a run or code of this project here, anything else in the browser.</summary>
    internal void OpenLink(Uri link)
    {
        if (_app.Session?.ScreenFor(link) is { } screen)
        {
            Navigation.Push(screen);
        }
        else
        {
            OpenInBrowser(link);
        }
    }

    /// <summary>Done when what is shown now has been drawn, and nothing of before is on the screen.</summary>
    internal async Task DrawnAsync()
    {
        // After everything that this change has set off, and its layout.
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Loaded);
        if (ElementComposition.GetElementVisual(this) is { } visual)
        {
            await visual.Compositor.RequestCompositionBatchCommitAsync().Rendered;
        }
    }

    /// <summary>The app is on screen again: what is shown is read again when it is old, and a token that could not be read is tried.</summary>
    internal void Resumed()
    {
        (_front ?? _views.LastOrDefault())?.Opened();
        _ = _app.StartAsync();
    }

    /// <summary>Android's back gesture under way: the screen follows the finger a little (0 to 1).</summary>
    internal void BackProgress(double progress) =>
        (_front ?? _views.LastOrDefault())?.Follow(progress);

    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Current = this;
        Navigation.Changed += ShowTop;
        _app.Changed += Follow;
        await _app.StartAsync();
        Follow();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Navigation.Changed -= ShowTop;
        _app.Changed -= Follow;
        CloseFrom(0);
        _shown?.States.Changed -= FollowUndo;
        _shown?.CodePlace.Changed -= FollowCode;
        _shown = null;
        Front(null);
        if (ReferenceEquals(Current, this))
        {
            Current = null;
        }

        base.OnDetachedFromVisualTree(e);
    }

    private void Follow()
    {
        if (!ReferenceEquals(_shown, _app.Session))
        {
            // Every view is of another connection.
            CloseFrom(0);
            _shown?.States.Changed -= FollowUndo;
            _shown?.CodePlace.Changed -= FollowCode;
            _shown = _app.Session;
            _shown?.States.Changed += FollowUndo;
            _shown?.CodePlace.Changed += FollowCode;
        }

        var wasBehind = _front is not null;
        Front(_app.Front switch
        {
            Phone.PhoneFront.Screens => null,
            Phone.PhoneFront.Connecting => _front is ConnectView view && view.Flow == _app.Connecting ? view : new ConnectView(this, _app, _app.Connecting!),
            _ => _front as LockView ?? new LockView(_app),
        });
        if (_front is null && (wasBehind || _views.Count == 0))
        {
            ShowTop();
        }

        FollowUndo();
        if (_app.Links.TakeWords() is { } linked)
        {
            Notice(linked);
        }
        else if (_app.TakeWords() is { } words)
        {
            Notice(words, _app.Session?.States.Undo);

            // What is in sight may show what was changed.
            _views.LastOrDefault()?.Opened();
        }

        MainActivity.Current?.FollowCover();
    }

    private void Front(ScreenView? view)
    {
        _screens.IsVisible = _sheets.IsVisible = view is null;
        if (ReferenceEquals(view, _front))
        {
            return;
        }

        _front?.Closed();
        _fronts.Children.Clear();
        _front = view;
        if (view is not null)
        {
            _placesBar.IsVisible = false;
            _fronts.Children.Add(view);
            view.Opened();
        }
    }

    // Not at once: the view that showed what was read is not taken away while it draws it.
    private void FollowCode()
    {
        if (_shown is { CodePlace: var place } && _codePlace is { } drawn && drawn != (place.Name, place.Tab))
        {
            Dispatcher.UIThread.Post(ShowTop);
        }
    }

    /// <summary>Another tab of the Pipelines or the Code place was chosen, which has a view of its own.</summary>
    internal void FollowTab() => ShowTop();

    /// <summary>The screen in sight has buttons in the places' room now, or not any more.</summary>
    internal void FollowPlaces()
    {
        if (_front is null && _views.FindLastIndex(v => v is not null and not SheetView) is >= 0 and var shown)
        {
            _placesBar.IsVisible = _views[shown]!.ShowsPlaces;
        }
    }

    private void ShowTop()
    {
        // A connection that is new is followed first: a screen of now would be of the one before. A window made anew waits until
        // the app is in front, which may bring a link: the screen under that would be read for nothing.
        if (_front is not null || _app.Session is not { } session || !ReferenceEquals(_shown, session) || _app.IsAway && _views.Count == 0)
        {
            return;
        }

        var stack = Navigation.Stack;
        var kept = 0;
        while (kept < stack.Count && kept < _views.Count && (_views[kept]?.IsOf(stack[kept]) ?? true))
        {
            kept++;
        }

        CloseFrom(kept);
        while (_views.Count < stack.Count)
        {
            _views.Add(null);
        }

        // Under a sheet the screen it was opened from stays in sight.
        var under = _views.Count - 1;
        while (under > 0 && stack[under].IsSheet)
        {
            under--;
        }

        for (var i = 0; i < under; i++)
        {
            _views[i]?.IsVisible = false;
        }

        for (var i = under; i < _views.Count; i++)
        {
            Shown(i);
        }

        // Not over a sheet's choices and buttons: it would take the taps on them.
        _noticeBox.VerticalAlignment = stack[^1].IsSheet ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        var view = _views[^1]!;
        session.Keep(stack);
        _placesBar.IsVisible = _views[under]!.ShowsPlaces;
        DrawPlaces();
        view.Opened();
    }

    // A view is made when its screen is in sight: after a restart the ones below wait until they are gone back to.
    private void Shown(int index)
    {
        var screen = Navigation.Stack[index];
        var view = _views[index];
        if (view is null)
        {
            _views[index] = view = Create(_app.Session!, screen);
            (screen.IsSheet ? _sheets : _screens).Children.Add(view);
        }

        view.IsVisible = true;
        view.Follow(0);
        view.Show(screen);
    }

    private ScreenView CodeOf(Phone.Connection.PhoneSession session) => session.CodePlace.Tab switch
    {
        Phone.Code.CodeTab.Code => new CodeView(this, session),
        Phone.Code.CodeTab.Wiki => new WikiView(this, session),
    };

    private ScreenView Create(Phone.Connection.PhoneSession session, Screen screen) => screen switch
    {
        PlaceScreen place => PlaceOf(session, place.Place),
        MyListScreen list => new MyListView(this, session, list),
        ReleaseScreen release => new ReleaseView(this, session, release.Version),
        RunScreen run => new RunView(this, session, run.Id),
        ApprovalScreen approval => new ApprovalView(this, session, approval.Id),
        ApprovalAskSheet ask => new ApprovalAskView(this, session.Answers, ask.Question),
        LogScreen log => new LogView(this, session, log),
        TestsScreen tests => new TestsView(this, session, tests),
        FailedTestScreen test => new FailedTestView(this, session, test),
        RunScopeSheet => new RunScopeSheetView(this, session),
        RunPipelineSheet => new RunPipelineSheetView(this, session),
        WikiPageScreen page => new WikiPageView(this, session, page),
        WikiLinkScreen link => new WikiLinkView(this, session, link),
        WikiSheet => new WikiSheetView(this, session),
        DiagramScreen diagram => new LargeDiagramView(this, diagram),
        WikiSearchScreen => new WikiSearchView(this, session),
        CodeFolderScreen folder => new FolderView(this, session, folder),
        CodeFileScreen file => new CodeFileView(this, session, file),
        CodeLinkScreen link => new CodeLinkView(this, session, link),
        BranchSheet branches => new BranchSheetView(this, session, branches),
        WorkItemScreen item => new WorkItemView(this, session, item.Id),
        SearchScreen search => new SearchView(this, session, search),
        SprintSheet => new SprintSheetView(this, session),
        SprintFilterSheet => new SprintFilterView(this, session),
        PullFilterSheet => new PullFilterView(this, session),
        PullRequestScreen pr => new PullRequestView(this, session, pr.Id),
        CommentScreen comment => new CommentView(this, session, comment),
        WriteRefusedSheet refused => new WriteRefusedView(this, needsCode: refused.NeedsCode),
        VoteSheet vote => new VoteSheetView(this, session, vote.Id),
        VoteAskSheet ask => new VoteAskView(this, session.Votes, ask.Question),
        AutoCompleteAskSheet ask => new AutoCompleteAskView(this, session.AutoComplete, ask.Question),
        PublishAskSheet ask => new PublishAskView(this, session.Publishing, ask.Question),
        StoppedWriteSheet stopped => new StoppedWriteView(this, session, stopped.Stop),
        ApprovalRefusedSheet { Id: var refused } => new WriteRefusedView(this, session.Approval(refused)),
        StateSheet change => new StateSheetView(this, session, change.Id),
        ReactionSheet react => new ReactionSheetView(this, session, react),
        StateAskSheet ask => new StateAskView(this, session.States, ask.Move),
        SettingsScreen => new SettingsView(this, _app, session),
        ProjectSheet => new ProjectSheetView(this, _app),
        ProjectScreen project => new ProjectView(this, _app, project.Project),
        RemoveProjectSheet remove => new RemoveProjectView(this, _app, remove.Project),
        ProfileForSheet profile => new ProfileForView(this, _app, profile.Project),
        TokenCheckScreen => new TokenCheckView(this, _app),
        AboutScreen => new AboutView(this, _app),
        LicencesScreen => new LicencesView(this),
        LicenceScreen licence => new LicenceTextView(this, licence.Title),
        FileScreen changed => new FileView(this, session, changed),
        FileMenuSheet menu => new FileMenuSheetView(this, menu.Menu),
        DeployMenuSheet menu => new DeployMenuView(this, session, menu),
        DeployScreen deploy => new DeployView(this, session, deploy),
        DeployPickSheet pick => new DeployPickView(this, session, pick),
        DeployAskScreen ask => new DeployAskView(this, session.Starts, ask.Question),
        TagScreen tag => new TagView(this, session, tag),
    };

    private ScreenView PlaceOf(Phone.Connection.PhoneSession session, Place place) => place switch
    {
        Place.MyWork => new MyWorkView(this, session),
        Place.PullRequests => new ListsView(this, session),
        Place.Sprints => new SprintsView(this, session),
        Place.Pipelines => session.Team switch
        {
            { Tab: Phone.Team.PipelinesTab.Deployments } team => new DeploymentsView(this, session, team),
            { Tab: Phone.Team.PipelinesTab.Releases } team => new ReleasesView(this, session, team),
            { Tab: Phone.Team.PipelinesTab.Runs } or null => new PipelinesView(this, session),
        },
        Place.Code => CodeOf(session),
    };

    private void CloseFrom(int index)
    {
        foreach (var view in _views.Skip(index).OfType<ScreenView>())
        {
            view.Closed();
            _screens.Children.Remove(view);
            _sheets.Children.Remove(view);
        }

        _views.RemoveRange(index, _views.Count - index);
    }

    private void DrawPlaces()
    {
        var session = _app.Session!;
        _codePlace = (session.CodePlace.Name, session.CodePlace.Tab);
        _places.Children.Clear();

        // As much room as its word needs, and the rest shared out: with a fifth each, the longest is cut on a narrow phone.
        _places.ColumnDefinitions = [.. Navigation.Places.Select(p => new ColumnDefinition(Ui.WidthInBar(session.NameOf(p)) + Sizes.IconGap, GridUnitType.Star))];
        for (var i = 0; i < Navigation.Places.Count; i++)
        {
            var place = Navigation.Places[i];
            var name = session.NameOf(place);
            var here = place == Navigation.Place;
            var colour = here ? "Text.Primary" : "Text.Muted";

            // Like Android's own bars, these words stop growing before they are cut.
            var label = Ui.Text(name, TextSize.InBar, colour, bold: here, wrap: false);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var picture = Ui.Icon(place == Place.Code && session.CodePlace.Tabs.Contains(Phone.Code.CodeTab.Wiki) ? "Icon.Phone.Book" : _icons[place], Sizes.BarIcon, colour);
            picture.HorizontalAlignment = HorizontalAlignment.Center;
            var button = Ui.Flat(Ui.Column(Sizes.SmallGap, picture, label), () => Navigation.Go(place), here ? $"{name}, shown" : name);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(2, Sizes.Gap);
            button.MinHeight = Sizes.Places;
            _places.Children.Add(button.At(column: i));
        }
    }
}
