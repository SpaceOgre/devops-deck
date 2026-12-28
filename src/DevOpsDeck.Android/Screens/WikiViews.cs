using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Code;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Wiki;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>What the two tabs of the Code place have in common.</summary>
internal static class CodeTop
{
    /// <summary>
    /// The tabs; none when there is one thing in the place. Drawn again when that changes. A tap means the tab that was drawn, also
    /// when there are others by then.
    /// </summary>
    internal static Control Tabs(Shell shell, CodePlace place, IReadOnlyList<CodeTab> tabs) => tabs.Count < 2 ? new Panel()
        : Ui.Tabs([.. tabs.Select(t => t.ToString())], tabs.TakeWhile(t => t != place.Tab).Count(), i =>
        {
            place.Show(tabs[i]);
            shell.FollowTab();
        });

    internal static bool IsShown(PhoneSession session, Screen screen, CodeTab tab) =>
        screen is PlaceScreen { Place: Place.Code } && session.CodePlace.Tab == tab;
}

/// <summary>The Wiki tab: the tree of a wiki's pages, and finding one by its title.</summary>
internal sealed class WikiView : ScreenView
{
    // Rows are drawn as far as they are scrolled to: a level can have hundreds.
    private const int Drawn = 60;

    // Deeper than this a level stands no further in, or no room is left for its titles.
    private const int DeepestIndent = 5;

    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly WikiTreePage _page;
    private readonly Border _title = new();
    private readonly Border _choose = new();
    private readonly PlaceLineView _line = new();
    private readonly Border _tabs = new();
    private readonly StackPanel _says = new();
    private readonly StackPanel _body;
    private readonly ScrollViewer _scroll;
    private readonly Border _find;
    private readonly TextBox _box;
    private int _drawn = Drawn;
    private int _rows;
    private object?[] _of = [];

    internal WikiView(Shell shell, PhoneSession session)
    {
        _shell = shell;
        _session = session;
        _page = session.Wiki;
        _box = Ui.Filter("Find a page", _page.Filter, text => _ = _page.ShowAsync(text));
        _box.InnerLeftContent = Glass();
        _find = Ui.Padded(_box, Sizes.IconGap);
        var words = PlaceHeader.Words(_title, _line);
        words.IsHitTestVisible = false;
        var header = Ui.Column(0, PlaceHeader.Around(shell, new Panel { Children = { _choose, words } }, new WikiSearchScreen()), _tabs, _says);
        header.MaxWidth = Sizes.Reading;
        Children.Add(header);
        (var whole, _body) = Scrolled(session.CodePlace.RefreshAsync, taken: () =>
        {
            _drawn = int.MaxValue;
            Draw();
        });
        _scroll = (ScrollViewer)_body.Parent!;
        _scroll.ScrollChanged += (_, _) =>
        {
            if (_drawn < _rows && _scroll.Offset.Y + (2 * _scroll.Viewport.Height) > _scroll.Extent.Height)
            {
                _drawn += Drawn;
                Draw();
            }
        };
        Children.Add(whole.At(row: 1));

        // The tabs hang on the repositories too.
        session.CodePlace.Changed += Draw;
        Draw();
    }

    /// <summary>The sign of a field for something to look for, inside it.</summary>
    internal static Control Glass()
    {
        var glass = Ui.Icon("Icon.Search", colour: "Text.Muted");
        glass.Margin = new Thickness(Sizes.IconGap, 0, 0, 0);
        return glass;
    }

    internal override bool IsOf(Screen screen) => CodeTop.IsShown(_session, screen, CodeTab.Wiki);

    internal override void Opened() => _ = _session.CodePlace.OpenAsync();

    internal override void Closed() => _session.CodePlace.Changed -= Draw;

