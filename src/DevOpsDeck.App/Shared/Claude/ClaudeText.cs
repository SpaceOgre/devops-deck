using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Claude;

/// <summary>
/// What is done to text from Azure DevOps or a clone before it goes into a prompt. It is untrusted: invisible and
/// direction characters are removed (the person must be able to see all of what they send), and e-mail addresses and
/// Azure DevOps request addresses are left out.
/// </summary>
public static partial class ClaudeText
{
    /// <summary>The longest title, branch, file or name written into a sentence.</summary>
    private const int MaxInline = 260;

    /// <summary>The line ends as <c>\n</c>.</summary>
    public static string Lines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    /// <summary>
    /// <paramref name="text"/> with <c>\n</c> line ends and without what cannot be seen: escape sequences, control
    /// characters (tab and line end stay), direction overrides, zero-width, filler, tag, private use and unassigned
    /// characters, unpaired surrogates,
    /// and variation selectors and joiners where they change nothing (a run of them can carry a hidden text). What emoji
    /// and some scripts need stays: one U+FE0E or U+FE0F after a symbol, one joiner between two visible characters that are
    /// not ASCII. Every other space becomes a normal one: which space it is can carry a text too.
    /// </summary>
    public static string Visible(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var source = Ansi().Replace(Lines(text), string.Empty);
        var result = new StringBuilder(source.Length);

        // The last character written, and whether a selector or joiner may follow it.
        var last = default(Rune);
        var selected = false;
        var joined = true;
        var i = 0;
        while (i < source.Length)
        {
            if (!Rune.TryGetRuneAt(source, i, out var rune))
            {
                i++;
                continue;
            }

            i += rune.Utf16SequenceLength;
            var value = rune.Value;
            if (value is 0x2028 or 0x2029)
            {
                rune = new Rune('\n');
            }
            else if (Rune.GetUnicodeCategory(rune) == UnicodeCategory.SpaceSeparator)
            {
                rune = new Rune(' ');
            }
            else if (value is 0xFE0E or 0xFE0F)
            {
                if (!selected && !joined && TakesSelector(last, source, i))
                {
                    result.Append(rune);
                    selected = true;
                }

                continue;
            }
            else if (value is 0x200C or 0x200D)
            {
                if (!joined && IsJoinable(last) && i < source.Length && Rune.TryGetRuneAt(source, i, out var next) && IsJoinable(next))
                {
                    result.Append(rune);
                    joined = true;
                }

                continue;
            }
            else if (value is not ('\n' or '\t') && (Rune.IsControl(rune) || IsHidden(rune)))
            {
                continue;
            }

            result.Append(rune);
            last = rune;
            selected = false;
            joined = false;
        }

        return result.ToString();
    }

    // Emoji and other symbols have a text and an emoji form; a digit, # and * only as the start of a keycap.
    private static bool TakesSelector(Rune before, string source, int next) =>
        before.IsAscii
            ? (Rune.IsDigit(before) || before.Value is '#' or '*') && next < source.Length && source[next] == '\u20E3'
            : Rune.GetUnicodeCategory(before) is UnicodeCategory.OtherSymbol or UnicodeCategory.MathSymbol or UnicodeCategory.OtherPunctuation;

    private static bool IsJoinable(Rune rune) =>
        !rune.IsAscii && !Rune.IsWhiteSpace(rune) && !Rune.IsControl(rune) && !IsHidden(rune);

    /// <summary>
    /// Untrusted text to quote: <see cref="Visible"/>, without e-mail and request addresses, and with the value of an
    /// <c>Authorization:</c> line and of <c>sig=</c>, <c>token=</c>, <c>password=</c>, <c>api_key=</c>, <c>AccountKey=</c>
    /// and <c>SharedAccessKey=</c> left out, also as <c>"token": "..."</c>. A value that looks like code stays.
    /// </summary>
    public static string Quoted(string? text) =>
        Address().Replace(
            Email().Replace(Secret().Replace(Visible(text), WithoutSecret), "[e-mail address]"),
            match => match.Value.Contains("/_apis/", StringComparison.OrdinalIgnoreCase) ? "[Azure DevOps address]" : match.Value);

    // "source.Token" and "Read(" are code; a JSON web token has dots too, and always starts "eyJ".
    private static string WithoutSecret(Match match) =>
        match.Groups["plain"] is { Success: true } plain
            && (match.Groups["call"].Success || (!plain.Value.StartsWith("eyJ", StringComparison.Ordinal) && Member().IsMatch(plain.Value)))
            ? match.Value
            : match.Groups["name"].Value + "[left out]";

    /// <summary>
    /// A Markdown text as the pane shows it: hidden HTML comments removed and <c>@&lt;id&gt;</c> mentions read as
    /// <c>@Name</c>, then <see cref="Quoted"/>.
    /// </summary>
    public static string Markdown(string? text, Func<Guid, string?>? name = null)
    {
        var shown = WithoutComments(text ?? string.Empty);
        shown = Mention().Replace(shown, match =>
            "@" + (Guid.TryParse(match.Groups[1].Value, out var id) && name?.Invoke(id) is { Length: > 0 } found ? found : "unknown user"));
        return Quoted(shown).Trim('\n');
    }

    // By hand, not by an expression: many openings without an end would each search the whole text.
    private static string WithoutComments(string text)
    {
        var result = new StringBuilder(text.Length);
        var from = 0;
        while (text.IndexOf("<!--", from, StringComparison.Ordinal) is var start and >= 0
            && text.IndexOf("-->", start + 4, StringComparison.Ordinal) is var end and >= 0)
        {
            result.Append(text, from, start - from);
            from = end + 3;
        }

        return result.Append(text, from, text.Length - from).ToString();
    }

