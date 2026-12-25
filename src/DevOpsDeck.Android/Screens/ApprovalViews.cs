using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input.TextInput;
using Avalonia.Layout;
using Avalonia.Threading;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Pipelines;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>One approval: what runs now and what comes, what is new, its run, and the two answers at the bottom while it waits for me.</summary>
internal sealed class ApprovalView : ScreenView
{
    // Of what is new, before it is asked for.
    private const int First = 3;

    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly ApprovalPage _page;
    private readonly Border _header = new();
    private readonly StackPanel _body;
    private readonly Border _footer = new();
    private bool _showsAll;
    private bool _showedPlaces;

    internal ApprovalView(Shell shell, PhoneSession session, Guid id)
    {
        _shell = shell;
        _session = session;
        _page = session.Approval(id);
        Children.Add(_header);
        (var whole, _body) = Scrolled(() =>
        {
            session.Answers.Forget(id);
            return _page.RefreshAsync();
        });
        Children.Add(whole.At(row: 1));
        Children.Add(_footer.At(row: 2));
        _showedPlaces = ShowsPlaces;
        _page.Changed += Draw;
    }

    /// <summary>The two answers take the places' room.</summary>
    internal override bool ShowsPlaces => !_page.HasButtons && (_page.Shown is not null || _page.Read is { Trouble: not null, IsReading: false });

    internal override bool IsOf(Screen screen) => screen is ApprovalScreen { Id: var id } && id == _page.Id;

    internal override void Opened()
    {
        Draw();
        _ = _page.OpenAsync();
    }

    internal override void Closed() => _page.Changed -= Draw;

    private void Draw()
    {
        var approval = _page.Shown;
        var status = StatusOf(approval);
        var state = StateOf(approval);
        _header.Child = Part("header", [state, status, _page.Title, _page.Address], () =>
        {
            var name = Ui.Beside(Ui.Icon("Icon.Deployment", colour: RunRows.Colour(status)), Ui.Text(state, colour: "Text.Secondary", wrap: false));
            name.VerticalAlignment = VerticalAlignment.Center;
            return ItemHeader.Build(_shell, name, _page.Title, _page.Address);
        });

        List<Control> parts = [];
        if (_page.Read is { Trouble: { } trouble, IsReading: false })
        {
            parts.Add(Part("trouble", [trouble], () => TroubleBanner(trouble, trouble.Kind == TroubleKind.NoNetwork ? "Pull down to try again." : null)));
        }
        else if (_page.Read.IsSlow)
        {
            parts.Add(Slow());
        }

        if (_session.Answers.WordsOf(_page.Id) is { } words)
        {
            parts.Add(Part("answer", [words], () =>
            {
                var banner = Ui.Banner(words, "Waiting");
                AutomationProperties.SetLiveSetting(banner, AutomationLiveSetting.Polite);
                return banner;
            }));
        }

        parts.Add(Part("title", [_page.Title, approval?.Run, approval?.WaitingSince, approval?.Status], () => Title(approval)));
        var check = _session.Answers.Check(_page);
        if (approval is not null)
        {
            parts.AddRange(About(approval, check.CanRun ? null : check.Reason));
        }
        else if (_page.Read.Trouble is null || _page.Read.IsReading)
        {
            parts.Add(Part("reading", [], () => Line("Reading")));
        }

        Fill(_body, parts);
        _footer.Child = _page.HasButtons ? Part("buttons", [check.CanRun, _session.Answers.IsSending(_page.Id)], () => Buttons(check.CanRun)) : null;
        if (_showedPlaces != ShowsPlaces)
        {
            _showedPlaces = ShowsPlaces;
            _shell.FollowPlaces();
        }
    }

