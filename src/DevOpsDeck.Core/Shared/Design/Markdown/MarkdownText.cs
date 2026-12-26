using System.Globalization;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>
/// What <see cref="Controls.MarkdownView"/> renders and how its text is prepared, as plain rules with no Avalonia
/// type, so tests read them directly.
/// </summary>
/// <remarks>
/// The pipeline is Azure DevOps's Markdown as pull requests use it: CommonMark with pipe tables, task lists,
/// strikethrough, autolinks and emoji shortcodes. Raw HTML is never rendered: <see cref="MarkdownPipelineBuilderExtensions.DisableHtml"/>
/// makes every tag (<c>&lt;script&gt;</c>, <c>&lt;img&gt;</c>, <c>&lt;details&gt;</c>, comments) literal text, so it
/// shows as written; our own parsers read <c>&lt;details&gt;</c> sections and a short list of inline tags
/// (<see cref="InlineHtmlTagsExtension"/>) without HTML; the one attribute that changes what is seen is a span's colour. MarkView's HTML subset (<c>UseHtmlSubset</c>, <c>UseHtmlDetails</c>, part of its default
/// <c>UseGitHubExtensions</c>) is therefore not used.
/// </remarks>
public static partial class MarkdownText
{
    /// <summary>
    /// A size Azure DevOps leaves out (<c>=300x</c>) is written as this ceiling, so MarkView's <c>=WxH</c> title
    /// caps only the other side.
    /// </summary>
    public const int Unbounded = 100_000;

    /// <summary>
    /// The Markdig pipeline every Markdown view uses. A single newline inside a paragraph is a line break, as Azure
    /// DevOps renders it (CommonMark would join the lines); code keeps its lines anyway. <c>&lt;details&gt;</c> sections
    /// (<see cref="DetailsExtension"/>), a short list of inline tags (<c>&lt;code&gt;</c>, <c>&lt;b&gt;</c>, <c>&lt;br&gt;</c>,
    /// <see cref="InlineHtmlTagsExtension"/>), mentions (<see cref="MentionsExtension"/>) and break opportunities in long paths
    /// (<see cref="PathBreaksExtension"/>) are ours; every other tag stays text.
    /// </summary>
    public static MarkdownPipeline Pipeline { get; } = new MarkdownPipelineBuilder()
        .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough)
        .UseAutoLinks()
        .UseEmojiAndSmiley(enableSmileys: false)
        .UsePipeTables()
        .UseTaskLists()
        .UseYamlFrontMatter()
        .UseSoftlineBreakAsHardlineBreak()
        .DisableHtml()
        .Use<DiagramExtension>()
        .Use<DetailsExtension>()
        .Use<InlineHtmlTagsExtension>()
        .Use<MentionsExtension>()
        .Use<PathBreaksExtension>()
        .Use<EmojiPresentationExtension>()
        .Build();

    // <!-- a comment -->, as pull request templates leave them; Azure DevOps does not show them.
    [GeneratedRegex(@"<!--.*?-->", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex HtmlComment();

    // ![alt](url =300x200), =300x or =x200: the size hint Azure DevOps writes after an image's address.
    [GeneratedRegex(@"(!\[[^\]\r\n]*\]\()([^\s\)]+)[ \t]+=(\d{0,5})x(\d{0,5})(\))", RegexOptions.CultureInvariant)]
    private static partial Regex SizeHint();

    /// <summary>
    /// Prepares a description for rendering. HTML comments (<c>&lt;!-- … --&gt;</c>, which pull request templates
    /// leave and Azure DevOps hides) are removed; any other HTML stays and shows as text. Azure DevOps's image size hints (<c>![alt](url =300x)</c>,
    /// <c>=x200</c>, <c>=300x200</c>) become the <c>"=WxH"</c> title MarkView sizes an image by (as a ceiling: an
    /// image is never enlarged), with <see cref="Unbounded"/> for a side left out; a hint with neither number is
    /// dropped. Comments and hints inside code spans and code blocks stay as written. Throws what Markdig throws for
    /// a text it cannot parse, so the caller can fall back to plain text.
    /// </summary>
    public static string Prepare(string? markdown) => Prepare(markdown, Pipeline);

    // Where the code spans and code blocks are: what they hold stays as written.
    private static List<(int Start, int End)> CodeRanges(string text, MarkdownPipeline pipeline)
    {
        var code = new List<(int Start, int End)>();
        foreach (var node in Markdig.Markdown.Parse(text, pipeline).Descendants())
        {
            if (node is CodeInline or CodeBlock)
            {
                code.Add((node.Span.Start, node.Span.End));
            }
        }

        return code;
    }

    internal static string Prepare(string? markdown, MarkdownPipeline pipeline)
    {
        var text = markdown ?? string.Empty;

        // Nothing to rewrite (most descriptions): no parse here, MarkView parses it once while rendering.
        if (!HtmlComment().IsMatch(text) && !SizeHint().IsMatch(text))
        {
            return text;
        }

        var code = CodeRanges(text, pipeline);
        if (HtmlComment().IsMatch(text))
        {
            text = HtmlComment().Replace(text, m => InCode(code, m) ? m.Value : string.Empty);
            code = CodeRanges(text, pipeline);
        }

        if (!SizeHint().IsMatch(text))
        {
            return text;
        }

        return SizeHint().Replace(text, m =>
        {
            if (InCode(code, m))
            {
                return m.Value;
            }

            var width = m.Groups[3].Value;
            var height = m.Groups[4].Value;
            var prefix = m.Groups[1].Value + m.Groups[2].Value;
            if (width.Length == 0 && height.Length == 0)
            {
                return prefix + m.Groups[5].Value;
            }

            return string.Create(
                CultureInfo.InvariantCulture,
                $"{prefix} \"={Side(width)}x{Side(height)}\"{m.Groups[5].Value}");
        });

        static bool InCode(List<(int Start, int End)> code, Match m) =>
            code.Exists(c => c.Start <= m.Index && m.Index <= c.End);

        // A side left out, or 0 (which would hide the image), is not capped.
        static int Side(string digits) =>
            digits.Length == 0 || int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture) is 0
                ? Unbounded
                : int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
    }
}
