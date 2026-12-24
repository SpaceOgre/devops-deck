using System.Buffers.Binary;
using System.IO.Compression;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>Small invented images, built part by part, so a test says which parts there are.</summary>
internal static class SampleImages
{
    /// <summary>What a test puts where a photo's place, camera or author would be: none of it may be left.</summary>
    public const string Private = "PRIVATE-PLACE-59.33";

    /// <summary>A whole PNG of one colour, any size, with <paramref name="extra"/> chunks before the picture.</summary>
    public static byte[] Png(int width = 4, int height = 3, params byte[][] extra)
    {
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        (header[8], header[9]) = (8, 2);
        var pixels = new MemoryStream();
        using (var packed = new ZLibStream(pixels, CompressionLevel.Optimal, leaveOpen: true))
        {
            var row = new byte[1 + (width * 3)];
            row.AsSpan(1).Fill(0x7B);
            for (var y = 0; y < height; y++)
            {
                packed.Write(row);
            }
        }

        return [0x89, .. "PNG\r\n"u8, 0x1A, 0x0A, .. Chunk("IHDR", header), .. extra.SelectMany(e => e), .. Chunk("IDAT", pixels.ToArray()), .. Chunk("IEND", [])];
    }

    public static byte[] Chunk(string name, byte[] data)
    {
        byte[] named = [.. System.Text.Encoding.ASCII.GetBytes(name), .. data];
        var chunk = new byte[data.Length + 12];
        BinaryPrimitives.WriteInt32BigEndian(chunk, data.Length);
        named.CopyTo(chunk, 4);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(chunk.Length - 4), Crc(named));
        return chunk;
    }

    private static uint Crc(byte[] data)
    {
        var crc = uint.MaxValue;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) == 1 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }
        }

        return ~crc;
    }

    /// <summary>EXIF as a camera writes it: its make, the orientation, and a text after the list.</summary>
    public static byte[] Exif(int orientation, bool little = true)
    {
        byte[] Short(int value) => little ? [(byte)value, 0] : [0, (byte)value];
        byte[] Long(int value) => little ? [(byte)value, 0, 0, 0] : [0, 0, 0, (byte)value];
        return
        [
            .. little ? "II*\0"u8 : "MM\0*"u8, .. Long(8), .. Short(2),
            .. little ? [0x0F, 0x01] : new byte[] { 0x01, 0x0F }, .. Short(2), .. Long(Private.Length), .. Long(38),
            .. little ? [0x12, 0x01] : new byte[] { 0x01, 0x12 }, .. Short(3), .. Long(1), .. Short(orientation), 0, 0,
            .. Long(0), .. System.Text.Encoding.ASCII.GetBytes(Private),
        ];
    }

    public static byte[] Segment(byte marker, params byte[] data) => [0xFF, marker, (byte)((data.Length + 2) >> 8), (byte)(data.Length + 2), .. data];

    /// <summary>A JPEG's parts in order; the picture's data is invented and only copied.</summary>
    public static byte[] Jpeg(params byte[][] extra) =>
    [
        0xFF, 0xD8, .. Segment(0xE0, [.. "JFIF\0"u8, 1, 1, 0, 0, 1, 0, 1, 0, 0]), .. extra.SelectMany(e => e), .. JpegPicture, 0xFF, 0xD9,
    ];

    /// <summary>Tables, frame and two scans with a stuffed FF and a restart marker in their data.</summary>
    public static byte[] JpegPicture { get; } =
    [
        .. Segment(0xDB, 1, 2, 3), .. Segment(0xC2, 8, 0, 1, 0, 1, 1), .. Segment(0xDA, 1, 1, 0), 0x12, 0xFF, 0x00, 0x34, 0xFF, 0xD0, 0x56,
        .. Segment(0xC4, 9, 9), .. Segment(0xDA, 1, 1, 1), 0x78, 0x9A,
    ];

    /// <summary>A GIF of one pixel with <paramref name="extra"/> extensions before the picture.</summary>
    public static byte[] Gif(params byte[][] extra) =>
    [
        .. "GIF89a"u8, 1, 0, 1, 0, 0x80, 0, 0, 0, 0, 0, 0xFF, 0xFF, 0xFF, .. extra.SelectMany(e => e),
        0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 1, 0, 0x3B,
    ];

    public static byte[] GifExtension(byte label, params byte[][] blocks) => [0x21, label, .. blocks.SelectMany(b => (byte[])[(byte)b.Length, .. b]), 0];

    public static byte[] WebPChunk(string name, params byte[] data)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, data.Length);
        return [.. System.Text.Encoding.ASCII.GetBytes(name), .. length, .. data, .. new byte[data.Length & 1]];
    }

    public static byte[] WebP(params byte[][] chunks)
    {
        byte[] body = [.. "WEBP"u8, .. chunks.SelectMany(c => c)];
        var length = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, body.Length);
        return [.. "RIFF"u8, .. length, .. body];
    }
}
