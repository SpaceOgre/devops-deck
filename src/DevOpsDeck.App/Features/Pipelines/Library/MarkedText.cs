using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace DevOpsDeck.App.Features.Pipelines.Library;

/// <summary>
/// A text that can be selected, with the places the filter found in it (<see cref="Content"/>): on the find colour,
/// bold and underlined, so the colour does not say it alone.
/// </summary>
public sealed class MarkedText : SelectableTextBlock
{
    public static readonly StyledProperty<MarkedTextContent?> ContentProperty =
        AvaloniaProperty.Register<MarkedText, MarkedTextContent?>(nameof(Content));

    public MarkedTextContent? Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ContentProperty)
        {
            Fill();
        }
    }

    // The table's rows are used again for other variables as it scrolls: what was selected is not the next one's.
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        ClearSelection();
    }

    private void Fill()
    {
        ClearSelection();
        Inlines?.Clear();
        if (Content is not { Marks.Count: > 0 } content)
        {
            Text = Content?.Text;
            return;
        }

        Text = null;
        var inlines = Inlines ??= [];
        var at = 0;
        foreach (var mark in content.Marks)
        {
            if (mark.Start > at)
            {
                inlines.Add(new Run(content.Text[at..mark.Start]));
            }

            at = mark.Start + mark.Length;
            var found = new Run(content.Text[mark.Start..at]) { FontWeight = FontWeight.Bold };
            found.Bind(TextElement.BackgroundProperty, this.GetResourceObservable("Diff.Find.Match"));
            var line = new TextDecoration { Location = TextDecorationLocation.Underline };
            line.Bind(TextDecoration.StrokeProperty, this.GetResourceObservable("Diff.Find.Match.Border"));
            found.TextDecorations = [line];
            inlines.Add(found);
        }

        if (at < content.Text.Length)
        {
            inlines.Add(new Run(content.Text[at..]));
        }
    }
}
