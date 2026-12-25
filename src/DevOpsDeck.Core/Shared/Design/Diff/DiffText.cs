using System.Text;

namespace DevOpsDeck.App.Shared.Design.Diff;

/// <summary>How a side's bytes were read as text.</summary>
public enum TextEncodingKind
{
    /// <summary>Nothing to read: the side does not exist (an added file's old side, a deleted file's new side).</summary>
    None,
    Utf8,
    Utf8Bom,
    Utf16LittleEndian,
    Utf16BigEndian,

    /// <summary>Not valid UTF-8 and no byte order mark: read byte by byte as Latin-1, so nothing is lost, but some characters may show wrong.</summary>
    Latin1,

    /// <summary>A NUL byte in the start: not text, no diff.</summary>
    Binary,
}

/// <summary>The line ends a side uses.</summary>
[Flags]
public enum LineEndings
{
    None = 0,
    Lf = 1,
    CrLf = 2,
    Cr = 4,
}

/// <summary>
/// One side of a diff as lines: the text read from its bytes (<see cref="Read"/>), split at <c>\r\n</c>, <c>\n</c> and
/// <c>\r</c>, with the line ends it used and whether its last line ended with one. An absent side (an added file's old
/// one) is <see cref="Empty"/>: no lines.
/// </summary>
public sealed class DiffText
{
    /// <summary>The most bytes of a side looked at for a NUL byte (git looks at the first 8,000).</summary>
    public const int BinaryProbeBytes = 8000;

    private DiffText(IReadOnlyList<string> lines, TextEncodingKind encoding, LineEndings endings, bool endsWithNewline, long byteCount)
    {
        Lines = lines;
        Encoding = encoding;
        Endings = endings;
        EndsWithNewline = endsWithNewline;
        ByteCount = byteCount;
    }

    /// <summary>No side: an added file's old side, a deleted file's new side.</summary>
    public static DiffText Empty { get; } = new([], TextEncodingKind.None, LineEndings.None, true, 0);

    /// <summary>The lines, without their line ends. An empty file has none; a file of one newline has one empty line.</summary>
    public IReadOnlyList<string> Lines { get; }

    public TextEncodingKind Encoding { get; }

    /// <summary>Every kind of line end found.</summary>
    public LineEndings Endings { get; }

    /// <summary>Whether the last line ends with a line end (true for an empty side).</summary>
    public bool EndsWithNewline { get; }

    /// <summary>How many bytes the side had.</summary>
    public long ByteCount { get; }

    public bool IsBinary => Encoding == TextEncodingKind.Binary;

    /// <summary>The encoding in words: <c>UTF-8</c>, <c>UTF-8 with BOM</c>, <c>UTF-16 LE</c>, <c>Latin-1</c>.</summary>
    public string EncodingName => NameOf(Encoding);

    /// <summary>The line ends in words: <c>LF</c>, <c>CRLF</c>, <c>CR</c>, or <c>mixed</c>; null for none.</summary>
    public string? EndingsName => Endings switch
    {
        LineEndings.None => null,
        LineEndings.Lf => "LF",
        LineEndings.CrLf => "CRLF",
        LineEndings.Cr => "CR",
        // Flags: every combination of endings is "mixed".
        _ => "mixed",
    };

    /// <summary>
    /// Reads a side's bytes: a byte order mark decides UTF-8 or UTF-16; without one a NUL byte in the first
    /// <see cref="BinaryProbeBytes"/> means binary, valid UTF-8 is UTF-8, and anything else is read as Latin-1 (best
    /// effort, said in the diff's notes). Decoding never throws.
    /// </summary>
    public static DiffText Read(ReadOnlySpan<byte> bytes)
    {
        string text;
        TextEncodingKind encoding;
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            text = new UTF8Encoding(false, false).GetString(bytes[3..]);
            encoding = TextEncodingKind.Utf8Bom;
        }
        else if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
        {
            text = new UnicodeEncoding(false, false, false).GetString(bytes[2..]);
            encoding = TextEncodingKind.Utf16LittleEndian;
        }
        else if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
        {
            text = new UnicodeEncoding(true, false, false).GetString(bytes[2..]);
            encoding = TextEncodingKind.Utf16BigEndian;
        }
        else if (bytes[..Math.Min(bytes.Length, BinaryProbeBytes)].Contains((byte)0))
        {
            return new DiffText([], TextEncodingKind.Binary, LineEndings.None, true, bytes.Length);
        }
        else if (IsValidUtf8(bytes))
        {
            text = System.Text.Encoding.UTF8.GetString(bytes);
            encoding = TextEncodingKind.Utf8;
        }
        else
        {
            text = System.Text.Encoding.Latin1.GetString(bytes);
            encoding = TextEncodingKind.Latin1;
        }

        var (lines, endings, endsWithNewline) = Split(text);
        return new DiffText(lines, encoding, endings, endsWithNewline, bytes.Length);
    }

    /// <summary>A side from text already read (tests, the gallery): UTF-8.</summary>
    public static DiffText FromString(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var (lines, endings, endsWithNewline) = Split(text);
        return new DiffText(lines, TextEncodingKind.Utf8, endings, endsWithNewline, System.Text.Encoding.UTF8.GetByteCount(text));
    }

    /// <summary>The words for an encoding.</summary>
    public static string NameOf(TextEncodingKind encoding) => encoding switch
    {
        TextEncodingKind.Utf8 => "UTF-8",
        TextEncodingKind.Utf8Bom => "UTF-8 with BOM",
        TextEncodingKind.Utf16LittleEndian => "UTF-16 LE",
        TextEncodingKind.Utf16BigEndian => "UTF-16 BE",
        TextEncodingKind.Latin1 => "Latin-1",
        TextEncodingKind.Binary => "binary",
        TextEncodingKind.None => "none",
    };

    private static bool IsValidUtf8(ReadOnlySpan<byte> bytes) => System.Text.Unicode.Utf8.IsValid(bytes);

    // Lines at \r\n, \n or \r; a final line end makes no empty last line.
    private static (List<string> Lines, LineEndings Endings, bool EndsWithNewline) Split(string text)
    {
        var lines = new List<string>();
        var endings = LineEndings.None;
        var start = 0;
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\n' || c == '\r')
            {
                lines.Add(text[start..i]);
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    endings |= LineEndings.CrLf;
                    i += 2;
                }
                else
                {
                    endings |= c == '\n' ? LineEndings.Lf : LineEndings.Cr;
                    i++;
                }

                start = i;
                continue;
            }

            i++;
        }

        var endsWithNewline = start == text.Length;
        if (!endsWithNewline)
        {
            lines.Add(text[start..]);
        }

        return (lines, endings, endsWithNewline);
    }
}
