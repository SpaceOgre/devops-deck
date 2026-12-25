using System.Buffers.Binary;

namespace DevOpsDeck.App.Shared.Images;

/// <summary>Whether an image moves: made smaller, it would stand still without a word.</summary>
public static class ImageMotion
{
    /// <summary>Whether what <see cref="ImageMetadata.Remove"/> gave has more than one picture to show.</summary>
#pragma warning disable CS8524 // No unnamed value: ImageFormats.Detect is the only source.
    public static bool Moves(ReadOnlySpan<byte> clean, ImageFormat format) => format switch
    {
        ImageFormat.Png => HasChunk(clean, "acTL"u8, first: 8, isLengthBefore: true),
        ImageFormat.Jpeg => false,
        ImageFormat.Gif => GifPictures(clean) > 1,
        ImageFormat.WebP => HasChunk(clean, "ANMF"u8, first: 12, isLengthBefore: false),
    };
#pragma warning restore CS8524

    private static int GifPictures(ReadOnlySpan<byte> clean)
    {
        var pictures = 0;
        for (var at = ImageMetadata.AfterGifHeader(clean); at < clean.Length && clean[at] != 0x3B; at = ImageMetadata.AfterGifPart(clean, at))
        {
            pictures += clean[at] == 0x2C ? 1 : 0;
        }

        return pictures;
    }

    // PNG: the length, the name, the data and four bytes to check it. WebP: the name, the length and the data, to an even number.
    private static bool HasChunk(ReadOnlySpan<byte> clean, ReadOnlySpan<byte> name, int first, bool isLengthBefore)
    {
        for (long at = first; at + 8 <= clean.Length;)
        {
            var head = clean.Slice((int)at, 8);
            if (head.Slice(isLengthBefore ? 4 : 0, 4).SequenceEqual(name))
            {
                return true;
            }

            at += isLengthBefore
                ? BinaryPrimitives.ReadUInt32BigEndian(head) + 12L
                : BinaryPrimitives.ReadUInt32LittleEndian(head[4..]) is var length ? 8L + length + (length & 1) : 0;
        }

        return false;
    }
}
