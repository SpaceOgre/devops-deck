using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Pipelines;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>What the two pages of tests have alike: they follow the run, and say what went wrong the same way.</summary>
internal abstract class TestScreenView : ScreenView
{
    private readonly Border _header = new();
    private readonly StackPanel _body;

    protected TestScreenView(Shell shell, PhoneSession session, int run)
    {
        Shell = shell;
        Session = session;
        Page = session.Run(run).Results;
        Children.Add(_header);
        (var whole, _body) = Scrolled(Page.RefreshAsync);
        Children.Add(whole.At(row: 1));
        Page.Run.Changed += Draw;
    }

    internal override bool ShowsPlaces => false;

    protected Shell Shell { get; }

    protected PhoneSession Session { get; }

    protected TestsPage Page { get; }

    /// <summary>The pipeline's name, and the run's number.</summary>
    protected (string? Pipeline, string? Number) PageName => (Page.Run.Shown?.Pipeline ?? Page.Run.Row?.Pipeline, Page.Run.Shown?.RunName ?? Page.Run.Row?.Name);

    internal override void Opened() => _ = Page.OpenAsync();

    internal override void Closed() => Page.Run.Changed -= Draw;

    protected abstract void Draw();

    protected void Fill(string title, string shareTitle, Uri? address, List<Control> parts)
    {
        _header.Child = Part("header", [title, shareTitle, address], () => ItemHeader.Build(Shell, title, shareTitle, address));
        if (Page.Trouble is { } trouble)
        {
            var at = Page.Run.TestNumbers is not null && Page.Run.Tests.ReadAt is { } read ? Trouble.Clock(read, Session.Time) : null;
            parts.Insert(0, Part("trouble", [trouble, at], () => TroubleBanner(trouble, trouble.Kind != TroubleKind.NoNetwork ? null
                : at is not null ? $"This is from {at}." : "Pull down to try again.")));
        }
        else if (Page.Run.Run.IsSlow || Page.Run.Stages.IsSlow || Page.Run.Tests.IsSlow || Page.Tests.IsSlow)
        {
            parts.Insert(0, Slow());
        }

        Fill(_body, parts);
    }

    protected static Control Facts(string title, string? under)
    {
        var name = Ui.Text(title, TextSize.Heading, bold: true);
        AutomationProperties.SetHeadingLevel(name, 1);
        return Ui.Padded(under is null ? name : Ui.Column(Sizes.SmallGap, name, Ui.Small(under, "Text.Secondary")), Sizes.SmallGap);
    }

    protected Control Browser(Uri address, Thickness margin)
    {
        var open = Ui.Secondary("Open in browser", () => Shell.OpenInBrowser(address), icon: "Icon.External");
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.Margin = margin;
        return open;
    }
}

/// <summary>The tests of a run: the numbers, what failed, each test project, and the code coverage. It only shows.</summary>
internal sealed class TestsView : TestScreenView
{
    private readonly TestsScreen _screen;

