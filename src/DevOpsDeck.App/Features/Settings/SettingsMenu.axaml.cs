using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>The Settings page's menu, drawn twice: beside the page and in the drop-down of a folded one.</summary>
public partial class SettingsMenu : SideMenu
{
    public SettingsMenu() => InitializeComponent();

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(SideMenu);
}
