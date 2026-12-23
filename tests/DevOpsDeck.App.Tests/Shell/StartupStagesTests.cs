using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Tests.Shell;

public class StartupStagesTests
{
    [Test]
    public async Task A_block_lists_the_stages_earliest_first_and_ends_with_a_separator()
    {
        var text = StartupStages.Format(
        [
            (StartupStages.Idle, 410.4),
            (StartupStages.Main, 18.2),
            (StartupStages.FirstFrame, 351.6),
        ]);

        await Assert.That(text).IsEqualTo("main\t18\nfirst-frame\t352\nidle\t410\n--\n");
    }

    [Test]
    public async Task The_stage_names_are_distinct_and_in_start_up_order()
    {
        var names = StartupStages.Names.ToList();

        await Assert.That(names.Distinct().Count()).IsEqualTo(names.Count);
        await Assert.That(names[0]).IsEqualTo(StartupStages.Main);
        await Assert.That(names.IndexOf(StartupStages.Shown)).IsLessThan(names.IndexOf(StartupStages.Opened));
        await Assert.That(names.IndexOf(StartupStages.Opened)).IsLessThan(names.IndexOf(StartupStages.FirstFrame));
    }

    [Test]
    public async Task Reads_its_file_after_the_argument()
    {
        await Assert.That(StartupProbe.ReadValue(["--startup-probe", "a.txt", StartupStages.Argument, "stages.txt"], StartupStages.Argument))
            .IsEqualTo("stages.txt");
    }
}
