namespace DevOpsDeck.App.Shared.People;

/// <summary>
/// What a person's card (<c>PersonCard</c>) does beyond showing: copy a text. Given once to the window (inherited by every
/// card in it); the app copies through the action pipeline and the clipboard, with the usual toast. No Avalonia types.
/// </summary>
public interface IPersonCardActions
{
    /// <summary>Copies <paramref name="text"/>; <paramref name="what"/> names it for the toast (<c>the name of Noor Sample</c>).</summary>
    void Copy(string what, string text);
}
