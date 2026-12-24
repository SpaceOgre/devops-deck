using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Shared.Sync;

public class SyncScheduleTests
{
    private static readonly DateTimeOffset _t0 = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
    private static readonly SyncSourceOptions _options = new("key", TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5));

    [Test]
    public async Task Refreshes_at_once_on_start()
    {
        var schedule = new SyncSchedule(_options);

        await Assert.That(schedule.TimeUntilNext(_t0, windowVisible: true, pageVisible: false)).IsEqualTo(TimeSpan.Zero);
    }

    [Test]
    public async Task Uses_the_visible_or_background_interval()
    {
        var schedule = Attempted();

        await Assert.That(schedule.TimeUntilNext(_t0.AddSeconds(10), true, pageVisible: true)).IsEqualTo(TimeSpan.FromSeconds(20));
        await Assert.That(schedule.TimeUntilNext(_t0.AddSeconds(10), true, pageVisible: false)).IsEqualTo(TimeSpan.FromSeconds(290));
        await Assert.That(schedule.TimeUntilNext(_t0.AddMinutes(10), true, pageVisible: false)).IsEqualTo(TimeSpan.Zero);
    }

    [Test]
    public async Task Pauses_while_the_window_is_hidden()
    {
        var schedule = Attempted();

        await Assert.That(schedule.TimeUntilNext(_t0.AddHours(1), windowVisible: false, pageVisible: true)).IsNull();
    }

    [Test]
    public async Task While_hidden_a_source_notifications_need_polls_every_five_minutes_doubled_on_battery_saver()
    {
        var schedule = Attempted();

        await Assert.That(SyncSchedule.HiddenInterval).IsEqualTo(TimeSpan.FromMinutes(5));
        await Assert.That(schedule.TimeUntilNext(_t0.AddMinutes(1), windowVisible: false, pageVisible: true, pollsWhileHidden: true))
            .IsEqualTo(TimeSpan.FromMinutes(4));
        await Assert.That(schedule.TimeUntilNext(_t0.AddMinutes(1), false, false, pollsWhileHidden: true, batterySaver: true))
            .IsEqualTo(TimeSpan.FromMinutes(9));
        await Assert.That(schedule.TimeUntilNext(_t0.AddMinutes(1), false, false, pollsWhileHidden: false, batterySaver: true)).IsNull();

        // Battery saver changes nothing while the window can be seen.
        await Assert.That(schedule.TimeUntilNext(_t0.AddMinutes(1), true, false, pollsWhileHidden: true, batterySaver: true))
            .IsEqualTo(TimeSpan.FromMinutes(4));
    }

    [Test]
    public async Task While_hidden_the_rate_limit_still_slows_down_and_holds_back()
    {
        var schedule = Attempted();
        schedule.RecordRateLimit(new AdoRateLimitStatus("Core", 200, 10, _t0.AddHours(1), null, _t0));

        await Assert.That(schedule.TimeUntilNext(_t0, false, false, pollsWhileHidden: true)).IsEqualTo(SyncSchedule.HiddenInterval * _options.SlowdownFactor);

        var held = Attempted();
        held.RecordRateLimited(_t0, TimeSpan.FromMinutes(30));
        await Assert.That(held.TimeUntilNext(_t0, false, false, pollsWhileHidden: true)).IsEqualTo(TimeSpan.FromMinutes(30));
    }

    [Test]
    public async Task A_list_beside_another_projects_has_its_own_interval_only_while_its_page_is_shown()
    {
        var schedule = Attempted();
        var beside = TimeSpan.FromMinutes(2);

        await Assert.That(schedule.TimeUntilNext(_t0, true, pageVisible: true, beside: beside)).IsEqualTo(beside);
        await Assert.That(schedule.TimeUntilNext(_t0, true, pageVisible: false, beside: beside)).IsEqualTo(_options.BackgroundInterval);
        await Assert.That(schedule.TimeUntilNext(_t0, false, true, pollsWhileHidden: true, beside: beside)).IsEqualTo(SyncSchedule.HiddenInterval);
    }

    [Test]
    public async Task With_little_left_a_list_beside_waits_for_the_reset_but_not_for_one_far_away()
    {
        var beside = TimeSpan.FromMinutes(1);
        var schedule = Attempted();
        schedule.RecordRateLimit(new AdoRateLimitStatus("Core", 200, 10, _t0.AddMinutes(8), null, _t0));
        await Assert.That(schedule.TimeUntilNext(_t0, true, true, beside: beside)).IsEqualTo(TimeSpan.FromMinutes(8));

        var far = Attempted();
        far.RecordRateLimit(new AdoRateLimitStatus("Core", 200, 10, _t0.AddHours(5), null, _t0));
        await Assert.That(far.TimeUntilNext(_t0, true, true, beside: beside)).IsEqualTo(_options.BackgroundInterval * _options.SlowdownFactor);
        far.RequestNow();
        await Assert.That(far.TimeUntilNext(_t0, true, true, beside: beside)).IsEqualTo(TimeSpan.Zero);
    }

    [Test]
    public async Task After_a_hold_the_project_in_front_is_read_before_those_beside()
    {
        var schedule = Attempted();
        schedule.RecordRateLimited(_t0, TimeSpan.FromMinutes(5));

        await Assert.That(schedule.TimeUntilNext(_t0, true, true)).IsEqualTo(TimeSpan.FromMinutes(5));
        await Assert.That(schedule.TimeUntilNext(_t0, true, true, beside: TimeSpan.FromMinutes(1)))
            .IsEqualTo(TimeSpan.FromMinutes(5) + SyncSchedule.BesideAfterHold);
    }

    [Test]
    public async Task A_manual_refresh_is_due_at_once()
    {
        var schedule = Attempted();

        schedule.RequestNow();

        await Assert.That(schedule.TimeUntilNext(_t0.AddSeconds(1), true, true)).IsEqualTo(TimeSpan.Zero);
    }

    [Test]
    public async Task Retry_after_holds_even_a_manual_refresh()
    {
        var schedule = Attempted();

        schedule.RecordRateLimit(new AdoRateLimitStatus("Core", null, null, null, TimeSpan.FromSeconds(90), _t0));
        schedule.RequestNow();

        await Assert.That(schedule.TimeUntilNext(_t0.AddSeconds(30), true, true)).IsEqualTo(TimeSpan.FromSeconds(60));
    }

    [Test]
    public async Task Little_remaining_slows_polling_until_the_reset()
    {
        var schedule = Attempted();

        schedule.RecordRateLimit(new AdoRateLimitStatus("Core", 200, 10, _t0.AddMinutes(10), null, _t0));

        await Assert.That(schedule.TimeUntilNext(_t0, true, pageVisible: true)).IsEqualTo(TimeSpan.FromSeconds(120));
        await Assert.That(schedule.TimeUntilNext(_t0.AddMinutes(11), true, pageVisible: true)).IsEqualTo(TimeSpan.Zero);
    }

    [Test]
    public async Task Plenty_remaining_changes_nothing()
    {
        var schedule = Attempted();

        schedule.RecordRateLimit(new AdoRateLimitStatus("Core", 200, 150, _t0.AddMinutes(10), null, _t0));

        await Assert.That(schedule.TimeUntilNext(_t0, true, pageVisible: true)).IsEqualTo(TimeSpan.FromSeconds(30));
    }

    [Test]
    public async Task A_rate_limited_failure_waits_its_retry_after_or_a_minute()
    {
        var schedule = Attempted();
        schedule.RecordRateLimited(_t0, TimeSpan.FromMinutes(2));
        await Assert.That(schedule.TimeUntilNext(_t0, true, true)).IsEqualTo(TimeSpan.FromMinutes(2));

        var other = Attempted();
        other.RecordRateLimited(_t0, null);
        await Assert.That(other.TimeUntilNext(_t0, true, true)).IsEqualTo(TimeSpan.FromMinutes(1));
    }

    [Test]
    public async Task The_same_rate_limit_status_counts_once()
    {
        var schedule = Attempted();
        var status = new AdoRateLimitStatus("Core", null, null, null, TimeSpan.FromSeconds(60), _t0);
        schedule.RecordRateLimit(status);
        schedule.RecordAttempt(_t0.AddMinutes(5));

        schedule.RecordRateLimit(status);

        await Assert.That(schedule.TimeUntilNext(_t0.AddMinutes(5), true, true)).IsEqualTo(TimeSpan.FromSeconds(30));
    }

    private static SyncSchedule Attempted()
    {
        var schedule = new SyncSchedule(_options);
        schedule.RecordAttempt(_t0);
        return schedule;
    }
}
