using Avalonia.Controls;
using Markdig.Extensions.Tables;
using MarkView.Avalonia.Extensions;
using MarkView.Avalonia.Rendering;
using MarkView.Avalonia.Rendering.Blocks;

namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>
/// MarkView lays a table out as a grid of equal star columns, so a wide table (a dependency update list) squeezes
/// into the pane and breaks words letter by letter. This keeps MarkView's own table renderer (its selection and
/// link focus stay intact), weights each column by its longest cell, clamped to 10..40 characters, so wide
/// columns take the room and short ones (versions, "major") stay narrow, and keeps each column at least as wide as
/// its longest word (<see cref="TableWidths"/>). A table that then does not fit moves sideways in itself.
/// </summary>
internal sealed class WeightedTablesExtension : IMarkViewExtension
{
    public void Register(AvaloniaRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        renderer.ReplaceOrAdd<TableRenderer>(new WeightedTableRenderer());
    }
}

internal sealed class WeightedTableRenderer : AvaloniaObjectRenderer<Table>
{
    // In characters: a short column keeps room for a bold header such as "Change" with its padding, a long one does not starve the others.
    private const int MinWeight = 10;
    private const int MaxWeight = 40;

    private readonly TableRenderer _inner = new();
    private readonly Func<Grid, Control> _frame;

    /// <param name="frame">What holds the drawn table and moves it sideways; null: <see cref="ScrollingTable"/>.</param>
    public WeightedTableRenderer(Func<Grid, Control>? frame = null) => _frame = frame ?? (grid => new ScrollingTable(grid));

    protected override void Write(AvaloniaRenderer renderer, Table obj)
    {
        var longest = new int[obj.ColumnDefinitions.Count];
        foreach (var row in obj.OfType<TableRow>())
        {
            for (var i = 0; i < row.Count && i < longest.Length; i++)
            {
                var hidden = row[i].GetData(InlineHtmlTagPairs.HiddenLength) as int? ?? 0;
                longest[i] = Math.Max(longest[i], row[i].Span.Length - hidden);
            }
        }

        for (var i = 0; i < longest.Length; i++)
        {
            if (obj.ColumnDefinitions[i].Width <= 0)
            {
                obj.ColumnDefinitions[i].Width = Math.Clamp(longest[i], MinWeight, MaxWeight);
            }
        }

        var holder = new StackPanel();
        renderer.Push(holder);
        _inner.Write(renderer, obj);
        renderer.Pop();
        var drawn = holder.Children.FirstOrDefault();
        holder.Children.Clear();
        if (drawn is not null)
        {
            renderer.WriteBlock(drawn is Grid grid ? _frame(grid) : drawn);
        }
    }
}
