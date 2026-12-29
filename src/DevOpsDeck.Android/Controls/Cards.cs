using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone.Team;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>A framed list with a row for each environment, and the environments' badges.</summary>
internal static class Cards
{
    /// <summary>The most of a row's width that badges beside its words take; longer names go over the words.</summary>
    private const double MostBeside = 96;

    /// <summary>An environment's name in its colour. A colour without a badge of its own is a dot before the name.</summary>
    internal static Control Environment(EnvironmentName environment)
    {
        var isOwn = environment.Tone is BadgeTone.Orange or BadgeTone.Green or BadgeTone.Teal or BadgeTone.Slate;
        var key = isOwn ? $"Environment.{environment.Tone}" : "Status.Neutral";
        Control name = Ui.Text(environment.Name, TextSize.Small, $"{key}.Foreground");
        if (Dot(environment) is { } dot)
        {
            var words = new DockPanel { HorizontalSpacing = Sizes.SmallGap };
            DockPanel.SetDock(dot, Dock.Left);
            words.Children.Add(dot);
            words.Children.Add(name);
            name = words;
        }

        return new Border
        {
            Child = name,
            CornerRadius = new CornerRadius(Sizes.SmallRadius),
            Padding = new Thickness(Sizes.Gap, 2),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        }.Token(Border.BackgroundProperty, $"{key}.Background");
    }

    /// <summary>The width of the badges of <paramref name="environments"/> beside each other or over the words of a row.</summary>
    internal static double BadgeWidth(IEnumerable<EnvironmentName> environments) => environments
        .Select(e => Math.Ceiling(Ui.SmallWidth(e.Name)) + (2 * Sizes.Gap) + (HasDot(e) ? Sizes.Dot + Sizes.SmallGap : 0) + 1)
        .DefaultIfEmpty()
        .Max();

    internal static bool AreBeside(double badgeWidth) => badgeWidth <= MostBeside;

    /// <summary>The frame around <paramref name="rows"/>.</summary>
    internal static Control Of(IReadOnlyList<Control> rows)
    {
        var column = new StackPanel();
        column.Children.AddRange(rows);
        return new Border
        {
            Child = column,
            Margin = new Thickness(Sizes.Edge, Sizes.Gap),
            CornerRadius = new CornerRadius(Sizes.Radius),
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
        }.Token(Border.BorderBrushProperty, "Border.Default").Token(Border.BackgroundProperty, "Surface.Raised");
    }

    /// <summary>One environment in a card: its badge, what is said of it, and its icon at the right.</summary>
    /// <param name="environment">The environment.</param>
    /// <param name="badgeWidth">The width of the widest badge of the card.</param>
    /// <param name="words">What is said.</param>
    /// <param name="status">The icon; null: a dash.</param>
    /// <param name="spoken">All of it for a screen reader.</param>
    /// <param name="isFirst">No line over it.</param>
    /// <param name="tap">What a tap does, or null.</param>
    /// <param name="menu">A button of its own at the end of the row, or null.</param>
    internal static Control Row(EnvironmentName environment, double badgeWidth, Control words, StatusKind? status, string spoken, bool isFirst, Action? tap, Control? menu = null)
    {
        var badge = Environment(environment);
        var grid = new Grid { ColumnSpacing = Sizes.IconGap };
        if (AreBeside(badgeWidth))
        {
            grid.ColumnDefinitions = [new ColumnDefinition(badgeWidth, GridUnitType.Pixel), new ColumnDefinition(1, GridUnitType.Star), new ColumnDefinition(GridLength.Auto)];
            grid.Children.Add(badge);
            grid.Children.Add(words.At(column: 1));
            grid.Children.Add(Sign(status).At(column: 2));
        }
        else
        {
            grid.ColumnDefinitions = [new ColumnDefinition(1, GridUnitType.Star), new ColumnDefinition(GridLength.Auto)];
            grid.Children.Add(Ui.Column(Sizes.SmallGap, badge, words));
            grid.Children.Add(Sign(status).At(column: 1));
        }

        var line = new Border
        {
            Child = grid,
            Padding = new Thickness(Sizes.IconGap),
            MinHeight = Sizes.Touch,
            BorderThickness = new Thickness(0, isFirst || menu is not null ? 0 : 1, 0, 0),
        }.Token(Border.BorderBrushProperty, "Border.Default");
        if (menu is not null)
        {
            // Beside what the row's own tap does, never in it.
            menu.VerticalAlignment = VerticalAlignment.Top;
            var both = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            both.Children.Add(Tapped(line, spoken, tap));
            both.Children.Add(menu.At(column: 1));
            return new Border { Child = both, BorderThickness = new Thickness(0, isFirst ? 0 : 1, 0, 0) }.Token(Border.BorderBrushProperty, "Border.Default");
        }

        return Tapped(line, spoken, tap);
    }

    private static Control Tapped(Border line, string spoken, Action? tap)
    {
        if (tap is null)
        {
            return line.Named(spoken);
        }

        var button = Ui.Flat(line, tap, spoken);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Padding = default;
        button.CornerRadius = default;
        return button;
    }

    /// <summary>A status, or a dash where nothing is or was; <paramref name="word"/> in its place when there is one.</summary>
    internal static Control Sign(StatusKind? status, string? word = null)
    {
        if (word is not null)
        {
            var said = Ui.Small(word);
            said.VerticalAlignment = VerticalAlignment.Top;
            return said;
        }

        if (status is { } known)
        {
            var icon = Ui.StatusIcon(known);
            icon.VerticalAlignment = VerticalAlignment.Top;
            return icon;
        }

        var dash = Ui.Text("–", colour: "Text.Muted", wrap: false);
        dash.MinWidth = Sizes.Icon;
        dash.TextAlignment = TextAlignment.Center;
        dash.VerticalAlignment = VerticalAlignment.Top;
        return dash;
    }

    private static bool HasDot(EnvironmentName environment) =>
        environment is { Colour: not null, Tone: not (BadgeTone.Orange or BadgeTone.Green or BadgeTone.Teal or BadgeTone.Slate) };

    private static Border? Dot(EnvironmentName environment) => HasDot(environment) && Color.TryParse(environment.Colour!.ToString(), out var colour)
        ? new Border
        {
            Width = Sizes.Dot,
            Height = Sizes.Dot,
            CornerRadius = new CornerRadius(Sizes.Dot / 2),
            Background = new SolidColorBrush(colour),
            VerticalAlignment = VerticalAlignment.Center,
        }
        : null;
}
