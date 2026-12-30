using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The dots of a deploy target: Deploy, Redeploy and Roll back, each that cannot be done with its reason.</summary>
internal sealed class DeployMenuView : SheetView
{
    internal DeployMenuView(Shell shell, PhoneSession session, DeployMenuSheet sheet)
        : base(shell, session.Team?.Deployments?.NameOf(sheet.Target) is { } name ? $"{name.App}, {name.Environment.Name}" : "Deployment")
    {
        var options = session.Team?.Deployments?.OptionsOf(sheet.Target) ?? [];
        Fill(Rows, options.Count == 0 ? [Line("It is not among the deployments any more.")] : [.. options.Select(o => Option(o, sheet.Target))]);
    }

    internal override bool IsOf(Screen screen) => screen is DeployMenuSheet;

    private Control Option(DeployOption option, string target)
    {
        var words = Ui.Text(option.Title, colour: option.WhyNot is null ? "Text.Primary" : "Text.Muted");
        var why = option.WhyNot is { } reason ? Ui.Small(reason, "Text.Secondary") : null;
        return Ui.ListRow(null, words, why, option.Title, option.WhyNot is null ? () =>
        {
            Close();
            Shell.Navigation.Push(new DeployScreen(option.Kind, target));
        }
        : null);
    }
}

/// <summary>What the two screens of a deployment have alike: a bar with the way back, and what it is about.</summary>
internal static class DeployTop
{
    internal static Control Build(Shell shell, string title, string? under)
    {
        var words = Ui.Column(2, Ui.Text(title, TextSize.Large, bold: true));
        AutomationProperties.SetHeadingLevel(words.Children[0], 1);
        if (under is not null)
        {
            words.Children.Add(Ui.Small(under, "Text.Secondary"));
        }

        words.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(Sizes.SmallGap, Sizes.SmallGap, Sizes.Edge, Sizes.SmallGap) };
        grid.Children.Add(Ui.Flat(Ui.Icon("Icon.Back", Sizes.BarIcon, "Text.Primary"), shell.Back, "Back"));
        grid.Children.Add(words.At(column: 1));
        return new Border { Child = grid, MaxWidth = Sizes.Reading };
    }

    /// <summary>What stays at the bottom.</summary>
    internal static Border Foot(Control content) =>
        new Border { Child = new Border { Child = content, MaxWidth = Sizes.Reading }, Padding = new Thickness(Sizes.Edge, Sizes.Gap), BorderThickness = new Thickness(0, 1, 0, 0) }
            .Token(Border.BorderBrushProperty, "Border.Subtle").Token(Border.BackgroundProperty, "Surface.Raised");

    internal static Control Warnings(IReadOnlyList<string> texts) => RunRows.Box("Look at this first", [.. texts.Select(t => Ui.Small(t, "Text.Secondary"))], StatusKind.Waiting);
}

/// <summary>The first screen of a deployment: where and what, what that means, and Check it, which starts nothing, or Go on for a roll back.</summary>
internal sealed class DeployView : ScreenView
{
    private readonly Shell _shell;
    private readonly DeployScreen _screen;
    private readonly DeployPage? _page;
    private readonly Border _header = new();
    private readonly StackPanel _body;
    private readonly Border _footer = new();

    // The reason that was shown last: a new one is brought into sight.
    private string? _told;

    // The button and its words are the last of what scrolls: large text and a long reason leave the rest no room.
    private bool _isLow;

