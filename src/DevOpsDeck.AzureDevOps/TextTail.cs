using System.Text;

namespace DevOpsDeck.AzureDevOps;

/// <summary>How much of a text answer <see cref="AdoHttp.GetTextTailAsync"/> keeps, and how much it reads at most.</summary>
/// <param name="MaxLines">The most lines kept: the last ones.</param>
/// <param name="MaxKeptBytes">The most bytes (UTF-8, a line break counted as one) the kept lines may take.</param>
/// <param name="MaxLineChars">A longer line is cut to this many characters and ends with an ellipsis.</param>
/// <param name="MaxDownloadBytes">Reading stops after this many bytes of the answer, also inside a line.</param>
public sealed record TextTailLimits(int MaxLines, long MaxKeptBytes, int MaxLineChars, long MaxDownloadBytes)
{
    /// <summary>Checks that every limit is positive.</summary>
    public TextTailLimits Validated()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxLines, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxKeptBytes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxLineChars, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxDownloadBytes, 1);
        return this;
    }
}

/// <summary>The kept tail of a text answer.</summary>
/// <param name="Lines">The kept lines, without their line breaks.</param>
/// <param name="FirstLine">The number of the first kept line, counted from 1 over everything read.</param>
/// <param name="TotalLines">How many lines were read in all.</param>
/// <param name="ReachedDownloadCap">Reading stopped at <see cref="TextTailLimits.MaxDownloadBytes"/>: there is more after the kept lines.</param>
/// <param name="CutLines">How many kept lines were longer than <see cref="TextTailLimits.MaxLineChars"/> and were cut.</param>
public sealed record TextTail(IReadOnlyList<string> Lines, long FirstLine, long TotalLines, bool ReachedDownloadCap, int CutLines = 0)
{
    /// <summary>How many lines before the kept ones were left out.</summary>
    public long LeftOut => FirstLine - 1;

    /// <summary>An empty answer.</summary>
    public static TextTail Empty { get; } = new([], 1, 0, false);
}

/// <summary>
/// Reads text line by line from a stream and keeps its tail within <see cref="TextTailLimits"/> (the transport's reader;
/// public for tests). UTF-8 unless a byte order mark says otherwise; <c>\r\n</c>, <c>\n</c> and <c>\r</c> end a line.
/// </summary>
public static class TextTailReader
{
    /// <summary>What was read: the tail, and whether the answer looks like an HTML page (its first character is <c>&lt;</c>).</summary>
    public readonly record struct Result(TextTail Tail, bool LooksLikeHtml);

    /// <summary>Reads <paramref name="stream"/> to its end (or to the download cap) keeping the tail.</summary>
    public static async Task<Result> ReadAsync(Stream stream, TextTailLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(limits);
        limits.Validated();
        var counting = new CappedStream(stream, limits.MaxDownloadBytes);
        using var reader = new StreamReader(counting, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 64 * 1024, leaveOpen: true);
        var kept = new Queue<(string Line, long Bytes, bool Cut)>();
        long keptBytes = 0;
        long total = 0;
        var cutKept = 0;
        var sawText = false;
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            // The line the cap cut through is not a line of the text, unless it is all there is.
            if (counting.IsCut && total > 0)
            {
                break;
            }

            if (!sawText && line.AsSpan().TrimStart().Length > 0)
            {
                sawText = true;
                if (line.AsSpan().TrimStart()[0] == '<')
                {
                    return new(TextTail.Empty, true);
                }
            }

            total++;
            var cut = line.Length > limits.MaxLineChars;
            if (cut)
            {
                line = string.Concat(line.AsSpan(0, limits.MaxLineChars), "…");
                cutKept++;
            }

            var bytes = Encoding.UTF8.GetByteCount(line) + 1L;
            kept.Enqueue((line, bytes, cut));
            keptBytes += bytes;
            while (kept.Count > limits.MaxLines || (keptBytes > limits.MaxKeptBytes && kept.Count > 1))
            {
                var dropped = kept.Dequeue();
                keptBytes -= dropped.Bytes;
                cutKept -= dropped.Cut ? 1 : 0;
            }
        }

        var first = total - kept.Count + 1;
        return new(new TextTail([.. kept.Select(k => k.Line)], first, total, counting.IsCut, cutKept), false);
    }

    // Ends at the download cap, so that one endless line is not read whole either.
    private sealed class CappedStream(Stream inner, long cap) : Stream
    {
        private long _read;

        /// <summary>There was more after the cap. Known once the reader asked for it.</summary>
        public bool IsCut { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _read;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (count == 0 || IsCut)
            {
                return 0;
            }

            var left = cap - _read;
            var read = inner.Read(buffer, offset, (int)Math.Clamp(left, 1, count));
            return Counted(read, left);
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (buffer.IsEmpty || IsCut)
            {
                return 0;
            }

            var left = cap - _read;
            var read = await inner.ReadAsync(buffer[..(int)Math.Clamp(left, 1, buffer.Length)], cancellationToken).ConfigureAwait(false);
            return Counted(read, left);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        // At the cap one byte more tells whether the text ends there.
        private int Counted(int read, long left)
        {
            IsCut = left <= 0 && read > 0;
            _read += IsCut ? 0 : read;
            return IsCut ? 0 : read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
