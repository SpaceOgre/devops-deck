using System.Globalization;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone.Diagrams;

namespace DevOpsDeck.Phone.Tests.Diagrams;

/// <summary>The round background of a button over a drawing: its icon and words are read over any colour of a drawing.</summary>
public sealed class LargeDiagramButtonTests
{
    [Test]
    public async Task A_button_is_read_over_black_and_over_white()
    {
        var tokens = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "android", "Tokens.axaml"));
        var raised = Colours(tokens, "Surface.Raised");
        var text = Colours(tokens, "Text.Primary");
        await Assert.That(raised.Count).IsEqualTo(2);

        for (var theme = 0; theme < raised.Count; theme++)
        {
            foreach (var drawing in new[] { "#000000", "#FFFFFF" })
            {
                var behind = Mixed(raised[theme], drawing, LargeDiagram.ButtonSolidness);
                await Assert.That(Contrast.Ratio(text[theme], behind)).IsGreaterThanOrEqualTo(Contrast.MinimumText).Because($"{theme}: over {drawing}");
            }
        }
    }

    private static List<string> Colours(string tokens, string key) =>
        [.. Regex.Matches(tokens, $@"x:Key=""{Regex.Escape(key)}"" Color=""(#\w+)""").Select(m => m.Groups[1].Value)];

    private static string Mixed(string over, string under, double alpha)
    {
        static int Channel(string colour, int at) => int.Parse(colour.AsSpan(1 + (2 * at), 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return "#" + string.Concat(Enumerable.Range(0, 3).Select(i =>
            ((int)Math.Round((alpha * Channel(over, i)) + ((1 - alpha) * Channel(under, i)))).ToString("X2", CultureInfo.InvariantCulture)));
    }
}
