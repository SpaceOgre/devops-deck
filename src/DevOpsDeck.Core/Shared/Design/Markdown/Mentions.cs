using System.Globalization;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Shared.People;
using Markdig;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.App.Shared.Design.Markdown;

/// <summary>What a mention names: <c>#123</c> a work item, <c>!123</c> a pull request.</summary>
public enum MentionKind
{
    WorkItem,
    PullRequest,
}

/// <summary>
/// A mention as its chip shows it, given by the page's <see cref="IMarkdownMentions"/>: the kind's or type's icon (in the
/// type's colour from data, made readable by <see cref="Controls.ColourIcon"/>), the id, the title and the state.
/// </summary>
/// <param name="Kind">Work item or pull request.</param>
/// <param name="Id">The id.</param>
/// <param name="Title">The full title (the chip trims it; the tooltip has it whole).</param>
/// <param name="IconKey">The icon in <c>Icons.axaml</c> (<c>Icon.Bug</c>, <c>Icon.PullRequest</c>).</param>
/// <param name="IconColour">The icon's colour from data, or null (a neutral icon).</param>
/// <param name="State">The state as written (<c>Active</c>, <c>Completed</c>), or null.</param>
/// <param name="StateColour">The state's colour from data, or null (then <paramref name="StateStatus"/>).</param>
/// <param name="StateStatus">The state's status colour when it has none of its own.</param>
public sealed record MarkdownMention(
    MentionKind Kind,
    int Id,
    string Title,
    string IconKey,
    HexColour? IconColour,
    string? State,
    HexColour? StateColour,
    StatusKind StateStatus)
{
    /// <summary>The id as the chip shows it (mono): <c>4102</c>.</summary>
    public string IdText => Id.ToString(CultureInfo.InvariantCulture);

    /// <summary>The mention as written: <c>#4102</c> or <c>!4817</c>.</summary>
    public string Written => MarkdownMentions.Written(Kind, Id);

    /// <summary>The chip's tooltip: the full title and the state.</summary>
    public string ToolTip => State is { Length: > 0 } state ? $"{Written} {Title} ({state})" : $"{Written} {Title}";
}

/// <summary>
/// A person mentioned (<c>@&lt;GUID&gt;</c>, how Azure DevOps stores a mention of a person or group), as its chip shows it:
/// <c>@</c> and the name, with the person's <see cref="Controls.Avatar"/> when the identity has a descriptor.
/// </summary>
/// <param name="Id">The identity id the mention names.</param>
/// <param name="Person">Who it is: name, descriptor (its picture), group or not.</param>
/// <param name="IsMe">Whether it is the signed-in user (the chip's name is semibold).</param>
public sealed record MarkdownPerson(Guid Id, PersonKey Person, bool IsMe = false)
{
    /// <summary>What the chip says, and what a copy gives: <c>@Robin Sample</c>.</summary>
    public string Text => "@" + Person.Name;

    /// <summary>The tooltip: the full name, and "(you)" for the signed-in user.</summary>
    public string ToolTip => IsMe ? $"{Person.Name} (you)" : Person.Name;

    /// <summary>Whether its card can show a picture: the identity has a descriptor (a group shows its group icon).</summary>
    public bool HasPicture => !string.IsNullOrWhiteSpace(Person.Descriptor);
}

/// <summary>
/// Gives <see cref="Controls.MarkdownView"/> what its mentions name. The view asks while it renders; a mention it gets no
/// answer for (not loaded yet, or an id that cannot be read) stays the text it was written as. When answers arrive the
/// page raises <see cref="Changed"/> and every view with mentions renders again. The design system knows nothing of
/// where the answers come from (a slice reads them from Azure DevOps).
/// </summary>
public interface IMarkdownMentions
{
    /// <summary>Raised when <see cref="Find"/> may answer differently than before.</summary>
    event EventHandler? Changed;

    /// <summary>The mention's chip, or null to keep it as text.</summary>
    MarkdownMention? Find(MentionKind kind, int id);

    /// <summary>
    /// The person a <c>@&lt;GUID&gt;</c> mention names, or null: it then shows as <c>@unknown user</c> (muted, the id as
    /// tooltip), never as the raw id.
    /// </summary>
    MarkdownPerson? FindPerson(Guid id);
}