    internal TestsView(Shell shell, PhoneSession session, TestsScreen screen)
        : base(shell, session, screen.RunId)
    {
        _screen = screen;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen == _screen;

    protected override void Draw()
    {
        var (pipeline, number) = PageName;
        var tests = Page.Run.TestNumbers;
        var isGoing = Page.Run.Run.Value?.IsActive == true;
        List<Control> parts = [];
        if (pipeline is not null)
        {
            var under = string.Join(", ", new[] { number, tests is null ? null : TestWords.Total(tests) }.OfType<string>());
            parts.Add(Part("facts", [pipeline, under], () => Facts(pipeline, under)));
        }

        if (tests is null || tests.IsEmpty)
        {
            if (tests is not null)
            {
                parts.Add(Part("none", [isGoing], () => Line(isGoing ? "No test results yet: the run is still running." : "It published no test results.")));
            }
            else if (Page.Trouble is null)
            {
                parts.Add(Part("reading", [], () => Line("Reading")));
            }
        }
        else
        {
            AddTests(parts, tests, isGoing);
        }

        Fill("Tests", pipeline is null ? "Tests of a pipeline run" : $"Tests of {pipeline} {number}", Page.Run.Address, parts);
    }

    private void AddTests(List<Control> parts, RunTests tests, bool isGoing)
    {
        if (TestWords.Numbers(tests) is { Count: > 0 } numbers)
        {
            parts.Add(Part("numbers", [.. numbers], () => Numbers(numbers)));
        }

        if (Page.AllPassed)
        {
            parts.Add(Part("all passed", [], () => Ui.Padded(Ui.Beside(Ui.StatusIcon(StatusKind.Succeeded), Ui.Text("All tests passed")), Sizes.Gap)));
        }

        foreach (var note in TestWords.Notes(tests, isGoing))
        {
            parts.Add(Part($"note {note}", [], () => Ui.Padded(Ui.Small(note, "Text.Secondary"), Sizes.SmallGap, Sizes.SmallGap)));
        }

        var hasFailed = tests.HasFailures || Page.Failed is { Failed.Count: > 0 };
        if (hasFailed)
        {
            var count = tests.FailedTotal is { } total ? RunTestRules.Count(total) : null;
            parts.Add(Part("failed", [count], () => Ui.Section("Failed", count)));
            if (Page.Failed is null && Page.Trouble is null)
            {
                parts.Add(Part("reading failed", [], () => Line("Reading")));
            }

            parts.AddRange(Page.ShownFailed.Select(t => Part($"test {t.RunId} {t.ResultId}", [t], () => Row(t))));
            if (Page.MoreText is { } more)
            {
                parts.Add(Part("more", [more], () => Ui.RowOf(Ui.Text(more, colour: "Text.Accent"), $"{more}, shows them here", Page.ShowAll)));
            }

            if (Page.FailedCutText is { } cut)
            {
                parts.Add(Part("cut", [cut], () => Ui.Padded(
                    Ui.Column(Sizes.Gap, Ui.Small(cut, "Text.Secondary"), Browser(Page.Run.Address, default)), Sizes.IconGap)));
            }
        }

        // With their names at once, unless those are not coming.
        var (heading, runs) = TestWords.Runs(tests, Page.Named);
        if (Page.Named is not null || Page.Trouble is not null)
        {
            parts.Add(Part("runs", [heading, runs.Count], () => Ui.Section(heading, Ui.Count(runs.Count))));
            parts.AddRange(runs.Select((r, i) => Part($"run {i}", [r], () => Row(r))));
        }
        else
        {
            parts.Add(Part("reading runs", [], () => Ui.Column(0, Ui.Section("Test runs"), Line("Reading"))));
        }

        if (Page.Covered is { } coverage)
        {
            parts.Add(Part("coverage", [coverage], () => Ui.Column(0, Ui.Section("Code coverage"), Read(
                Ui.ListRow(Ui.Icon("Icon.Phone.Tests", colour: "Text.Accent"), Ui.Text(coverage.Percent), Ui.Small(coverage.Counts, "Text.Secondary"), string.Empty, null),
                $"{coverage.Percent}, {coverage.Counts}"))));
        }
    }

    // A screen reader reads it as one sentence, not text by text.
    private static SpokenLine Read(Control shown, string sentence) => new SpokenLine { Children = { shown } }.Named(sentence);

    private static Control Numbers(IReadOnlyList<TestNumber> numbers)
    {
        var boxes = new NumberBoxes();
        boxes.Children.AddRange(numbers.Select(n =>
        {
            var count = RunTestRules.Count(n.Count);
            return Read(NumberBoxes.Box(count, n.Name, n.Status == StatusKind.Neutral ? "Text.Primary" : RunRows.Colour(n.Status)), $"{count} {n.Name.ToLowerInvariant()}");
        }));
        return Ui.Padded(boxes, Sizes.SmallGap);
    }

    private Control Row(FailedTest test)
    {
        var (said, place) = (TestWords.FirstLine(test), TestWords.Place(test));
        var second = Ui.Column(Sizes.SmallGap);
        second.Children.AddRange(new[] { said, place }.OfType<string>().Select(t => Ui.Small(t, "Text.Secondary")));
        return WithSign(Ui.StatusIcon(StatusKind.Failed), test.Name, second.Children.Count > 0 ? second : null, "Icon.ChevronRight",
            string.Join(", ", new[] { $"{test.Name} failed", said, place }.OfType<string>()),
            () => Shell.Navigation.Push(new FailedTestScreen(Page.Run.Id, test.RunId, test.ResultId)));
    }

    // One with failures leads to its own page in the browser, which has all of them.
    private Control Row(TestRunLine run) => run.Address is { } address
        ? WithSign(Ui.StatusIcon(run.Status), run.Name, Ui.Small(run.Text, "Text.Secondary"), "Icon.External", $"{run.Name}, {run.Text}, opens in the browser", () => Shell.OpenInBrowser(address))
        : Read(Ui.ListRow(Ui.StatusIcon(run.Status), Ui.Text(run.Name), Ui.Small(run.Text, "Text.Secondary"), string.Empty, null), $"{run.Name}, {run.Text}");

    private static Control WithSign(Control icon, string name, Control? second, string sign, string sentence, Action tap)
    {
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = Sizes.Gap };
        var title = Ui.Text(name);
        content.Children.Add(Ui.Beside(icon, second is null ? title : Ui.Column(Sizes.SmallGap, title, second)));
        content.Children.Add(Ui.Icon(sign, Sizes.SmallIcon, "Text.Muted").At(column: 1));
        return Ui.RowOf(content, sentence, tap);
    }
}

