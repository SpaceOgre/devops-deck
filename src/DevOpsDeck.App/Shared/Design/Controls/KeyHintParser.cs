namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// Splits a shortcut such as <c>Ctrl+Shift+P</c> into its keys. A <c>+</c> that is itself the key
/// (<c>Ctrl++</c>, or <c>+</c> alone) is kept as a key.
/// </summary>
public static class KeyHintParser
{
    public static IReadOnlyList<string> Split(string? keys)
    {
        if (string.IsNullOrWhiteSpace(keys))
        {
            return [];
        }

        var parts = new List<string>();
        var start = 0;
        var text = keys.Trim();
        for (var i = 0; i < text.Length; i++)
        {
            // A '+' separates keys only when there is a key before it; otherwise it is the key.
            if (text[i] == '+' && i > start)
            {
                parts.Add(text[start..i].Trim());
                start = i + 1;
            }
        }

        if (start < text.Length)
        {
            parts.Add(text[start..].Trim());
        }

        return parts;
    }
}
