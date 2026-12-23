using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Settings;

public class ListPaneWidthTests
{
    [Test]
    public async Task The_list_pane_width_is_saved_in_settings_and_read_back()
    {
        using var test = new TestServices();
        var width = new ListPaneWidth(test.Services.Settings);
        await Assert.That(width.Value).IsNull();

        width.Save(612.4);
        width.Save(double.NaN);
        width.Save(-3);

        await Assert.That(width.Value).IsEqualTo(612);
        await Assert.That(new ListPaneWidth(new SettingsStore(test.Services.Paths.SettingsFile)).Value).IsEqualTo(612);
        var file = await File.ReadAllTextAsync(test.Services.Paths.SettingsFile);
        await Assert.That(file).Contains("\"listPaneWidth\": 612");
    }
}
