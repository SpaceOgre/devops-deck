using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Tests.Shared.Design;

public class ThemeChoiceTests
{
    [Test]
    public async Task Follows_the_os_when_it_states_a_preference()
    {
        await Assert.That(ThemeChoice.Resolve(ThemePreference.System, osStatesPreference: true))
            .IsEqualTo(AppliedTheme.FollowSystem);
    }

    [Test]
    public async Task Is_dark_when_the_os_states_no_preference()
    {
        await Assert.That(ThemeChoice.Resolve(ThemePreference.System, osStatesPreference: false))
            .IsEqualTo(AppliedTheme.Dark);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task An_override_wins(bool osStatesPreference)
    {
        await Assert.That(ThemeChoice.Resolve(ThemePreference.Light, osStatesPreference)).IsEqualTo(AppliedTheme.Light);
        await Assert.That(ThemeChoice.Resolve(ThemePreference.Dark, osStatesPreference)).IsEqualTo(AppliedTheme.Dark);
    }
}
