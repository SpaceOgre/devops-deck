using Microsoft.Win32;

namespace DevOpsDeck.App.Shared.Design;

/// <summary>The theme asked for: the OS setting (the default), or an override.</summary>
public enum ThemePreference
{
    System,
    Dark,
    Light,
}

/// <summary>The theme to apply: follow the OS (and its later changes), or a fixed one.</summary>
public enum AppliedTheme
{
    FollowSystem,
    Dark,
    Light,
}

/// <summary>
/// Picks the theme: an override wins; otherwise the app follows the OS light/dark setting, and is dark when
/// the OS states no preference.
/// </summary>
public static class ThemeChoice
{
    public static AppliedTheme Resolve(ThemePreference preference, bool osStatesPreference) => preference switch
    {
        ThemePreference.Dark => AppliedTheme.Dark,
        ThemePreference.Light => AppliedTheme.Light,
        ThemePreference.System when osStatesPreference => AppliedTheme.FollowSystem,
        ThemePreference.System => AppliedTheme.Dark,
    };

    /// <summary>
    /// Whether the OS says light or dark. Windows says it with <c>AppsUseLightTheme</c> under
    /// <c>HKCU\...\Themes\Personalize</c>; when that value is missing it has no preference. macOS always has one.
    /// </summary>
    public static bool OsStatesPreference()
    {
        if (!OperatingSystem.IsWindows())
        {
            return true;
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}
