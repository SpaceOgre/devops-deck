using System.Text;

namespace DevOpsDeck.App.Shared.Profiles;

/// <summary>A piece of a <see cref="MergeQueueText"/>: words as they are, or a part that changes.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Text">The words of <see cref="MergeQueuePieceKind.Words"/>, and what <see cref="MergeQueuePieceKind.Priority"/> looks for.</param>
public sealed record MergeQueuePiece(MergeQueuePieceKind Kind, string Text = "");

/// <summary>The kinds of piece.</summary>
public enum MergeQueuePieceKind
{
    /// <summary>Words that are always the same.</summary>
    Words,

    /// <summary><c>{place}</c>: the number in line.</summary>
    Place,

    /// <summary><c>{suffix}</c>: st, nd, rd or th after the number.</summary>
    Suffix,

    /// <summary><c>{priority: express}</c>: words that are there only with priority, spaces included.</summary>
    Priority,

    /// <summary><c>{activity}</c>: what the queue is doing with it, at least one character.</summary>
    Activity,

    /// <summary><c>{anything}</c>: any text, or none.</summary>
    Anything,
}

/// <summary>
/// An expression of the profile's <c>mergeQueue</c> section written without regular expressions, as Settings › Team profile
/// shows it: the queue's text with a word in braces where it changes (<c>Car {place}{priority: express}: {activity}</c>). A
/// brace that is part of the text is written twice (<c>{{</c>).
/// <list type="bullet">
/// <item>The file holds the expression only. <see cref="ToExpression"/> writes it, <see cref="FromExpression"/> reads it back.</item>
/// <item><see cref="FromExpression"/> knows only what <see cref="ToExpression"/> writes, and spellings that mean precisely the
/// same (<c>\-</c> for <c>-</c>, <c>.*</c> at an open end). For anything else it gives null, and the caller keeps the
/// expression as it is: one that is nearly the same must never be rewritten.</item>
/// <item><c>{anything}</c> first or last leaves the expression open there (no <c>^</c>, no <c>$</c>).</item>
/// </list>
/// </summary>
public sealed class MergeQueueText
{
    public const string AnythingPart = "anything";

    private const string PlaceExpression = @"(?<place>\d+)";
    private const string SuffixExpression = "(?<suffix>st|nd|rd|th)";
    private const string ActivityExpression = "(?<activity>.+)";
    private const string AnythingExpression = ".*";
    private const string PriorityStart = "(?<priority>";
    private const string PriorityEnd = ")?";

    // What a regular expression gives a meaning outside a class.
    private const string Special = @"\*+?|{[()^$.";

    private static readonly (string Expression, MergeQueuePieceKind Kind)[] _expressions =
    [
        (PlaceExpression, MergeQueuePieceKind.Place),
        (SuffixExpression, MergeQueuePieceKind.Suffix),
        (ActivityExpression, MergeQueuePieceKind.Activity),
        (AnythingExpression, MergeQueuePieceKind.Anything),
    ];

    private MergeQueueText(IReadOnlyList<MergeQueuePiece> pieces, IReadOnlyList<(int Start, int Length)> parts, string? unknown)
    {
        Pieces = pieces;
        Parts = parts;
        Unknown = unknown;
    }

    /// <summary>The pieces in order: words are never next to words, nor anything next to anything.</summary>
    public IReadOnlyList<MergeQueuePiece> Pieces { get; }

    /// <summary>Where the parts stand in the text that was parsed.</summary>
    public IReadOnlyList<(int Start, int Length)> Parts { get; }

    /// <summary>The first word in braces that is no part, so it counts as plain text; null without one.</summary>
    public string? Unknown { get; }

    public bool Has(MergeQueuePieceKind kind) => Pieces.Any(p => p.Kind == kind);