    internal DeployView(Shell shell, PhoneSession session, DeployScreen screen)
    {
        (_shell, _screen, _page) = (shell, screen, session.Team?.Deploy(screen));
        Children.Add(_header);
        (var whole, _body) = Scrolled(() => _page?.RefreshAsync() ?? Task.CompletedTask);
        Children.Add(whole.At(row: 1));
        Children.Add(_footer.At(row: 2));
        SizeChanged += (_, _) => Dispatcher.UIThread.Post(Fit, DispatcherPriority.Background);
        _page?.Changed += Draw;
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen is DeployScreen other && other == _screen;

    internal override void Opened()
    {
        Draw();
        _ = _page?.OpenAsync();
    }

    internal override void Closed() => _page?.Changed -= Draw;

    private void Draw()
    {
        if (_page is not { } page)
        {
            _header.Child = Part("header", [], () => DeployTop.Build(_shell, "Deploy", null));
            Fill(_body, [Part("none", [], () => Line("This project has no team profile with deploy targets."))]);
            return;
        }

        _header.Child = Part("header", [page.Title, page.App], () => DeployTop.Build(_shell, page.Title, page.App));
        List<Control> parts = [];
        if (page is { Trouble: { } trouble, IsReading: false })
        {
            parts.Add(Part("trouble", [trouble], () => TroubleBanner(trouble)));
        }

        var isBack = page.Kind == DeployKind.RollBack;
        if (isBack && page.Where is { } fixedWhere)
        {
            // The row that was tapped says it, and there is nothing else to choose than the run.
            parts.Add(Part("where", [page.App, fixedWhere, page.WhereMark], () =>
            {
                List<Control> words = [Ui.Text(page.App!, bold: true), Cards.Environment(fixedWhere)];
                if (page.WhereMark is { } mark)
                {
                    words.Add(Ui.Small(mark, "Text.Primary"));
                }

                return Ui.RowOf(Ui.Pair("Where", Ui.Wrapped([.. words]), Sizes.DeployFactName), $"Where: {page.App}, {fixedWhere.Name}{(page.WhereMark is { } spoken ? $", {spoken}" : null)}", null);
            }));
        }
        else if (!isBack)
        {
            parts.Add(Part("where", [page.App, page.Where], () => Pick("Where", page.Where is { } where ? Ui.Wrapped(Ui.Text(page.App!, bold: true), Cards.Environment(where)) : null, "Choose where",
            page.Where is { } spoken ? $"{page.App}, {spoken.Name}" : null, DeployPick.Where)));
        }

        if (page.Mode is { } mode)
        {
            parts.Add(Part("mode", [mode, .. page.Goes], () => Pick("Mode", Ui.Column(Sizes.SmallGap, Ui.Text(mode, bold: true), Goes(page.Goes)), string.Empty, $"{mode}, goes to {Spoken(page.Goes)}", DeployPick.Mode)));
        }
        else if (page.Goes.Count > 0)
        {
            parts.Add(Part("goes", [.. page.Goes], () => Ui.RowOf(Ui.Pair("Goes to", Goes(page.Goes), Sizes.DeployFactName), $"Goes to {Spoken(page.Goes)}", null)));
        }

        if (page.Where is not null)
        {
            parts.Add(Part("what", [page.What, page.WhatNote, page.WhatPick], () =>
            {
                // A branch's commit has lines of its own under the name.
                var words = page.What is not { } what ? null
                    : page.WhatNote is not { } note ? Ui.Wrapped(Ui.Text(what, bold: true))
                    : note.Contains('\n', StringComparison.Ordinal) ? Under(what, note)
                    : Ui.Wrapped(Ui.Text(what, bold: true), Ui.Small(note, "Text.Secondary"));
                var spoken = page.What is null ? null : page.WhatNote is { } more ? $"{page.What}, {more.ReplaceLineEndings(", ")}" : page.What;
                return page.WhatPick switch
                {
                    null => Ui.RowOf(Ui.Pair("Branch", words ?? Ui.Text("Not known"), Sizes.DeployFactName), $"Branch: {spoken}", null),
                    DeployPick.Run => Pick(RunPick(page.Kind), words, "Choose the run", spoken, DeployPick.Run),
                    { } pick => Pick(SourcePick(pick), words, $"Choose the {SourcePick(pick).ToLowerInvariant()}", spoken, pick),
                };
            }));
        }

        parts.AddRange(page.Parts.Select(p => Part($"part {p.Parameter}", [p], () => Ui.Switch(p.Label, p.IsOn ? "is deployed" : "is left out", p.IsOn, () => page.Turn(p.Parameter, !p.IsOn)))));
        parts.AddRange(page.Facts.Select(f => Part($"fact {f.Label}", [f], () => Ui.RowOf(Fact(f), $"{f.Label}: {f.Text}", null))));
        if (page.Warnings.Count > 0)
        {
            parts.Add(Part("warnings", [.. page.Warnings], () => DeployTop.Warnings(page.Warnings)));
        }

        if (page.MayTurnUp is { } mayTurnUp)
        {
            parts.Insert(0, Part("may turn up", [mayTurnUp], () => Ui.Padded(Ui.Banner(mayTurnUp, "Waiting"), Sizes.Gap)));
        }

        if (page.Problem is { } problem)
        {
            // First, or the reason is below what fits.
            parts.Insert(0, Part("problem", [problem], () =>
            {
                var banner = Ui.Banner(problem, "Failed");
                AutomationProperties.SetLiveSetting(banner, AutomationLiveSetting.Polite);
                return Ui.Padded(banner, Sizes.Gap);
            }));
        }

        if (_isLow)
        {
            Children.Remove(_footer);
            parts.Add(_footer);
        }

        Fill(_body, parts);
        if (!_isLow && !Children.Contains(_footer))
        {
            Children.Add(_footer);
        }

        if (page.Problem is not null && page.Problem != _told)
        {
            _body.FindAncestorOfType<ScrollViewer>()?.Offset = default;
        }

        _told = page.Problem;
        _footer.Child = Part("foot", [page.WhyNot, page.IsChecking, isBack], () =>
        {
            var foot = Ui.Column(Sizes.Gap, Ui.Primary(page.IsChecking ? "Checking" : isBack ? "Go on" : "Check it", () => _ = page.CheckAsync(), page.WhyNot is null && !page.IsChecking));
            foot.Children.Insert(0, Ui.Small(page.IsChecking ? "Azure DevOps checks whether the run can start" : page.WhyNot ?? (isBack ? "There is no dry run for a roll back. The next screen asks you before anything is started." : "Azure DevOps checks the run first. That starts nothing."), "Text.Secondary"));
            return DeployTop.Foot(foot);
        });
        Dispatcher.UIThread.Post(Fit, DispatcherPriority.Background);
    }

    private void Fit()
    {
        var isLow = Bounds.Height > 0 && Bounds.Height - _header.DesiredSize.Height - _footer.DesiredSize.Height < Sizes.FieldRoom;
        if (isLow != _isLow)
        {
            _isLow = isLow;
            Draw();
        }
    }

    internal static string SourcePick(DeployPick pick) => pick switch
    {
        DeployPick.Branch => "Branch",
        DeployPick.Source => "Version or branch",
        DeployPick.Version or DeployPick.Where or DeployPick.Mode or DeployPick.Run => "Version",
    };

    internal static Control Fact(DeployFact fact) =>
        Ui.Pair(fact.Label, fact.Note is { } note ? Under(fact.Text, note) : Ui.Text(fact.Text, bold: true), Sizes.DeployFactName);

    /// <summary>A name in bold with a line or two under it.</summary>
    internal static Control Under(string name, string note)
    {
        var words = Ui.Column(2, Ui.Text(name, bold: true));
        words.Children.AddRange(note.Split('\n').Select(l => Ui.Small(l, "Text.Secondary")));
        return words;
    }

    internal static string RunPick(DeployKind kind) => kind == DeployKind.RollBack ? "Run to go back to" : "Run to deploy again";

    // Where the run goes, before anything else is chosen: the mode decides it, not the row that was tapped.
    private static Control Goes(IReadOnlyList<DeployGoes> goes) => Ui.Wrapped(
        [Ui.Small("→", "Text.Secondary"), .. goes.Select(g => g.Mark is { } mark ? Ui.Wrapped(Cards.Environment(g.Environment), Ui.Small(mark, "Text.Primary")) : Cards.Environment(g.Environment))]);

    private static string Spoken(IReadOnlyList<DeployGoes> goes) => string.Join(", ", goes.Select(g => g.Mark is { } mark ? $"{g.Environment.Name} ({mark})" : g.Environment.Name));

    private Control Pick(string label, Control? chosen, string empty, string? spoken, DeployPick pick)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = Sizes.Gap };
        var words = chosen ?? Ui.Text(empty, colour: "Text.Muted");
        words.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(words);
        grid.Children.Add(Ui.Icon("Icon.ChevronDown", Sizes.SmallIcon).At(column: 1));
        var button = Ui.Flat(grid, () => _shell.Navigation.Push(new DeployPickSheet(_screen, pick)), $"{label}: {spoken ?? empty}");
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.BorderThickness = new Thickness(1);
        button.CornerRadius = new CornerRadius(Sizes.Radius);
        return Ui.Padded(Ui.Column(Sizes.SmallGap, Ui.Small(label, "Text.Secondary"), button.Token(Avalonia.Controls.Primitives.TemplatedControl.BorderBrushProperty, "Border.Default")), Sizes.Gap, Sizes.SmallGap);
    }
}

