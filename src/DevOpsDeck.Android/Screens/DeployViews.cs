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

        var ofRun = page.Kind is DeployKind.Redeploy or DeployKind.RollBack;
        if (page.Where is not null)
        {
            parts.Add(Part("what", [page.What, page.WhatNote], () =>
            {
                var words = page.What is not { } what ? null : page.WhatNote is { } note ? Ui.Wrapped(Ui.Text(what, bold: true), Ui.Small(note, "Text.Secondary")) : Ui.Wrapped(Ui.Text(what, bold: true));
                return Pick(ofRun ? RunPick(page.Kind) : "Version", words, ofRun ? "Choose the run" : "Choose the version", page.What is null ? null : $"{page.What}, {page.WhatNote}", ofRun ? DeployPick.Run : DeployPick.Version);
            }));
        }

        parts.AddRange(page.Parts.Select(p => Part($"part {p.Parameter}", [p], () => Ui.Switch(p.Label, p.IsOn ? "is deployed" : "is left out", p.IsOn, () => page.Turn(p.Parameter, !p.IsOn)))));
        parts.AddRange(page.Facts.Select(f => Part($"fact {f.Label}", [f], () => Ui.RowOf(Ui.Pair(f.Label, Ui.Text(f.Text, bold: true), Sizes.DeployFactName), $"{f.Label}: {f.Text}", null))));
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
    private readonly DeployPickSheet _sheet;
    private readonly DeployPage? _page;

    internal DeployPickView(Shell shell, PhoneSession session, DeployPickSheet sheet)
        : base(shell, sheet.Pick switch
        {
            DeployPick.Where => "Where",
            DeployPick.Mode => "Mode",
            DeployPick.Version => "Version",
            DeployPick.Run => DeployView.RunPick(sheet.Of.Kind),
        })
    {
        (_sheet, _page) = (sheet, session.Team?.Deploy(sheet.Of));
        _page?.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is DeployPickSheet other && other == _sheet;

    internal override void Closed() => _page?.Changed -= Draw;

    private void Draw()
    {
        var rows = _page?.RowsOf(_sheet.Pick) ?? [];
        List<Control> parts = [.. rows.Select(r => Part($"row {r.Key}", [r], () => Choice(r.Title, r.WhyNot is { } why ? $"{r.Note}. {why}" : r.Note, r.IsChosen, r.WhyNot is not null ? null : () =>
        {
            Close();
            _page!.Choose(_sheet.Pick, r.Key);
        }, r.Environment is { } environment ? Cards.Environment(environment) : null)))];
        if (rows.Count == 0)
        {
            parts.Add(Part("none", [_page?.IsReading], () => Line(_page?.IsReading == true ? "Reading" : "There is none to choose.")));
        }

        if (_page?.CutOf(_sheet.Pick) is { } cut)
        {
            parts.Add(Part("cut", [cut], () => Line(cut)));
        }

        Fill(Rows, parts);
    }
}

/// <summary>
/// The second screen of a deployment: what it puts where, in place of what, and the name of each production to type; its button asks who it
/// is. Nothing was started before that.
/// </summary>
internal sealed class DeployAskView : ScreenView
{
    private readonly Shell _shell;
    private readonly DeploymentStarts _starts;
    private readonly DeployQuestion _question;
    private readonly Border _header = new();
    private readonly Border _footer = new();
    private readonly StackPanel _scrolled = new();

    // The bar and the buttons are among what scrolls: with the keyboard up and large text they leave the field no room.
    private bool _isLow;

