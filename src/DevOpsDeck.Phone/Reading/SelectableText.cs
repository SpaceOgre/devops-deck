using System.Globalization;
using System.Text;
using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.Phone.Reading;

/// <summary>A piece of a text that is drawn on its own: a paragraph, a table's cell, a list's mark, a block of code, a diagram.</summary>
/// <param name="Text">What it says, one character for each that is drawn.</param>
/// <param name="After">What is between it and the next one when both are copied.</param>
/// <param name="Written">What is copied for a character that is drawn as something else (a mention, a diagram), by its place.</param>
/// <param name="Links">The links in it, with their places in <paramref name="Text"/>.</param>
public sealed record TextPiece(string Text, string After, IReadOnlyDictionary<int, string>? Written = null, IReadOnlyList<TextLink>? Links = null)
{
    /// <summary>The character that stands for something drawn.</summary>
    public const char Drawn = '\uFFFC';

    /// <summary>Whether <paramref name="other"/> reads the same.</summary>
    public bool Reads(TextPiece other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Text == other.Text && After == other.After && (Written ?? _nothing).SequenceEqual(other.Written ?? _nothing)
            && (Links ?? []).SequenceEqual(other.Links ?? []);
    }

    private static readonly Dictionary<int, string> _nothing = [];
}

/// <summary>A link in a piece of a text, and the web address it leads to.</summary>
public sealed record TextLink(TextPart Part, string Address);

/// <summary>A part of a text, from its first character to the one after its last.</summary>
public readonly record struct TextPart(int Start, int End)
{
    /// <summary>The part between two places, in whatever order.</summary>
    public static TextPart Between(int one, int other) => new(Math.Min(one, other), Math.Max(one, other));

    /// <summary>The least part that has both in it.</summary>
    public TextPart With(TextPart other) => new(Math.Min(Start, other.Start), Math.Max(End, other.End));
}

/// <summary>A text of several pieces, as one row of characters of which a part can be selected.</summary>
public sealed class SelectableText
{
    private readonly int[] _starts;

    public SelectableText(IReadOnlyList<TextPiece> pieces)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        Pieces = pieces;
        _starts = new int[pieces.Count];
        for (var i = 1; i < pieces.Count; i++)
        {
            _starts[i] = _starts[i - 1] + pieces[i - 1].Text.Length + pieces[i - 1].After.Length;
        }
    }

    public IReadOnlyList<TextPiece> Pieces { get; }

    /// <summary>All of it.</summary>
    public TextPart All => Pieces.Count == 0 ? default : new(0, At(Pieces.Count - 1, Pieces[^1].Text.Length));

    /// <summary>The place in the whole text of a place in a piece.</summary>
    public int At(int piece, int place) => _starts[piece] + Math.Clamp(place, 0, Pieces[piece].Text.Length);

    /// <summary>What of <paramref name="part"/> is in a piece, counted from the piece's start; null when nothing is.</summary>
    public TextPart? In(int piece, TextPart part)
    {
        var start = Math.Max(0, part.Start - _starts[piece]);
        var end = Math.Min(Pieces[piece].Text.Length, part.End - _starts[piece]);
        return start < end ? new(start, end) : null;
    }

    /// <summary>The word at a place in a piece, or the one that ends there; else the one character, and null where there is none.</summary>
    public TextPart? Word(int piece, int place)
    {
        var text = Pieces[piece].Text;
        if (text.Length == 0)
        {
            return null;
        }

        var at = Math.Clamp(place, 0, text.Length - 1);
        if (!IsInWord(text, at) && at > 0 && IsInWord(text, at - 1))
        {
            at--;
        }

        var (start, end) = (at, at + 1);
        if (IsInWord(text, at))
        {
            while (start > 0 && IsInWord(text, start - 1))
            {
                start--;
            }

            while (end < text.Length && IsInWord(text, end))
            {
                end++;
            }
        }
        else
        {
            // What is one sign may be several characters.
            foreach (var first in StringInfo.ParseCombiningCharacters(text))
            {
                if (first <= at)
                {
                    start = first;
                }
                else
                {
                    end = first;
                    return new(At(piece, start), At(piece, end));
                }
            }

            end = text.Length;
        }

        return new(At(piece, start), At(piece, end));
    }

    /// <summary>The address of the first link that has something of <paramref name="part"/> in it; null when none has.</summary>
    public string? Link(TextPart part)
    {
        for (var i = 0; i < Pieces.Count; i++)
        {
            if (In(i, part) is { } within
                && Pieces[i].Links?.FirstOrDefault(l => l.Part.Start < within.End && within.Start < l.Part.End) is { } link)
            {
                return link.Address;
            }
        }

        return null;
    }

    /// <summary>What is copied of <paramref name="part"/>: plain text, as it reads.</summary>
    public string Copy(TextPart part)
    {
        var copied = new StringBuilder();
        for (var i = 0; i < Pieces.Count; i++)
        {
            var piece = Pieces[i];
            if (In(i, part) is { } within)
            {
                for (var c = within.Start; c < within.End; c++)
                {
                    _ = piece.Written?.TryGetValue(c, out var written) == true ? copied.Append(written) : copied.Append(piece.Text[c]);
                }
            }

            var end = _starts[i] + piece.Text.Length;
            if (part.Start <= end && part.End > end)
            {
                copied.Append(piece.After);
            }
        }

        return PathBreaksExtension.Strip(copied.ToString().ReplaceLineEndings("\n"));
    }

    /// <summary>Whether <paramref name="other"/> has the same text in the same pieces: a part of the one is that part of the other.</summary>
    public bool Reads(SelectableText other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Pieces.Count == other.Pieces.Count && Pieces.Zip(other.Pieces).All(p => p.First.Reads(p.Second));
    }

    // Letters, digits and what belongs to them; a mark inside a word (it's, 1.5) holds it together.
    private static bool IsInWord(string text, int at)
    {
        var c = text[at];
        if (IsLetterOrDigit(text, at) || c is '_' or PathBreaksExtension.Break)
        {
            return true;
        }

        return at > 0 && at < text.Length - 1 && c switch
        {
            '\'' or '’' => char.IsLetter(text[at - 1]) && char.IsLetter(text[at + 1]),
            '.' or ',' => char.IsDigit(text[at - 1]) && char.IsDigit(text[at + 1]),
            _ => false,
        };
    }

    private static bool IsLetterOrDigit(string text, int at)
    {
        // The second half of a pair is what its first half is.
        var first = char.IsLowSurrogate(text[at]) && at > 0 && char.IsHighSurrogate(text[at - 1]) ? at - 1 : at;
        return char.IsLetterOrDigit(text, first)
            || char.GetUnicodeCategory(text, first) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
    }
}
