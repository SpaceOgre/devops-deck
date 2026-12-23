using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Threading;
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
    private readonly TextBox _box = Ui.Field("Search");
    private readonly Button _clear;
    private readonly StackPanel _rows = new() { MaxWidth = Sizes.Reading };

    internal SearchView(Shell shell, PhoneSession session)
    {
        _shell = shell;
        _session = session;
        _page = session.Search();
        _box.PlaceholderText = "Search";
        _box.IsUndoEnabled = false;
        _box.Text = _page.Text;
        TextInputOptions.SetContentType(_box, TextInputContentType.Search);
        TextInputOptions.SetReturnKeyType(_box, TextInputReturnKeyType.Search);
        TextInputOptions.SetIsSensitive(_box, true);
        TextInputOptions.SetShowSuggestions(_box, false);
        TextInputOptions.SetAutoCapitalization(_box, false);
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
        Children.Add(header);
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
        List<Control> parts = [];
        if (_page.Text.Length == 0)
        {
            parts.Add(Part("hint", [], () => Line("A number goes straight to it: 4120 or !4821.")));
        }

        parts.AddRange(_page.Straight.Select(s => Part($"straight {s.Words}", [], () => Ui.ListRow(
            Ui.Icon("Icon.ChevronRight", colour: "Text.Accent"), Ui.Text(s.Words, colour: "Text.Accent"), null, s.Words, () => _shell.Navigation.Push(s.Opens)))));
        if (_page.OnThisPhone is { Count: > 0 } held)
        {
            parts.Add(Part("held", [held.Count], () => Ui.Section("On this phone", held.Count < SearchPage.MaxHeld ? Ui.Count(held.Count) : $"the first {Ui.Count(held.Count)}")));
            parts.AddRange(held.Select(h => Part($"held {h.Opens}", [h], () => h.PullRequest is { } pr
                ? ItemRows.PullRequest(_shell, _session, pr, withAuthor: true)
                : ItemRows.WorkItem(_shell, h.WorkItem!))));
        }

        if (_page.CanAsk)
        {
            parts.AddRange(InAzureDevOps());
        }

        Fill(_rows, parts);
    }

    private IEnumerable<Control> InAzureDevOps()
    {
        var found = _page.Found;
        yield return Part("asked", [], () => Ui.Section("In Azure DevOps"));
        if (found.Trouble is { } trouble && !found.IsReading)
        {
            yield return Part("trouble", [trouble], () => TroubleBanner(trouble, trouble.Kind == TroubleKind.MissingScope ? "What is on this phone is still found." : null));
        }

        if (found.IsReading)
        {
            yield return Part("reading", [found.IsSlow], () => Line(found.IsSlow ? "Azure DevOps is slow to answer, still searching" : "Searching"));
        }

        foreach (var row in found.Value?.Rows ?? [])
        {
            yield return Part($"found {row.Id}", [row], () => ItemRows.WorkItem(_shell, row));
        }

        if (found.IsReading)
        {
            yield break;
        }

        if (found.Value?.Words is { } words)
        {
            yield return Part("words", [words], () => Line(words));
        }

        if (found.Value is null)
        {
            yield return Part("ask", [], () => Ask("Search work items in Azure DevOps", Ask));
        }
        else if (found.Value.HasMore)
        {
            yield return Part("more", [], () => Ask("Show more", () => _ = _page.AskMoreAsync()));
        }
    }

    private static Border Ask(string words, Action ask) => Ui.Padded(Ui.Secondary(words, ask, icon: "Icon.Search"), Sizes.IconGap, Sizes.IconGap);
}
