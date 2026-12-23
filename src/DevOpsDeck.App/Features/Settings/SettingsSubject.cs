using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// The Settings page as the side pane's strip names it in a narrow window (its first tab, where a list page shows its
/// selection): Settings, with its rail icon, titled by the tab shown (<c>Team profile</c>).
/// </summary>
public sealed partial class SettingsSubject : ObservableObject, IPaneSubject
{
    /// <summary>The page, as a reference no link names (a link to it never focuses the page instead of opening beside).</summary>
    public ItemRef Ref { get; } = new("page", "settings");

    public string SubjectName => SettingsViewModel.PageSubjectName;

    public string ShortLabel => SettingsViewModel.PageSubjectName;

    /// <summary>The page shown, by its name in the menu (<see cref="SettingsViewModel.TitleOf"/>).</summary>
    [ObservableProperty]
    public partial string? Title { get; set; } = nameof(SettingsTab.General);

    public string IconKey => KindIcons.Settings;

    public HexColour? IconColour => null;

    public StatusKind Status => StatusKind.Neutral;
}