    private IEnumerable<Control> About(ApprovalSnapshot approval, string? whyNot)
    {
        if (_page.HasButtons && whyNot is { } why && !_session.Answers.IsUnsure(_page.Id))
        {
            var isOnItsWay = _page.IsBeingRead || _session.Answers.IsSending(_page.Id);
            yield return Part("why not", [why, isOnItsWay], () => isOnItsWay
                ? Line(_session.Answers.IsSending(_page.Id) ? "Sending your answer" : "Reading what runs there now")
                : RunRows.Box("Cannot be answered now.", [Ui.Small(why, "Text.Secondary")], StatusKind.Failed));
        }

        foreach (var warning in _page.Warnings)
        {
            yield return Part($"warning {warning.Title}", [warning], () =>
            {
                List<Control> lines = [Ui.Small(warning.Text, "Text.Secondary")];
                if (warning.Run is { } run)
                {
                    lines.Add(Link("Open the later run", () => _shell.Navigation.Push(new RunScreen(run))));
                }

                return RunRows.Box(warning.Title, lines, StatusKind.Waiting);
            });
        }

        if (!_page.HasButtons)
        {
            yield return Part("over", [approval.Status, approval.Answer, approval.MyAnswer, whyNot], () => RunRows.Box(StateOf(approval), whyNot is null ? [] : [Ui.Small(whyNot, "Text.Secondary")], StatusOf(approval)));
        }

        foreach (var card in _page.Cards)
        {
            yield return Part($"card {card.Title}", [.. card.Facts], () => Card(card.Title, [.. card.Facts.Select(Fact)]));
        }

        if (NewsOf() is { } news)
        {
            yield return news;
        }

        yield return Part("run", [approval.Name, _page.Approvals, approval.Instructions, approval.Approvers.Count, ApprovalRules.TimeoutText(approval)], () =>
        {
            List<Control> rows = _page.Approvals is { } approvals ? [Fact(new("Approvals", approvals))] : [];
            if (approval.RunId is { } run)
            {
                rows.Insert(0, Pair("Run", Link(approval.Name, () => _shell.Navigation.Push(new RunScreen(run)))));
            }

            if (ApprovalRules.TimeoutText(approval) is { Length: > 0 } timeout && approval.Status == ApproverStatus.Pending)
            {
                rows.Add(Ui.Small(timeout, "Text.Secondary"));
            }

            return Card(null, rows);
        });
        if (!string.IsNullOrWhiteSpace(approval.Instructions))
        {
            // Plain text: whatever is in it stays as it is written.
            yield return Part("instructions", [approval.Instructions], () => Card("Instructions", [Ui.Text(approval.Instructions.Trim())]));
        }

        if (_page.Address is { } address && (!_page.HasButtons && approval.Status == ApproverStatus.Pending && approval.MyAnswer is null || whyNot is not null && _page.HasButtons && !_page.IsBeingRead))
        {
            yield return Part("browser", [address], () => Left(Ui.Secondary("Open in browser", () => _shell.OpenInBrowser(address), icon: "Icon.External")));
        }
        else if (!_page.HasButtons && approval.RunId is { } run)
        {
            yield return Part("open run", [run], () => Left(Ui.Secondary("Open the run", () => _shell.Navigation.Push(new RunScreen(run)))));
        }
    }

    private Control? NewsOf()
    {
        var news = _page.News;
        if (news.Value is not { } all)
        {
            return news.Trouble is { } trouble && !news.IsReading ? Part("no news", [trouble], () => Line($"What is new could not be read. {trouble.Text}"))
                : news.IsReading ? Part("reading news", [], () => Line("Reading what is new")) : null;
        }

        return Part("news", [string.Join('\n', all.Select(c => $"{c.Running} {c.Coming} {c.Commits} {c.Items.Count} {c.Problem}")), _showsAll], () => Ui.Column(0, [.. all.Select(Contents)]));
    }

    private Control Contents(ApprovalContents contents)
    {
        List<Control> rows = [];
        if (contents.Read)
        {
            var isNone = contents is { Commits: 0, MayHaveMoreCommits: false };
            rows.Add(Ui.Small(isNone ? "No new commit" : $"{Ui.Count(contents.Commits)}{(contents.MayHaveMoreCommits ? " or more" : null)} new {(contents.Commits == 1 ? "commit" : "commits")} since {contents.Running}", "Text.Secondary"));
            var items = contents.Items.Where(i => i.IsNew).ToList();
            var list = Ui.Column(0);
            rows.Add(list);
            foreach (var item in _showsAll ? items : items.Take(First))
            {
                var brush = item.Colour is { } colour ? new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(colour.R, colour.G, colour.B)) : null;
                var row = Ui.Flat(Ui.Beside(Ui.Icon(item.IconKey, Sizes.SmallIcon, brush: brush), Ui.Text(item.Title)), () => _shell.Navigation.Push(new WorkItemScreen(item.Id)), $"{item.Type} {item.Id}, {item.Title}");
                row.HorizontalContentAlignment = HorizontalAlignment.Left;
                row.HorizontalAlignment = HorizontalAlignment.Stretch;
                row.Padding = new Thickness(0, Sizes.SmallGap);
                list.Children.Add(row);
            }

            if (!_showsAll && items.Count > First)
            {
                list.Children.Add(Link($"{Ui.Count(items.Count - First)} more", () =>
                {
                    _showsAll = true;
                    Draw();
                }));
            }
        }

