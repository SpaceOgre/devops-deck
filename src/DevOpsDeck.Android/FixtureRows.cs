#if FIXTURES
using Avalonia.Controls;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.PhoneUi.Controls;
using DevOpsDeck.PhoneUi.Screens;

namespace DevOpsDeck.PhoneUi;

/// <summary>The rows of Settings that only the fixture build has.</summary>
internal static class FixtureRows
{
    internal static IEnumerable<SettingsRow> Of(Phone.PhoneApp app) =>
    [
        new("pretend", [AndroidHost.Invented.Pretends], Pretending),
        new("stored", [], Stored),
        new("pretend version", [PretendVersion.Chosen], () => PretendVersion.Row(app)),
    ];

    private static Control Pretending() => Ui.Setting(
        "Pretend", "this build only", Ui.Picker("Pretend", Enum.GetValues<Pretend>(), AndroidHost.Invented.Pretends, p => p.ToString(), p => AndroidHost.Invented.Pretends = p), "Pretend", null);

    private static StackPanel Stored()
    {
        var column = new StackPanel();
        column.Children.Add(Ui.Setting("What is stored of the token", "this build only", null, "Show what is stored of the token", () => _ = ShowAsync()));
        return column;

        async Task ShowAsync()
        {
            var stored = await Task.Run(AndroidHost.Stored);
            if (column.Children.Count > 1)
            {
                column.Children.RemoveAt(1);
            }

            column.Children.Add(Ui.Padded(Ui.Small(stored, "Text.Secondary"), Sizes.Gap));
        }
    }
}
#endif