/// <summary>
/// Finds mentions in Markdown: <c>#12345</c> (a work item) and <c>!12345</c> (a pull request), as Azure DevOps reads
/// them. The mark must start the text or follow a space or punctuation (not <c>abc#123</c>, not an entity's
/// <c>&amp;#123;</c>), and be followed by digits only, up to a space or punctuation (not <c>#123abc</c>, not a colour
/// such as <c>#fff</c>, not a heading's <c>#title</c>). Never in code, never in a link's text, never in an address.
/// A person is <c>@&lt;GUID&gt;</c> (<see cref="PersonMentionInline"/>): <c>@</c> after the same marks, then <c>&lt;</c>, an
/// identity id in its 8-4-4-4-12 hex form in any case, and <c>&gt;</c>; anything else starting with <c>@</c> stays text.
/// </summary>
public static partial class MarkdownMentions
{
    /// <summary>The longest id read: 9 digits, so it always fits an <see cref="int"/> (the shared item id rule).</summary>
    public const int MaxDigits = Items.ItemAddresses.MaxIdDigits;

    /// <summary>The length of a person mention as written: <c>@&lt;</c>, 36 characters of id and <c>&gt;</c>.</summary>
    public const int PersonLength = 39;

    [GeneratedRegex(@"(?<![\p{L}\p{N}_&])(?<mark>[#!])(?<id>\d{1,9})(?![\p{L}\p{N}_])", RegexOptions.CultureInvariant)]
    private static partial Regex Candidate();

    [GeneratedRegex(@"(?<![\p{L}\p{N}_&])@<[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}>", RegexOptions.CultureInvariant)]
    private static partial Regex PersonCandidate();

    /// <summary>A person mention as written: <c>@&lt;7B1D2E00-…&gt;</c> (upper case, as Azure DevOps writes it).</summary>
    public static string Written(Guid id) => "@<" + id.ToString("D").ToUpperInvariant() + ">";

    /// <summary>A mention as written: <c>#4102</c> or <c>!4817</c>.</summary>
    public static string Written(MentionKind kind, int id) =>
        (kind == MentionKind.WorkItem ? "#" : "!") + id.ToString(CultureInfo.InvariantCulture);

    /// <summary>Whether <paramref name="markdown"/> may hold a mention (a quick test, no parse).</summary>
    public static bool MayHaveMentions(string? markdown) =>
        markdown is not null && (Candidate().IsMatch(markdown) || PersonCandidate().IsMatch(markdown));

    /// <summary>The people mentioned in <paramref name="markdown"/> in order, each once, by the rules the view renders by.</summary>
    public static IReadOnlyList<Guid> FindPeople(string? markdown)
    {
        if (markdown is null || !PersonCandidate().IsMatch(markdown))
        {
            return [];
        }

        return [.. Markdig.Markdown.Parse(MarkdownText.Prepare(markdown), MarkdownText.Pipeline)
            .Descendants<PersonMentionInline>()
            .Select(m => m.Id)
            .Distinct()];
    }

    /// <summary><paramref name="markdown"/> with <c>@Name</c> for each person mention that <paramref name="nameOf"/> knows: to read, never to send.</summary>
    public static string WithPeople(string markdown, Func<Guid, string?> nameOf)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        ArgumentNullException.ThrowIfNull(nameOf);
        return PersonCandidate().Replace(markdown, m => nameOf(Guid.Parse(m.ValueSpan[2..^1])) is { } name ? "@" + name : m.Value);
    }

    /// <summary>
    /// The mentions of <paramref name="markdown"/> in order, each once, parsed by the same rules the view renders by
    /// (so none in code, link text or addresses).
    /// </summary>
    public static IReadOnlyList<(MentionKind Kind, int Id)> Find(string? markdown)
    {
        if (markdown is null || !Candidate().IsMatch(markdown))
        {
            return [];
        }

        return [.. Markdig.Markdown.Parse(MarkdownText.Prepare(markdown), MarkdownText.Pipeline)
            .Descendants<MentionInline>()
            .Select(m => (m.Kind, m.Id))
            .Distinct()];
    }
}

/// <summary>A mention in the parsed text; rendered as a chip when the page knows it, else as its text.</summary>
public sealed class MentionInline : LeafInline
{
    public MentionKind Kind { get; init; }

    public int Id { get; init; }

    /// <summary>As written: <c>#4102</c>.</summary>
    public string Text => MarkdownMentions.Written(Kind, Id);
}

/// <summary>A person mentioned in the parsed text (<c>@&lt;GUID&gt;</c>); rendered as a <see cref="Controls.PersonMention"/>.</summary>
public sealed class PersonMentionInline : LeafInline
{
    public Guid Id { get; init; }

    /// <summary>As written, upper case: <c>@&lt;7B1D2E00-…&gt;</c>.</summary>
    public string Text => MarkdownMentions.Written(Id);
}

