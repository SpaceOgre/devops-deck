using System.Buffers.Binary;

namespace DevOpsDeck.App.Shared.Images;

/// <summary>An image a text can hold. SVG is none of them: it can carry scripts and addresses.</summary>
public enum ImageFormat
{
    Png,
    Jpeg,
    Gif,
    WebP,
}

/// <summary>Which image a file is, by its content: its name is not asked.</summary>
public static class ImageFormats
{
    /// <summary>The formats in words, for a dialog and a refusal.</summary>
    public const string InWords = "PNG, JPEG, GIF or WebP";

    /// <summary>The format <paramref name="content"/> starts as, or null when it is none of ours.</summary>
    public static ImageFormat? Detect(ReadOnlySpan<byte> content) =>
        IsPng(content) ? ImageFormat.Png
        : content.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? ImageFormat.Jpeg
        : content.StartsWith("GIF87a"u8) || content.StartsWith("GIF89a"u8) ? ImageFormat.Gif
        : content.Length >= 12 && content.StartsWith("RIFF"u8) && content[8..].StartsWith("WEBP"u8) ? ImageFormat.WebP
        : null;

    /// <summary>The extension a file of this format gets, whatever the one it came with.</summary>
#pragma warning disable CS8524 // No unnamed value: Detect is the only source.
    public static string ExtensionOf(ImageFormat format) => format switch
    {
        ImageFormat.Png => ".png",
        ImageFormat.Jpeg => ".jpg",
        ImageFormat.Gif => ".gif",
        ImageFormat.WebP => ".webp",
    };
#pragma warning restore CS8524

    private static bool IsPng(ReadOnlySpan<byte> content) =>
        content.Length >= 8 && BinaryPrimitives.ReadUInt64BigEndian(content) == 0x89504E470D0A1A0A;
}
