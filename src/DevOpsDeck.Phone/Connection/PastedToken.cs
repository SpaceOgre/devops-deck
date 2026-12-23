namespace DevOpsDeck.Phone.Connection;

/// <summary>
/// What the step for the token says about the clipboard. "Paste" empties it. A keyboard can also put its own copy in the
/// field (the suggestion above the keys), and so can a password manager: that is no paste for the app, only much text at
/// once.
/// </summary>
public static class PastedToken
{
    /// <summary>Nobody types this many characters in one go, and no token is shorter.</summary>
    private const int AtOnce = 8;

    public const string Nothing = "There is no text on the clipboard.";

    public const string Emptied = "Pasted, and removed from the clipboard.";

    public const string EmptiedNotKeyboard = "Removed from the clipboard. Your keyboard may still have it in its own list of copied texts: delete it there too.";

    public const string NotEmptied = "This did not come through Paste, so the clipboard was not emptied. If you copied the token, delete it from your keyboard's list of copied texts.";

    /// <summary>The field's text grew by more than typing does.</summary>
    public static bool CameAtOnce(string? before, string? after) => (after?.Length ?? 0) - (before?.Length ?? 0) >= AtOnce;

    /// <summary>The clipboard still has the token that is in the field, so it can be emptied. Never anything else that is on it.</summary>
    public static bool IsStillOn(string? clipboard, string? field) => clipboard?.Trim() is { Length: >= AtOnce } copied && field?.Contains(copied, StringComparison.Ordinal) == true;
}
