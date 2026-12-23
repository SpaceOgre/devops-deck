using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input.TextInput;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>
/// The field for a token: dots instead of its text, a keyboard that learns nothing from it, nothing to copy or undo, and
/// for a screen reader only that something is in it.
/// </summary>
internal sealed class TokenBox : TextBox
{
    internal TokenBox()
    {
        Ui.AsField(this, "Token");
        PasswordChar = '•';
        IsUndoEnabled = false;
        TextInputOptions.SetContentType(this, TextInputContentType.Password);
        TextInputOptions.SetIsSensitive(this, true);
        TextInputOptions.SetShowSuggestions(this, false);
        TextInputOptions.SetAutoCapitalization(this, false);
    }

    protected override Type StyleKeyOverride => typeof(TextBox);

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    // TextBox's own gives the text itself to whatever reads the screen.
    private sealed class Peer(TokenBox owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Edit;

        protected override string? GetNameCore() => string.IsNullOrEmpty(owner.Text) ? "Token, a password field, empty" : "Token, a password field, filled in";
    }
}
