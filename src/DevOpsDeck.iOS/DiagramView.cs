using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.PhoneUi;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// The trial's own in place of the desktop's: a Mermaid diagram in a text, drawn as wide as the page at most, or its text
/// with the reason. Opening it large is for the real app.
/// </summary>
internal sealed class DiagramView : Decorator
{
    // The typeface the room for words was reckoned with: a wider one would write over the lines.
    private static readonly FontFamily _font = new("avares://Avalonia.Fonts.Inter/Assets#Inter, $Default");

    public DiagramView(string written, MarkdownView host)
    {
        _ = host;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        Child = Ui.Text("Drawing the diagram…", colour: "Text.Secondary");
        var painter = new DiagramPainter(this, Show);
        painter.Written = written;

        void Show(Drawn drawn) => Child = drawn.Picture is { } picture
            ? new DiagramCanvas { Picture = picture, Font = _font, MonoFont = new FontFamily("Menlo"), HorizontalAlignment = HorizontalAlignment.Center }
            : Ui.Text($"{drawn.WhyNot}\n\n{written}", colour: "Text.Secondary");
    }
}
