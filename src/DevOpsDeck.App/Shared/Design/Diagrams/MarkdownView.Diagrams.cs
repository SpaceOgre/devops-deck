using System.Windows.Input;
using Avalonia;
using DevOpsDeck.App.Shared.Design.Diagrams;
using DevOpsDeck.App.Shared.Design.Markdown;
using MarkView.Avalonia;
using MarkView.Avalonia.Extensions;
using MarkView.Avalonia.Rendering;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>The part that draws Mermaid diagrams. The phone app has a <see cref="DiagramView"/> of its own.</summary>
public partial class MarkdownView
{
    public static readonly StyledProperty<string?> WebAddressProperty = AvaloniaProperty.Register<MarkdownView, string?>(nameof(WebAddress));

    /// <summary>The text's own page on the web, for a diagram's Open in browser; none: it has no such button.</summary>
    public string? WebAddress
    {
        get => GetValue(WebAddressProperty);
        set => SetValue(WebAddressProperty, value);
    }

    partial void AddDiagrams(MarkdownViewer viewer) => viewer.Extensions.Add(new DiagramsExtension(this));

    internal ICommand? BrowserCommand => LinkBrowserCommand ?? LinkCommand;

    private sealed class DiagramsExtension(MarkdownView view) : IMarkViewExtension
    {
        // First, or the renderer of every other code block would take it.
        public void Register(AvaloniaRenderer renderer) => renderer.ObjectRenderers.Insert(0, new DiagramRenderer(view));
    }

    private sealed class DiagramRenderer(MarkdownView view) : AvaloniaObjectRenderer<DiagramBlock>
    {
        protected override void Write(AvaloniaRenderer renderer, DiagramBlock obj)
        {
            var written = obj.Written;
            var diagram = new DiagramView(written, view);
            MarkdownSelection.SetCopyText(diagram, written);
            renderer.WriteBlock(diagram);
        }
    }
}
