using System.Globalization;

namespace DevOpsDeck.App.Shared.Items;

/// <summary>
/// What copying an item's id puts on the clipboard, on the computer and the phone: the number alone, as people write it in a
/// chat or a commit message (<c>4821</c>; the <c>!</c> and <c>#</c> are added where they are wanted). A pipeline run's is its
/// build id.
/// </summary>
public static class CopiedId
{
    /// <summary>What is said when the clipboard did not take it.</summary>
    public const string Failed = "The clipboard could not be written.";

    public static string Of(int id) => id.ToString(CultureInfo.InvariantCulture);
}
