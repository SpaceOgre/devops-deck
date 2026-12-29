using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.Phone.WorkItems;

namespace DevOpsDeck.PhoneUi;

/// <summary>
/// The trial's three screens: My work, one work item with its description, and invented samples of what no work item has.
/// The safe areas (notch, home bar) are Avalonia's own padding of the main view.
/// </summary>
internal sealed class TrialView : UserControl
{
    private readonly TrialStart _start;
    private readonly Grid _page = new() { RowDefinitions = new RowDefinitions("Auto,*") };
    private PhoneApp? _app;
    private Action? _leave;

    internal TrialView(TrialStart start)
    {
        _start = start;
        Content = _page;
        this.Token(BackgroundProperty, "Surface.Panel");
        Show("DevOpsDeck invented", Ui.Text("Reading the invented data…", colour: "Text.Secondary"), back: false);
        _ = OpenAsync();
    }

    private async Task OpenAsync()
    {
        try
        {
            _app = await Trial.OpenAsync(_start);
            var session = _app.Session ?? throw new InvalidOperationException("The invented connection did not open.");
            await session.RefreshAsync(Place.MyWork, pulled: true);
            switch (_start.Screen)
            {
                case { } number when int.TryParse(number, CultureInfo.InvariantCulture, out var id):
                    await ShowItemAsync(session, id);
                    break;
                case "samples":
                    ShowSamples();
                    break;
                default:
                    ShowMyWork(session);
                    break;
            }
        }
#pragma warning disable CA1031 // A trial: whatever fails is shown and written where the workflow reads it.
        catch (Exception e)
#pragma warning restore CA1031
        {
            Show("It failed", Ui.Text(e.ToString(), "FontSize.Small", "Text.Primary"), back: false);
            Trial.Shown(["FAILED", e.ToString()]);
        }
    }

    private void Show(string title, Control body, bool back)
    {
        _leave?.Invoke();
        _leave = null;
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), MinHeight = Ui.Touch, Margin = new Thickness(Ui.Edge, Ui.Gap, Ui.Edge, 0) };
        if (back)
        {
            var button = new Button { Content = "‹ Back", MinHeight = Ui.Touch, Margin = new Thickness(0, 0, Ui.Gap, 0) };
            button.Click += (_, _) => ShowMyWork(_app!.Session!);
            header.Children.Add(button);
        }

        var words = Ui.Text(title, "FontSize.Heading", bold: true);
        words.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(words, 1);
        header.Children.Add(words);

        var invented = Ui.Text("Invented data, no network", "FontSize.Small", "Text.Secondary");
        var whole = Ui.Column(invented, body);
        // The widest text column on a tablet or a phone on its side.
        whole.MaxWidth = 720;
        whole.Margin = new Thickness(Ui.Edge, Ui.Gap, Ui.Edge, Ui.Edge);
        var scroll = new ScrollViewer { Content = whole };
        Grid.SetRow(scroll, 1);
        _page.Children.Clear();
        _page.Children.AddRange([header, scroll]);
    }

    private void ShowMyWork(PhoneSession session)
    {
        var body = new StackPanel { Spacing = Ui.Gap };
        Show("My work", body, back: false);

        void Draw()
        {
            var work = MyWork.Of(session);
            body.Children.Clear();
            var numbers = new Avalonia.Controls.Primitives.UniformGrid { Columns = work.Numbers.Count };
            foreach (var number in work.Numbers)
            {
                var count = number.Count is { } n ? n.ToString(CultureInfo.InvariantCulture) + (number.OrMore ? "+" : "") : "–";
                var card = Ui.Card(Ui.Column(Ui.Text(count, "FontSize.Heading", bold: true), Ui.Text(number.Name, "FontSize.Small", "Text.Secondary")));
                card.Margin = new Thickness(0, 0, Ui.Gap / 2, 0);
                card.Padding = new Thickness(Ui.Gap);
                numbers.Children.Add(card);
            }

            body.Children.Add(numbers);
            body.Children.Add(Ui.Heading("Needs you"));
            if (work.Nothing is { } nothing)
            {
                body.Children.Add(Ui.Text(nothing, colour: "Text.Secondary"));
            }

            body.Children.AddRange(work.Lines.Select(Line));
            body.Children.Add(Ui.Heading("Working on"));
            if (work.WorkingSays is { } says)
            {
                body.Children.Add(Ui.Text(says, colour: "Text.Secondary"));
            }

            body.Children.AddRange(work.Working.Select(item =>
                Ui.Row(item.Title, $"{item.Type} {item.Id} · {item.State}", item.Status, () => _ = ShowItemAsync(session, item.Id))));
            var samples = new Button { Content = "A diagram, code and a table", MinHeight = Ui.Touch, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
            samples.Click += (_, _) => ShowSamples();
            body.Children.Add(samples);
        }

        session.Lists.Changed += Draw;
        session.MyRuns.Changed += Draw;
        _leave = () =>
        {
            session.Lists.Changed -= Draw;
            session.MyRuns.Changed -= Draw;
        };
        Draw();
        Trial.Shown(Trial.Checks(_start));
    }

    private static Control Line(NeedLine line) => line switch
    {
        NeedApproval(var approval) => Ui.Row(approval.Title, approval.Stage is { } stage ? $"Waits for your approval · {stage}" : "Waits for your approval", StatusKind.Waiting),
        NeedRun(var run) => Ui.Row(run.Name, $"{run.Pipeline} · {run.State}", run.Status),
        NeedMine(var pull, var reason, var status) => Ui.Row(pull.Title, $"!{pull.Id} · {reason}", status),
        NeedReview(var pull) => Ui.Row(pull.Title, $"!{pull.Id} · Review for {pull.Author}", pull.Status),
        NeedMore(_, var words) => Ui.Text(words, "FontSize.Small", "Text.Secondary"),
    };

    private async Task ShowItemAsync(PhoneSession session, int id)
    {
        var page = session.WorkItem(id);
        var body = new StackPanel { Spacing = Ui.Gap };
        Show(id.ToString(CultureInfo.InvariantCulture), body, back: true);
        await page.OpenAsync();
        var read = page.Read.Value ?? throw new InvalidOperationException($"Work item {id} was not read.");
        var description = read.Details.Description;
        body.Children.AddRange(
        [
            Ui.Text($"{page.TypeName} · {page.Shown?.State}", "FontSize.Small", "Text.Secondary"),
            Ui.Heading(page.Shown?.Title ?? ""),
        ]);
        if (description.PlainText.Length > 0 || description.Markdown.Length > 0)
        {
            body.Children.Add(Ui.Card(description.IsPlain ? Ui.Text(description.PlainText) : new MarkdownView { Markdown = description.Markdown, Images = session.Images }));
        }
        Trial.Shown(Trial.Checks(_start));
    }

    private void ShowSamples()
    {
        var checks = Trial.Checks(_start);
        Show("Samples", Ui.Column(new MarkdownView { Markdown = Trial.Samples }, Ui.Card(Ui.Text(string.Join('\n', checks), "FontSize.Small", "Text.Secondary"))), back: true);
        Trial.Shown(checks);
    }
}
