using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The buttons under a pull request: my vote on it, and its auto-complete.</summary>
internal static class PullRequestButtons
{
    /// <summary>What <see cref="Build"/> draws from; null for no buttons: the switch is off, or there is nothing to do with it.</summary>
    internal static object?[]? Of(PhoneSession session, PullRequestPage page)
    {
        if (!session.Votes.IsOn || page.Details.Value is not { Snapshot: { State: PullRequestState.Active } pr })
        {
            return null;
        }

        // Set is for my own only; cancelling is for whatever has it, a draft too.
        AutoCompleteChange? change = pr.AutoCompleteSetBy is not null ? AutoCompleteChange.Cancel : pr is { CreatedByMe: true, IsDraft: false } ? AutoCompleteChange.Set : null;
        if (pr.IsDraft && change is null)
        {
            return null;
        }

        var approve = session.Votes.Check(page, PullRequestVote.Approve);
        var isAnyOn = Enum.GetValues<PullRequestVote>().Any(v => session.Votes.Check(page, v).CanRun);
        var auto = change is { } of ? session.AutoComplete.Check(page, of) : null;
        List<string> words = [.. new[] { session.Votes.WordsOf(page.Id), session.AutoComplete.WordsOf(page.Id) }.OfType<string>()];
        if (words.Count == 0 && !page.IsReadingComments)
        {
            words = [.. new[] { isAnyOn || pr.IsDraft ? null : approve.Reason, auto is { CanRun: false } no ? no.Reason : null }.OfType<string>().Distinct(StringComparer.Ordinal)];
        }

        return [approve.CanRun, isAnyOn, words.Count == 0 ? null : string.Join("\n", words), pr.MyVote ?? PullRequestRules.NoVote, change, auto?.CanRun ?? false, pr.IsDraft];
    }

    internal static Control Build(Shell shell, PhoneSession session, PullRequestPage page)
    {
        var from = Of(session, page)!;
        var (canApprove, isAnyOn, words, mine) = ((bool)from[0]!, (bool)from[1]!, (string?)from[2], (int)from[3]!);
        var (change, canChange, isDraft) = ((AutoCompleteChange?)from[4], (bool)from[5]!, (bool)from[6]!);
        var auto = change switch
        {
            AutoCompleteChange.Set => Ui.Primary("Set auto-complete", () => _ = session.AutoComplete.TapAsync(page, AutoCompleteChange.Set), canChange),
            AutoCompleteChange.Cancel => Ui.Secondary("Cancel auto-complete", () => _ = session.AutoComplete.TapAsync(page, AutoCompleteChange.Cancel)),
            null => null,
        };
        var buttons = new ButtonPair();
        if (auto is not null)
        {
            auto.IsEnabled = canChange;
            auto.HorizontalAlignment = HorizontalAlignment.Stretch;
        }

        if (change == AutoCompleteChange.Set)
        {
            buttons.Children.Add(auto!);
        }

        if (!isDraft)
        {
            buttons.Children.Add(Vote(shell, session, page, canApprove, isAnyOn, mine, isFirst: change != AutoCompleteChange.Set));
        }

        if (change == AutoCompleteChange.Cancel)
        {
            buttons.Children.Add(auto!);
        }

        var foot = Ui.Column(Sizes.Gap, buttons);
        if (words is not null)
        {
            var said = Ui.Small(words, "Text.Secondary");
            AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
            foot.Children.Insert(0, said);
        }

        return Ui.Padded(foot, Sizes.Gap);
    }

    private static Control Vote(Shell shell, PhoneSession session, PullRequestPage page, bool canApprove, bool isAnyOn, int mine, bool isFirst)
    {
        void Choose() => shell.Navigation.Push(new VoteSheet(page.Id));
        void Approve() => _ = session.Votes.TapAsync(page, PullRequestVote.Approve);

        if (mine != PullRequestRules.NoVote)
        {
            // What I said stays in sight; another vote is one tap away.
            var name = $"Your vote: {PullRequestRules.DescribeVote(mine).ToLowerInvariant()}";
            var given = Ui.Secondary(name, Choose);

            // The vote's icon, the words, and the chevron that says there is a choice behind them.
            var words = Ui.Text(name, colour: "Text.Primary");
            words.VerticalAlignment = VerticalAlignment.Center;
            var parts = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = Sizes.IconGap };
            parts.Children.Add(VoteSign.Of(mine));
            parts.Children.Add(words.At(column: 1));
            parts.Children.Add(Ui.Icon("Icon.ChevronDown", colour: "Text.Accent").At(column: 2));
            given.Content = parts;
            given.IsEnabled = isAnyOn;
            given.HorizontalAlignment = HorizontalAlignment.Stretch;
            return given;
        }

