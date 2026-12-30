using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>What the Pipelines place has over its content: its name, and the tabs that the team profile gives.</summary>
internal static class PipelinesTop
{
    internal static StackPanel Build(Shell shell, PhoneSession session, PlaceLineView line, Panel says)
    {
        var header = Ui.Column(0, PlaceHeader.Build(shell, Place.Pipelines, line));
        if (session.Team is { } team)
        {
            header.Children.Add(Ui.Tabs([.. team.Tabs.Select(t => t.ToString())], team.Tabs.TakeWhile(t => t != team.Tab).Count(), i =>
            {
                shell.ShowPipelinesTab(team.Tabs[i]);
                shell.FollowTab();
            }));
        }

        if (shell.ShowsProfileLine)
        {
            header.Children.Add(ProfileLine(shell, session));
        }

        header.Children.Add(says);
        header.MaxWidth = Sizes.Reading;
        return header;
    }

    // Where the tabs would be: what is missing, and the way to the project's team profile.
    private static Border ProfileLine(Shell shell, PhoneSession session)
    {
        var words = Ui.Flat(Ui.Text(Phone.PhoneApp.ProfileLineWords, colour: "Text.Accent"), () => shell.Navigation.Push(new ProjectScreen(session.Saved.ProjectId)), Phone.PhoneApp.ProfileLineWords);
        words.HorizontalAlignment = HorizontalAlignment.Stretch;
        words.HorizontalContentAlignment = HorizontalAlignment.Left;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var line = new Border { Child = grid, Padding = new Thickness(Sizes.Edge - Sizes.IconGap, Sizes.SmallGap), BorderThickness = new Thickness(0, 0, 0, 1) }
            .Token(Border.BorderBrushProperty, "Border.Subtle");
        var cross = Ui.Flat(Ui.Icon("Icon.Close", colour: "Text.Secondary"), () =>
        {
            shell.HideProfileLine();
            line.IsVisible = false;
        }, "Hide this line");
        grid.Children.Add(words);
        grid.Children.Add(cross.At(column: 1));
        return line;
    }

    /// <summary>Whether a view made for <paramref name="tab"/> of <paramref name="team"/> is still the one to show.</summary>
    internal static bool IsShown(PhoneSession session, TeamPages? team, PipelinesTab tab) =>
        ReferenceEquals(session.Team, team) && (team?.Tab ?? PipelinesTab.Runs) == tab;

    /// <summary>What is said under a failure. Since when what is shown is stands over the list, after any failure.</summary>
    internal static string? After(Trouble trouble, bool isShown) => trouble.Kind == TroubleKind.NoNetwork && !isShown ? "Pull down to try again." : null;
}

/// <summary>The Deployments tab: a card for each app, with what runs in each environment and what is on its way.</summary>
internal sealed class DeploymentsView : ScreenView
{
    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly TeamPages _team;
    private readonly DeploymentsPage _page;
    private readonly PlaceLineView _line = new();
    private readonly StackPanel _says = new();
    private readonly StackPanel _body;

