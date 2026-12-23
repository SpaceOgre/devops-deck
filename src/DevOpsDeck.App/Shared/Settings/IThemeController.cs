using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Shared.Settings;

/// <summary>Applies a theme to the running app. The shell implements it; view models only call it.</summary>
public interface IThemeController
{
    /// <summary>The preference currently applied.</summary>
    ThemePreference Current { get; }

    /// <summary>Applies <paramref name="preference"/> at once (it is not saved here).</summary>
    void Apply(ThemePreference preference);
}