        var isOwn = page.Details.Value!.Snapshot.CreatedByMe;
        var approve = isOwn || !isFirst ? Ui.Secondary("Approve", Approve) : Ui.Primary("Approve", Approve, canApprove);
        approve.IsEnabled = canApprove;
        approve.HorizontalAlignment = HorizontalAlignment.Stretch;
        var other = Ui.Secondary(string.Empty, Choose);
        other.Content = Ui.Icon("Icon.ChevronDown", colour: "Text.Primary");
        other.MinWidth = Sizes.Touch;
        other.IsEnabled = isAnyOn;
        other.VerticalAlignment = VerticalAlignment.Stretch;
        AutomationProperties.SetName(other, "Other votes");
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = Sizes.Gap };
        row.Children.Add(approve);
        row.Children.Add(other.At(column: 1));
        return row;
    }
}

/// <summary>The question before a write to a pull request: what it is about, and at the bottom the button that sends it.</summary>
internal abstract class PullRequestAskView<TQuestion, TChange> : SheetView
    where TQuestion : PullRequestQuestion<TChange>
    where TChange : struct, Enum
{
    private readonly PullRequestWrite<TQuestion, TChange> _write;

    protected PullRequestAskView(Shell shell, PullRequestWrite<TQuestion, TChange> write, TQuestion question)
        : base(shell, question.Title)
    {
        (_write, Question) = (write, question);
        _write.Changed += Draw;
    }

    protected TQuestion Question { get; }

    /// <summary>The button is the red one.</summary>
    protected virtual bool IsDanger => false;

    internal override void Closed() => _write.Changed -= Draw;

    protected void AddWords(string words) =>
        Rows.Children.Add(Ui.Padded(Ui.Column(Sizes.IconGap, Ui.Text(Question.Subject, bold: true), Ui.Text(words)), Sizes.Gap));

    protected void AddNote(VoteNote? note)
    {
        if (note is not null)
        {
            Rows.Children.Add(RunRows.Box(note.Title, [Ui.Small(note.Text, "Text.Secondary")], StatusKind.Waiting));
        }
    }

    // The sheet closes when it is not asked any more: a yes makes it that.
    protected virtual void Draw() => Foot.Child = Part("foot", [Question.Problem, _write.IsBusy, Question.IsReady], () =>
    {
        var close = Ui.Secondary(Question.Decline, Close);
        close.HorizontalAlignment = HorizontalAlignment.Stretch;
        var foot = Ui.Column(Sizes.Gap,
            Ui.Primary(Question.Confirm, () => _ = _write.ConfirmAsync(Question, AskAsync), !_write.IsBusy && Question.IsReady,
                Question.AsksWho ? "Icon.Phone.Fingerprint" : null, IsDanger), close);
        if (Question.Problem is { } problem)
        {
            var said = Ui.Small(problem, "Status.Failed.Foreground");
            AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
            foot.Children.Insert(0, said);
        }

        return Ui.Padded(foot, Sizes.IconGap, Sizes.IconGap);
    });

    private static Task<bool> AskAsync(TQuestion question) =>
        MainActivity.Current is { } activity && Fingerprint.IsPossible(activity) ? Fingerprint.AskAsync(activity, question.PromptTitle, question.PromptText) : Task.FromResult(false);
}

/// <summary>The question before auto-complete is set or cancelled.</summary>
internal sealed class AutoCompleteAskView : PullRequestAskView<AutoCompleteQuestion, AutoCompleteChange>
{
    private readonly PullRequestAutoComplete _autoComplete;
    private readonly StackPanel _ways = new();
    private readonly StackPanel _branch = new();

