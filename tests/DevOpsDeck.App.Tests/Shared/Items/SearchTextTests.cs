using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Tests.Shared.Items;

/// <summary>A text of the Search API with the words it found marked in it.</summary>
public sealed class SearchTextTests
{
    [Test]
    [Arguments("the <highlighthit>rollout</highlighthit> and <HIGHLIGHTHIT>roll</HIGHLIGHTHIT>back", "the rollout and rollback", new[] { 4, 7, 16, 4 })]
    [Arguments("  one\r\n\t two  <highlighthit>three</highlighthit>  ", "one two three", new[] { 8, 5 })]
    [Arguments("<highlighthit></highlighthit>none", "none", new int[0])]
    [Arguments("<highlighthit>never closed", "never closed", new int[0])]
    [Arguments("closed only</highlighthit>", "closed only", new int[0])]
    [Arguments("<highlighthit>a<highlighthit>b</highlighthit>c</highlighthit>", "abc", new[] { 0, 2 })]
    [Arguments("<b>&amp; <script>", "<b>&amp; <script>", new int[0])]
    [Arguments(null, "", new int[0])]
    public async Task The_marks_become_places_in_plain_text(string? written, string text, int[] places)
    {
        var marked = SearchText.Marked(written);
        await Assert.That(marked.Text).IsEqualTo(text);
        await Assert.That(marked.Hits).IsEquivalentTo(places.Chunk(2).Select(p => new CharRange(p[0], p[1])));
    }
}