        if (contents.Problem is { } problem)
        {
            rows.Add(Ui.Small(problem, "Text.Secondary"));
        }

        return Card($"What is new in {contents.Coming}", rows);
    }

    private Control Title(ApprovalSnapshot? approval)
    {
        var title = Ui.Text(_page.Title, TextSize.Heading, bold: true);
        AutomationProperties.SetHeadingLevel(title, 1);
        if (approval?.Run is not { } run)
        {
            return Ui.Padded(title, Sizes.SmallGap);
        }

        var person = new PersonKey(run.RequestedForId, run.RequestedFor, Descriptor: run.RequestedForDescriptor);
        Control who = approval is { WaitingSince: { } since, Status: ApproverStatus.Pending or ApproverStatus.NotYet }
            ? new DockPanel
            {
                HorizontalSpacing = 6,
                Children = { new Avatar(person, _session.Pictures), new AgeText(since, _session.Time, age => $"{run.RequestedFor} started it, waits {(age == "now" ? "since just now" : $"for {age}")}", "Text.Secondary") },
            }
            : Ui.Person(_session.Pictures, person, Ui.Small($"{person.Name} started it", "Text.Secondary"));
        return Ui.Padded(Ui.Column(Sizes.Gap, title, who), Sizes.SmallGap);
    }

    private Control Buttons(bool canAnswer)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,2*"), ColumnSpacing = Sizes.IconGap, MaxWidth = Sizes.Reading };
        var reject = Ui.Secondary("Reject", () => _session.Answers.Tap(_page, approves: false), canAnswer ? "Status.Failed.Foreground" : "Text.Muted");
        reject.IsEnabled = canAnswer;
        reject.HorizontalAlignment = HorizontalAlignment.Stretch;
        grid.Children.Add(reject);
        grid.Children.Add(Ui.Primary("Approve", () => _session.Answers.Tap(_page, approves: true), canAnswer).At(column: 1));
        return new Border { Child = grid, Padding = new Thickness(Sizes.Edge, Sizes.Gap), BorderThickness = new Thickness(0, 1, 0, 0) }
            .Token(Border.BorderBrushProperty, "Border.Subtle").Token(Border.BackgroundProperty, "Surface.Raised");
    }

    private static string StateOf(ApprovalSnapshot? approval) => approval switch
    {
        null => "Approval",
        { MyAnswer: ApproverStatus.Rejected } => "Rejected by you",
        { MyAnswer: ApproverStatus.Approved, Status: ApproverStatus.Pending } => "Approved by you, waits for others",
        { MyAnswer: ApproverStatus.Approved } => "Approved by you",
        { Status: ApproverStatus.Approved } => "Approved",
        { Status: ApproverStatus.NotYet } => "Not your turn yet",
        { Status: ApproverStatus.Pending, ForOthers: true } => "Waits for others",
        { Status: ApproverStatus.Pending } => "Waits for your approval",
        _ => ApprovalRules.EndedText(approval.Status, approval.Approvers)?.TrimEnd('.') ?? "No longer pending",
    };

    private static StatusKind StatusOf(ApprovalSnapshot? approval) => approval switch
    {
        null => StatusKind.Neutral,
        { MyAnswer: ApproverStatus.Rejected } or { Status: ApproverStatus.Rejected } => StatusKind.Failed,
        { Status: ApproverStatus.Approved } => StatusKind.Succeeded,
        { Status: ApproverStatus.Pending or ApproverStatus.NotYet } => StatusKind.Waiting,
        _ => StatusKind.Neutral,
    };

    private static Control Fact(ApprovalFact fact)
    {
        var value = Ui.Wrapped(Ui.Text(fact.Text, bold: true));
        if (fact.Badge is { } badge)
        {
            value.Children.Add(Ui.Badge(badge, fact.Status));
        }

        return Pair(fact.Name, value);
    }

    // The name goes over the value when both do not fit beside each other.
    private static Control Pair(string name, Control value)
    {
        var words = Ui.Text(name, colour: "Text.Secondary");
        words.MinWidth = Sizes.FactName;
        return new WrapPanel { ItemSpacing = Sizes.IconGap, LineSpacing = 2, Children = { words, value } };
    }

    private static Control Card(string? title, IReadOnlyList<Control> rows)
    {
        var words = Ui.Column(Sizes.SmallGap);
        if (title is not null)
        {
            var heading = Ui.Small(title, "Text.Secondary", bold: true);
            AutomationProperties.SetHeadingLevel(heading, 2);
            words.Children.Add(heading);
        }

        words.Children.AddRange(rows);
        words.Margin = new Thickness(Sizes.IconGap);
        return Cards.Of([words]);
    }

    private static Button Link(string text, Action open)
    {
        var button = Ui.Flat(Ui.Text(text, colour: "Text.Accent"), open, text);
        button.Padding = new Thickness(0, Sizes.SmallGap);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        return button;
    }

    private static Border Left(Button button)
    {
        button.HorizontalAlignment = HorizontalAlignment.Left;
        return Ui.Padded(button, Sizes.Gap, Sizes.Edge);
    }
}

