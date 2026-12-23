using DevOpsDeck.App.Shared.Lists;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.App.Tests.Shared.Lists;

public class TimeTextTests
{
    [Test]
    [Arguments(0, "now")]
    [Arguments(45, "45m")]
    [Arguments(5 * 60, "5h")]
    [Arguments(3 * 24 * 60, "3d")]
    [Arguments(43 * 24 * 60, "6w")]
    public async Task Ages_are_short(int minutes, string expected)
    {
        await Assert.That(TimeText.Age(TimeSpan.FromMinutes(minutes))).IsEqualTo(expected);
    }

    [Test]
    public async Task No_time_has_no_age()
    {
        await Assert.That(TimeText.Age(null, DateTimeOffset.UnixEpoch)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task The_status_shows_the_update_in_the_time_providers_zone()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 9, 30, 0, TimeSpan.Zero));
        time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("Test+2", TimeSpan.FromHours(2), "Test+2", "Test+2"));

        await Assert.That(TimeText.Status(time.GetUtcNow(), isRefreshing: true, time)).IsEqualTo("Updated 11:30");
        await Assert.That(TimeText.Status(null, isRefreshing: true, time)).IsEqualTo("Loading…");
        await Assert.That(TimeText.Status(null, isRefreshing: false, time)).IsEqualTo(string.Empty);
    }
}