    /// <summary>Reads a typed text. Every text can be read: a brace that starts no part is a brace.</summary>
    public static MergeQueueText Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var pieces = new Pieced();
        List<(int, int)> parts = [];
        string? unknown = null;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '{')
            {
                pieces.Add(text[i]);
                continue;
            }

            if (i + 1 < text.Length && text[i + 1] == '{')
            {
                pieces.Add('{');
                i++;
                continue;
            }

            var end = text.IndexOf('}', i);
            if (end > 0 && PartOf(text[(i + 1)..end]) is { } part)
            {
                pieces.Add(part);
                parts.Add((i, end - i + 1));
                i = end;
                continue;
            }

            unknown ??= end > 0 ? text[i..(end + 1)] : text[i..];
            pieces.Add('{');
        }

        return new MergeQueueText(pieces.ToList(), parts, unknown);
    }

    /// <summary>The text of an expression, or null when this form of writing cannot say precisely the same.</summary>
    public static MergeQueueText? FromExpression(string expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        if (expression.Length == 0)
        {
            return Parse(string.Empty);
        }

        var (start, end) = (0, expression.Length);
        var isOpenAtStart = expression[0] != '^';
        if (!isOpenAtStart)
        {
            start = 1;
        }

        // A dollar sign that is escaped is text.
        var isOpenAtEnd = end == start || expression[end - 1] != '$' || IsEscaped(expression, end - 1);
        if (!isOpenAtEnd)
        {
            end--;
        }

        if (ReadPieces(expression[start..end]) is not { } inner)
        {
            return null;
        }

        // ".*" at a closed end says "to the end of the line", which leaving the end open does not. At an open start it
        // would take the last match in place of the first. At an open end it adds nothing.
        var only = inner is [{ Kind: MergeQueuePieceKind.Anything }];
        if ((inner.Count > 0 && inner[0].Kind == MergeQueuePieceKind.Anything && !(only && isOpenAtStart && isOpenAtEnd))
            || (!isOpenAtEnd && inner.Count > 0 && inner[^1].Kind == MergeQueuePieceKind.Anything)
            || (inner.Count == 0))
        {
            return null;
        }

        var pieces = new Pieced();
        if (isOpenAtStart)
        {
            pieces.Add(new MergeQueuePiece(MergeQueuePieceKind.Anything));
        }

        foreach (var piece in inner)
        {
            pieces.Add(piece);
        }

        if (isOpenAtEnd)
        {
            pieces.Add(new MergeQueuePiece(MergeQueuePieceKind.Anything));
        }

        return Parse(Write(pieces.ToList()));
    }

    /// <summary>The expression as the profile holds it; empty for an empty text.</summary>
    public string ToExpression()
    {
        if (Pieces.Count == 0)
        {
            return string.Empty;
        }

        if (Pieces is [{ Kind: MergeQueuePieceKind.Anything }])
        {
            return AnythingExpression;
        }

        var expression = new StringBuilder();
        for (var i = 0; i < Pieces.Count; i++)
        {
            var (kind, text) = Pieces[i];
            var isAnything = kind == MergeQueuePieceKind.Anything;
            if (i == 0 && !isAnything)
            {
                expression.Append('^');
            }

            if (!isAnything || (i > 0 && i < Pieces.Count - 1))
            {
                expression.Append(kind switch
                {
                    MergeQueuePieceKind.Words => Escape(text),
                    MergeQueuePieceKind.Priority => PriorityStart + Escape(text) + PriorityEnd,
                    MergeQueuePieceKind.Place or MergeQueuePieceKind.Suffix or MergeQueuePieceKind.Activity or MergeQueuePieceKind.Anything
                        => _expressions.First(e => e.Kind == kind).Expression,
                });
            }

            if (i == Pieces.Count - 1 && !isAnything)
            {
                expression.Append('$');
            }
        }

        return expression.ToString();
    }

    /// <summary>The text as it is typed.</summary>
    public override string ToString() => Write(Pieces);

    /// <summary>A part as it is typed: <c>{place}</c>, <c>{priority: express}</c>.</summary>
    public static string PartText(MergeQueuePieceKind kind, string word = "") => kind switch
    {
        MergeQueuePieceKind.Place => $"{{{MergeQueueExpression.PlacePart}}}",
        MergeQueuePieceKind.Suffix => $"{{{MergeQueueExpression.SuffixPart}}}",
        MergeQueuePieceKind.Priority => $"{{{MergeQueueExpression.PriorityPart}:{word}}}",
        MergeQueuePieceKind.Activity => $"{{{MergeQueueExpression.ActivityPart}}}",
        MergeQueuePieceKind.Anything => $"{{{AnythingPart}}}",
        MergeQueuePieceKind.Words => word.Replace("{", "{{", StringComparison.Ordinal),
    };

    private static string Write(IEnumerable<MergeQueuePiece> pieces) => string.Concat(pieces.Select(p => PartText(p.Kind, p.Text)));

    // What stands between two braces: a part's name, in any case, or "priority:" and its words.
    private static MergeQueuePiece? PartOf(string inside)
    {
        var colon = inside.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0)
        {
            var word = inside[(colon + 1)..];
            return Is(inside[..colon], MergeQueueExpression.PriorityPart) && IsPriorityWord(word)
                ? new MergeQueuePiece(MergeQueuePieceKind.Priority, word)
                : null;
        }

        return Is(inside, MergeQueueExpression.PlacePart) ? new(MergeQueuePieceKind.Place)
            : Is(inside, MergeQueueExpression.SuffixPart) ? new(MergeQueuePieceKind.Suffix)
            : Is(inside, MergeQueueExpression.ActivityPart) ? new(MergeQueuePieceKind.Activity)
            : Is(inside, AnythingPart) ? new(MergeQueuePieceKind.Anything)
            : null;

        static bool Is(string name, string part) => string.Equals(name.Trim(), part, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPriorityWord(string word) => !string.IsNullOrWhiteSpace(word) && !word.Contains('{', StringComparison.Ordinal) && !word.Contains('}', StringComparison.Ordinal);

    private static List<MergeQueuePiece>? ReadPieces(string expression)
    {
        var pieces = new Pieced();
        var isAfterAnything = false;
        for (var i = 0; i < expression.Length;)
        {
            var rest = expression.AsSpan(i);
            var known = _expressions.FirstOrDefault(e => expression.AsSpan(i).StartsWith(e.Expression, StringComparison.Ordinal));
            if (known.Expression is not null)
            {
                var isAnything = known.Kind == MergeQueuePieceKind.Anything;
                if (isAnything && isAfterAnything)
                {
                    return null;
                }

                pieces.Add(new MergeQueuePiece(known.Kind));
                isAfterAnything = isAnything;
                i += known.Expression.Length;
                continue;
            }

            isAfterAnything = false;
            if (rest.StartsWith(PriorityStart, StringComparison.Ordinal))
            {
                i += PriorityStart.Length;
                var word = new StringBuilder();
                while (i < expression.Length && expression[i] != ')')
                {
                    if (ReadCharacter(expression, ref i) is not { } character)
                    {
                        return null;
                    }

                    word.Append(character);
                }

                if (!expression.AsSpan(i).StartsWith(PriorityEnd, StringComparison.Ordinal) || !IsPriorityWord(word.ToString()))
                {
                    return null;
                }

                pieces.Add(new MergeQueuePiece(MergeQueuePieceKind.Priority, word.ToString()));
                i += PriorityEnd.Length;
                continue;
            }

            if (ReadCharacter(expression, ref i) is not { } plain)
            {
                return null;
            }

            pieces.Add(plain);
        }

        return pieces.ToList();
    }

    // One character of plain text, moving past it; null when it means something else (or is a line break, which a box of one line cannot hold).
    private static char? ReadCharacter(string expression, ref int i)
    {
        var character = expression[i++];
        if (character == '\\')
        {
            // "\d", "\1" and "\<" mean something; an escaped sign or space is itself.
            return i < expression.Length && expression[i] is var escaped
                && (escaped == ' ' || (char.IsAscii(escaped) && (char.IsPunctuation(escaped) || char.IsSymbol(escaped)) && escaped is not ('_' or '<' or '\'')))
                    ? expression[i++]
                    : null;
        }

        return Special.Contains(character, StringComparison.Ordinal) || character is '\n' or '\r' ? null : character;
    }

    private static string Escape(string text)
    {
        var escaped = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (Special.Contains(character, StringComparison.Ordinal))
            {
                escaped.Append('\\');
            }

            escaped.Append(character);
        }

        return escaped.ToString();
    }

    private static bool IsEscaped(string expression, int at)
    {
        var slashes = 0;
        while (at - slashes > 0 && expression[at - slashes - 1] == '\\')
        {
            slashes++;
        }

        return slashes % 2 == 1;
    }

    // Pieces being put together: neighbouring words are one, and so is anything beside anything.
    private sealed class Pieced
    {
        private readonly List<MergeQueuePiece> _pieces = [];
        private readonly StringBuilder _words = new();

        public void Add(char character) => _words.Append(character);

        public void Add(MergeQueuePiece piece)
        {
            if (piece.Kind == MergeQueuePieceKind.Words)
            {
                _words.Append(piece.Text);
                return;
            }

            Flush();
            if (piece.Kind != MergeQueuePieceKind.Anything || _pieces is not [.., { Kind: MergeQueuePieceKind.Anything }])
            {
                _pieces.Add(piece);
            }
        }

        public List<MergeQueuePiece> ToList()
        {
            Flush();
            return _pieces;
        }

        private void Flush()
        {
            if (_words.Length > 0)
            {
                _pieces.Add(new MergeQueuePiece(MergeQueuePieceKind.Words, _words.ToString()));
                _words.Clear();
            }
        }
    }
}