    /// <summary>
    /// Markdown made from HTML without the backslashes the conversion added so the pane shows the text as written: in a
    /// quoted block they would be read as part of the text. Code keeps its own.
    /// </summary>
    public static string Unescaped(string? markdown)
    {
        var text = markdown ?? string.Empty;

        // By hand, not by an expression: many backticks without a partner would each search the whole text. Code ends at
        // the next run of as many backticks; the runs of each length are met in order, so each is looked at once.
        var closers = new Dictionary<int, Queue<int>>();
        for (var at = text.IndexOf('`', StringComparison.Ordinal); at >= 0 && at < text.Length; at = text.IndexOf('`', at))
        {
            var length = Ticks(text, at);
            if (!closers.TryGetValue(length, out var starts))
            {
                closers[length] = starts = new Queue<int>();
            }

            starts.Enqueue(at);
            at += length;
        }

        var result = new StringBuilder(text.Length);
        var i = 0;
        while (i < text.Length)
        {
            if (text[i] == '\\' && i + 1 < text.Length && char.IsAscii(text[i + 1]) && (char.IsPunctuation(text[i + 1]) || char.IsSymbol(text[i + 1])))
            {
                result.Append(text[i + 1]);
                i += 2;
                continue;
            }

            var end = i + 1;
            if (text[i] == '`')
            {
                var length = Ticks(text, i);
                end = i + length;
                if (closers.TryGetValue(length, out var starts))
                {
                    while (starts.Count > 0 && starts.Peek() < end)
                    {
                        starts.Dequeue();
                    }

                    end = starts.Count > 0 ? starts.Dequeue() + length : end;
                }
            }

            result.Append(text, i, end - i);
            i = end;
        }

        return result.ToString();
    }

    private static int Ticks(string text, int start)
    {
        var end = start;
        while (end < text.Length && text[end] == '`')
        {
            end++;
        }

        return end - start;
    }

    /// <summary>
    /// A title, branch, file or name for a sentence of the prompt: one line, no backtick (it could open a fence) or double
    /// quote (it could end the quotes around it), and not longer than <paramref name="max"/>.
    /// </summary>
    public static string Inline(string? text, int max = MaxInline)
    {
        var line = Space().Replace(Quoted(text), " ").Trim().Replace('`', '\'').Replace('"', '\'');
        return Cut(line, max) is var cut && cut.Length < line.Length ? cut + "…" : line;
    }

    /// <summary>The first <paramref name="length"/> characters, never half of a surrogate pair.</summary>
    public static string Cut(string text, int length) =>
        text.Length <= length ? text
        : length <= 0 ? string.Empty
        : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];

    // Joiners and U+FE0E/U+FE0F count as hidden here: Visible keeps the ones that do something.
    private static bool IsHidden(Rune rune) =>
        IsBlank(rune.Value) || Rune.GetUnicodeCategory(rune) is UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned;

    private static bool IsBlank(int c) =>
        c is 0x00AD or 0x034F or 0x061C or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or 0x2800 or 0x3164 or 0xFEFF or 0xFFA0 or 0x16FE4 or 0x1D159
        or (>= 0x180B and <= 0x180F)
        or (>= 0x200B and <= 0x200F)
        or (>= 0x202A and <= 0x202E)
        or (>= 0x2060 and <= 0x206F)
        or (>= 0xFE00 and <= 0xFE0F)
        or (>= 0xFFF0 and <= 0xFFFB)
        or (>= 0x13430 and <= 0x1345F)
        or (>= 0x1BCA0 and <= 0x1BCA3)
        or (>= 0x1D173 and <= 0x1D17A)
        or (>= 0xE0000 and <= 0xE0FFF);

    // The usual forms of a secret that ends up in a log or a comment; never a promise that every one is found.
    // A name must not go on from a letter (cancellationToken=), except where the value is a JSON text. Each value is
    // taken once and judged after, never looked ahead at: hostile text must not take long.
    [GeneratedRegex(
        @"(?<name>Authorization[""']?[ \t]*:[ \t]*)(?!\[left out\])[^\s][^\n]*"
        + @"|(?<name>(?:sig|token|password|api_key|AccountKey|SharedAccessKey)""[ \t]*:[ \t]*)""(?>[^""\\\n]*(?:\\.[^""\\\n]*)*)"""
        + @"|(?<name>(?:(?<!\p{L})(?:sig|token|password|api_key)|AccountKey|SharedAccessKey)=)(?![=\s]|\[left out\])"
        + @"(?:""[^""\n]*""|'[^'\n]*'|(?<plain>(?>[^\s&;,""'<>(]+))(?<call>\()?)",
        RegexOptions.IgnoreCase)]
    private static partial Regex Secret();

    [GeneratedRegex(@"\.\p{L}")]
    private static partial Regex Member();

    [GeneratedRegex(@"\x1B(\[[0-?]*[ -/]*[@-~]|\][^\x07\x1B\n]*(\x07|\x1B\\)?|[@-_])")]
    private static partial Regex Ansi();

    [GeneratedRegex(@"[\p{L}\p{N}._%+\-]+@[\p{L}\p{N}\-]+(\.[\p{L}\p{N}\-]+)*\.\p{L}{2,}")]
    private static partial Regex Email();

    // A whole address in one go (never backtracked: hostile text must not take long); Quoted looks for /_apis/ in it.
    [GeneratedRegex(@"https?://(?>[^\s()<>\[\]""'`]*)", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    [GeneratedRegex(@"@<([0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12})>")]
    private static partial Regex Mention();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Space();
}
