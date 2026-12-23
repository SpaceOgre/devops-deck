using System.Text;
using Markdig;
using Markdig.Helpers;
using Markdig.Renderers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>
/// Long paths break at their separators. Text breaks only at spaces and hyphens, so a path such as
/// <c>services/orders/src/Orders.Api/Features/Invoices/GetOverdueInvoicesEndpoint.cs</c> in a narrow table column broke letter by letter.
/// In text outside code (paragraphs, table cells, link text, headings), a word of at least <see cref="MinLength"/>
/// characters that holds a <c>/</c> or <c>\</c> gets a zero-width space (U+200B, an invisible break opportunity) after
/// each <c>/</c>, <c>\</c> and <c>.</c> inside it (not the extension's dot), so it breaks there first; a word with <c>&lt;</c> or <c>&gt;</c>
/// (HTML shown as text) is left as written. Code spans and code blocks are left alone.
/// The view takes the marks out of anything copied (<see cref="Strip"/>), so a copied path is the path.
/// </summary>
public sealed class PathBreaksExtension : IMarkdownExtension
{
    /// <summary>The invisible break opportunity inserted.</summary>
    public const char Break = '​';

    /// <summary>Shorter words fit a column anyway: they are left as they are.</summary>
    public const int MinLength = 16;

    public void Setup(MarkdownPipelineBuilder pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        pipeline.DocumentProcessed -= InsertBreaks;
        pipeline.DocumentProcessed += InsertBreaks;
    }

    public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
    {
    }

    /// <summary><paramref name="text"/> with a break opportunity after each separator of its long path-like words.</summary>
    public static string WithBreaks(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.IndexOfAny(['/', '\\']) < 0)
        {
            return text;
        }

        var result = new StringBuilder(text.Length + 8);
        var wordStart = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && !char.IsWhiteSpace(text[i]))
            {
                continue;
            }

            AppendWord(result, text.AsSpan(wordStart, i - wordStart));
            if (i < text.Length)
            {
                result.Append(text[i]);
            }

            wordStart = i + 1;
        }

        return result.ToString();
    }

    /// <summary><paramref name="text"/> without the break opportunities <see cref="WithBreaks"/> inserted.</summary>
    public static string Strip(string text) => text?.Replace(Break.ToString(), string.Empty, StringComparison.Ordinal) ?? string.Empty;

    private static void AppendWord(StringBuilder result, ReadOnlySpan<char> word)
    {
        // A word with < or > is HTML written as text (<script>…</script>), which shows exactly as written.
        if (word.Length < MinLength || word.IndexOfAny('/', '\\') < 0 || word.IndexOfAny('<', '>') >= 0)
        {
            result.Append(word);
            return;
        }

        // The last dot (a file's extension) keeps its word together: RetryBudget.cs never breaks as "RetryBudget." "cs".
        var lastDot = word.LastIndexOf('.');
        var lastSlash = word.LastIndexOfAny('/', '\\');
        for (var i = 0; i < word.Length; i++)
        {
            result.Append(word[i]);
            var breaksHere = word[i] is '/' or '\\' || (word[i] == '.' && !(i == lastDot && lastDot > lastSlash));
            if (breaksHere && i < word.Length - 1 && word[i + 1] is not ('/' or '\\' or '.'))
            {
                result.Append(Break);
            }
        }
    }

    private static void InsertBreaks(MarkdownDocument document)
    {
        foreach (var literal in document.Descendants<LiteralInline>())
        {
            var text = literal.Content.ToString();
            var broken = WithBreaks(text);
            if (!ReferenceEquals(broken, text) && broken.Length != text.Length)
            {
                literal.Content = new StringSlice(broken);
            }
        }
    }
}
