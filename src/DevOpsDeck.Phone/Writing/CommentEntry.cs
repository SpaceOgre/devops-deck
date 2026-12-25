using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.Phone.Storage;

namespace DevOpsDeck.Phone.Writing;

/// <summary>What the field under an item's comments says.</summary>
/// <param name="Kept">The text that was begun, or null.</param>
/// <param name="IsReading">The comments are being read.</param>
/// <param name="HasFailed">They could not be read the last time.</param>
public sealed record CommentEntry(KeptText? Kept, bool IsReading, bool HasFailed)
{
    /// <summary>The most of a text that a screen reader says of it.</summary>
    public const int MaxSpoken = 80;

    private const string Write = "Write a comment";

    /// <summary>The line in it: the beginning of the text, and first that it may have been sent.</summary>
    public string Text => Kept is null ? Write : Kept.MayHaveBeenSent ? $"May have been sent: {Beginning}" : Beginning;

    /// <summary>What a screen reader says.</summary>
    public string Name => Kept is null ? Write : $"{Write}, {(Kept.MayHaveBeenSent ? "may have been sent" : "begun and not sent")}: {Beginning}";

    /// <summary>
    /// What the list above it is worth to someone who looks whether their comment is there: null when it was read, or when
    /// there is nothing to look for.
    /// </summary>
    public string? Looking => Kept is not { MayHaveBeenSent: true } ? null
        : IsReading ? "Reading the comments again. Yours may not be in the list yet."
        : HasFailed ? "The comments could not be read, so it is not known whether yours is there."
        : null;

    private string Beginning
    {
        get
        {
            var text = Kept!.Text.TrimStart().ReplaceLineEndings(" ");
            if (text.Length == 0 && Kept.Images.Count > 0)
            {
                return WordText.Count(Kept.Images.Count, "image");
            }

            if (text.Length <= MaxSpoken)
            {
                return text;
            }

            // Not through the middle of a sign that is two characters long.
            return $"{text[..(char.IsHighSurrogate(text[MaxSpoken - 1]) ? MaxSpoken - 1 : MaxSpoken)]}…";
        }
    }
}