    private void Draw()
    {
        // Another wiki, or another title, begins at its top; the same one, read again, stays where it is.
        object?[] of = [_page.Place, _page.Filter];
        if (!of.SequenceEqual(_of))
        {
            (_of, _drawn, _scroll.Offset) = (of, Drawn, default);
        }

        // Another wiki was chosen: nothing is looked for in it yet.
        if ((_box.Text ?? string.Empty) != _page.Filter)
        {
            _box.Text = _page.Filter;
        }

        var tabs = _session.CodePlace.Tabs;
        _tabs.Child = Part("tabs", [.. tabs], () => CodeTop.Tabs(_shell, _session.CodePlace, tabs));
        var name = _page.Place?.Name ?? "Wiki";
        var hasOthers = _page.Places.Count > 1;
        _title.Child = Part("title", [name, hasOthers], () => hasOthers ? PlaceHeader.Chosen(name) : Alone(name));
        _choose.Child = hasOthers ? Part("choose", [name], () => PlaceHeader.Choose($"{name}, choose another wiki", () => _shell.Navigation.Push(new WikiSheet()))) : null;
        _line.Line = _page.Line;
        var level = _page.IsFinding ? _page.All : _page.Root;
        var isReading = _page.Wikis.IsReading || level is { IsReading: true };
        var at = level?.ReadAt is { } read ? Trouble.Clock(read, _session.Time) : null;
        var trouble = isReading && at is null ? null : _page.Trouble;
        Fill(_says, Says(_page.Wikis.IsSlow || level is { IsSlow: true }, trouble is null ? null : Part("trouble", [trouble, at], () => TroubleBanner(trouble, trouble.Kind switch
        {
            TroubleKind.NoNetwork when at is not null => $"These pages are from {at}.",
            TroubleKind.NoNetwork => "Pull down to try again.",
            TroubleKind.MissingScope => "Code can still be read.",
            TroubleKind.TokenRefused or TroubleKind.CannotBeRead or TroubleKind.AskedToWait or TroubleKind.Other => null,
        }))));

        List<Control> parts = _page.Place is null ? [] : [_find];
        if (level?.Value is null)
        {
            _rows = 0;
            if (trouble is null)
            {
                parts.Add(Part("no value", [], () => Line("Reading")));
            }
            else if (_page.CanFindAgain)
            {
                parts.Add(Part("find again", [], () => Ui.Padded(Ui.Secondary("Try again", () => _ = _page.FindAgainAsync()), Sizes.IconGap, Sizes.IconGap)));
            }
        }
        else if (_page.IsFinding)
        {
            var found = _page.Found;
            _rows = found.Count;
            if (found.Count == 0)
            {
                parts.Add(Part("none", [], () => Line("No page has that in its title. The search at the top looks in the pages' texts.")));
            }

            parts.AddRange(found.Take(_drawn).Select(p => Part($"found {p.Path}", [p], () => Ui.ListRow(null, Ui.Text(p.Title),
                p.Above.Count == 0 ? null : Ui.Small(string.Join(" / ", p.Above)), string.Join(", in ", p.Above.Reverse().Prepend(p.Title)), () => Open(p)))));
        }
        else
        {
            var rows = _page.Rows;
            _rows = rows.Count;
            if (rows.Count == 0)
            {
                parts.Add(Part("empty", [], () => Line("This wiki has no pages yet.")));
            }

            foreach (var row in rows.Take(_drawn))
            {
                parts.Add(Part($"row {row.Page.Path}", [row.Page, row.Depth, row.IsOpen], () => Row(row)));
                if (row.Below is { } below)
                {
                    parts.Add(Part($"below {row.Page.Path}", [below, row.Depth], () => below.Trouble is { } why ? TroubleBanner(why)
                        : Indented(Line(below.IsSlow ? "Azure DevOps is slow to answer, still reading" : "Reading"), row.Depth + 1)));
                }
            }
        }

        Fill(_body, parts);
    }

    private static TextBlock Alone(string name)
    {
        var title = PlaceHeader.Title(name);
        AutomationProperties.SetHeadingLevel(title, 1);
        return title;
    }

    private static T Indented<T>(T control, int depth)
        where T : Control
    {
        control.Margin = new Thickness(Math.Min(depth, DeepestIndent) * Sizes.Edge, 0, 0, 0);
        return control;
    }