/// <summary>One of its choices.</summary>
internal sealed class DeployPickView : SheetView
{
    /// <summary>How many branches are drawn; the box finds the others.</summary>
    private const int Drawn = 100;

    private readonly DeployPickSheet _sheet;
    private readonly DeployPage? _page;

    internal DeployPickView(Shell shell, PhoneSession session, DeployPickSheet sheet)
        : base(shell, sheet.Pick switch
        {
            DeployPick.Where => "Where",
            DeployPick.Mode => "Mode",
            DeployPick.Version or DeployPick.Branch or DeployPick.Source => DeployView.SourcePick(sheet.Pick),
            DeployPick.Run => DeployView.RunPick(sheet.Of.Kind),
        })
    {
        (_sheet, _page) = (sheet, session.Team?.Deploy(sheet.Of));
        if (HasBox && _page is { } page)
        {
            page.Find(string.Empty);
            var box = Ui.Filter(sheet.Pick == DeployPick.Source ? "Find a version or a branch" : "Find a branch", string.Empty, page.Find);
            box.InnerLeftContent = WikiView.Glass();
            Head.Child = Ui.Padded(box, Sizes.SmallGap);
            if (page.AllowedText is { } allowed)
            {
                Foot.Child = Ui.Padded(Ui.Small(allowed, "Text.Secondary"), Sizes.Gap);
            }
        }

        _page?.Changed += Draw;
        Draw();
    }

