using DevOpsDeck.App.Features.Pipelines;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// Where an open job's steps go (<see cref="JobLogLayout"/>): a column beside the log once the pane holds the column's
/// minimum, the divider and the log's minimum; at the saved width, kept between the column's minimum and what leaves the
/// log its own; above the log in a narrower pane.
/// </summary>
public class JobLogLayoutTests
{
    private static readonly LogStepsLimits _limits = LogStepsLimits.Standard;

    [Test]
    public async Task The_steps_are_beside_the_log_from_the_pane_that_holds_both_minimums()
    {
        await Assert.That(_limits.PaneMin).IsEqualTo(684);
        await Assert.That(JobLogLayout.Compute(_limits.PaneMin, null, _limits)).IsEqualTo(new LogStepsColumn(true, _limits.Min, _limits.Min));
        await Assert.That(JobLogLayout.Compute(_limits.PaneMin - 1, null, _limits).Beside).IsFalse();
        await Assert.That(JobLogLayout.Compute(440, null, _limits).Beside).IsFalse(); // the side pane
    }

    [Test]
    [Arguments(1200, null, 320)] // until dragged: the token's width
    [Arguments(1200, 500.0, 500)] // the saved width
    [Arguments(800, 500.0, 316)] // narrowed so the log keeps 480 beside it
    [Arguments(1200, 100.0, 200)] // never below the column's minimum
    public async Task The_column_takes_its_saved_width_within_its_limits(double pane, double? saved, double expected) =>
        await Assert.That(JobLogLayout.Compute(pane, saved, _limits).Width).IsEqualTo(expected);

    // An unknown width counted as wide, so a 440 px side pane drew the column beside, then flipped.
    [Test]
    [Arguments(double.NaN)]
    [Arguments(0.0)]
    [Arguments(double.PositiveInfinity)]
    public async Task Before_its_width_is_known_the_steps_start_above_the_log(double pane) =>
        await Assert.That(JobLogLayout.Compute(pane, 400, _limits)).IsEqualTo(new LogStepsColumn(false, 0, 0));

    // The drag's maximum is part of the layout, so a resized pane lays the column out again.
    [Test]
    [Arguments(1200, 716)] // 1200 - 4 - 480
    [Arguments(900, 416)]
    [Arguments(1600, 1116)]
    public async Task The_widest_a_drag_may_make_the_column_follows_the_pane(double pane, double max) =>
        await Assert.That(JobLogLayout.Compute(pane, null, _limits).Max).IsEqualTo(max);
}
