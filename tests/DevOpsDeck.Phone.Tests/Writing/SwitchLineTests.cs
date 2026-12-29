using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Tests.Support;
using static DevOpsDeck.Phone.Tests.Writing.AutoCompleteTests;

namespace DevOpsDeck.Phone.Tests.Writing;

/// <summary>The line under a pull request while "Change pull requests" is off.</summary>
public sealed class SwitchLineTests
{
    private const int Own = 4821;
    private const int Theirs = 4830;
    private const int OwnDraft = 4802;

    [Test]
    [Arguments(Own)]
    [Arguments(Theirs)]
    [Arguments(OwnDraft)]
    public async Task Off_an_open_one_has_the_line_and_on_it_has_not(int id)
    {
        using var phone = await OpenAsync(new Wire(), id, isOn: false);
        await Assert.That(Shows(phone, id)).IsTrue();
        Switch(phone, on: true);
        await Assert.That(Shows(phone, id)).IsFalse();
        Switch(phone, on: false);
        await Assert.That(Shows(phone, id)).IsTrue();
    }

    [Test]
    public async Task One_that_is_closed_has_none()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Theirs, isOn: false);
        Change(wire, "closed", Theirs);
        await Page(phone, Theirs).RefreshAsync();
        await Assert.That(Shows(phone, Theirs)).IsFalse();
    }

    [Test]
    public async Task One_that_is_not_read_has_none()
    {
        using var phone = await OpenAsync(new Wire(), Own, isOn: false);
        await Assert.That(Shows(phone, Theirs)).IsFalse();
    }

    /// <summary>The cross hides it for good, after a restart and after the switch was on and off again. Nothing is asked of Azure DevOps and nothing is turned on.</summary>
    [Test]
    public async Task The_cross_hides_it_for_good()
    {
        var wire = new Wire();
        using var phone = await OpenAsync(wire, Own, isOn: false);
        wire.Clear();
        phone.App.HideSwitchLine();
        await Assert.That(Shows(phone, Own)).IsFalse();
        await Assert.That((wire.Read.Count, wire.Written.Count, phone.App.Settings.Shown!.ChangePullRequests)).IsEqualTo((0, 0, false));
        Switch(phone, on: true);
        Switch(phone, on: false);
        await Assert.That(Shows(phone, Own)).IsFalse();
        await Assert.That(phone.Again().Settings.SwitchLineHidden).IsTrue();
    }

    /// <summary>Settings opened from the line begins at the switch, also after Android stopped the app; back is the pull request again.</summary>
    [Test]
    public async Task Settings_at_the_switch_is_kept_and_back_returns()
    {
        var navigation = new Navigation();
        navigation.Push(new PullRequestScreen(Own));
        navigation.Push(new SettingsScreen(AtSwitch: true));
        var restored = new Navigation();
        restored.Restore(navigation.Save());
        await Assert.That(restored.Top).IsEqualTo(new SettingsScreen(AtSwitch: true));
        restored.Back();
        await Assert.That(restored.Top).IsEqualTo(new PullRequestScreen(Own));
    }

    private static bool Shows(InventedApp phone, int id) => phone.App.ShowsSwitchLine(Page(phone, id));

    private static void Switch(InventedApp phone, bool on) => phone.App.Set(s => s.WithShown(p => p with { ChangePullRequests = on }));
}