    private bool HasBox => _sheet.Pick is DeployPick.Branch or DeployPick.Source;

    // Its height stays while the box makes the list shorter.
    protected override bool IsTall => HasBox;

    internal override bool IsOf(Screen screen) => screen is DeployPickSheet other && other == _sheet;

    internal override void Closed()
    {
        _page?.Changed -= Draw;
        if (HasBox)
        {
            _page?.Find(string.Empty);
        }
    }

    private void Draw() => Fill(Rows, _sheet.Pick == DeployPick.Source
        ? [Heading("Branches"), .. RowsOf(DeployPick.Branch), Heading("Versions"), .. RowsOf(DeployPick.Version)]
        : RowsOf(_sheet.Pick));

    private Control Heading(string name) => Part($"heading {name}", [], () => Group(name));

    private List<Control> RowsOf(DeployPick pick)
    {
        var rows = _page?.RowsOf(pick) ?? [];
        var cut = _page?.CutOf(pick);
        List<Control> parts = [.. rows.Take(pick == DeployPick.Branch ? Drawn : rows.Count).Select(r => Part($"{pick} {r.Key}", [r], () => Choice(r.Title, r.WhyNot is { } why ? $"{r.Note}. {why}" : r.Note, r.IsChosen, r.WhyNot is not null ? null : () =>
        {
            Close();
            _page!.Choose(pick, r.Key);
        }, r.Environment is { } environment ? Cards.Environment(environment) : null)))];
        if (pick == DeployPick.Branch && rows.Count > Drawn)
        {
            parts.Add(Part("first", [rows.Count], () => Line($"The first {Drawn} of {Ui.Count(rows.Count)} are shown. The box finds the others.")));
        }

        if (rows.Count == 0 && cut is null)
        {
            parts.Add(Part($"none {pick}", [_page?.IsReading], () => Line(_page?.IsReading == true ? "Reading" : "There is none to choose.")));
        }

        if (cut is not null)
        {
            parts.Add(Part($"cut {pick}", [cut], () => Line(cut)));
        }

        return parts;
    }
}

