using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Markdig.Syntax;
using MarkView.Avalonia.Extensions;
using MarkView.Avalonia.Rendering;
using MarkView.Avalonia.Rendering.Blocks;
using MarkView.Avalonia.SyntaxHighlighting;

namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>
/// Syntax colours in a <see cref="Controls.MarkdownView"/>'s fenced code blocks. MarkView writes a block plain and
/// asks <see cref="CodeHighlighter"/> for its colours as the block comes near the visible area; the highlighter only
/// reads lines <see cref="PrepareAsync"/> already tokenised off the UI thread, and a line not tokenised yet stays plain
/// (the view renders again once they are, see <see cref="Controls.MarkdownView"/>).
/// </summary>
public static class CodeColours
{
    /// <summary>
    /// The most runs of one colour a block may take to be coloured (<see cref="CodeTokenizer.RunsOf"/>). A block is one
    /// text, and Avalonia lays a text out in time that grows with the square of its runs. Measured in the published app
    /// with dense C# (16 runs a line), showing the block coloured cost the UI thread about 40 ms more at 100 lines
    /// (1,600 runs), 100 ms at 150, 0.35 s at 500 and 6 s at 2,000. A block of comments or plain text takes far fewer
    /// runs, so it is coloured however long it is, up to <see cref="CodeTokenizer.MaxLines"/>.
    /// </summary>
    public const int MaxRuns = 1_600;

    private static readonly PendingWork _pending = new();

    /// <summary>How many tokenising jobs are running (<c>--screenshot</c> waits for none).</summary>
    public static int Pending => _pending.Count;

    /// <summary>Completes once no tokenising job is running.</summary>
    public static Task WhenIdleAsync() => _pending.WhenIdleAsync();

    /// <summary>Whether <paramref name="markdown"/> may hold a fenced code block, so a job is worth starting.</summary>
    public static bool MayHaveCode(string? markdown) =>
        markdown is not null && (markdown.Contains("```", StringComparison.Ordinal) || markdown.Contains("~~~", StringComparison.Ordinal));

    /// <summary>
    /// Tokenises, off the UI thread, every fenced code block of <paramref name="markdown"/> (the text as MarkView renders
    /// it) in a known language and within the caps (<see cref="CodeTokenizer.MaxLines"/>, <see cref="CodeTokenizer.MaxChars"/>,
    /// <see cref="MaxRuns"/>).
    /// </summary>
    /// <returns>How many blocks can be coloured.</returns>
    public static Task<int> PrepareAsync(string markdown, CodeTokenizer tokenizer, CancellationToken cancellationToken) =>
        _pending.TrackAsync(() => Task.Run(() => Prepare(markdown, tokenizer, cancellationToken), cancellationToken));

    /// <summary>The lines of a code block as MarkView passes them to the highlighter.</summary>
    internal static List<string> LinesOf(CodeBlock block)
    {
        var lines = new List<string>(block.Lines.Count);
        for (var i = 0; i < block.Lines.Count; i++)
        {
            lines.Add(block.Lines.Lines[i].Slice.ToString());
        }

        return lines;
    }

    private static int Prepare(string markdown, CodeTokenizer tokenizer, CancellationToken cancellationToken)
    {
        var document = Markdig.Markdown.Parse(markdown, MarkdownText.Pipeline);
        var colourable = 0;
        foreach (var block in document.Descendants<FencedCodeBlock>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (CodeLanguages.IdOf(block.Info) is not { } language)
            {
                continue;
            }

            var lines = LinesOf(block);
            if (!CodeTokenizer.IsWithinCap(lines))
            {
                continue;
            }

            if (tokenizer.Tokenize(language, lines, MaxRuns, cancellationToken))
            {
                colourable++;
            }
        }

        return colourable;
    }
}

/// <summary>
/// MarkView's highlighter over <see cref="CodeTokenizer.Find"/>: the colours of lines already tokenised, in both
/// themes at once (MarkView then recolours a block in place when the theme changes), from the <c>Syntax.*</c> tokens.
/// One per view, so the view learns when a block it shows could not be coloured yet (<paramref name="missed"/>).
/// </summary>
internal sealed class CodeHighlighter(Func<CodeTokenizer> tokenizer, Action missed) : IDualThemeCodeHighlighter
{
    // The state after a line that was not tokenised: the rest of the block stays plain too.
    private static readonly object _notTokenised = new();

    public IReadOnlyList<(string Text, IBrush? Foreground)>? Highlight(ReadOnlyMemory<char> line, string? language) =>
        HighlightVariant(line, language, IsDark());

    public IReadOnlyList<(string Text, IBrush? Foreground)>? Highlight(ReadOnlyMemory<char> line, string? language, ref object? state) =>
        HighlightVariant(line, language, IsDark(), ref state);