/// <summary>One failed test: what it said and where. Plain text, whatever is in it; long lines wrap.</summary>
internal sealed class FailedTestView : TestScreenView
{
    private readonly FailedTestScreen _screen;

    internal FailedTestView(Shell shell, PhoneSession session, FailedTestScreen screen)
        : base(shell, session, screen.RunId)
    {
        _screen = screen;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen == _screen;

    protected override void Draw()
    {
        var test = Page.Find(_screen);
        List<Control> parts = [];
        if (test is not null)
        {
            parts.Add(Part("test", [test], () => Test(test)));
        }
        else if (Page.Failed is not null || Page.Run.TestNumbers is { IsEmpty: true })
        {
            parts.Add(Part("gone", [], () => Ui.Column(0, Line("This test is no longer among the failed tests that were read."), Browser(Page.Run.Address, new Thickness(Sizes.Edge, 0)))));
        }
        else if (Page.Trouble is null)
        {
            parts.Add(Part("reading", [], () => Line("Reading")));
        }

        Fill("Failed test", test?.Name ?? "Failed test", test?.WebUrl, parts);
    }

    private StackPanel Test(FailedTest test)
    {
        var all = Ui.Column(0, Facts(test.Name, TestWords.WholePlace(test)));
        if (test.Message is { } message)
        {
            all.Children.AddRange(Said("What it said", message, test.IsMessageCut));
        }
        else
        {
            all.Children.Add(Line("It gave no message."));
        }

        if (test.Stack is { } stack)
        {
            all.Children.AddRange(Said("Where", stack, test.IsStackCut));
        }

        var buttons = Ui.Column(Sizes.IconGap, Wide(Ui.Secondary("Copy", () => MainActivity.Current?.Copy("Failed test", TestWords.Copied(test)))));
        if (test.WebUrl is { } address)
        {
            buttons.Children.Add(Wide(Ui.Secondary("Open in browser", () => Shell.OpenInBrowser(address))));
        }

        all.Children.Add(Ui.Padded(buttons, Sizes.Edge, Sizes.Edge));
        return all;
    }

    private static Button Wide(Button button)
    {
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        return button;
    }

    private static IEnumerable<Control> Said(string heading, string text, bool isCut)
    {
        var name = Ui.Small(heading, "Text.Secondary", bold: true);
        AutomationProperties.SetHeadingLevel(name, 2);
        yield return Ui.Padded(name, Sizes.IconGap);
        yield return new Border
        {
            Child = Ui.Text(text, TextSize.Small).Token(TextBlock.FontFamilyProperty, "Font.Mono"),
            Margin = new Thickness(Sizes.Edge, 0),
            Padding = new Thickness(Sizes.IconGap),
            CornerRadius = new CornerRadius(Sizes.Radius),
            BorderThickness = new Thickness(1),
        }.Token(Border.BackgroundProperty, "Surface.Raised").Token(Border.BorderBrushProperty, "Border.Subtle");
        if (isCut)
        {
            yield return Ui.Padded(Ui.Small(TestWords.CutText, "Text.Secondary"), Sizes.Gap, Sizes.SmallGap);
        }
    }
}
