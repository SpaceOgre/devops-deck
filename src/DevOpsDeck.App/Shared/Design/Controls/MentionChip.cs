using Avalonia;
using Avalonia.Controls;
using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A mention (<c>#4102</c>, <c>!4817</c>) in a <see cref="MarkdownView"/>'s text, as Azure DevOps shows one: the icon
/// (a work item type's in its colour), the id, the title (trimmed; the tooltip has it whole) and the state. A button: a
/// click, Enter or Space runs <see cref="Button.Command"/> with the <see cref="MarkdownMention"/>, which the page decides
/// what to do with; a Ctrl+click runs <see cref="LinkButton.BrowserCommand"/> (the browser) when set.
/// </summary>
public class MentionChip : LinkButton
{
    public static readonly StyledProperty<MarkdownMention?> MentionProperty =
        AvaloniaProperty.Register<MentionChip, MarkdownMention?>(nameof(Mention));

    protected override Type StyleKeyOverride => typeof(MentionChip);

    /// <summary>What the chip shows.</summary>
    public MarkdownMention? Mention
    {
        get => GetValue(MentionProperty);
        set => SetValue(MentionProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == MentionProperty)
        {
            var mention = change.GetNewValue<MarkdownMention?>();
            ToolTip.SetTip(this, mention?.ToolTip);
            Avalonia.Automation.AutomationProperties.SetName(this, mention?.ToolTip);
        }
    }
}
