using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>What a <see cref="ScrollHandle"/> says beside it.</summary>
internal static class ScrollWords
{
    /// <summary>
    /// In a list with headings: the last one that the top of the screen is at or under. A heading is what a screen reader
    /// takes for one, below the page's own title.
    /// </summary>
    internal static string? Heading(ScrollViewer scroll)
    {
        if (scroll.Content is not Control content)
        {
            return null;
        }

        string? word = null;
        var best = double.NegativeInfinity;
        foreach (var heading in content.GetVisualDescendants().OfType<Control>().Where(c => AutomationProperties.GetHeadingLevel(c) >= 2 && c.IsEffectivelyVisible))
        {
            if (heading.TranslatePoint(default, scroll) is { Y: var top } && top <= heading.Bounds.Height && top > best)
            {
                var text = heading as TextBlock ?? heading.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault();
                (best, word) = (top, text?.Text);
            }
        }

        return word;
    }
}