/// <summary>
/// The second screen of a deployment: what it puts where, in place of what, and the name of each production to type; its button asks who it
/// is. Nothing was started before that.
/// </summary>
internal sealed class DeployAskView : QuestionView
{
    private readonly Shell _shell;
    private readonly DeploymentStarts _starts;
    private readonly DeployQuestion _question;

    internal DeployAskView(Shell shell, DeploymentStarts starts, DeployQuestion question)
    {
        (_shell, _starts, _question) = (shell, starts, question);
        Header.Child = DeployTop.Build(shell, question.Title, question.App);
        var body = Body;
        body.Children.Add(Ui.Padded(question.IsChecked ? Ui.Beside(Ui.StatusIcon(StatusKind.Succeeded), Ui.Text("Azure DevOps has checked the run: it can start."))
            : Ui.Text("Not checked by Azure DevOps: there is no dry run for a roll back."), Sizes.Gap));
        body.Children.AddRange(question.Puts.Select(p => Ui.Padded(Put(p, question.IsOfApps), Sizes.Gap)));
        body.Children.AddRange(question.Facts.Select(f => Ui.Padded(DeployView.Fact(f), Sizes.Gap)));
        if (question.PartsText is { } parts)
        {
            body.Children.Add(Ui.Padded(Ui.Text(parts), Sizes.Gap));
        }

        // One box, whatever there is to look at.
        if ((IReadOnlyList<string>)[.. question.Production is { } production ? [production] : Array.Empty<string>(), .. question.Warnings] is { Count: > 0 } warnings)
        {
            body.Children.Add(DeployTop.Warnings(warnings));
        }

        body.Children.AddRange(question.Names.Select(n => Box(n, Draw)));
        _starts.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is DeployAskScreen { Question: var question } && question == _question;

    internal override void Closed() => _starts.Changed -= Draw;

    private static Control Put(DeployPut put, bool isOfApps)
    {
        // The words flow, with the badge among them; a screen reader hears one sentence.
        var what = isOfApps ? $"{put.App} {put.What}" : put.What;
        var puts = put.IsSure ? "It puts " : "It may put ";
        var line = Ui.Wrapped(Said(puts, what, " on"), Cards.Environment(put.Environment), Said("in place of ", put.Before, "."));
        AutomationProperties.SetName(line, $"{puts}{what} on {put.Environment.Name} in place of {put.Before}.");
        return line;
    }

    private void Draw()
    {
        var (isSending, isOut) = (_starts.IsSending(_question), _starts.IsOut(_question));
        Footer.Child = Part("foot", [_question.IsReady, _question.Problem, _starts.IsBusy, isSending, isOut], () =>
        {
            // Until it has gone out, closing the screen stops it, by whatever way.
            var cancel = Ui.Secondary(isOut ? "Close" : "Cancel", _shell.Back);
            var buttons = new ButtonPair
            {
                Children =
                {
                    cancel,
                    Ui.Primary(isSending ? "Starting" : $"{_question.Verb} with {Host.App.Environment.Os.Proof}", () => _ = _starts.ConfirmAsync(_question, AskAsync), _question.IsReady && !_starts.IsBusy, isDanger: true),
                },
            };
            var foot = Ui.Column(Sizes.Gap, buttons);
            if ((isOut ? "It is being started. Closing this does not stop it." : isSending ? "Looking once more at what runs there, then it is sent" : _question.Problem) is { } words)
            {
                var said = Ui.Small(words, isSending ? "Text.Secondary" : "Status.Failed.Foreground");
                AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
                foot.Children.Insert(0, said);
            }

            return DeployTop.Foot(foot);
        });
    }

    private static Task<bool> AskAsync(DeployQuestion question) =>
        Host.Device.Lock.AskAsync(question.PromptTitle, question.PromptText);
}