/// <summary>Parses mentions (<see cref="MarkdownMentions"/>' rules) and keeps link text free of them.</summary>
public sealed class MentionsExtension : IMarkdownExtension
{
    public void Setup(MarkdownPipelineBuilder pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        if (!pipeline.InlineParsers.Contains<MentionParser>())
        {
            // First, so it sees '!' before the image parser; it only takes '!' followed by a digit.
            pipeline.InlineParsers.Insert(0, new MentionParser());
        }

        if (!pipeline.InlineParsers.Contains<PersonMentionParser>())
        {
            // Before the autolink parser could see the '<' (it would not take a GUID anyway: no scheme, no '@' inside).
            pipeline.InlineParsers.Insert(0, new PersonMentionParser());
        }

        pipeline.DocumentProcessed -= KeepLinkTextPlain;
        pipeline.DocumentProcessed += KeepLinkTextPlain;
    }

    public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
    {
    }

    // [see #123](https://…): the link's text is text; the mention inside it stays as written.
    private static void KeepLinkTextPlain(MarkdownDocument document)
    {
        foreach (var mention in document.Descendants<MentionInline>().ToList())
        {
            if (InLink(mention))
            {
                mention.ReplaceBy(new LiteralInline(mention.Text) { Span = mention.Span });
            }
        }

        foreach (var person in document.Descendants<PersonMentionInline>().ToList())
        {
            if (InLink(person))
            {
                person.ReplaceBy(new LiteralInline(person.Text) { Span = person.Span });
            }
        }
    }

    private static bool InLink(Inline inline)
    {
        for (var parent = inline.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is LinkInline)
            {
                return true;
            }
        }

        return false;
    }
}

internal sealed class MentionParser : InlineParser
{
    public MentionParser() => OpeningCharacters = ['#', '!'];

    public override bool Match(InlineProcessor processor, ref StringSlice slice)
    {
        ArgumentNullException.ThrowIfNull(processor);
        var before = slice.PeekCharExtra(-1);
        if (char.IsLetterOrDigit(before) || before is '_' or '&')
        {
            return false;
        }

        var mark = slice.CurrentChar;
        var start = slice.Start;
        var digits = 0;
        var id = 0;
        for (var c = slice.PeekCharExtra(1); c is >= '0' and <= '9'; c = slice.PeekCharExtra(digits + 1))
        {
            if (++digits > MarkdownMentions.MaxDigits)
            {
                return false;
            }

            id = (id * 10) + (c - '0');
        }

        var after = slice.PeekCharExtra(digits + 1);
        // An id is above 0 (the shared rule, ItemAddresses.IdOf): "#0" stays text.
        if (digits == 0 || id == 0 || char.IsLetterOrDigit(after) || after == '_')
        {
            return false;
        }

        var position = processor.GetSourcePosition(start, out var line, out var column);
        processor.Inline = new MentionInline
        {
            Kind = mark == '#' ? MentionKind.WorkItem : MentionKind.PullRequest,
            Id = id,
            Line = line,
            Column = column,
            Span = new SourceSpan(position, position + digits),
        };
        slice.Start = start + digits + 1;
        return true;
    }
}

// @<7B1D2E00-0000-4000-8000-0000000000A1>: '@' after the start, a space or punctuation (not '&' or '_'), '<', a GUID in
// its 8-4-4-4-12 form (any case), '>'. Anything else is left to the other parsers ('@' alone is text).
internal sealed class PersonMentionParser : InlineParser
{
    public PersonMentionParser() => OpeningCharacters = ['@'];

    public override bool Match(InlineProcessor processor, ref StringSlice slice)
    {
        ArgumentNullException.ThrowIfNull(processor);
        var before = slice.PeekCharExtra(-1);
        if (char.IsLetterOrDigit(before) || before is '_' or '&')
        {
            return false;
        }

        var start = slice.Start;
        if (slice.Length < MarkdownMentions.PersonLength || slice.PeekCharExtra(1) != '<' || slice.PeekCharExtra(MarkdownMentions.PersonLength - 1) != '>')
        {
            return false;
        }

        var text = slice.Text.AsSpan(start + 2, 36);
        if (!Guid.TryParseExact(text, "D", out var id))
        {
            return false;
        }

        var position = processor.GetSourcePosition(start, out var line, out var column);
        processor.Inline = new PersonMentionInline
        {
            Id = id,
            Line = line,
            Column = column,
            Span = new SourceSpan(position, position + MarkdownMentions.PersonLength - 1),
        };
        slice.Start = start + MarkdownMentions.PersonLength;
        return true;
    }
}
