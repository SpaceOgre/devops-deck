using System.Buffers.Binary;

namespace DevOpsDeck.App.Shared.Images;

/// <summary>
/// Takes out of an image what says where, when, with what and by whom it was made, without decoding it: the picture's own
/// data is copied byte for byte, so nothing is lost. What is kept is a list of what a picture needs to look the same (its
/// size, colours, colour profile and animation); everything else goes, also what stands after the image's end.
/// </summary>
/// <remarks>
/// A photo taken with the phone on its side says so in the same data (EXIF). Turning the picture itself would mean encoding
/// it again, so that one number stays, alone, in data written here: every viewer turns the picture by it.
/// </remarks>
public static class ImageMetadata
{
    private const int MaxOrientation = 8;

    /// <summary><paramref name="content"/> without its data about itself, or null when it is not a whole image of that format.</summary>
    public static byte[]? Remove(ReadOnlySpan<byte> content, ImageFormat format)
    {
        try
        {
#pragma warning disable CS8524 // No unnamed value: ImageFormats.Detect is the only source.
            return format switch
            {
                ImageFormat.Png => Png(content),
                ImageFormat.Jpeg => Jpeg(content),
                ImageFormat.Gif => Gif(content),
                ImageFormat.WebP => WebP(content),
            };
#pragma warning restore CS8524
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or OverflowException)
        {
            // A length that points outside the file: it ends too early, or is not what it says.
            return null;
        }
    }

    // A signature, then chunks: length, name, data, checksum.
    private static byte[]? Png(ReadOnlySpan<byte> content)
    {
        var kept = new MemoryStream(content.Length);
        kept.Write(content[..8]);
        var at = 8;
        var hasPicture = false;
        while (true)
        {
            var length = Length(BinaryPrimitives.ReadUInt32BigEndian(content.Slice(at, 4)));
            var chunk = content.Slice(at, checked(length + 12));
            var name = chunk.Slice(4, 4);
            if (at == 8 && !name.SequenceEqual("IHDR"u8))
            {
                return null;
            }

            if (IsPictureChunk(name))
            {
                kept.Write(chunk);
            }
            else if (name.SequenceEqual("eXIf"u8))
            {
                WriteOrientationChunk(kept, OrientationOf(chunk.Slice(8, length)));
            }
            else if (char.IsAsciiLetterUpper((char)name[0]))
            {
                // Needed to draw the picture, by the format's own rule, and unknown here.
                return null;
            }

            hasPicture |= name.SequenceEqual("IDAT"u8);
            if (name.SequenceEqual("IEND"u8))
            {
                return hasPicture ? kept.ToArray() : null;
            }

            at += chunk.Length;
        }
    }

    private static bool IsPictureChunk(ReadOnlySpan<byte> name) =>
        name.SequenceEqual("IHDR"u8) || name.SequenceEqual("PLTE"u8) || name.SequenceEqual("IDAT"u8) || name.SequenceEqual("IEND"u8)
        || name.SequenceEqual("tRNS"u8) || name.SequenceEqual("bKGD"u8) || name.SequenceEqual("pHYs"u8) || name.SequenceEqual("sBIT"u8)
        || name.SequenceEqual("cHRM"u8) || name.SequenceEqual("gAMA"u8) || name.SequenceEqual("sRGB"u8) || name.SequenceEqual("iCCP"u8)
        || name.SequenceEqual("cICP"u8) || name.SequenceEqual("mDCV"u8) || name.SequenceEqual("cLLI"u8)
        || name.SequenceEqual("acTL"u8) || name.SequenceEqual("fcTL"u8) || name.SequenceEqual("fdAT"u8);

