using System.Text.RegularExpressions;
using System.Xml.Linq;
using DevOpsDeck.App.Shared.Design.Markdown;
using Mermaider;
using Mermaider.Models;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>
/// Draws a diagram's text: checks it (<see cref="DiagramSource"/>), lets the drawing library place its parts, or places those of
/// a sequence, a flowchart and a git graph itself (<see cref="SequenceLayout"/>, <see cref="FlowLayout"/>, <see cref="GitLayout"/>), and reads the result into shapes (<see cref="DiagramSvg"/>). One at a time and off the UI thread, within fixed limits. Nothing is read
/// from a host or a file, nothing is stored on disk and nothing is logged.
/// </summary>
internal static class DiagramDrawing
{
    private const int MaxSide = 12_000;
    private const int MaxShapes = 12_000;
    private const int MaxKept = 60;
    private const string Misplaced = "The app would draw a part of it in the wrong place.";

    private static readonly ResourceLimits _limits = ResourceLimits.Default with
    {
        MaxElements = 250,
        MaxNodesAfterLayout = 1_500,
        MaxOutputLength = 1_500_000,
        MaxRecursionDepth = 16,
    };

    // A phone is several times slower: what the desktop draws, it draws too.
    private static readonly TimeSpan _deadline = TimeSpan.FromSeconds(OperatingSystem.IsAndroid() ? 5 : 2);

    // One at a time, so a page full of diagrams takes one processor at most.
    private static readonly SemaphoreSlim _turn = new(1);

    private static readonly Lock _gate = new();
    private static readonly Dictionary<(string Text, DiagramColours Colours), Drawn> _kept = [];
    private static readonly Queue<(string Text, DiagramColours Colours)> _order = [];

    // What took too long, or failed in a way nobody foresaw, once: the second time it stays.
    private static readonly HashSet<(string Text, DiagramColours Colours)> _failed = [];

    /// <summary>Completes once no diagram is being drawn: <c>--screenshot</c> and tests wait for it.</summary>
    public static Task WhenIdleAsync() => MarkdownImageLoads.WhenIdleAsync();

    /// <summary>The drawing made before for this text and these colours, or why there is none; null when it was not tried.</summary>
    public static Drawn? Known(string text, DiagramColours colours)
    {
        lock (_gate)
        {
            return _kept.GetValueOrDefault((text, colours));
        }
    }

    /// <summary>Draws <paramref name="text"/>, or says why not. Ends early, and keeps nothing, when cancelled.</summary>
    public static Task<Drawn> DrawAsync(string text, DiagramColours colours, CancellationToken cancellationToken) =>
        MarkdownImageLoads.TrackAsync(() => Task.Run(() => DrawInTurnAsync(text, colours, cancellationToken), cancellationToken));

