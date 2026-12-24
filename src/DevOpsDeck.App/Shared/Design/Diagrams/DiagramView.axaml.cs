using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>What a diagram in a text asks of the window: to show it large, or to copy its text.</summary>
public sealed class DiagramRequestEventArgs(RoutedEvent routedEvent, DiagramRequest request) : RoutedEventArgs(routedEvent)
{
    public DiagramRequest Request { get; } = request;
}

/// <param name="Written">The diagram's text.</param>
/// <param name="Browse">Opens the page it is on in the browser; null without an address.</param>
public sealed record DiagramRequest(string Written, Action? Browse);

/// <summary>
/// A Mermaid diagram in a <see cref="MarkdownView"/>. It is drawn once it comes near the visible part and again when the
/// theme changes (<see cref="DiagramPainter"/>). It never hides a diagram it cannot draw.
/// </summary>
public partial class DiagramView : UserControl
{
    public static readonly RoutedEvent<DiagramRequestEventArgs> OpenRequestedEvent =
        RoutedEvent.Register<DiagramView, DiagramRequestEventArgs>(nameof(OpenRequestedEvent), RoutingStrategies.Bubble);

    public static readonly RoutedEvent<DiagramRequestEventArgs> CopyRequestedEvent =
        RoutedEvent.Register<DiagramView, DiagramRequestEventArgs>(nameof(CopyRequestedEvent), RoutingStrategies.Bubble);

    private readonly string _written;
    private readonly MarkdownView? _host;
    private readonly DiagramPainter _painter;

    public DiagramView()
        : this(string.Empty, null)
    {
    }

    public DiagramView(string written, MarkdownView? host)
    {
        _written = written;
        _host = host;
        InitializeComponent();
        Written.Text = written;
        Browse.IsVisible = MarkdownLinks.ToWeb(host?.WebAddress) is not null;
        Open.Click += (_, _) => RaiseEvent(new DiagramRequestEventArgs(OpenRequestedEvent, Request));
        Copy.Click += (_, _) => RaiseEvent(new DiagramRequestEventArgs(CopyRequestedEvent, Request));
        Browse.Click += (_, _) => OpenInBrowser();
        _painter = new DiagramPainter(this, Show) { Written = written };
    }

    private DiagramRequest Request => new(_written, Browse.IsVisible ? OpenInBrowser : null);

    private void Show(Drawn drawn)
    {
        var kind = drawn.Picture?.Kind ?? DiagramSource.KindOf(_written) ?? "Diagram";
        Canvas.Picture = drawn.Picture;
        Heading.Text = drawn.Picture?.Title;
        Heading.IsVisible = Heading.Text is not null;
        Lacks.Text = drawn.Picture?.Lacks;
        Lacks.IsVisible = Lacks.Text is not null;
        Waiting.IsVisible = false;
        Open.IsVisible = drawn.Picture is not null;
        AsText.IsVisible = drawn.Picture is null;
        Why.Text = $"{kind} (Mermaid), shown as its text. {drawn.WhyNot}";
        AutomationProperties.SetName(this, NameOf(kind, drawn.Picture?.Title));
        AutomationProperties.SetName(Open, $"{NameOf(kind, drawn.Picture?.Title)}, open it large");
        AutomationProperties.SetHelpText(Open, _written);
    }

    /// <summary>What a screen reader calls a diagram: "Flowchart diagram", "Pie chart: Orders".</summary>
    internal static string NameOf(string kind, string? title) =>
        (kind.Contains("diagram", StringComparison.OrdinalIgnoreCase) || kind.Contains("chart", StringComparison.Ordinal) && kind != "Flowchart" ? kind : $"{kind} diagram") + (title is null ? string.Empty : $": {title}");

    private void OpenInBrowser()
    {
        if (_host is { BrowserCommand: { } command } && MarkdownLinks.ToWeb(_host.WebAddress) is { } address)
        {
            MarkdownView.Run(command, address);
        }
    }
}
