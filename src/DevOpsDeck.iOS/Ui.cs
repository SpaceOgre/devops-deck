using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.PhoneUi;

/// <summary>The few pieces the trial's screens are made of, with the design's colours.</summary>
internal static class Ui
{
    /// <summary>From the screen's side to the content.</summary>
    internal const double Edge = 16;

    internal const double Gap = 8;

    /// <summary>The least a finger hits, in Apple's points.</summary>
    internal const double Touch = 44;

    internal static T Token<T>(this T target, AvaloniaProperty property, string key)
        where T : Control
    {
        target.Bind(property, target.GetResourceObservable(key));
        return target;
    }

    internal static TextBlock Text(string text, string size = "FontSize.Base", string colour = "Text.Primary", bool bold = false) =>
        new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal }
            .Token(TextBlock.FontSizeProperty, size).Token(TextBlock.ForegroundProperty, colour);

    internal static TextBlock Heading(string text) => Text(text, "FontSize.Large", bold: true);

    internal static StackPanel Column(params Control[] children)
    {
        var column = new StackPanel { Spacing = Gap };
        column.Children.AddRange(children);
        return column;
    }

    internal static Border Card(Control content) =>
        new Border { Child = content, CornerRadius = new CornerRadius(Gap), BorderThickness = new Thickness(1), Padding = new Thickness(Edge, Gap) }
            .Token(Border.BackgroundProperty, "Surface.Raised").Token(Border.BorderBrushProperty, "Border.Default");

    /// <summary>A row: a dot in the status's colour, its title and a line under it; with an action it is a button.</summary>
    internal static Control Row(string title, string under, StatusKind status, Action? tapped = null)
    {
        var dot = new Border { Width = Gap, Height = Gap, CornerRadius = new CornerRadius(Gap), Margin = new Thickness(0, 0, Gap, 0), VerticalAlignment = VerticalAlignment.Center }
            .Token(Border.BackgroundProperty, $"Status.{status}.Foreground");
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var words = Column(Text(title), Text(under, "FontSize.Small", "Text.Secondary"));
        words.Spacing = 0;
        Grid.SetColumn(words, 1);
        row.Children.AddRange([dot, words]);
        var card = Card(row);
        if (tapped is null)
        {
            return card;
        }

        var button = new Button { Content = card, Padding = default, Background = Brushes.Transparent, MinHeight = Touch, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        button.Click += (_, _) => tapped();
        return button;
    }
}