    internal AutoCompleteAskView(Shell shell, PullRequestAutoComplete autoComplete, AutoCompleteQuestion question)
        : base(shell, autoComplete, question)
    {
        _autoComplete = autoComplete;
        AddWords(question.Words);
        AddNote(question.Merges);
        Rows.Children.Add(_ways);
        foreach (var fact in question.Facts)
        {
            var isUnderSwitch = question.AsksBranch && fact.Name == "Then";
            if (isUnderSwitch)
            {
                // The switch has a line under it, and the ways to merge one under them.
                Rows.Children.Add(question.Ways.Count > 0 ? _branch : new Border { Child = _branch, BorderThickness = new Avalonia.Thickness(0, 1, 0, 0) }.Token(Border.BorderBrushProperty, "Border.Subtle"));
            }

            Rows.Children.Add(FactOf(fact, hasLine: !isUnderSwitch));
        }

        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is AutoCompleteAskSheet { Question: var question } && question == Question;

    private static Border FactOf(AutoCompleteFact f, bool hasLine) =>
        new Border
        {
            // The name over the value in all of them: side by side only the short ones would fit.
            Child = Ui.Column(Sizes.SmallGap, [Ui.Small(f.Name, "Text.Secondary"), .. f.Lines.Select((line, i) => Ui.Text(line, bold: i == 0 && (f.Lines.Count == 1 || f.Name == "Merge")))]),
            Margin = new Avalonia.Thickness(Sizes.Edge, 0),
            Padding = new Avalonia.Thickness(0, Sizes.IconGap),
            BorderThickness = new Avalonia.Thickness(0, hasLine ? 1 : 0, 0, 0),
        }.Token(Border.BorderBrushProperty, "Border.Subtle");

    protected override void Draw()
    {
        if (Question.Ways.Count > 0)
        {
            Fill(_ways, [Part("ways", [Question.Chosen], () =>
            {
                var choice = new StackPanel { Children = { Ui.Section("How it is merged") } };
                if (Question.WhyAsked is { } why)
                {
                    choice.Children.Add(Ui.Padded(Ui.Small(why, "Text.Secondary"), Sizes.Gap, Sizes.SmallGap));
                }

                choice.Children.AddRange(Question.Ways.Select(w => Choice(w.Name, w.Meaning, w == Question.Chosen, () => _autoComplete.Choose(Question, w))));
                return choice;
            })]);
        }

        if (Question.AsksBranch)
        {
            Fill(_branch, [Part("branch", [Question.DeletesBranch], () =>
                Ui.Switch("Delete the source branch", Question.BranchWords, Question.DeletesBranch, () => _autoComplete.ChooseBranch(Question, !Question.DeletesBranch)))]);
        }

        base.Draw();
    }
}

/// <summary>Why a write was not sent: the pull request is not as it was shown.</summary>
internal sealed class StoppedWriteView : SheetView
{
    private readonly StoppedWrite _stop;

    internal StoppedWriteView(Shell shell, PhoneSession session, StoppedWrite stop)
        : base(shell, stop.Title)
    {
        _stop = stop;
        Fill(Rows, Ui.Padded(Ui.Text(stop.Text), Sizes.Gap));
        var see = Ui.Primary(stop.HasNewChanges ? "See what is new" : "Read it again", () =>
        {
            Close();
            if (stop.HasNewChanges && shell.Navigation.Top is PullRequestScreen { Id: var id } shown && id == stop.Id)
            {
                shell.Navigation.Replace(shown with { Tab = PullRequestTab.Files });
            }

            _ = session.PullRequest(stop.Id).RefreshAsync();
        });
        var close = Ui.Secondary("Close", Close);
        close.HorizontalAlignment = HorizontalAlignment.Stretch;
        Foot.Child = Ui.Padded(Ui.Column(Sizes.Gap, see, close), Sizes.IconGap, Sizes.IconGap);
    }

    internal override bool IsOf(Screen screen) => screen is StoppedWriteSheet { Stop: var stop } && stop == _stop;
}