    private void Open(WikiPageRef page)
    {
        if (_page.Place is { } place)
        {
            _shell.Navigation.Push(new WikiPageScreen(place.Wiki.Id, place.Branch, page.Path));
        }
    }

    // The title opens the page, the sign at its right the pages below it.
    private Control Row(WikiPageRow row)
    {
        var title = Indented(Ui.Text(row.Page.Title), row.Depth);
        var open = Ui.Flat(title, () => Open(row.Page), $"{row.Page.Title}, level {row.Depth + 1}");
        open.HorizontalAlignment = HorizontalAlignment.Stretch;
        open.HorizontalContentAlignment = HorizontalAlignment.Left;
        open.Padding = new Thickness(Sizes.Edge, Sizes.IconGap, Sizes.SmallGap, Sizes.IconGap);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(open);
        if (row.Page.HasSubPages)
        {
            var toggle = Ui.Flat(Ui.Icon(row.IsOpen ? "Icon.ChevronDown" : "Icon.ChevronRight"), () => _ = _page.ToggleAsync(row.Page),
                $"Pages below {row.Page.Title}, {(row.IsOpen ? "shown" : "hidden")}");
            toggle.Padding = new Thickness(Sizes.Edge, 0);
            toggle.VerticalAlignment = VerticalAlignment.Stretch;
            grid.Children.Add(toggle.At(column: 1));
        }

        return new Border { Child = grid, BorderThickness = new Thickness(0, 0, 0, 1) }.Token(Border.BorderBrushProperty, "Border.Subtle");
    }
}

/// <summary>The project's wikis, each with its branches when it is published from several.</summary>
internal sealed class WikiSheetView : SheetView
{
    private readonly WikiTreePage _page;

    internal WikiSheetView(Shell shell, PhoneSession session)
        : base(shell, "Wikis")
    {
        _page = session.Wiki;
        _page.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is WikiSheet;

    internal override void Closed() => _page.Changed -= Draw;

    private void Draw() => Fill(Rows, _page.Places is { Count: > 0 } places
        ? [.. places.Select(p => Part($"wiki {p.Id}", [p.Name, p == _page.Place], () => Choice(p.Name, null, p == _page.Place, () =>
        {
            Close();
            _ = _page.ChooseAsync(p);
        })))]
        : [Part("reading", [], () => Line("Reading"))]);
}

/// <summary>A page of a wiki: its text, what is on it, and the pages below it.</summary>
internal sealed class WikiPageView : ScreenView
{
    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly WikiPageScreen _screen;
    private readonly WikiReadPage _page;
    private readonly Border _header = new();
    private readonly StackPanel _body;
    private bool _showsOutline;

    // Drawn once for a text: it keeps its sections and its place when the same text is read again.
    private MarkdownView? _text;
    private string? _drawn;
    private bool _picturesMissing;

    // The heading that was asked for, until there is a text to go to it in.
    private string? _anchor;
    private Screen? _asked;

