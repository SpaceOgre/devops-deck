namespace DevOpsDeck.App.Shared.Mentions;

/// <summary>
/// The text last cut or copied from a box with mentions, and who was chosen in it. One per organisation
/// (<see cref="Connection.OrganisationSession.MentionClip"/>), whose ids they are, so a mention goes from one text to another.
/// Only a paste of exactly that text takes them. In memory only.
/// </summary>
public sealed class MentionClip
{
    private string _text = string.Empty;
    private MentionRange[] _ranges = [];

    /// <summary>Remembers <paramref name="text"/> and the mentions in it, placed from its start.</summary>
    internal void Set(string text, IEnumerable<MentionRange> ranges) => (_text, _ranges) = (text, [.. ranges]);

    /// <summary>The mentions of <paramref name="pasted"/>; none when it is not the text that was cut or copied.</summary>
    internal IReadOnlyList<MentionRange> In(string pasted) => string.Equals(pasted, _text, StringComparison.Ordinal) ? _ranges : [];
}
