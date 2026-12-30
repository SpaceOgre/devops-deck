using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.Phone;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The top of a place: its name, a line under it, the project, the search and Settings, which every place has.</summary>
internal static class PlaceHeader
{
    internal static Control Build(Shell shell, Place place, PlaceLineView line)
    {
        var name = Title(Navigation.NameOf(place));
        AutomationProperties.SetHeadingLevel(name, 1);
        return Around(shell, Words(name, line));
    }

    /// <summary>A place's title: one line, also in the largest text, so that every place begins at the same height.</summary>
    internal static TextBlock Title(string text) => Ui.Text(text, TextSize.Place, bold: true, wrap: false);

    /// <summary>The title and the line under it, where they are in every place.</summary>
    /// <remarks>
    /// Beside the project's button there is less room: both give way in size before they are cut, the line never below the
    /// size it has without Android's font size setting.
    /// </remarks>
    internal static Border Words(Control title, PlaceLineView line) =>
        new() { Child = Host.App.Projects.HasSeveral ? Ui.Column(2, new FitTitle(PhoneType.SmallestTitle) { Child = title }, new FitTitle(Math.Max(0.8, 1 / Math.Max(1, PhoneType.Factor)), () => line.Needed) { Child = line }) : Ui.Column(2, title, line), Padding = new Thickness(Sizes.Edge, Sizes.IconGap, Sizes.Gap, Sizes.Gap) };

    /// <summary>
    /// A title with others behind it. The button over it (<see cref="Choose"/>) says the name to a screen reader, whole:
    /// read here too, it would come twice.
    /// </summary>
    internal static SpokenLine Chosen(string title)
    {
        // A long name gives way in its middle: what tells one from another is often at its end.
        var words = Title(title);
        words.TextTrimming = TextTrimming.PrefixCharacterEllipsis;
        var chevron = Ui.Icon("Icon.ChevronDown");
        DockPanel.SetDock(chevron, Dock.Right);
        return new SpokenLine { HorizontalSpacing = Sizes.Gap, HorizontalAlignment = HorizontalAlignment.Left, Children = { chevron, words } };
    }

    /// <summary>The button behind such a title and its line: a finger needs more height than a title has.</summary>
    internal static Button Choose(string name, Action open)
    {
        var button = Ui.Flat(new Panel(), open, name);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.VerticalAlignment = VerticalAlignment.Stretch;
        AutomationProperties.SetHeadingLevel(button, 1);
        return button;
    }

    /// <param name="shell">The shell.</param>
    /// <param name="words">The title and its line.</param>
    /// <param name="search">The search of the place's own, instead of the one for everything.</param>
    internal static Control Around(Shell shell, Control words, Screen? search = null)
    {
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        top.Children.Add(words);
        var settings = SettingsButton(shell);
        var buttons = Ui.Row(
            0,
            Ui.Flat(Ui.Icon("Icon.Search", Sizes.BarIcon), () => shell.Navigation.Push(search ?? new SearchScreen()), search is null ? "Search" : "Search the wiki"),
            settings);
        if (ProjectSign.Button(shell) is { } project)
        {
            buttons.Children.Insert(0, project);
        }

        buttons.VerticalAlignment = VerticalAlignment.Top;
        buttons.Margin = new Thickness(0, Sizes.SmallGap, Sizes.SmallGap, 0);
        top.Children.Add(buttons.At(column: 1));
        return top;
    }

    // With a dot while a newer version is out. It comes and goes without moving anything.
    private static Button SettingsButton(Shell shell)
    {
        var dot = new Avalonia.Controls.Shapes.Ellipse
        {
            Width = Sizes.Dot,
            Height = Sizes.Dot,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
        }.Token(Avalonia.Controls.Shapes.Shape.FillProperty, "Accent");
        var picture = new Panel { Children = { Ui.Icon("Icon.Settings", Sizes.BarIcon), dot } };
        picture.Width = Sizes.BarIcon + Sizes.Gap;
        picture.Height = Sizes.BarIcon + Sizes.SmallGap;
        var button = Ui.Flat(picture, () => shell.Navigation.Push(new SettingsScreen()), "Settings");
        void Follow()
        {
            var isNew = shell.Updates.State.Offer is not null;
            dot.IsVisible = isNew;
            AutomationProperties.SetName(button, isNew ? "Settings, a new version is out" : "Settings");
        }

        button.AttachedToVisualTree += (_, _) =>
        {
            shell.Updates.Changed += Follow;
            Follow();
        };
        button.DetachedFromVisualTree += (_, _) => shell.Updates.Changed -= Follow;
        Follow();
        return button;
    }
}
