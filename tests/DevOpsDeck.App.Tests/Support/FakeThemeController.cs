using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Tests.Support;

internal sealed class FakeThemeController : IThemeController
{
    public ThemePreference Current { get; private set; }

    public List<ThemePreference> Applied { get; } = [];

    public void Apply(ThemePreference preference)
    {
        Current = preference;
        Applied.Add(preference);
    }
}
