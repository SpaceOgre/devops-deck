using System.Buffers.Binary;

namespace DevOpsDeck.App.Shared.Images;

/// <summary>What an image says about its size and which way is up, read without decoding it.</summary>
/// <param name="Width">In pixels.</param>
/// <param name="Height">In pixels.</param>
/// <param name="Orientation">As EXIF counts: 1 is as it stands.</param>
public readonly record struct ImageHeader(int Width, int Height, int Orientation)
{
    /// <summary>
    /// The header of what <see cref="ImageMetadata.Remove"/> gave, whose parts are whole; null when it has no size. When
    /// several parts say one, the largest counts.
    /// </summary>
    public static ImageHeader? Read(ReadOnlySpan<byte> clean, ImageFormat format)
    {
        try
        {
#pragma warning disable CS8524 // No unnamed value: ImageFormats.Detect is the only source.
            var header = format switch
            {
                ImageFormat.Png => Png(clean),
                ImageFormat.Jpeg => Jpeg(clean),
                ImageFormat.Gif => Gif(clean),
                ImageFormat.WebP => WebP(clean),
            };
#pragma warning restore CS8524
            return header is { Width: > 0, Height: > 0 } ? header : null;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or OverflowException)
        {
            return null;
        }
    }

    private ImageHeader Or(int width, int height) => (long)width * height > (long)Width * Height ? this with { Width = width, Height = height } : this;

    private static ImageHeader Png(ReadOnlySpan<byte> content)
    {
        var header = new ImageHeader(
            checked((int)BinaryPrimitives.ReadUInt32BigEndian(content.Slice(16, 4))), checked((int)BinaryPrimitives.ReadUInt32BigEndian(content.Slice(20, 4))), 1);
        for (var at = 8; at < content.Length;)
        {
            var length = checked((int)BinaryPrimitives.ReadUInt32BigEndian(content.Slice(at, 4)));
            if (content.Slice(at + 4, 4).SequenceEqual("eXIf"u8))
            {
                header = header with { Orientation = ImageMetadata.OrientationOf(content.Slice(at + 8, length)) };
            }

            at = checked(at + length + 12);
        }

        return header;
    }

    private static ImageHeader Jpeg(ReadOnlySpan<byte> content)
    {
        var header = new ImageHeader(0, 0, 1);
        for (var at = 2; content.Slice(at + 1, 1)[0] is not 0xD9 and var marker;)
        {
            var length = BinaryPrimitives.ReadUInt16BigEndian(content.Slice(at + 2, 2));
            var data = content.Slice(at + 4, length - 2);
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                header = header.Or(BinaryPrimitives.ReadUInt16BigEndian(data.Slice(3, 2)), BinaryPrimitives.ReadUInt16BigEndian(data.Slice(1, 2)));
            }
            else if (marker == 0xE1 && data.StartsWith("Exif\0\0"u8))
            {
                header = header with { Orientation = ImageMetadata.OrientationOf(data[6..]) };
            }

            at += length + 2;

            // After a scan's header its data, to the next marker.
            while (marker == 0xDA && (content.Slice(at, 1)[0] != 0xFF || content.Slice(at + 1, 1)[0] is 0 or (>= 0xD0 and <= 0xD7)))
            {
                at++;
            }
        }

        return header;
    }

    // The screen, and every picture on it: a decoder makes room for one that is larger than the screen.
    private static ImageHeader Gif(ReadOnlySpan<byte> content)
    {
        var (width, height) = (Number(content, 6), Number(content, 8));
        for (var at = ImageMetadata.AfterGifHeader(content); content.Slice(at, 1)[0] is not 0x3B and var part;)
        {
            if (part == 0x2C)
            {
                width = Math.Max(width, Number(content, at + 1) + Number(content, at + 5));
                height = Math.Max(height, Number(content, at + 3) + Number(content, at + 7));
            }

            at = ImageMetadata.AfterGifPart(content, at);
        }

        return new(width, height, 1);

        static int Number(ReadOnlySpan<byte> content, int at) => BinaryPrimitives.ReadUInt16LittleEndian(content.Slice(at, 2));
    }

    private static ImageHeader WebP(ReadOnlySpan<byte> content)
    {
        var header = new ImageHeader(0, 0, 1);
        for (var at = 12; at < content.Length;)
        {
            var name = content.Slice(at, 4);
            var length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(content.Slice(at + 4, 4)));
            var data = content.Slice(at + 8, length);
            if (name.SequenceEqual("VP8X"u8))
            {
                header = header.Or(1 + Three(data[4..]), 1 + Three(data[7..]));
            }
            else if (name.SequenceEqual("VP8 "u8))
            {
                header = header.Or(
                    BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(6, 2)) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(8, 2)) & 0x3FFF);
            }
            else if (name.SequenceEqual("VP8L"u8))
            {
                var size = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(1, 4));
                header = header.Or(1 + (int)(size & 0x3FFF), 1 + (int)((size >> 14) & 0x3FFF));
            }
            else if (name.SequenceEqual("EXIF"u8))
            {
                header = header with { Orientation = ImageMetadata.OrientationOf(data) };
            }

            at = checked(at + 8 + length + (length & 1));
        }

        return header;

        static int Three(ReadOnlySpan<byte> at) => at.Slice(0, 3)[0] | (at[1] << 8) | (at[2] << 16);
    }
}
