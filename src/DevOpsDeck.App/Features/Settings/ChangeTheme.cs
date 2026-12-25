using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>Applies a theme at once and saves it, from the Settings page or the palette.</summary>
public static class ChangeTheme
{
    public static void Run(SettingsStore settings, IThemeController theme, ThemePreference preference)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(theme);
        theme.Apply(preference);
        settings.Update(s => s with { Theme = preference });
    }

    public static string Describe(ThemePreference preference) => preference switch
    {
        ThemePreference.Dark => "Dark",
        ThemePreference.Light => "Light",
        ThemePreference.System => "Follow system",
    };
}
