using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using DevOpsDeck.App.Shared.About;
using DevOpsDeck.Phone;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The licences the app holds, read from itself and only when they are opened.</summary>
internal static class Licences
{
    internal static IReadOnlyList<LicenceSection> Read() => LicenceText.Of(typeof(Licences).Assembly);

    internal static Control Header(Shell shell, string title, Control? way = null)
    {
        var words = Ui.Text(title, TextSize.Heading, bold: true);
        AutomationProperties.SetHeadingLevel(words, 1);
        var header = Ui.Column(0, Ui.BackButton(shell.Back), Ui.Padded(words));
        if (way is not null)
        {
            header.Children.Add(Ui.Padded(way, 0, Sizes.Gap));
        }

        header.MaxWidth = Sizes.Reading;
        return header;
    }
}

/// <summary>One row for each part: the app's own licence, then the work of others in it.</summary>
internal sealed class LicencesView : ScreenView
{
    internal LicencesView(Shell shell)
    {
        Children.Add(Licences.Header(shell, AboutWords.Licences));
        var rows = new StackPanel { MaxWidth = Sizes.Reading };
        foreach (var section in Licences.Read())
        {
            var under = section switch
            {
                { Title: AboutWords.Name } => "MIT licence",
                { Packages: [var only] } => only,
                { Packages.Count: > 1 } => $"{section.Packages.Count} packages",
                _ => null,
            };
            var title = section.Title;
            rows.Children.Add(Ui.Setting(
                title, under, Ui.Icon("Icon.ChevronRight", Sizes.SmallIcon, "Text.Muted"), under is null ? title : $"{title}, {under}",
                () => shell.Navigation.Push(new LicenceScreen(title))));
        }

        Children.Add(ScrollHandle.Over(new ScrollViewer { Content = rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }).At(row: 1));
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen is LicencesScreen;
}

/// <summary>One part's packages and texts. Pieces are drawn as far as they are scrolled to: the longest is very long.</summary>
internal sealed class LicenceTextView : ScreenView
{
    private const int Drawn = 6;

    private readonly string _title;
    private readonly StackPanel _body = new() { MaxWidth = Sizes.Reading };
    private int _drawn;

    internal LicenceTextView(Shell shell, string title)
    {
        _title = title;
        // A part that this build does not have (a screen kept over an update) shows its name alone.
        var section = Licences.Read().FirstOrDefault(s => s.Title == title) ?? new LicenceSection(title, [], []);
        var all = string.Join("\n\n", [string.Join('\n', section.Packages), .. section.Texts]).Trim();
        var copy = Ui.Secondary("Copy all of it", () => MainActivity.Current?.Copy(title, all));
        Children.Add(Licences.Header(shell, title, Ui.Wrapped(copy)));
        if (section.Packages.Count > 0)
        {
            _body.Children.Add(Ui.Padded(TextSelection.In(Ui.Text(string.Join('\n', section.Packages))), Sizes.Gap));
        }

        var scroll = new ScrollViewer { Content = _body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        More(section);
        scroll.ScrollChanged += (_, _) =>
        {
            if (_drawn < section.Texts.Count && scroll.Offset.Y + (2 * scroll.Viewport.Height) > scroll.Extent.Height)
            {
                More(section);
            }
        };
        var handle = ScrollHandle.Over(scroll);
        handle.Taken = () =>
        {
            while (_drawn < section.Texts.Count)
            {
                More(section);
            }
        };
        Children.Add(handle.At(row: 1));
    }

    internal override bool ShowsPlaces => false;

    internal override bool IsOf(Screen screen) => screen is LicenceScreen licence && licence.Title == _title;

    private void More(LicenceSection section)
    {
        foreach (var text in section.Texts.Skip(_drawn).Take(Drawn))
        {
            _body.Children.Add(Ui.Padded(TextSelection.In(Ui.Small(text, "Text.Secondary")), Sizes.Gap));
            _drawn++;
        }
    }
}
