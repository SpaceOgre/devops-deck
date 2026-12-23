using Avalonia.Controls.Primitives;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// On or off, for a setting that takes effect at once. The knob's side says which (never colour alone), Space and Enter
/// flip it, and a screen reader hears its name and whether it is on. It draws no text: a <see cref="SettingRow"/> names
/// it, else give it an <c>AutomationProperties.Name</c>.
/// </summary>
public class Switch : ToggleButton
{
    /// <summary>Flips it as a click would (a click on its row's text).</summary>
    public void Flip()
    {
        if (IsEffectivelyEnabled)
        {
            OnClick();
        }
    }
}
