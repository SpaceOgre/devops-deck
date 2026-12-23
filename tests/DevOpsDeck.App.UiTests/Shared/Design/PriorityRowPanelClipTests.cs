using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// <see cref="PriorityRowPanel"/> keeps every part inside the slot it gives it: a part it drops (given no width) draws
/// nothing, also one with a fixed size of its own (a 16 px icon), which Avalonia arranges at its own width centred on the
/// slot whatever the slot's width, so clipping it to its own bounds is not enough.
/// </summary>
public class PriorityRowPanelClipTests
{
    [Test]
    public async Task A_dropped_part_with_a_fixed_width_draws_nothing_and_a_shown_one_draws_whole()
    {
        var (dropped, shown) = await HeadlessApp.RunAsync(async () =>
        {
            var title = new TextBlock { Text = "A title that takes the room", TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
            PriorityRowPanel.SetGiveWay(title, 9);
            PriorityRowPanel.SetMinimum(title, 0);
            PriorityRowPanel.SetDrops(title, false);
            var icon = new Border { Width = 16, Height = 16, Background = Avalonia.Media.Brushes.Black, VerticalAlignment = VerticalAlignment.Center };
            PriorityRowPanel.SetGiveWay(icon, 1);
            PriorityRowPanel.SetDockRight(icon, true);
            var panel = new PriorityRowPanel { Spacing = 8, Children = { title, icon } };
            var window = new Window { Width = 600, Height = 100, Content = new Border { Child = panel, HorizontalAlignment = HorizontalAlignment.Left } };
            window.Show();

            panel.Width = 60;
            window.UpdateLayout();
            var narrow = Drawn(icon);

            panel.Width = 600;
            window.UpdateLayout();
            var wide = Drawn(icon);
            window.Close();
            await Task.CompletedTask;
            return (Dropped: narrow, Shown: wide);
        });

        await Assert.That(dropped).IsEqualTo(0);
        await Assert.That(shown).IsEqualTo(16);
    }

    // The width a control draws: its bounds cut by its own clip (ClipToBounds, Clip).
    private static double Drawn(Control control)
    {
        var rect = new Rect(control.Bounds.Size);
        if (control.Clip is { } clip)
        {
            rect = rect.Intersect(clip.Bounds);
        }

        return rect.Width;
    }
}