    internal WikiPageView(Shell shell, PhoneSession session, WikiPageScreen screen)
    {
        _shell = shell;
        _session = session;
        _screen = screen;
        _page = session.WikiPage(screen);
        Children.Add(_header);
        // Before the first heading, and in a text without any, it says the page's title.
        (var whole, _body) = Scrolled(_page.RefreshAsync, scroll => _text?.HeadingAt(scroll) ?? _page.Title);
        Children.Add(whole.At(row: 1));
        _page.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => _screen.IsPageOf(screen);

    internal override void Show(Screen screen)
    {
        // Gone back to, it stays where it was.
        if (screen != _asked && screen is WikiPageScreen { Anchor: var anchor })
        {
            (_asked, _anchor) = (screen, anchor);
            GoToAnchor();
        }
    }

    internal override void Opened() => _ = _page.OpenAsync();

    internal override void Closed() => _page.Changed -= Draw;

    private void Draw()
    {
        _header.Child = Part("header", [_page.Above, _page.Title, _page.Address], () => ItemHeader.Build(_shell, _page.Above ?? string.Empty, _page.Title, _page.Address));
        List<Control> parts = [];
        if (_page.Trouble is { } trouble)
        {
            var more = _page.OldSince ?? (trouble.Kind == TroubleKind.NoNetwork ? "Pull down to try again." : null);
            parts.Add(Part("trouble", [trouble, more], () => TroubleBanner(trouble, more)));
        }

        if (_page.IsSlow)
        {
            parts.Add(Slow());
        }

        if (_page.IsNotHere)
        {
            parts.Add(Part("not here", [], () => Ui.Banner("The wiki of this page is not there any more, or not one you may see.", "Waiting")));
        }

        parts.Add(Part("title", [_page.Title, _page.ChangedBy], Title));
        if (_page.Content.Value is { } shown)
        {
            if (_page.PicturesTrouble is { } pictures)
            {
                parts.Add(Part("pictures", [pictures], () => Ui.Banner(pictures, "Waiting")));
            }

            if (_page.Outline is { Count: > 0 } outline)
            {
                parts.Add(Part("outline", [shown.Document.Markdown, _showsOutline], () => Outline(outline)));
            }

            if (shown.Document.Markdown.Trim().Length > 0)
            {
                parts.Add(Text(shown.Document.Markdown));
            }
            else
            {
                parts.Add(Part("empty", [], () => Line("This page has no text.")));
            }

            if (_page.Below is { Count: > 0 } below)
            {
                parts.Add(Part("below", [below.Count], () => Ui.Section("Pages below", Ui.Count(below.Count))));
                parts.AddRange(below.Select(b => Part($"below {b.Path}", [b], () => Ui.ListRow(null, Ui.Text(b.Title), null, b.Title, () => _shell.Navigation.Push(_page.ScreenOf(b))))));
            }
        }
        else if (_page.IsReading && !_page.IsSlow)
        {
            parts.Add(Part("reading", [], () => Line("Reading")));
        }

        Fill(_body, parts);
        GoToAnchor();
    }

    private Control Title()
    {
        var title = Ui.Title(_page.Title, TextSize.Place);
        var words = Ui.Column(Sizes.SmallGap, title);
        if (_page.ChangedBy is { } by)
        {
            words.Children.Add(Ui.Small(by));
        }

        return Ui.Padded(words, Sizes.Gap, Sizes.IconGap);
    }

    // "On this page": closed until it is asked for, and closed again once it has led somewhere.
    private Control Outline(IReadOnlyList<WikiOutlineLine> outline)
    {
        var sign = Ui.Icon(_showsOutline ? "Icon.ChevronDown" : "Icon.ChevronRight");
        DockPanel.SetDock(sign, Dock.Right);
        var head = Ui.Flat(new DockPanel { Children = { sign, Ui.Text("On this page", colour: "Text.Secondary", bold: true) } }, () => Fold(!_showsOutline),
            $"On this page, {(_showsOutline ? "shown" : "hidden")}");
        head.HorizontalAlignment = head.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var rows = Ui.Column(0, head);
        if (_showsOutline)
        {
            foreach (var line in outline)
            {
                var row = Ui.Flat(Ui.Text(line.Text, colour: "Text.Accent"), () =>
                {
                    Fold(false);
                    GoTo(line.Index);
                }, line.Text);
                row.HorizontalAlignment = HorizontalAlignment.Stretch;
                row.HorizontalContentAlignment = HorizontalAlignment.Left;
                row.Padding = new Thickness(Sizes.IconGap + (line.Depth * Sizes.Edge), Sizes.Gap, Sizes.IconGap, Sizes.Gap);
                rows.Children.Add(row);
            }
        }

        var box = new Border { Child = rows, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(Sizes.Radius) }.Token(Border.BorderBrushProperty, "Border.Default");
        return Ui.Padded(box, 0, Sizes.Gap);
    }

    private void Fold(bool isOpen)
    {
        _showsOutline = isOpen;
        Draw();
    }

    private Control Text(string markdown)
    {
        var picturesMissing = _page.PicturesTrouble is not null;
        if (_text is not null && _drawn == markdown)
        {
            _text.Images = _page.Pictures;
            if (_picturesMissing && !picturesMissing)
            {
                _text.RenderAgain();
            }
        }
        else
        {
            _drawn = markdown;
            _text = WikiMarkdown.Build(_page, new Run<MarkdownMention>(m => _shell.Navigation.Push(ThreadCard.ScreenOf(m))), new Run<Uri>(Follow), markdown);
        }

        _picturesMissing = picturesMissing;
        return Part("text", [_text], () => Ui.Padded(_text, Sizes.Gap, Sizes.Edge));
    }

    private void Follow(Uri link)
    {
        Action step = _page.Follow(link) switch
        {
            WikiStep.Within { Heading: { } heading } => () => GoTo(heading),
            WikiStep.Within { Heading: null } => () => _shell.Notice("That heading is not on this page."),
            WikiStep.ToPage { Screen: var screen } => () => _shell.Navigation.Push(screen),
            WikiStep.InBrowser => () => _shell.OpenInBrowser(link),
            WikiStep.Elsewhere => () => _shell.OpenLink(link),
        };
        step();
    }

    private void GoToAnchor()
    {
        if (_anchor is null || _text is null)
        {
            return;
        }

        var heading = _page.HeadingOf(_anchor);
        _anchor = null;
        if (heading is { } index)
        {
            GoTo(index);
        }
    }

    // After the layout of what this change drew: a new text has no height before it.
    private void GoTo(int heading) => Dispatcher.UIThread.Post(() => _text?.ScrollToHeading(heading), DispatcherPriority.Loaded);
}

/// <summary>A wiki page from another app's link, until it is known which it is: then the page is in its place.</summary>
internal sealed class WikiLinkView : ScreenView
{
    private readonly Shell _shell;
    private readonly WikiLinkScreen _screen;
    private readonly WikiLinkPage _page;
    private readonly StackPanel _body;

