using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Tests.Shell;

public class PaletteViewModelTests
{
    private static readonly string[] _titles = ["Go to My work", "Go to Settings", "Theme: dark", "Theme: light"];

    [Test]
    public async Task Opens_with_every_command_and_the_first_selected()
    {
        var palette = Open(out _);

        await Assert.That(palette.Items).Count().IsEqualTo(4);
        await Assert.That(palette.Selected!.Title).IsEqualTo("Go to My work");
        await Assert.That(palette.HasNoMatches).IsFalse();
    }

    [Test]
    public async Task Filter_needs_every_word_in_any_order()
    {
        var palette = Open(out _);

        palette.Filter = "dark THEME";

        await Assert.That(palette.Items.Select(c => c.Title)).IsEquivalentTo(["Theme: dark"]);
        palette.Filter = "nothing like it";
        await Assert.That(palette.HasNoMatches).IsTrue();
        await Assert.That(palette.Selected).IsNull();
    }

    [Test]
    public async Task Arrow_keys_move_and_wrap()
    {
        var palette = Open(out _);

        palette.MoveSelection(-1);
        await Assert.That(palette.Selected!.Title).IsEqualTo("Theme: light");
        palette.MoveSelection(1);
        await Assert.That(palette.Selected!.Title).IsEqualTo("Go to My work");
        palette.MoveSelection(1);
        await Assert.That(palette.Selected!.Title).IsEqualTo("Go to Settings");
    }

    [Test]
    public async Task Enter_runs_the_selection_and_closes()
    {
        var palette = Open(out var ran);

        palette.MoveSelection(1);
        palette.RunSelected();

        await Assert.That(ran).IsEquivalentTo(["Go to Settings"]);
        await Assert.That(palette.IsOpen).IsFalse();
    }

    [Test]
    public async Task Reopening_clears_the_filter()
    {
        var palette = Open(out _);
        palette.Filter = "theme";
        palette.Close();

        palette.Open(palette.Items.ToList());

        await Assert.That(palette.Filter).IsEmpty();
    }

    private static PaletteViewModel Open(out List<string> ran)
    {
        var log = new List<string>();
        ran = log;
        var palette = new PaletteViewModel();
        palette.Open(_titles.Select(t => new PaletteCommand(t, () => log.Add(t))).ToList());
        return palette;
    }
}
