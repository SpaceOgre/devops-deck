using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Threading;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Search;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>
/// The search: what is on this phone while the person types, and Azure DevOps when they ask for it. What they type is in
/// the page's memory only, and the keyboard is asked to learn nothing from it.
/// </summary>
internal sealed class SearchView : ScreenView
{
    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly SearchPage _page;
    private readonly TextBox _box = Ui.Quiet(Ui.Field("Search"));
    private readonly Button _clear;
    private readonly Border _tabs = new();
    private readonly StackPanel _rows = new() { MaxWidth = Sizes.Reading };

    internal SearchView(Shell shell, PhoneSession session)
    {
        _shell = shell;
        _session = session;
        _page = session.Search();
        _box.PlaceholderText = "Search";
        _box.Text = _page.Text;
        _box.TextChanged += (_, _) => _page.Type(_box.Text ?? string.Empty);
        _box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Enter();
            }
        };
        _clear = Ui.Flat(Ui.Icon("Icon.Close", Sizes.BarIcon), () =>
        {
            _box.Text = string.Empty;
            _box.Focus();
        }, "Clear");

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(Sizes.SmallGap, Sizes.Gap) };
        header.Children.Add(Ui.Flat(Ui.Icon("Icon.Back", Sizes.BarIcon, "Text.Primary"), () => shell.Navigation.Back(), "Back"));
        header.Children.Add(_box.At(column: 1));
        header.Children.Add(_clear.At(column: 2));
        Children.Add(Ui.Column(0, header, _tabs));
        Children.Add(new ScrollViewer { Content = _rows, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }.At(row: 1));
        _page.Changed += Draw;
        Draw();
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen is SearchScreen;

    // Back from an item it found: the results are looked at, not the keyboard.
    internal override void Opened()
    {
        if (_page.Text.Length == 0)
        {
            Dispatcher.UIThread.Post(() => _box.Focus(), DispatcherPriority.Background);
        }
    }

    internal override void Closed() => _page.Changed -= Draw;

    private void Enter()
    {
        if (_page.Enter() is { } screen)
        {
            _shell.Navigation.Push(screen);
        }
        else
        {
            Ask();
        }
    }

    // The keyboard goes away: it would cover what is found.
    private void Ask()
    {
        TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
        _ = _page.AskAsync();
    }

    private void Draw()
    {
        _clear.IsVisible = _page.Text.Length > 0;
        var isCode = _page.Tab == SearchTab.Code;
        var code = _page.FoundCode.Value is { Total: > 0 and var total } ? $"Code {Ui.Count(total)}" : "Code";
        _tabs.Child = Part("tabs", [isCode, code], () => Ui.Tabs(["Work items", code], isCode ? 1 : 0, i => _page.Show(i == 0 ? SearchTab.WorkItems : SearchTab.Code)));
        List<Control> parts = [];
        if (_page.Text.Length == 0)
        {
            var hint = isCode ? "Searches the code of every repository in the project, when you press Enter." : "A number goes straight to it: 4120 or !4821.";
            parts.Add(Part("hint", [hint], () => Line(hint)));
        }

        parts.AddRange((isCode ? [] : _page.Straight).Select(s => Part($"straight {s.Words}", [], () => Ui.ListRow(
            Ui.Icon("Icon.ChevronRight", colour: "Text.Accent"), Ui.Text(s.Words, colour: "Text.Accent"), null, s.Words, () => _shell.Navigation.Push(s.Opens)))));
        if (!isCode && _page.OnThisPhone is { Count: > 0 } held)
        {
            parts.Add(Part("held", [held.Count], () => Ui.Section("On this phone", held.Count < SearchPage.MaxHeld ? Ui.Count(held.Count) : $"the first {Ui.Count(held.Count)}")));
            parts.AddRange(held.Select(h => Part($"held {h.Opens}", [h], () => h.PullRequest is { } pr
                ? ItemRows.PullRequest(_shell, _session, pr, withAuthor: true)
                : ItemRows.WorkItem(_shell, h.WorkItem!))));
        }

        if (_page.CanAsk)
        {
            parts.AddRange(isCode ? InCode() : InAzureDevOps());
        }

        Fill(_rows, parts);
    }

    private IEnumerable<Control> InAzureDevOps() => Asked(_page.Found, "What is on this phone is still found.", "Search work items in Azure DevOps",
        found => found.Rows.Select(row => Part($"found {row.Id}", [row], () => ItemRows.WorkItem(_shell, row))), found => (found.Words, found.HasMore));

    private IEnumerable<Control> InCode() => Asked(_page.FoundCode, "Work items can still be searched.", "Search code in Azure DevOps",
        found => found.Files.Select((hit, i) => Part($"code {i}", [hit], () => Hit(hit))), found => (found.Words, found.HasMore));

    // What was asked of Azure DevOps, the same for both tabs.
    private IEnumerable<Control> Asked<T>(Load<T> found, string still, string ask, Func<T, IEnumerable<Control>> rows, Func<T, (string? Words, bool HasMore)> end)
        where T : class
    {
        var tab = _page.Tab;
        yield return Part("asked", [], () => Ui.Section("In Azure DevOps"));
        if (found.Trouble is { } trouble && !found.IsReading)
        {
            yield return Part("trouble", [trouble], () => TroubleBanner(trouble, trouble.Kind is TroubleKind.MissingScope or TroubleKind.CannotBeRead ? still : null));
        }

        if (found.IsReading)
        {
            yield return Part("reading", [found.IsSlow], () => Line(found.IsSlow ? "Azure DevOps is slow to answer, still searching" : "Searching"));
        }

        foreach (var row in found.Value is null ? [] : rows(found.Value))
        {
            yield return row;
        }

        if (found.IsReading)
        {
            yield break;
        }

        var (words, hasMore) = found.Value is null ? default : end(found.Value);
        if (words is not null)
        {
            yield return Part("words", [words], () => Line(words));
        }

        if (found.Value is null)
        {
            yield return Part("ask", [tab], () => Ask(ask, Ask));
        }
        else if (hasMore)
        {
            yield return Part("more", [], () => Ask("Show more", () => _ = _page.AskMoreAsync()));
        }
    }

    private Control Hit(CodeHit hit)
    {
        var type = FileType.Of(hit.Name);
        var under = Ui.Column(Sizes.SmallGap, Ui.Small(hit.Where));
        if (hit.Code is { } code)
        {
            var line = Ui.Text(string.Empty, TextSize.Small, "Text.Secondary", wrap: false).Token(TextBlock.FontFamilyProperty, "Font.Mono");
            line.Inlines!.Add(new Run($"{hit.Line}  "));
            var at = 0;
            foreach (var word in hit.Words)
            {
                line.Inlines.Add(new Run(code[at..word.Start]));
                line.Inlines.Add(CodeList.Found(new Run(code.Substring(word.Start, word.Length)), isCurrent: false));
                at = word.Start + word.Length;
            }

            line.Inlines.Add(new Run(code[at..]));
            under.Children.Add(line);
        }

        Action? open = hit.Opens is { } screen ? () => _shell.Navigation.Push(screen) : hit.Web is { } web ? () => _shell.OpenInBrowser(web) : null;
        return Ui.ListRow(Ui.Icon(type.Icon, colour: type.Token), Ui.Text(hit.Name), under,
            $"{hit.Name}, {hit.Where}{(hit.Line is null ? null : $", line {hit.Line}: {hit.Code}")}{(hit.Opens is null && hit.Web is not null ? ", opens in the browser" : null)}", open);
    }

    private static Border Ask(string words, Action ask) => Ui.Padded(Ui.Secondary(words, ask, icon: "Icon.Search"), Sizes.IconGap, Sizes.IconGap);
}