    private static void WriteOrientationChunk(MemoryStream kept, int orientation)
    {
        if (orientation <= 1)
        {
            return;
        }

        byte[] named = [.. "eXIf"u8, .. OrientationOnly(orientation)];
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(number, (uint)(named.Length - 4));
        kept.Write(number);
        kept.Write(named);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc32(named));
        kept.Write(number);
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = uint.MaxValue;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc >> 1) ^ ((crc & 1) * 0xEDB88320);
            }
        }

        return ~crc;
    }

    // Segments up to the end marker: FF, a marker, a length, data. After a scan's header comes its data, with no length.
    private static byte[]? Jpeg(ReadOnlySpan<byte> content)
    {
        var kept = new MemoryStream(content.Length);
        kept.Write(content[..2]);
        var at = 2;
        var (orientation, orientationAt) = (1, 2L);
        var hasScan = false;
        while (true)
        {
            if (content.Slice(at, 1)[0] != 0xFF)
            {
                return null;
            }

            while (content.Slice(at + 1, 1)[0] == 0xFF)
            {
                at++; // fill bytes before a marker
            }

            var marker = content[at + 1];
            if (marker == 0xD9)
            {
                kept.Write(content.Slice(at, 2));
                return hasScan ? WithOrientation(kept.ToArray(), orientation, (int)orientationAt) : null;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(content.Slice(at + 2, 2));
            if (length < 2 || marker is 0 or 0x01 or (>= 0xD0 and <= 0xD8))
            {
                return null;
            }

            var segment = content.Slice(at, length + 2);
            var data = segment[4..];
            at += segment.Length;
            if (marker == 0xE0 && data.StartsWith("JFIF\0"u8) && data.Length >= 14)
            {
                // Without the small picture it may hold.
                kept.Write([0xFF, 0xE0, 0, 16]);
                kept.Write(data[..12]);
                kept.Write([0, 0]);
                orientationAt = kept.Length;
            }
            else if (marker == 0xE1 && data.StartsWith("Exif\0\0"u8))
            {
                orientation = Math.Max(orientation, OrientationOf(data[6..]));
            }
            else if (marker is (>= 0xC0 and <= 0xCF and not 0xC8) or (>= 0xDA and <= 0xDD)
                || (marker == 0xE2 && data.StartsWith("ICC_PROFILE\0"u8))
                || (marker == 0xEE && data.StartsWith("Adobe"u8)))
            {
                kept.Write(segment);
            }

            if (marker == 0xDA)
            {
                hasScan = true;
                var end = at;
                while (content.Slice(end, 1)[0] != 0xFF || content.Slice(end + 1, 1)[0] is 0 or (>= 0xD0 and <= 0xD7))
                {
                    end++;
                }

                kept.Write(content[at..end]);
                at = end;
            }
        }
    }

    private static byte[] WithOrientation(byte[] jpeg, int orientation, int at)
    {
        if (orientation <= 1)
        {
            return jpeg;
        }

        byte[] data = [.. "Exif\0\0"u8, .. OrientationOnly(orientation)];
        return [.. jpeg.AsSpan(0, at), 0xFF, 0xE1, 0, (byte)(data.Length + 2), .. data, .. jpeg.AsSpan(at)];
    }

    // Header, screen, colours, then blocks: an extension (0x21) or a picture (0x2C), each ending in sub-blocks, to 0x3B.
    private static byte[]? Gif(ReadOnlySpan<byte> content)
    {
        var kept = new MemoryStream(content.Length);
        var at = AfterGifHeader(content);
        kept.Write(content[..at]);
        var hasPicture = false;
        var control = 0..0; // how the next frame is drawn: written with it
        while (true)
        {
            var start = at;
            at = content.Slice(at, 1)[0] is 0x21 or 0x2C ? AfterGifPart(content, at) : at;
            switch (content[start])
            {
                case 0x3B:
                    kept.WriteByte(0x3B);
                    return hasPicture ? kept.ToArray() : null;
                case 0x2C:
                    kept.Write(content[control]);
                    kept.Write(content[start..at]);
                    (control, hasPicture) = (0..0, true);
                    break;
                case 0x21:
                    var label = content[start + 1];
                    var data = content[(start + 2)..at];

                    // How a frame is drawn and how often the animation runs; not comments, nor other programs' data (XMP),
                    // nor a text to draw, which no viewer shows: the control before that goes with it.
                    if (label is 0xF9 or 0x01)
                    {
                        control = label == 0xF9 ? start..at : 0..0;
                    }
                    else if (label == 0xFF && (data.StartsWith("\u000BNETSCAPE2.0"u8) || data.StartsWith("\u000BANIMEXTS1.0"u8)))
                    {
                        kept.Write(content[start..at]);
                    }

                    break;
                default:
                    return null;
            }
        }
    }

    /// <summary>Where a GIF's first part starts: after its screen and the screen's colours.</summary>
    internal static int AfterGifHeader(ReadOnlySpan<byte> content) => 13 + ColourTable(content.Slice(10, 1)[0]);

    /// <summary>Where the part after the one at <paramref name="at"/> starts, an extension (0x21) or a picture (0x2C).</summary>
    internal static int AfterGifPart(ReadOnlySpan<byte> content, int at)
    {
        at += content[at] == 0x2C ? 11 + ColourTable(content.Slice(at + 9, 1)[0]) : 2;
        while (content.Slice(at, 1)[0] is not 0 and var length)
        {
            at += length + 1;
        }

        return at + 1;
    }

    private static int ColourTable(byte flags) => (flags & 0x80) == 0 ? 0 : 3 << ((flags & 7) + 1);

    // RIFF: "RIFF", length, "WEBP", then chunks: name, length, data, a zero when the length is odd.
    private static byte[]? WebP(ReadOnlySpan<byte> content)
    {
        var length = Length(BinaryPrimitives.ReadUInt32LittleEndian(content.Slice(4, 4)));
        var chunks = content.Slice(12, length - 4);
        var orientation = 1;
        var body = WebPChunks(chunks, frame: false, ref orientation);
        if (body is null)
        {
            return null;
        }

        // The extended header says which parts follow: of these only the orientation may.
        if (body.AsSpan().StartsWith("VP8X"u8))
        {
            body[8] = (byte)((body[8] & ~0x0C) | (orientation > 1 ? 0x08 : 0));
            if (orientation > 1)
            {
                var exif = OrientationOnly(orientation);
                body = [.. body, .. "EXIF"u8, (byte)exif.Length, 0, 0, 0, .. exif];
            }
        }

        var file = new byte[body.Length + 12];
        content[..12].CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), (uint)(body.Length + 4));
        body.CopyTo(file, 12);
        return file;
    }

    private static byte[]? WebPChunks(ReadOnlySpan<byte> chunks, bool frame, ref int orientation)
    {
        var kept = new MemoryStream(chunks.Length);
        var hasPicture = false;
        while (chunks.Length > 0)
        {
            var name = chunks[..4];
            var length = Length(BinaryPrimitives.ReadUInt32LittleEndian(chunks.Slice(4, 4)));
            var data = chunks.Slice(8, length);

            // The last chunk's zero is sometimes left out.
            var whole = Math.Min(checked(8 + length + (length & 1)), chunks.Length);
            if (name.SequenceEqual("VP8 "u8) || name.SequenceEqual("VP8L"u8))
            {
                hasPicture = true;
                Write(kept, name, data);
            }
            else if (name.SequenceEqual("ALPH"u8))
            {
                Write(kept, name, data);
            }
            else if (!frame && name.SequenceEqual("ANMF"u8))
            {
                if (WebPChunks(data[16..], frame: true, ref orientation) is not { } drawn)
                {
                    return null;
                }

                hasPicture = true;
                Write(kept, name, [.. data[..16], .. drawn]);
            }
            else if (!frame && name.SequenceEqual("EXIF"u8))
            {
                orientation = Math.Max(orientation, OrientationOf(data.StartsWith("Exif\0\0"u8) ? data[6..] : data));
            }
            else if (!frame && (name.SequenceEqual("VP8X"u8) || name.SequenceEqual("ICCP"u8) || name.SequenceEqual("ANIM"u8)))
            {
                if (name.SequenceEqual("VP8X"u8) && length < 10)
                {
                    return null;
                }

                Write(kept, name, data);
            }

            chunks = chunks[whole..];
        }

        return hasPicture ? kept.ToArray() : null;

        static void Write(MemoryStream kept, ReadOnlySpan<byte> name, ReadOnlySpan<byte> data)
        {
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(number, (uint)data.Length);
            kept.Write(name);
            kept.Write(number);
            kept.Write(data);
            if ((data.Length & 1) == 1)
            {
                kept.WriteByte(0);
            }
        }
    }

    private static int Length(uint length) => length <= int.MaxValue ? (int)length : throw new ArgumentOutOfRangeException(nameof(length));

    // EXIF is a TIFF file: byte order, 42, where the first list is; the list's entries are 12 bytes, orientation is 0x0112.
    internal static int OrientationOf(ReadOnlySpan<byte> tiff)
    {
        if (tiff.Length < 8 || !(tiff.StartsWith("II"u8) || tiff.StartsWith("MM"u8)))
        {
            return 1;
        }

        var little = tiff[0] == (byte)'I';
        var list = little ? BinaryPrimitives.ReadUInt32LittleEndian(tiff[4..]) : BinaryPrimitives.ReadUInt32BigEndian(tiff[4..]);
        if (list > tiff.Length - 2)
        {
            return 1;
        }

        var count = Short(tiff[(int)list..], little);
        for (var i = 0; i < count; i++)
        {
            var at = (int)list + 2 + (i * 12);
            if (at + 12 > tiff.Length)
            {
                return 1;
            }

            if (Short(tiff[at..], little) == 0x0112)
            {
                return Short(tiff[(at + 8)..], little) is >= 1 and <= MaxOrientation and var orientation ? orientation : 1;
            }
        }

        return 1;

        static int Short(ReadOnlySpan<byte> at, bool little) =>
            little ? BinaryPrimitives.ReadUInt16LittleEndian(at) : BinaryPrimitives.ReadUInt16BigEndian(at);
    }

    // A TIFF list with that one entry and nothing else: 26 bytes.
    private static byte[] OrientationOnly(int orientation) =>
        [.. "MM\0*"u8, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0];
}