    internal WikiLinkView(Shell shell, PhoneSession session, WikiLinkScreen screen)
    {
        _shell = shell;
        _screen = screen;
        _page = session.WikiLink(screen);
        Children.Add(ItemHeader.Build(shell, Ui.Text(_page.Title, bold: true, wrap: false), _page.Title, _page.Address));
        (var whole, _body) = Scrolled(_page.RefreshAsync);
        Children.Add(whole.At(row: 1));
        _page.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen == _screen;

    internal override void Opened() => _ = _page.OpenAsync();

    internal override void Closed()
    {
        _page.Changed -= Draw;
        _page.Close();
    }

    private void Draw()
    {
        if (_page.Found is { } found && _shell.Navigation.Top == _screen)
        {
            _shell.Navigation.Found(found);
            return;
        }

        List<Control> parts = [];
        if (_page.Trouble is { } trouble)
        {
            parts.Add(Part("trouble", [trouble], () => TroubleBanner(trouble, trouble.Kind == TroubleKind.NoNetwork ? "Pull down to try again." : null)));
        }
        else if (_page.IsNotHere)
        {
            parts.Add(Part("not here", [], () => Ui.Banner(
                "This wiki is not among those the app can show. It may be another branch of it, switched off, or not one you may see.",
                "Waiting",
                _page.Address is { } address ? Ui.Secondary("Open in the browser", () => _shell.OpenInBrowser(address), icon: "Icon.External") : null)));
        }
        else
        {
            parts.Add(Part("reading", [], () => Line("Reading")));
        }

        if (_page.IsSlow)
        {
            parts.Add(Slow());
        }

        Fill(_body, parts);
    }
}

/// <summary>The search in the pages' texts, asked of Azure DevOps when the person presses Enter.</summary>
internal sealed class WikiSearchView : ScreenView
{
    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly WikiSearchPage _page;
    private readonly TextBox _box = Ui.Quiet(Ui.Field("Search the wiki"));
    private readonly StackPanel _rows = new() { MaxWidth = Sizes.Reading };