    internal DeployAskView(Shell shell, DeploymentStarts starts, DeployQuestion question)
    {
        (_shell, _starts, _question) = (shell, starts, question);
        _header.Child = DeployTop.Build(shell, question.Title, question.App);
        Children.Add(_header);
        var body = new StackPanel { MaxWidth = Sizes.Reading };
        body.Children.Add(Ui.Padded(question.IsChecked ? Ui.Beside(Ui.StatusIcon(StatusKind.Succeeded), Ui.Text("Azure DevOps has checked the run: it can start."))
            : Ui.Text("Not checked by Azure DevOps: there is no dry run for a roll back."), Sizes.Gap));
        body.Children.AddRange(question.Puts.Select(p => Ui.Padded(Put(p, question.IsOfApps), Sizes.Gap)));
        body.Children.AddRange(question.Facts.Select(f => Ui.Padded(Ui.Pair(f.Label, Ui.Text(f.Text, bold: true), Sizes.DeployFactName), Sizes.Gap)));
        if (question.PartsText is { } parts)
        {
            body.Children.Add(Ui.Padded(Ui.Text(parts), Sizes.Gap));
        }

        // One box, whatever there is to look at.
        if ((IReadOnlyList<string>)[.. question.Production is { } production ? [production] : Array.Empty<string>(), .. question.Warnings] is { Count: > 0 } warnings)
        {
            body.Children.Add(DeployTop.Warnings(warnings));
        }

        body.Children.AddRange(question.Names.Select(Box));
        _scrolled.Children.Add(body);
        Children.Add(new ScrollViewer { Content = _scrolled, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }.At(row: 1));
        Children.Add(_footer.At(row: 2));

        // The keyboard comes up after the field has the cursor, and takes the room it was in.
        SizeChanged += (_, _) => Dispatcher.UIThread.Post(Fit, DispatcherPriority.Background);
        _starts.Changed += Draw;
        Draw();
    }

    internal override bool ShowsPlaces => false;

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

    private void Fit()
    {
        var isLow = Bounds.Height > 0 && Bounds.Height - _header.DesiredSize.Height - _footer.DesiredSize.Height < Sizes.FieldRoom;
        if (isLow != _isLow)
        {
            _isLow = isLow;
            var (from, to) = isLow ? (Children, _scrolled.Children) : (_scrolled.Children, Children);
            from.RemoveAll([_header, _footer]);
            to.Insert(0, _header);
            to.Add(_footer);
        }

        // After that has its place: the words over the field too, when there is room for them.
        Dispatcher.UIThread.Post(() =>
        {
            if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox box)
            {
                (box.Parent as Control)?.BringIntoView();
                box.BringIntoView();
            }
        }, DispatcherPriority.Background);
    }

    private static TextBlock Said(string before, string bold, string after)
    {
        var words = Ui.Text(string.Empty);
        words.Inlines!.AddRange([new Run(before), new Run(bold) { FontWeight = FontWeight.SemiBold }, new Run(after)]);
        return words;
    }

    private Border Box(DeployName name)
    {
        // The keyboard is asked to suggest and to learn nothing.
        var box = Ui.Quiet(Ui.Field($"The name of the environment, {name.Name}, to go on"));
        box.PlaceholderText = "Name of the environment";
        TextInputOptions.SetReturnKeyType(box, TextInputReturnKeyType.Done);
        box.Text = name.Typed;
        var wrong = Ui.Small(string.Empty, "Status.Failed.Foreground");
        AutomationProperties.SetLiveSetting(wrong, AutomationLiveSetting.Polite);
        Tell();
        box.TextChanged += (_, _) =>
        {
            if (name.Typed != (box.Text ?? string.Empty))
            {
                name.Typed = box.Text ?? string.Empty;
                Tell();
                Draw();
            }
        };
        box.LostFocus += (_, _) => Left();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Left();
            }
        };
        return Ui.Padded(Ui.Column(Sizes.SmallGap, Said("Type ", name.Name, " to go on"), box, wrong), Sizes.Gap);

        void Left()
        {
            name.Leave();
            Tell();
            if (wrong.IsVisible)
            {
                // Once it has its place, which may be under the buttons.
                Dispatcher.UIThread.Post(() => wrong.BringIntoView(), DispatcherPriority.Background);
            }
        }

        void Tell() => (wrong.Text, wrong.IsVisible) = (name.Problem ?? string.Empty, name.Problem is not null);
    }

    private void Draw()
    {
        var (isSending, isOut) = (_starts.IsSending(_question), _starts.IsOut(_question));
        _footer.Child = Part("foot", [_question.IsReady, _question.Problem, _starts.IsBusy, isSending, isOut], () =>
        {
            // Until it has gone out, closing the screen stops it, by whatever way.
            var cancel = Ui.Secondary(isOut ? "Close" : "Cancel", _shell.Back);
            var buttons = new ButtonPair
            {
                Children =
                {
                    cancel,
                    Ui.Primary(isSending ? "Starting" : $"{_question.Verb} with fingerprint", () => _ = _starts.ConfirmAsync(_question, AskAsync), _question.IsReady && !_starts.IsBusy, isDanger: true),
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
        MainActivity.Current is { } activity && Fingerprint.IsPossible(activity) ? Fingerprint.AskAsync(activity, question.PromptTitle, question.PromptText) : Task.FromResult(false);
}
