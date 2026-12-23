using Avalonia.Controls;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// Maps a status or tone to the pseudo-class its control theme styles (<c>:succeeded</c>, <c>:green</c>, ...),
/// so templates pick colours from the tokens without converters or reflection.
/// </summary>
internal static class ToneClasses
{
    private static readonly string[] _statusClasses = [":neutral", ":succeeded", ":failed", ":running", ":waiting"];

    private static readonly string[] _toneClasses =
        [":neutral", ":succeeded", ":failed", ":running", ":waiting", ":orange", ":green", ":teal", ":slate", ":draft"];

    public static void Apply(IPseudoClasses pseudoClasses, StatusKind status) =>
        Apply(pseudoClasses, _statusClasses, (int)status);

    public static void Apply(IPseudoClasses pseudoClasses, BadgeTone tone) =>
        Apply(pseudoClasses, _toneClasses, (int)tone);

    private static void Apply(IPseudoClasses pseudoClasses, string[] names, int selected)
    {
        for (var i = 0; i < names.Length; i++)
        {
            pseudoClasses.Set(names[i], i == selected);
        }
    }
}
