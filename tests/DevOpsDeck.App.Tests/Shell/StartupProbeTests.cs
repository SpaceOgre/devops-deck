using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Tests.Shell;

public class StartupProbeTests
{
    [Test]
    public async Task Reads_the_path_after_the_argument()
    {
        var path = StartupProbe.ReadOutputPath(["--other", StartupProbe.Argument, "startup.txt"]);

        await Assert.That(path).IsEqualTo("startup.txt");
    }

    [Test]
    public async Task Is_off_without_the_argument()
    {
        await Assert.That(StartupProbe.ReadOutputPath(["--other"])).IsNull();
        await Assert.That(StartupProbe.ReadOutputPath(null)).IsNull();
    }

    [Test]
    public async Task Is_off_when_the_argument_has_no_path()
    {
        await Assert.That(StartupProbe.ReadOutputPath([StartupProbe.Argument])).IsNull();
    }
}
