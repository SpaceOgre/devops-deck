namespace DevOpsDeck.App.Shared.Design.Diff;

/// <summary>Texts whatever way their lines end: a text box writes its own endings.</summary>
public static class LineBreaks
{
    /// <summary><paramref name="text"/> with every line ended by a line feed. Only the usual endings: other characters stay.</summary>
    public static string Normalize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
    }

    /// <summary>Whether two texts are the same but for the way their lines end.</summary>
    public static bool AreSame(string a, string b) => string.Equals(Normalize(a), Normalize(b), StringComparison.Ordinal);
}