/// <summary>The question before an answer: what it does, a comment, the name to type where it needs one; its button asks who it is.</summary>
internal sealed class ApprovalAskView : SheetView
{
    private readonly ApprovalAnswers _answers;
    private readonly AnswerQuestion _question;

    internal ApprovalAskView(Shell shell, ApprovalAnswers answers, AnswerQuestion question)
        : base(shell, question.Title)
    {
        (_answers, _question) = (answers, question);
        var comment = Ui.Prose(Ui.Field(question.Approves ? "Comment, optional" : "Why, optional"));
        comment.PlaceholderText = question.Approves ? "Comment (optional)" : "Why (optional)";
        comment.MinHeight = Sizes.Touch + Sizes.Edge;
        comment.Text = question.Comment;
        comment.TextChanged += (_, _) => _answers.Write(question, comment.Text ?? string.Empty);
        var words = Ui.Column(Sizes.IconGap, Ui.Text(question.Words));
        words.Children.AddRange(question.Replaces.Select(r => Ui.Text(r)));
        words.Children.AddRange(question.Warnings.Select(w => Ui.Text(w.Text, colour: "Status.Waiting.Foreground")));
        words.Children.Add(comment);
        if (question.Name is { } name)
        {
            var type = Ui.Text(string.Empty);
            type.Inlines!.AddRange([new Run("Type "), new Run(name) { FontWeight = Avalonia.Media.FontWeight.SemiBold }, new Run(" to approve it.")]);
            var box = Ui.Quiet(Ui.Field($"The name of the {question.NameOf}, {name}, to approve it"));

            // What a screen reader says of an empty field is its placeholder, not its name.
            box.PlaceholderText = $"Name of the {question.NameOf}";
            TextInputOptions.SetReturnKeyType(box, TextInputReturnKeyType.Done);
            box.Text = question.Typed;
            box.TextChanged += (_, _) =>
            {
                question.Typed = box.Text ?? string.Empty;
                Draw();
            };
            words.Children.Add(Ui.Column(Sizes.SmallGap, type, box));
        }

        Rows.Children.Add(Ui.Padded(words, Sizes.Gap));

        // The keyboard comes up after the field has the cursor, and takes the room it was in.
        SizeChanged += (_, _) => Dispatcher.UIThread.Post(() => (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as TextBox)?.BringIntoView(), DispatcherPriority.Background);
        _answers.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is ApprovalAskSheet { Question: var question } && question == _question;

    internal override void Closed() => _answers.Changed -= Draw;

    private void Draw()
    {
        // The sheet closes when it is not asked any more: Android's yes makes it that.
        Foot.Child = Part("foot", [_question.IsReady, _question.Problem, _answers.IsBusy], () =>
        {
            var cancel = Ui.Secondary("Cancel", Close);
            cancel.HorizontalAlignment = HorizontalAlignment.Stretch;
            var foot = Ui.Column(Sizes.Gap,
                Ui.Primary(_question.Verb, () => _ = _answers.ConfirmAsync(_question, AskAsync), _question.IsReady && !_answers.IsBusy, isDanger: !_question.Approves), cancel);
            if (_question.Problem is { } problem)
            {
                var said = Ui.Small(problem, "Status.Failed.Foreground");
                AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
                foot.Children.Insert(0, said);
            }

            return Ui.Padded(foot, Sizes.IconGap, Sizes.IconGap);
        });
    }

    private static Task<bool> AskAsync(AnswerQuestion question) =>
        MainActivity.Current is { } activity && Fingerprint.IsPossible(activity) ? Fingerprint.AskAsync(activity, question.PromptTitle, question.PromptText) : Task.FromResult(false);
}