    // Over the list at its bottom, while a deployment can be started from here.
    private readonly Border _deploy = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(Sizes.Edge) };

    internal DeploymentsView(Shell shell, PhoneSession session, TeamPages team)
    {
        (_shell, _session, _team, _page) = (shell, session, team, team.Deployments!);
        Children.Add(PipelinesTop.Build(shell, session, _line, _says));
        (var whole, _body) = Scrolled(_page.RefreshAsync, ScrollWords.Heading);
        Children.Add(whole.At(row: 1));
        Children.Add(_deploy.At(row: 1));
        _page.Changed += Draw;
        AgeText.Moved += _page.Tell;
        Draw();
    }

    internal override bool IsOf(Screen screen) =>
        screen is PlaceScreen { Place: Place.Pipelines } && PipelinesTop.IsShown(_session, _team, PipelinesTab.Deployments);

    internal override void Opened()
    {
        _page.Tell();
        _ = _page.OpenAsync();
    }

    internal override void Closed()
    {
        _page.Changed -= Draw;
        AgeText.Moved -= _page.Tell;
    }

    private void Draw()
    {
        var load = _page.Runs;
        _line.Line = _page.Line;
        var at = load.ReadAt is { } read ? Trouble.Clock(read, _session.Time) : null;
        var trouble = load.IsReading && at is null ? null : load.Trouble;
        Fill(_says, Says(load.IsSlow, trouble is null ? null : Part("trouble", [trouble, at], () => TroubleBanner(trouble, PipelinesTop.After(trouble, at is not null)))));

        if (load.Value is null)
        {
            _deploy.Child = null;
            Fill(_body, trouble is null ? [Part("no value", [load.IsReading], () => Line(load.IsReading ? "Reading" : "Not read yet"))] : []);
            return;
        }

        var isOn = _session.Starts.IsOn;
        _deploy.Child = isOn && _page.CanDeploy ? Part("deploy", [], () => Ui.Primary("Deploy…", () => _shell.Navigation.Push(new DeployScreen(DeployKind.Deploy, null)))) : null;
        var width = Cards.BadgeWidth(_page.Apps.SelectMany(a => a.Rows).Select(r => r.Environment));
        Fill(_body, [.. Old(_page.Old), .. _page.Apps.SelectMany(app => new[]
        {
            Part($"name {app.Name}", [], () => Heading(app.Name)),
            Part($"app {app.Name}", [width, isOn, .. app.Rows.Select(r => (r.Spoken, r.Status, r.Card.RunId))], () => Cards.Of([.. app.Rows.Select((r, i) => Row(r, width, i == 0, isOn))])),
        }), .. isOn && _page.WhyNoDeploy is { } why ? [Part("no deploy", [why], () => Line(why))] : Array.Empty<Control>(),
            .. _deploy.Child is null ? Array.Empty<Control>() : [Part("room", [], () => new Border { Height = Sizes.Touch + (2 * Sizes.Edge) })]]);
    }

    private IEnumerable<Control> Old(string? text) => text is null ? [] : [Part("old", [text], () => Line(text))];

    private static Border Heading(string name)
    {
        var words = Ui.Text(name, bold: true);
        AutomationProperties.SetHeadingLevel(words, 2);
        return Ui.Padded(words, Sizes.IconGap, 0);
    }

    private Control Row(DeploymentRow row, double width, bool isFirst, bool hasMenu)
    {
        var card = row.Card;
        var words = Ui.Column(Sizes.SmallGap, Ui.Wrapped(Ui.Text(card.Version, bold: true), Ui.Text(card.Since, TextSize.Small, "Text.Muted")));
        foreach (var line in card.Lines)
        {
            words.Children.Add(Ui.Small(line.IsNote ? line.Text : $"{line.Label} {line.Text}", Colour(line)));
        }

        if (card.ShareText is { } share)
        {
            words.Children.Add(Ui.Small(share));
        }

        return Cards.Row(row.Environment, width, words, row.Status, row.Spoken, isFirst, row.Opens is { } screen ? () => _shell.Navigation.Push(screen) : null,
            hasMenu ? Ui.Flat(Ui.Icon("Icon.Phone.More", Sizes.BarIcon), () => _shell.Navigation.Push(new DeployMenuSheet(row.Target)), $"What can be started on {row.Environment.Name}") : null);
    }

    private static string Colour(DeploymentCardLine line) =>
        line.IsFailed || line.IsRunning || line.IsWaiting ? $"Status.{line.Tone}.Foreground" : "Text.Muted";
}

/// <summary>The Releases tab: the versions of each sprint, with what became of them in every environment.</summary>
internal sealed class ReleasesView : ScreenView
{
    /// <summary>The most of the screen's width that a column for each environment may take.</summary>
    private const double MostForColumns = 0.55;

    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly TeamPages _team;
    private readonly ReleasesPage _page;
    private readonly PlaceLineView _line = new();
    private readonly StackPanel _says = new();
    private readonly StackPanel _body;

    // Which row of the calendar has its table open; it stays through every draw.
    private readonly CalendarChoice _calendarRow = new();

    // The headings and versions as drawn, by name: what may stay in its place when a sprint is put away.
    private readonly List<(string Name, Control Drawn)> _places = [];