    public IReadOnlyList<(string Text, IBrush? Foreground)>? HighlightVariant(ReadOnlyMemory<char> line, string? language, bool isDark)
    {
        object? state = null;
        return HighlightVariant(line, language, isDark, ref state);
    }

    public IReadOnlyList<(string Text, IBrush? Foreground)>? HighlightVariant(
        ReadOnlyMemory<char> line, string? language, bool isDark, ref object? state) =>
        HighlightBoth(line, language, ref state)?.Select(t => (t.Text, isDark ? t.Dark : t.Light)).ToList();

    public IReadOnlyList<(string Text, IBrush? Dark, IBrush? Light)>? HighlightBoth(ReadOnlyMemory<char> line, string? language)
    {
        object? state = null;
        return HighlightBoth(line, language, ref state);
    }

    public IReadOnlyList<(string Text, IBrush? Dark, IBrush? Light)>? HighlightBoth(
        ReadOnlyMemory<char> line, string? language, ref object? state)
    {
        if (CodeLanguages.IdOf(language) is not { } id || ReferenceEquals(state, _notTokenised))
        {
            return null;
        }

        var previous = state as CodeLine;
        if (tokenizer().Find(id, previous, line.Span) is not { } found)
        {
            state = _notTokenised;
            missed();
            return null;
        }

        state = found;
        var tokens = new List<(string, IBrush?, IBrush?)>(found.Tokens.Count);
        var start = 0;
        foreach (var token in found.Tokens)
        {
            var (dark, light) = SyntaxBrushes.Of(token.Kind);
            tokens.Add((found.Text.Substring(start, token.Length), dark, light));
            start += token.Length;
        }

        return tokens;
    }

    private static bool IsDark() => Application.Current?.ActualThemeVariant == ThemeVariant.Dark;
}

/// <summary>The <c>Syntax.*</c> token of each <see cref="SyntaxKind"/>, in the dark and the light theme.</summary>
internal static class SyntaxBrushes
{
    private static (IBrush? Dark, IBrush? Light)[]? _brushes;

    /// <summary>The token's key: <c>Syntax.Keyword</c>; null for <see cref="SyntaxKind.Plain"/> (the block's text colour).</summary>
    public static string? KeyOf(SyntaxKind kind) => kind switch
    {
        SyntaxKind.Keyword => "Syntax.Keyword",
        SyntaxKind.StringLiteral => "Syntax.String",
        SyntaxKind.Comment => "Syntax.Comment",
        SyntaxKind.Number => "Syntax.Number",
        SyntaxKind.Type => "Syntax.Type",
        SyntaxKind.Function => "Syntax.Function",
        SyntaxKind.Punctuation => "Syntax.Punctuation",
        SyntaxKind.Added => "Syntax.Added",
        SyntaxKind.Removed => "Syntax.Removed",
        SyntaxKind.Plain => null,
    };

    /// <summary>Both themes' brushes of a kind; nulls for plain text, or when the tokens are not loaded.</summary>
    public static (IBrush? Dark, IBrush? Light) Of(SyntaxKind kind)
    {
        if (_brushes is null)
        {
            // Read once the application's resources exist (tests may ask before).
            if (Application.Current is null)
            {
                return (null, null);
            }

            _brushes = Load();
        }

        return _brushes[(int)kind];
    }

    private static (IBrush? Dark, IBrush? Light)[] Load()
    {
        var kinds = Enum.GetValues<SyntaxKind>();
        var brushes = new (IBrush?, IBrush?)[kinds.Length];
        foreach (var kind in kinds)
        {
            brushes[(int)kind] = KeyOf(kind) is { } key ? (Find(key, ThemeVariant.Dark), Find(key, ThemeVariant.Light)) : (null, null);
        }

        return brushes;
    }

    private static ImmutableSolidColorBrush? Find(string key, ThemeVariant theme) =>
        Application.Current is { } app && app.TryGetResource(key, theme, out var value) && value is ISolidColorBrush brush
            ? new ImmutableSolidColorBrush(brush.Color)
            : null;
}

/// <summary>Puts <see cref="CodeHighlighter"/> and MarkView's TextMate code block renderer in a view's renderer.</summary>
internal sealed class CodeColoursExtension(CodeHighlighter highlighter) : IMarkViewExtension
{
    public void Register(AvaloniaRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        // The renderer is MarkView's own code block renderer for a highlighter (language label, wrapping, selection and
        // copy as before); it has nothing of TextMate but its name.
        renderer.CodeHighlighter = highlighter;
        renderer.ReplaceOrAdd<CodeBlockRenderer>(new TextMateCodeBlockRenderer());
    }
}
