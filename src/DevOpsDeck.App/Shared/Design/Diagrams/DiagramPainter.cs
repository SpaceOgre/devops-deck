using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// Keeps a control's drawing of a diagram right: made when the control is shown, again when the theme changes, and stopped
/// when the control is taken away before it is done.
/// </summary>
internal sealed class DiagramPainter
{
    private readonly Control _owner;
    private readonly Action<Drawn> _show;
    private CancellationTokenSource? _drawing;

    /// <param name="owner">Whose theme decides the colours.</param>
    /// <param name="show">Shows a drawing, or why there is none.</param>
    public DiagramPainter(Control owner, Action<Drawn> show)
    {
        _owner = owner;
        _show = show;
        owner.AttachedToVisualTree += (_, _) => Draw();
        owner.DetachedFromVisualTree += (_, _) => Stop();
        owner.ActualThemeVariantChanged += (_, _) => Draw();
    }

    /// <summary>The diagram's text; null: nothing is drawn.</summary>
    public string? Written
    {
        get;
        set
        {
            field = value;
            Draw();
        }
    }

    private void Stop()
    {
        _drawing?.Cancel();
        _drawing?.Dispose();
        _drawing = null;
    }

    private void Draw()
    {
        Stop();
        if (Written is not { } written || !_owner.IsAttachedToVisualTree())
        {
            return;
        }

        var colours = Colours();
        if (DiagramDrawing.Known(written, colours) is { } known)
        {
            _show(known);
            return;
        }

        var drawing = new CancellationTokenSource();
        _drawing = drawing;
        _ = DrawAsync(written, colours, drawing);
    }

    private async Task DrawAsync(string written, DiagramColours colours, CancellationTokenSource drawing)
    {
        try
        {
            var drawn = await DiagramDrawing.DrawAsync(written, colours, drawing.Token);
            if (ReferenceEquals(_drawing, drawing))
            {
                _show(drawn);
            }
        }
        catch (OperationCanceledException)
        {
            // Taken away, or drawn in another theme meanwhile.
        }
    }

    // The app's colours in the owner's theme, for a drawing on Surface.Panel.
    private DiagramColours Colours()
    {
        return new(Of("Surface.Panel"), Of("Text.Primary"), Of("Text.Secondary"), Of("Text.Muted"), Of("Accent"));

        DiagramColour Of(string token) =>
            _owner.TryFindResource(token, _owner.ActualThemeVariant, out var value) && value is ISolidColorBrush { Color: var colour }
                ? new(colour.R, colour.G, colour.B)
                : throw new InvalidOperationException($"There is no colour {token}.");
    }
}