    internal ReleasesView(Shell shell, PhoneSession session, TeamPages team)
    {
        (_shell, _session, _team, _page) = (shell, session, team, team.Releases!);
        Children.Add(PipelinesTop.Build(shell, session, _line, _says));
        (var whole, _body) = Scrolled(_page.RefreshAsync, ScrollWords.Heading);
        Children.Add(whole.At(row: 1));
        _body.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
            {
                Draw();
            }
        };
        _page.Changed += Draw;
        _session.Tags.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) =>
        screen is PlaceScreen { Place: Place.Pipelines } && PipelinesTop.IsShown(_session, _team, PipelinesTab.Releases);

    internal override void Opened() => _ = _page.OpenAsync();

    internal override void Closed()
    {
        _page.Changed -= Draw;
        _session.Tags.Changed -= Draw;
    }

    private void Draw()
    {
        var versions = _page.Versions;
        var runs = _page.Deployments?.Runs;
        _line.Line = _page.Line;
        var at = _page.ReadAt is { } read ? Trouble.Clock(read, _session.Time) : null;
        var isFirst = versions.IsReading && at is null;
        var trouble = isFirst ? null : versions.Trouble ?? (runs is { IsReading: false } ? runs.Trouble : null);
        Fill(_says, Says(versions.IsSlow || runs?.IsSlow == true, trouble is null ? null : Part("trouble", [trouble, at], () => TroubleBanner(trouble, PipelinesTop.After(trouble, at is not null)))));

        if (_page.Groups is not { } groups)
        {
            var isReading = versions.IsReading || runs?.IsReading == true;
            Fill(_body, trouble is null || isReading ? [Part("no value", [isReading], () => Line(isReading ? "Reading" : "Not read yet"))] : []);
            return;
        }

        // A column for each environment while they have room, else each is named under its version: no name is ever cut.
        var environments = _page.Environments;
        var words = groups.SelectMany(g => g.Rows.Concat(g.Hotfixes)).SelectMany(r => r.Cells).Select(c => c.Word).OfType<string>().Distinct();
        var badge = words.Select(w => Math.Ceiling(Ui.SmallWidth(w)) + 1).Append(Cards.BadgeWidth(environments)).Append(Sizes.Icon).Max();
        var width = _body.Bounds.Width;
        double? column = environments.Count > 0 && environments.Count * (badge + Sizes.Gap) <= width * MostForColumns ? badge : null;

        List<Control> parts = [];
        _places.Clear();
        if (_page.Head is { } head)
        {
            var calendar = _page.Calendar;
            var folded = _shell.IsCalendarFolded(_page.CalendarEnvironments.Count);
            parts.Add(Part("head", [head, calendar, folded], () => ReleaseHeadBlock.Build(head, calendar, _page.CalendarEnvironments, _calendarRow, folded, () =>
            {
                _shell.FoldCalendar(!folded);
                Draw();
            })));
        }

        if (_page.Old is { } old)
        {
            parts.Add(Part("old", [old], () => Line(old)));
        }

        if (_page.NotKnown is { } unknown)
        {
            parts.Add(Part("not known", [unknown], () => Line(unknown)));
        }

        if ((_page.None ?? _page.NoTags) is { } none)
        {
            parts.Add(Part("none", [none], () => Line(none)));
        }

        AddEnd(parts, "earlier", _page.CanShowEarlier ? "Show an earlier sprint" : null, _page.ShowEarlier, _page.HideEarlierText, () => Hide(_page.HideEarlier, g => g[0]));

        foreach (var group in groups)
        {
            Add(HeadingName(group.Sprint), [group.Title, group.Phase, group.Dates, group.Note, column, .. environments], () => Heading(group, column, environments));
            if (group.Empty is { } empty && group.Rows.Count == 0)
            {
                parts.Add(Part($"empty {group.Sprint}", [empty], () => Line(empty)));
            }

            AddRows(group, group.Rows);
            if (group.Hotfixes.Count > 0)
            {
                parts.Add(Part($"hotfixes {group.Sprint}", [], () => Ui.Section("Older versions", "Hotfixes")));
                AddRows(group, group.Hotfixes);
            }

            if (group.MoreOrFewer is { } text)
            {
                parts.Add(Part($"more {group.Sprint}", [text], () => Alone(More(text, () => Hide(() => _page.ShowMoreOrFewer(group.Sprint), _ => group)))));
            }
        }

        AddEnd(parts, "later", _page.CanShowLater ? "Show a later sprint" : null, _page.ShowLater, _page.HideLaterText, () => Hide(_page.HideLater, g => g[^1]));

        if (_page.Cut is { } cut)
        {
            parts.Add(Part("cut", [cut], () => Line(cut)));
        }

        Fill(_body, parts);

        void Add(string name, object?[] from, Func<Control> draw)
        {
            var part = Part(name, from, draw);
            _places.Add((name, part));
            parts.Add(part);
        }

        void AddRows(ReleaseGroup group, IReadOnlyList<ReleaseRow> rows)
        {
            foreach (var row in rows)
            {
                Add($"version {group.Sprint} {row.Key}", [row.Spoken, column, CanTag(row)], () => Row(row, column));
            }
        }
    }

    private static string HeadingName(Guid sprint) => $"group {sprint}";

    // What shows one sprint more at an end, and beside it what puts those opened there away; under it where there is no room.
    private void AddEnd(List<Control> parts, string name, string? showText, Action show, string? hideText, Action hide)
    {
        if (showText is null && hideText is null)
        {
            return;
        }

        parts.Add(Part(name, [showText, hideText], () =>
        {
            List<Control> buttons = [];
            if (showText is not null)
            {
                buttons.Add(More(showText, show));
            }

            if (hideText is not null)
            {
                buttons.Add(More(hideText, hide, "Text.Secondary"));
            }

            return Alone([.. buttons]);
        }));
    }

    // Takes parts away and keeps what is looked at in its place: the page draws at once, and the new places are known once
    // they are laid out.
    private void Hide(Action hide, Func<IReadOnlyList<ReleaseGroup>, ReleaseGroup> nearest)
    {
        var scroll = (ScrollViewer)_body.Parent!;
        var (before, offset) = (Places(), scroll.Offset.Y);
        hide();
        scroll.UpdateLayout();
        var name = _page.Groups is { Count: > 0 } groups ? HeadingName(nearest(groups).Sprint) : null;
        scroll.Offset = new Vector(0, ListPlace.After(before, offset, scroll.Viewport.Height, Places(), name));
    }

    private IReadOnlyList<PlacedPart> Places() => [.. _places.Select(p => new PlacedPart(p.Name, p.Drawn.Bounds.Top, p.Drawn.Bounds.Height))];

    private static WrapPanel Alone(params Control[] buttons)
    {
        var panel = Ui.Wrapped(buttons);
        panel.Margin = new Thickness(Sizes.SmallGap);
        panel.ItemSpacing = 0;
        return panel;
    }

    private static Button More(string text, Action run, string colour = "Text.Accent") => Ui.Flat(Ui.Text(text, colour: colour), run, text);

    private static Border Heading(ReleaseGroup group, double? column, IReadOnlyList<EnvironmentName> environments)
    {
        var title = Ui.Text(group.Title, bold: true);
        AutomationProperties.SetHeadingLevel(title, 2);
        var words = Ui.Column(2, title);
        words.Children.AddRange(new[] { group.Phase, group.Dates, group.Note }.Where(t => !string.IsNullOrEmpty(t)).Select((t, i) => Ui.Small(t!, i == 0 ? "Text.Secondary" : "Text.Muted")));
        var row = Columns(words, column, [.. environments.Select(Cards.Environment)]);
        return new Border { Child = row, Padding = new Thickness(Sizes.Edge, 18, Sizes.Edge, Sizes.Gap), BorderThickness = new Thickness(0, 0, 0, 1) }
            .Token(Border.BorderBrushProperty, "Border.Subtle");
    }

    private bool CanTag(ReleaseRow row) => _session.Tags.IsOn && _page.CanTag(row);

    // Beside the row, and not in it: a button within one is not found by a screen reader. An untagged version is nowhere, so its cells say nothing.
    private Grid Tagged(ReleaseRow row)
    {
        var tag = Ui.Flat(Ui.Text("Tag…", colour: "Text.Accent"), () => _shell.Navigation.Push(new TagScreen(row.Key)), $"Tag {row.Name}…");
        var end = new Border { Child = tag, Padding = new Thickness(0, 0, Sizes.SmallGap, 0), BorderThickness = new Thickness(0, 0, 0, 1) }.Token(Border.BorderBrushProperty, "Border.Subtle");
        return new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { Row(row with { Cells = [] }, null, isTagged: true), end.At(column: 1) } };
    }

    private Control Row(ReleaseRow row, double? column, bool isTagged = false)
    {
        if (!isTagged && CanTag(row))
        {
            return Tagged(row);
        }

        var words = Ui.Column(2, Ui.Text(row.Name, colour: row.IsNext ? "Text.Secondary" : "Text.Primary", bold: true), Ui.Small(row.Note));
        if (column is null && row.Cells.Count > 0)
        {
            var cells = Ui.Wrapped([.. row.Cells.Select(Cell)]);
            cells.ItemSpacing = Sizes.IconGap;
            words.Children.Add(cells);
        }

        var content = Ui.Beside(Ui.Icon("Icon.Release", colour: row.IsNext ? "Text.Muted" : "Text.Secondary"), words);
        return Ui.RowOf(Columns(content, column, [.. row.Cells.Select(c => Cards.Sign(c.Status, c.Word))]), row.Spoken, () => _shell.Navigation.Push(row.Opens));
    }

    private static Control Cell(ReleaseCell cell)
    {
        var name = new DockPanel { HorizontalSpacing = Sizes.SmallGap };
        if (cell.Word is null)
        {
            var sign = Cards.Sign(cell.Status);
            DockPanel.SetDock(sign, Dock.Left);
            name.Children.Add(sign);
        }

        name.Children.Add(Ui.Small(cell.Word is { } word ? $"{cell.Environment.Name} {word}" : cell.Environment.Name, "Text.Secondary"));
        return name;
    }

    private static Grid Columns(Control words, double? width, IReadOnlyList<Control> cells)
    {
        var grid = new Grid { ColumnSpacing = Sizes.Gap, ColumnDefinitions = [new ColumnDefinition(1, GridUnitType.Star)] };
        grid.Children.Add(words);
        if (width is not { } column)
        {
            return grid;
        }

        foreach (var cell in cells)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(column, GridUnitType.Pixel));
            cell.HorizontalAlignment = HorizontalAlignment.Center;
            grid.Children.Add(cell.At(column: grid.ColumnDefinitions.Count - 1));
        }

        return grid;
    }
}