    // On the thread pool from the wait on: the turn is given back whatever the UI thread does.
    private static async Task<Drawn> DrawInTurnAsync(string text, DiagramColours colours, CancellationToken cancellationToken)
    {
        await _turn.WaitAsync(cancellationToken);
        try
        {
            if (Known(text, colours) is { } known)
            {
                return known;
            }

            var drawn = await DrawAsync(text, colours, _deadline, cancellationToken);
            lock (_gate)
            {
                if (!drawn.IsKept && !_failed.Remove((text, colours)))
                {
                    if (_failed.Count >= MaxKept)
                    {
                        _failed.Clear();
                    }

                    _failed.Add((text, colours));
                    return drawn;
                }

                if (_kept.TryAdd((text, colours), drawn))
                {
                    _order.Enqueue((text, colours));
                }

                if (_order.Count > MaxKept)
                {
                    _kept.Remove(_order.Dequeue());
                }
            }

            return drawn;
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>Draws <paramref name="text"/> on this thread, or says why not.</summary>
    internal static async Task<Drawn> DrawAsync(string text, DiagramColours colours, TimeSpan deadline, CancellationToken cancellationToken)
    {
        try
        {
            var source = DiagramSource.Read(text);
            return Read(source, await PlaceAsync(source, colours, deadline, cancellationToken), colours);
        }
        catch (DiagramNotDrawnException e)
        {
            return new Drawn.NotMade(e.Message, ByTheText: e.InnerException is not RegexMatchTimeoutException);
        }
        catch (MermaidResourceLimitException)
        {
            return new Drawn.NotMade("It is too large to draw.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new Drawn.NotMade("It takes too long to draw.", ByTheText: false);
        }
        catch (MermaidParseException e)
        {
            return new Drawn.NotMade(e.Line is { } ? "The app cannot read a line of it." : "The app cannot read it.");
        }
#pragma warning disable CA1031 // The text is anyone's: whatever goes wrong with it, it shows as text.
        catch (Exception e) when (e is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return new Drawn.NotMade("The app cannot draw it.", ByTheText: false);
        }
    }

    /// <summary>The shapes of a drawing, when they say what the text says.</summary>
    internal static Drawn Read(DiagramSource source, XElement drawing, DiagramColours colours)
    {
        var (width, height, shapes) = DiagramSvg.Read(drawing, colours);
        return width > MaxSide || height > MaxSide || shapes.Count > MaxShapes ? new Drawn.NotMade("It is too large to draw.")
            : shapes.Count == 0 || !source.Facts.AreIn(DiagramFacts.Of(drawing)) ? new Drawn.NotMade("The app would leave out a part of it.")
            : !DiagramLegible.IsAll(shapes) || DiagramPlaces.Of(shapes, source.AxisFormat) is not { } places ? new Drawn.NotMade("The app would draw parts of it on each other.")
            : !source.Places.AreIn(places) ? new Drawn.NotMade(Misplaced)
            : new Drawn.Made(new DiagramPicture(source.Kind, source.Title, source.Lacks, width, height, [.. shapes.Select(s => s.Shape)]) { Start = DiagramPlaces.StartOf(shapes) });
    }

    /// <summary>What the drawing library makes of a text that was read, with its sizes put right, or what the app does itself.</summary>
    internal static async Task<XElement> PlaceAsync(DiagramSource source, DiagramColours colours, TimeSpan deadline, CancellationToken cancellationToken)
    {
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            limit.CancelAfter(deadline);
            if (source.Draw(colours, limit.Token) is { } own)
            {
                return own;
            }
        }

        var drawing = await PlaceByLibraryAsync(source.Text, source.Kind, colours, deadline, cancellationToken);
        DiagramRepairs.All(drawing, source.AxisFormat);
        return drawing;
    }

    /// <summary>What the drawing library makes of a text, as it is.</summary>
    internal static async Task<XElement> PlaceByLibraryAsync(string text, string kind, DiagramColours colours, TimeSpan deadline, CancellationToken cancellationToken)
    {
        using var svg = new MemoryStream();
        await MermaidRenderer.RenderSvgAsync(text, svg, OptionsFor(DiagramStatements.All.First(s => s.Name == kind).Type, colours, deadline), cancellationToken);
        svg.Position = 0;
        return DiagramSvg.Load(svg);
    }

    private static RenderOptions OptionsFor(DiagramTypes type, DiagramColours colours, TimeSpan deadline) => new()
    {
        Bg = Hex(colours.Background),
        Fg = Hex(colours.Text),
        Muted = Hex(colours.Muted),
        Line = Hex(colours.Line),
        Accent = Hex(colours.Accent),
        Default = Hex(colours.Line),
        Gradient = false,
        Elevation = 0,
        AllowedDiagrams = type,
        Limits = _limits with { RenderDeadline = deadline },
        SanitizeMode = SanitizeMode.Block,

        // The colours a text sets itself are left out, so what is written on them can always be read.
        Strict = new StrictStylingOptions { AllowedClasses = [], Mode = StrictStylingMode.Strip },
    };

    private static string Hex(DiagramColour colour) => $"#{colour.R:x2}{colour.G:x2}{colour.B:x2}";
}

/// <summary>A diagram's drawing, or in a few words why there is none.</summary>
internal closed record Drawn
{
    public DiagramPicture? Picture => this is Made made ? made.Drawing : null;

    public string? WhyNot => this is NotMade not ? not.Why : null;

    /// <summary>Whether the text alone decides it. A busy moment does not: it is tried once more the next time it is shown.</summary>
    public bool IsKept => this is not NotMade { ByTheText: false };

    public sealed record Made(DiagramPicture Drawing) : Drawn;

    public sealed record NotMade(string Why, bool ByTheText = true) : Drawn;
}
