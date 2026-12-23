using DevOpsDeck.App.Features.WorkItems;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>
/// How the Environments table's columns share the room left once the change column has given way: each its natural
/// width (at least a plain cell's), and when they do not fit, the widest narrow first, all to one level, none below a
/// plain cell.
/// </summary>
public class EnvironmentTableFitTests
{
    [Test]
    [Arguments(new double[] { 120, 40, 50 }, 400, new double[] { 120, 64, 64 })] // room enough: natural, at least 64
    [Arguments(new double[] { 120, 40, 50 }, 228, new double[] { 100, 64, 64 })] // the widest narrows first
    [Arguments(new double[] { 120, 110, 50 }, 254, new double[] { 95, 95, 64 })] // two wide ones narrow to one level
    [Arguments(new double[] { 120, 40, 50 }, 100, new double[] { 64, 64, 64 })] // never below a plain cell
    public async Task Columns_keep_their_width_until_the_room_runs_out_then_the_widest_narrow(double[] natural, double room, double[] expected)
    {
        var widths = EnvironmentTable.Fit(natural, 64, room);

        await Assert.That(widths.Select(w => Math.Round(w, 3))).IsEquivalentTo(expected, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }
}
