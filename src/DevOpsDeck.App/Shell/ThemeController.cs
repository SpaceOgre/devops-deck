using Avalonia;
using Avalonia.Styling;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shell;

/// <summary>Applies a theme preference to the running application (see <see cref="ThemeChoice"/>).</summary>
internal sealed class ThemeController(Application application) : IThemeController
{
    public ThemePreference Current { get; private set; } = ThemePreference.System;

    public void Apply(ThemePreference preference)
    {
        Current = preference;
        application.RequestedThemeVariant = ThemeChoice.Resolve(preference, ThemeChoice.OsStatesPreference()) switch
        {
            AppliedTheme.Dark => ThemeVariant.Dark,
            AppliedTheme.Light => ThemeVariant.Light,
            AppliedTheme.FollowSystem => ThemeVariant.Default,
        };
    }
}