    internal WikiSearchView(Shell shell, PhoneSession session)
    {
        _shell = shell;
        _session = session;
        _page = session.WikiSearch();
        _box.Text = _page.Text;
        _box.PlaceholderText = "Words in the pages";
        _box.InnerLeftContent = WikiView.Glass();
        _box.TextChanged += (_, _) => _page.Type(_box.Text ?? string.Empty);
        _box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Ask();
            }
        };
        var title = Ui.Text("Search the wiki", TextSize.Large, bold: true, wrap: false);
        AutomationProperties.SetHeadingLevel(title, 1);
        var header = Ui.Column(0, ItemHeader.Build(shell, title, string.Empty, null), Ui.Padded(_box));
        header.MaxWidth = Sizes.Reading;
        Children.Add(header);
        Children.Add(ScrollHandle.Over(new ScrollViewer { Content = _rows, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }).At(row: 1));
        _page.Changed += Draw;
        Draw();
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen is WikiSearchScreen;

    // Back from a page it found: the results are looked at, not the keyboard.
    internal override void Opened()
    {
        if (_page.Text.Length == 0)
        {
            Dispatcher.UIThread.Post(() => _box.Focus(), DispatcherPriority.Background);
        }
    }

    internal override void Closed() => _page.Changed -= Draw;

    // The keyboard goes away: it would cover what is found.
    private void Ask()
    {
        if (_page.CanAsk)
        {
            TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
            _ = _page.AskAsync();
        }
    }

    private void Draw()
    {
        var found = _page.Found;
        List<Control> parts = [];
        if (found.Trouble is { } trouble && !found.IsReading)
        {
            parts.Add(Part("trouble", [trouble], () => TroubleBanner(trouble)));
        }

        if (found.Value is { } hits)
        {
            if (hits.Pages.Count > 0)
            {
                parts.Add(Part("pages", [hits.Total], () => Ui.Section("Pages", Ui.Count(hits.Total))));
                parts.AddRange(hits.Pages.Select((h, i) => Part($"page {i}", [h], () => Hit(h))));
            }

            if (hits.Note is { } note)
            {
                parts.Add(Part("note", [note], () => Line(note)));
            }
        }

        if (found.IsReading)
        {
            parts.Add(Part("reading", [found.IsSlow], () => Line(found.IsSlow ? "Azure DevOps is slow to answer, still searching" : "Searching")));
        }
        else if (found.Value is null)
        {
            parts.Add(_page.CanAsk ? Part("ask", [], () => Button("Search in Azure DevOps", Ask)) : Part("hint", [], () => Line("Nothing is sent until you press Enter.")));
        }
        else if (found.Value.HasMore)
        {
            parts.Add(Part("more", [], () => Button("Show more", () => _ = _page.AskMoreAsync())));
        }

        Fill(_rows, parts);
    }

    private static Border Button(string words, Action run) => Ui.Padded(Ui.Secondary(words, run, icon: "Icon.Search"), Sizes.IconGap, Sizes.IconGap);

    private Control Hit(WikiHit hit)
    {
        var under = Ui.Column(Sizes.SmallGap, Ui.Small(hit.Where));
        if (hit.Text is { } text)
        {
            var line = Ui.Small(string.Empty, "Text.Secondary");
            var at = 0;
            foreach (var word in hit.Words)
            {
                line.Inlines!.Add(new Run(text[at..word.Start]));
                line.Inlines.Add(CodeList.Found(new Run(text.Substring(word.Start, word.Length)), isCurrent: false));
                at = word.Start + word.Length;
            }

            line.Inlines!.Add(new Run(text[at..]));
            under.Children.Add(line);
        }

        return Ui.ListRow(null, Ui.Text(hit.Title, bold: true), under, $"{hit.Title}, {hit.Where}{(hit.Text is null ? null : $": {hit.Text}")}", () => _shell.Navigation.Push(hit.Opens));
    }
}
