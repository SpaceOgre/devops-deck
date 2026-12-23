using System.Xml.Linq;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Design;

/// <summary>What gives way in a pane's row of buttons, in which order, and that nothing is lost on the way.</summary>
public class ActionRowLayoutTests
{
    private const double Spacing = 8;
    private const double More = 70;

    // The pull request's row: the vote shortens, Comment leaves, the vote loses its text, auto-complete leaves last.
    private static readonly ActionSlot[] _voted =
    [
        new(200, 180, 90, 50, Shortens: 1, DropsText: 3),
        new(170, 150, 150, 150, Leaves: 4),
        new(100, 80, 80, 80, Leaves: 2),
    ];

    private static readonly ActionSlot[] _plain = [new(100, 80, 80, 80), new(120, 100, 60, 60), new(90, 70, 70, 70)];

    [Test]
    [Arguments(564, "Full Full Full")] // 200 + 170 + 100 + 70 and three spaces
    [Arguments(563, "NoKeys NoKeys NoKeys")]
    [Arguments(504, "NoKeys NoKeys NoKeys")] // 180 + 150 + 80 + 70 + 24
    [Arguments(503, "Compact NoKeys NoKeys")]
    [Arguments(414, "Compact NoKeys NoKeys")]
    [Arguments(413, "Compact NoKeys -")]
    [Arguments(326, "Compact NoKeys -")]
    [Arguments(325, "Icon NoKeys -")]
    [Arguments(286, "Icon NoKeys -")]
    [Arguments(285, "NoKeys - -")] // auto-complete left: the vote's words have room again
    [Arguments(257, "Compact - -")]
    [Arguments(167, "Icon - -")]
    public async Task The_pull_requests_row_gives_way_in_the_order_it_states(double width, string expected)
    {
        await Assert.That(Text(ActionRowLayout.Compute(width, Spacing, More, true, _voted))).IsEqualTo(expected);
    }

    [Test]
    [Arguments(374, "Full Full Full")] // no lines of its own: without More, 100 + 120 + 90 + 16
    [Arguments(325, "NoKeys NoKeys NoKeys")]
    [Arguments(265, "NoKeys Compact Compact")]
    [Arguments(226, "NoKeys Compact Compact")] // the last width without More
    [Arguments(225, "NoKeys - -")] // More takes as much as the button that left: the next one leaves too
    [Arguments(200, "NoKeys - -")]
    public async Task Buttons_without_a_stated_step_shorten_then_leave_from_the_right(double width, string expected)
    {
        var plan = ActionRowLayout.Compute(width, Spacing, More, false, _plain);

        await Assert.That(Text(plan)).IsEqualTo(expected);
        await Assert.That(plan.ShowsMore).IsEqualTo(expected.Contains('-', StringComparison.Ordinal));
    }

    [Test]
    public async Task At_every_width_the_row_fits_and_the_first_button_and_more_stay()
    {
        var wrong = new List<string>();
        foreach (var slots in new[] { _voted, _plain })
        {
            for (var width = 700; width >= 0; width--)
            {
                var plan = ActionRowLayout.Compute(width, Spacing, More, true, slots);
                var shown = plan.Places.Where(p => !p.InMore).ToList();
                var used = shown.Sum(p => p.Width) + More + (shown.Count * Spacing);
                if (plan.Places[0].InMore || !plan.ShowsMore || (used > width && plan.Places[0].Width > 0))
                {
                    wrong.Add($"{width}: {Text(plan)}, {used} px");
                }
            }
        }

        await Assert.That(wrong).IsEmpty();
    }

    [Test]
    public async Task With_nothing_left_to_give_the_first_buttons_text_is_cut()
    {
        var plan = ActionRowLayout.Compute(120, Spacing, More, true, _plain);

        await Assert.That(Text(plan)).IsEqualTo("Compact - -");
        await Assert.That(plan.Places[0].Width).IsEqualTo(120 - More - Spacing);
    }

    [Test]
    public async Task A_row_without_buttons_is_more_alone()
    {
        await Assert.That(ActionRowLayout.Compute(100, Spacing, More, true, []).ShowsMore).IsTrue();
        await Assert.That(ActionRowLayout.Compute(100, Spacing, More, false, []).ShowsMore).IsFalse();
    }

    [Test]
    public async Task Every_row_and_menu_button_in_a_view_says_which_item_it_acts_on()
    {
        XNamespace controls = "using:DevOpsDeck.App.Shared.Design.Controls";
        var without = AppSources.Files("src/DevOpsDeck.App", ".axaml")
            .SelectMany(f => XDocument.Parse(f.Text).Descendants()
                .Where(e => e.Name == controls + "ActionRow" || (e.Name == controls + "ActionMenuButton" && e.Parent?.Name != controls + "ActionRow"))
                .Where(e => e.Attribute("Subject") is null)
                .Select(e => $"{f.Path}: {e.Name.LocalName}"));

        await Assert.That(without).IsEmpty().Because("an open menu closes when its Subject changes, so it never acts on another item");
    }

    private static string Text(ActionRowPlan plan) => string.Join(" ", plan.Places.Select(p => p.InMore ? "-" : p.Form.ToString()));
}