/// <summary>A version: what waits for me, where it is, and the work items it has.</summary>
internal sealed class ReleaseView : ScreenView
{
    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly TeamPages? _team;
    private readonly string _version;
    private readonly ReleasePage? _page;
    private readonly Border _header = new();
    private readonly StackPanel _body;

    internal ReleaseView(Shell shell, PhoneSession session, string version)
    {
        (_shell, _session, _team, _version) = (shell, session, session.Team, version);
        _page = session.Team?.Release(version);
        Children.Add(_header);
        (var whole, _body) = Scrolled(() => _page?.RefreshAsync() ?? Task.CompletedTask);
        Children.Add(whole.At(row: 1));
        if (_page is null)
        {
            // It was open when the profile was removed, or replaced by one without versions.
            _header.Child = ItemHeader.Build(shell, "Release", version, null);
            Fill(_body, Line("Versions need your team's profile. Settings has it."));
            return;
        }

        _page.Changed += Draw;
        Draw();
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen is ReleaseScreen { Version: var version } && version == _version && ReferenceEquals(_team, _session.Team);

    internal override void Opened() => _ = _page?.OpenAsync();

    internal override void Closed()
    {
        if (_page is not null)
        {
            _page.Changed -= Draw;
        }
    }

    private void Draw()
    {
        var page = _page!;
        var releases = page.Releases;
        var runs = releases.Deployments?.Runs;
        _header.Child = Part("header", [page.Name, page.Address], () => ItemHeader.Build(_shell, "Release", page.Name, page.Address));

        List<Control> parts = [];
        var trouble = releases.Versions is { Trouble: { } ofVersions, IsReading: false } ? ofVersions
            : runs is { Trouble: { } ofRuns, IsReading: false } ? ofRuns
            : page.Contents is { Trouble: { } ofContents, IsReading: false } ? ofContents : null;
        var at = releases.ReadAt is { } read ? Trouble.Clock(read, _session.Time) : null;
        if (trouble is not null)
        {
            parts.Add(Part("trouble", [trouble, at], () => TroubleBanner(trouble, PipelinesTop.After(trouble, at is not null))));
        }
        else if (releases.Versions.IsSlow || runs?.IsSlow == true || page.Contents.IsSlow)
        {
            parts.Add(Slow());
        }

        parts.Add(Part("title", [page.Name, page.About], () => Title(page.Name, page.About)));
        if (page.Old is { } old)
        {
            parts.Add(Part("old", [old], () => Line(old)));
        }

        if (page.NotFound is { } notFound)
        {
            parts.Add(Part("not found", [notFound], () => Line(notFound)));
        }

        if (page.Attention is { } attention)
        {
            var waits = page.MyWaits;
            parts.Add(Part("attention", [attention, .. waits], () => RunRows.Box(attention.Title, [.. Under(attention.Detail, waits)], attention.Status)));
            parts.AddRange(waits.Select(w => Part($"open {w.Approval}", [waits.Count > 1, w.Place], () => Open(w, waits.Count > 1))));
        }

        if (page.Facts is { Count: > 0 } facts)
        {
            var width = Cards.BadgeWidth(facts.Select(f => f.Environment));
            parts.Add(Part("facts", [.. facts], () => Cards.Of([.. facts.Select((f, i) => Fact(f, width, i == 0))])));
        }
        else if (page.IsFound && releases.NotKnown is { } unknown)
        {
            parts.Add(Part("unknown", [unknown], () => Line(unknown)));
        }

        parts.AddRange(InIt(page, trouble is null));
        Fill(_body, parts);
    }

    private static Border Title(string name, string? about)
    {
        var title = Ui.Title(name);
        return Ui.Padded(about is null ? title : Ui.Column(Sizes.SmallGap, title, Ui.Small(about, "Text.Secondary")), Sizes.SmallGap);
    }

    private IEnumerable<Control> Under(string? detail, IReadOnlyList<ReleaseWait> waits)
    {
        if (detail is not null)
        {
            yield return Ui.Small(detail, "Text.Secondary");
        }

        foreach (var wait in waits)
        {
            if (wait.Since is { } since)
            {
                var place = waits.Count > 1 ? $"{wait.Place}: waiting" : "Waiting";
                yield return new AgeText(since, _session.Time, age => age == "now" ? $"{place} since just now" : $"{place} for {age}", "Text.Secondary");
            }
        }
    }

    private Border Open(ReleaseWait wait, bool isOneOfMany) => Ui.Padded(
        Ui.Primary(isOneOfMany ? $"Look at {wait.Place} and answer" : "Look at it and answer", () => _shell.Navigation.Push(new ApprovalScreen(wait.Approval))), Sizes.SmallGap);

    private Control Fact(ReleaseFact fact, double width, bool isFirst)
    {
        var words = Ui.Column(2, Ui.Text(fact.Text, colour: fact.Status is null ? "Text.Secondary" : "Text.Primary"));
        if (fact.Note is { } note)
        {
            words.Children.Add(Ui.Small(note));
        }

        return Cards.Row(fact.Environment, width, words, fact.Status, string.Join(", ", new[] { fact.Environment.Name, fact.Text, fact.Note }.OfType<string>()), isFirst,
            fact.Opens is { } screen ? () => _shell.Navigation.Push(screen) : null);
    }

    private IEnumerable<Control> InIt(ReleasePage page, bool isWell)
    {
        if (page.Words is { } words)
        {
            yield return Part("in it", [words.Summary], () => Ui.Section("What is in it", words.Summary));
            if (page.OldContents is { } old)
            {
                yield return Part("old contents", [old], () => Line(old));
            }

            foreach (var item in page.Items)
            {
                yield return Part($"item {item.Item.Id} {item.IsUnder}", [item], () => ItemRows.OfRelease(_shell, item));
            }

            foreach (var said in new[] { words.Unlinked, words.Note, words.ReleasedEarlier, words.EarlierPatches }.Where(w => !string.IsNullOrEmpty(w)))
            {
                yield return Part($"said {said}", [], () => Line(said!));
            }
        }
        else if (page.Nothing is { } nothing)
        {
            yield return Part("nothing", [nothing], () => Line(nothing));
        }
        else if (isWell && page.NotFound is null)
        {
            yield return Part("reading", [], () => Line("Reading"));
        }
    }
}
