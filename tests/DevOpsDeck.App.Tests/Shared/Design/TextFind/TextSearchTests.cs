using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Design.TextFind;

namespace DevOpsDeck.App.Tests.Shared.Design.TextFind;

/// <summary>The find box's search, shared by the job log and the diff: case, places, the cap and the count's words.</summary>
public class TextSearchTests
{
    private static List<CharRange> Places(string text, string query, bool matchCase = false, int max = TextSearch.MaxMatches)
    {
        var found = new List<CharRange>();
        TextSearch.FindIn(text, query, matchCase, found, max);
        return found;
    }

    [Test]
    public async Task Case_is_ignored_unless_asked_and_places_do_not_overlap()
    {
        await Assert.That(Places("Retry retry RETRY", "retry").Count).IsEqualTo(3);
        await Assert.That(Places("Retry retry RETRY", "retry", matchCase: true)).IsEquivalentTo([new CharRange(6, 5)], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(Places("aaaa", "aa").Count).IsEqualTo(2);
        await Assert.That(Places("straße", "STRASSE")).IsEmpty();
        await Assert.That(Places("anything", "")).IsEmpty();
        await Assert.That(Places("x x x x", "x", max: 2).Count).IsEqualTo(2);
    }

    [Test]
    public async Task The_count_says_where_the_current_place_is()
    {
        await Assert.That(TextSearch.CountText(2, 12, true)).IsEqualTo("3 of 12");
        await Assert.That(TextSearch.CountText(-1, 12, true)).IsEqualTo("12 matches");
        await Assert.That(TextSearch.CountText(-1, 1, true)).IsEqualTo("1 match");
        await Assert.That(TextSearch.CountText(-1, 0, true)).IsEqualTo("No matches");
        await Assert.That(TextSearch.CountText(0, TextSearch.MaxMatches, true)).IsEqualTo("1 of 10000+");
        await Assert.That(TextSearch.CountText(-1, 0, false)).IsEmpty();
    }
}
